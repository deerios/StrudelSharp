namespace StrudelSharp.Audio;

/// <summary>
/// Turns a pattern into sound. <see cref="Read"/> produces the next samples whenever the audio device asks for them: interleaved,
/// in stereo unless there are more channels, and normally between -1 and 1 but louder where the pattern is too loud.
/// </summary>
public sealed class StrudelPlayer
{
    private const double Tick = 0.05; // seconds of the pattern that are read at a time
    private const double Lookahead = 0.07; // read this much early, because stretched notes and ducking start before their event

    private readonly SoundBank _sounds;
    private readonly Dictionary<double, Orbit> _orbits = [];
    private readonly Dictionary<string, Bus> _buses = [];
    private readonly PriorityQueue<Voice, (double, long)> _waiting = new();
    private readonly List<Voice> _playing = []; // the oldest first
    private readonly Dictionary<string, (double Time, List<Voice> Voices)> _cutGroups = [];
    private readonly HashSet<string> _warnings = [];
    private readonly float[][] _mix;
    private readonly Random _random = new(1);
    private int _mixPosition = Block.Size;
    private long _blocks, _voiceCount;

    // The tempo is constant since a checkpoint, where the pattern was at _checkpointCycle at the time _checkpointTime
    private double _cps, _lastEnd, _checkpointCycle, _checkpointTime;
    private int _ticks;
    private long _ticksSinceCheckpoint;
    private double? _newCps;
    private Dictionary<double, Fraction> _timelines = [];

    /// <param name="pattern">The pattern to play.</param>
    /// <param name="cps">The tempo in cycles per second.</param>
    /// <param name="sampleRate">Samples per second for each channel.</param>
    /// <param name="sounds">The sounds to use, by default <see cref="SoundBank.Default"/>.</param>
    /// <param name="outputChannels">How many channels the audio device has. The control <c>channels</c> picks the ones to play on.</param>
    public StrudelPlayer(Pattern pattern, double cps = 0.5, int sampleRate = 44100, SoundBank? sounds = null, int outputChannels = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputChannels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cps);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 3000);
        (Pattern, _cps, SampleRate, _sounds) = (pattern, cps, sampleRate, sounds ?? SoundBank.Default);
        _mix = [.. Enumerable.Range(0, outputChannels).Select(_ => new float[Block.Size])];
    }

    public int SampleRate { get; }
    public int OutputChannels => _mix.Length;

    /// <summary>How many notes can sound at the same time. When there are more, the oldest fade out.</summary>
    public int MaxPolyphony { get; set => field = Math.Max(1, value); } = 128;
    /// <summary>Gives each orbit a pair of output channels: 1 and 2 for the first, 3 and 4 for the second, and so on.</summary>
    public bool MultiChannelOrbits { get; set; }
    /// <summary>Changes what the gain and the other volume controls mean, for example <c>x => x * x</c> for finer steps when quiet.</summary>
    public Func<double, double> GainCurve { get; set; } = x => x;
    /// <summary>Controls for events that do not set them, for example <c>ControlMap.Of("release", 0.1)</c>.</summary>
    public ControlMap Defaults { get; set; } = ControlMap.Empty;

    /// <summary>The pattern. Setting it while playing switches over without a break.</summary>
    public Pattern Pattern { get; set => Volatile.Write(ref field, value); }
    /// <summary>The tempo in cycles per second. The control <c>cps</c> in the pattern changes it as well.</summary>
    public double Cps
    {
        get => _newCps ?? _cps;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _newCps = value;
        }
    }
    /// <summary>Forgets when each <see cref="Pattern.Timeline"/> started.</summary>
    public void ResetTimelines() => _timelines = [];

    /// <summary>Seconds played so far.</summary>
    public double Position => (double)_blocks * Block.Size / SampleRate - (double)(Block.Size - _mixPosition) / SampleRate;

    /// <summary>
    /// When true, <see cref="Read"/> waits for sounds that are still loading and errors are thrown. When false, as needed for live playback,
    /// events that are not ready are left out and problems are only reported to <see cref="Warning"/>.
    /// </summary>
    public bool WaitForSounds { get; set; }

    /// <summary>Called for problems with events, such as an unknown sound. Each message is reported once.</summary>
    public event Action<string>? Warning;

    /// <summary>Loads the sounds of the first cycles, so that none is missing when playback begins.</summary>
    public async Task LoadAsync(double cycles)
    {
        var loads = new Dictionary<string, Task>();
        foreach (var hap in Pattern.QueryArc(0, cycles))
        {
            if (!hap.HasOnset || hap.Value is not ControlMap map || IsRest(new(map))) continue;
            string key = Values.Format(new[] { LoadedSound.Name(new(map)), map["n"], map["note"], map["freq"], map["ir"], map["i"], map["room"] });
            if (!loads.ContainsKey(key)) loads[key] = LoadedSound.LoadAsync(new(map), _sounds, SampleRate).AsTask();
        }
        foreach (var load in loads.Values)
        {
            try
            {
                await load.ConfigureAwait(false);
            }
            catch (Exception e) when (!WaitForSounds)
            {
                Warn(e.Message);
            }
        }
    }

    /// <summary>Renders the start of a pattern, waiting for all sounds. The result is interleaved stereo.</summary>
    /// <seealso cref="Render(double)"/>
    public static float[] Render(Pattern pattern, double cps, double seconds, int sampleRate = 44100, SoundBank? sounds = null, Action<string>? warning = null)
    {
        var player = new StrudelPlayer(pattern, cps, sampleRate, sounds) { WaitForSounds = true };
        if (warning is not null) player.Warning += warning;
        return player.Render(seconds);
    }

    /// <summary>Renders the next seconds. Set <see cref="WaitForSounds"/> to be sure that no sound is missing.</summary>
    public float[] Render(double seconds)
    {
        var samples = new float[(int)Math.Round(seconds * SampleRate) * OutputChannels];
        Read(samples);
        return samples;
    }

    /// <summary>Fills the span with the next samples, one for each channel in turn. The length must be a multiple of the number of channels.</summary>
    public void Read(Span<float> samples)
    {
        if (samples.Length % OutputChannels != 0) throw new ArgumentException($"expected room for groups of {OutputChannels} samples", nameof(samples));
        for (int i = 0; i < samples.Length; i += OutputChannels)
        {
            if (_mixPosition == Block.Size)
            {
                RenderBlock();
                _mixPosition = 0;
            }
            for (int c = 0; c < OutputChannels; c++) samples[i + c] = _mix[c][_mixPosition];
            _mixPosition++;
        }
    }

    private void RenderBlock()
    {
        double time = (double)_blocks * Block.Size / SampleRate, end = (double)(_blocks + 1) * Block.Size / SampleRate;
        while (_ticks * Tick < end + Lookahead) ReadPattern(_ticks++ * Tick);

        while (_waiting.TryPeek(out var next, out _) && next.Start < end)
        {
            _playing.Add(_waiting.Dequeue());
            next.Begin();
            if (_playing.Count > MaxPolyphony) _playing[_playing.Count - MaxPolyphony - 1].FadeOut(next.Start, 0.25);
            // a stretched note at the very beginning would have to start before it: catch up with what cannot be heard
            if (_blocks > 0) continue;
            for (int early = (int)Math.Floor(next.Start * SampleRate / Block.Size); early < 0; early++) next.Render((double)early * Block.Size / SampleRate);
        }
        foreach (var voice in _playing)
        {
            voice.Render(time);
            voice.Mix(time);
        }
        foreach (var voice in _playing)
            if (voice.Finished) voice.Leave();
        _playing.RemoveAll(v => v.Finished);

        foreach (var channel in _mix) Array.Clear(channel);
        foreach (var orbit in _orbits.Values) orbit.Render(_mix, time);
        _blocks++;
    }

    // ---- scheduling, following Strudel's cyclist ----

    private void ReadPattern(double time)
    {
        if (_newCps is { } cps)
        {
            (_cps, _newCps) = (cps, null);
            _ticksSinceCheckpoint = 0;
        }
        if (_ticksSinceCheckpoint++ == 0) (_checkpointCycle, _checkpointTime) = (_lastEnd, time);
        double begin = _lastEnd, end = _checkpointCycle + (time + Tick - _checkpointTime) * _cps;
        bool changed;
        do
        {
            changed = false;
            _lastEnd = end;
            foreach (var hap in Query(begin, end))
            {
                var controls = hap.Value as ControlMap;
                double cycle = hap.Part.Begin.ToDouble(), start = (cycle - _checkpointCycle) / _cps + _checkpointTime;
                if (start > time + Tick) continue;
                double tempo = controls?["cps"] is { } value ? Values.ToNumber(value) : _cps;
                Schedule(hap, controls, start, tempo);
                if (tempo == _cps || tempo <= 0) continue;
                changed = true;
                _cps = tempo;
                (_checkpointCycle, _checkpointTime) = (cycle, start);
            }
            if (changed)
            {
                begin = end;
                end = _checkpointCycle + (time + Tick - _checkpointTime) * _cps;
                if (end < begin)
                {
                    _lastEnd = end;
                    break;
                }
            }
        } while (changed);
    }

    private IEnumerable<Hap> Query(double begin, double end)
    {
        try
        {
            return [.. Pattern.Query(new State(new(begin, end)) { Cps = _cps, Timelines = _timelines }).Where(h => h.HasOnset)
                .OrderBy(h => h.Part.Begin).ThenBy(h => (h.Value as ControlMap)?["cps"] is null)];
        }
        catch (Exception e) when (!WaitForSounds)
        {
            Warn(e.Message);
            return [];
        }
    }

    private static bool IsRest(ControlReader controls) => controls.Text("s") is "-" or "~" or "_" || controls.Number("speed") == 0;

    private void Schedule(Hap hap, ControlMap? map, double start, double cps)
    {
        try
        {
            if (map is null) throw new InvalidOperationException($"the event {hap} has no sound. Add .Note() or .S() to the pattern");
            map = Defaults.Union(map, (_, own) => own);
            var controls = new ControlReader(map);
            if (IsRest(controls)) return;

            double number = controls.Number("orbit", 1);
            var load = LoadedSound.LoadAsync(controls, _sounds, SampleRate);
            LoadedSound sound;
            if (load.IsCompleted || WaitForSounds) sound = load.AsTask().GetAwaiter().GetResult();
            else
            {
                Warn($"\"{LoadedSound.Name(controls)}\" is still loading, so some events are left out");
                load.AsTask().ContinueWith(t => Warn(t.Exception!.InnerException!.Message), TaskContinuationOptions.OnlyOnFaulted);
                return;
            }

            if (!_orbits.TryGetValue(number, out var orbit)) _orbits[number] = orbit = new(SampleRate, ChannelsFor(controls, number));
            if (controls.Number("stretch") is not null) start -= StretchEffect.Latency;
            Duck(controls, start);
            var voice = new Voice(controls, sound, orbit, new(start, hap.Duration.ToDouble() / cps, cps, hap.WholeOrPart.Begin.ToDouble(),
                _random, SampleRate, GainCurve, FindBus, Warn));
            if (sound.Sound is SoundBank.SampleSound) Cut(controls, voice);
            _waiting.Enqueue(voice, (start, _voiceCount++));
        }
        catch (Exception e) when (!WaitForSounds)
        {
            Warn(e.Message);
        }
    }

    /// <summary>The output channels of a new orbit, from 0. They stay the same for as long as the orbit exists.</summary>
    private int[] ChannelsFor(ControlReader controls, double orbit)
    {
        double[] channels = controls.Numbers("channels") ?? (MultiChannelOrbits && orbit > 0 ? [2 * orbit - 1, 2 * orbit] : [1, 2]);
        return [.. channels.Select(c => (int)Values.Mod(c - 1, OutputChannels))];
    }

    private Bus FindBus(object? name)
    {
        string key = Values.Format(name);
        if (!_buses.TryGetValue(key, out var bus)) _buses[key] = bus = new();
        return bus;
    }

    private void Duck(ControlReader controls, double time)
    {
        if (controls.Numbers("duckorbit") is not { } targets) return;
        double[] onsets = controls.Numbers("duckonset") ?? [0], attacks = controls.Numbers("duckattack") ?? [0.1], depths = controls.Numbers("duckdepth") ?? [1];
        for (int i = 0; i < targets.Length; i++)
        {
            double At(double[] values) => i < values.Length ? values[i] : values[0];
            if (_orbits.TryGetValue(targets[i], out var orbit)) orbit.Duck(time, At(onsets), Math.Max(At(attacks), 0.002), At(depths));
            else Warn($"orbit {targets[i]} cannot be ducked because nothing has played on it yet");
        }
    }

    /// <summary>Ends the sounds of the same cut group. With <c>scut</c>, sounds that start together do not cut each other off.</summary>
    private void Cut(ControlReader controls, Voice voice)
    {
        if (controls["cut"] is { } cut) Replace($"cut {Values.Format(cut)}", together: false);
        if (controls["scut"] is { } scut) Replace($"scut {Values.Format(scut)}", together: true);

        void Replace(string key, bool together)
        {
            if (_cutGroups.TryGetValue(key, out var group) && (!together || group.Time != voice.Start))
            {
                foreach (var previous in group.Voices) previous.FadeOut(voice.Start, 0.01);
                group = default;
            }
            var voices = group.Voices ?? [];
            voices.Add(voice);
            _cutGroups[key] = (voice.Start, voices);
        }
    }

    private void Warn(string message)
    {
        lock (_warnings)
            if (!_warnings.Add(message)) return;
        Warning?.Invoke(message);
    }
}
