namespace StrudelSharp.Audio;

/// <summary>When a note plays and what surrounds it.</summary>
/// <param name="Start">In seconds, like all times.</param>
/// <param name="Cycle">Where in the pattern the note begins. LFOs follow this, so that they go on from note to note.</param>
internal sealed record Playback(double Start, double Duration, double Cps, double Cycle, Random Random, int SampleRate,
    Func<double, double> GainCurve, Func<object?, Bus> FindBus, Action<string> Warn)
{
    public double End => Start + Duration;
}

/// <summary>A note while it is playing: its sound, its effects, and where the result goes.</summary>
internal sealed class Voice
{
    private readonly Playback _playback;
    private readonly Source _source;
    private readonly Automation _envelope;
    private readonly List<Effect> _effects = [];
    private readonly Orbit _orbit;
    private readonly Param _dry, _delay, _room, _busGain;
    private readonly Bus? _bus;
    private readonly bool _echoes; // whether one of its own effects goes on after the sound has ended
    private readonly double _releaseEnd;
    private readonly int _sampleRate;
    private Block _block = new();
    private Automation? _fade;
    private int _ringing;
    private double _time = double.NaN;

    public double Start => _playback.Start;
    public bool Finished { get; private set; }
    /// <summary>The sound of the last block that was rendered.</summary>
    public Block Output { get; private set; } = new();

    public Voice(ControlReader controls, LoadedSound sound, Orbit orbit, Playback playback)
    {
        (_playback, _orbit, _sampleRate) = (playback, orbit, playback.SampleRate);
        var (start, end, curve) = (playback.Start, playback.End, playback.GainCurve);
        Param P(double value) => new(value, _sampleRate);

        ControlReader[] chain = [.. controls.Chain, controls];
        var targets = Array.ConvertAll(chain, _ => new ModulationTargets());
        var main = targets[^1];
        (_source, _envelope) = SourceFactory.Create(controls, sound, playback, main);

        double release = controls.Number("release", 0.01), effectRelease = controls.Number("FXrelease", 0);
        _releaseEnd = end + Math.Max(release, effectRelease);
        for (int i = 0; i < chain.Length; i++)
        {
            var effects = new EffectFactory(chain[i], controls, playback, _releaseEnd, targets[i]);
            effects.AddTo(_effects);
            if (i < chain.Length - 1) _echoes |= effects.AddSpaceTo(_effects, sound.Rooms[i]);
        }
        if (effectRelease > release)
            _effects.Add(new GainEffect(new(1, _sampleRate, new Automation(1).Set(1, end + release).LinearTo(0, _releaseEnd))));

        var post = P(curve(controls.Number("postgain", 1)));
        main.Add("postgain", post);
        if (post.Value != 1 || controls.Modulates) _effects.Add(new GainEffect(post));

        main.Add("dry", _dry = P(controls.Number("dry") is { } dry ? curve(dry) : 1));
        double delay = curve(controls.Number("delay", 0)), feedback = controls.Number("delayfeedback", 0.5);
        double delayTime = controls.Number("delaytime") ?? controls.Number("delaysync", 3.0 / 16) / playback.Cps;
        _delay = P(0);
        if (delay > 0 && delayTime > 0 && feedback > 0)
        {
            orbit.SetDelay(delayTime, Math.Min(feedback, 0.98), start);
            main.Add("delay", _delay = P(delay));
            main.Add("delaytime", orbit.DelayTime!);
            main.Add("delayfeedback", orbit.DelayFeedback!);
        }
        _room = P(0);
        if (controls.Number("room") is { } room and > 0)
        {
            orbit.SetRoom(controls.Number("roomsize"), controls.Number("roomfade"), controls.Number("roomlp"), controls.Number("roomdim"),
                sound.Rooms[^1], controls.Number("irspeed"), controls.Number("irbegin"));
            main.Add("room", _room = P(room));
        }
        _busGain = P(curve(controls.Number("busgain", 1)));
        if (controls["bus"] is { } bus)
        {
            _bus = playback.FindBus(bus);
            main.Add("busgain", _busGain);
        }
        if (controls.Number("djf") is { } djf)
        {
            orbit.SetDjf(djf, start);
            main.Add("djf", orbit.Djf!);
        }
        for (int i = 0; i < chain.Length; i++) ModulatorFactory.Connect(chain[i], i, targets, playback, _releaseEnd);
    }

    /// <summary>Called when the note is about to start.</summary>
    public void Begin() => _bus?.Add(this, _busGain);

    /// <summary>Called when the note has finished.</summary>
    public void Leave() => _bus?.Remove(this);

    /// <summary>Fades the note out and ends it.</summary>
    public void FadeOut(double time, double seconds)
    {
        (_fade ??= new(1)).Set(1, time).LinearTo(0, time + seconds);
        _source.Stop = Math.Min(_source.Stop, time + seconds);
    }

    /// <summary>Makes the sound of a block, unless that has already been done.</summary>
    public void Render(double time)
    {
        if (time == _time) return;
        _time = time;
        var block = _block;
        block.Clear();
        _source.Render(block, time);
        block.SourceEnded = _source.Ended;
        Span<double> gains = stackalloc double[Block.Size];
        if (!_source.Ended)
        {
            Apply(_envelope, gains);
            if (_fade is not null) Apply(_fade, gains);
        }
        foreach (var effect in _effects) effect.Process(block, time);
        // filters may ring for a while after the sound has ended
        Finished = _source.Ended && (time >= _releaseEnd || !_echoes)
            && (_echoes || _effects.Count == 0 || IsSilent(block) || (_ringing += Block.Size) > _sampleRate);
        (_block, Output) = (Output, block);

        void Apply(Automation automation, Span<double> gains)
        {
            automation.Fill(gains, time, 1.0 / _sampleRate);
            for (int i = 0; i < Block.Size; i++)
            {
                block.Left[i] *= (float)gains[i];
                block.Right[i] *= (float)gains[i];
            }
        }
    }

    /// <summary>Adds the sound to its orbit.</summary>
    public void Mix(double time)
    {
        Output.AddTo(_orbit.Dry, _dry, time);
        Output.AddTo(_orbit.DelayInput, _delay, time);
        Output.AddTo(_orbit.RoomInput, _room, time);
    }

    private static bool IsSilent(Block block)
    {
        for (int i = 0; i < Block.Size; i++)
            if (Math.Abs(block.Left[i]) > 1e-5f || Math.Abs(block.Right[i]) > 1e-5f) return false;
        return true;
    }
}
