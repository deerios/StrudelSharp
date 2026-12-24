namespace StrudelSharp.Audio;

/// <summary>Produces the raw sound of a single note.</summary>
internal abstract class Source(double start, double stop, int sampleRate)
{
    protected int SampleRate => sampleRate;
    protected double Step => 1.0 / sampleRate;
    protected double Start => start;
    /// <summary>When the sound ends, in seconds. Can be moved forward to cut it off.</summary>
    public double Stop { get; set; } = stop;
    /// <summary>True once the sound has nothing left to play.</summary>
    public bool Ended { get; protected set; }

    /// <summary>Fills an empty block whose first sample is at the given time.</summary>
    public void Render(Block block, double time)
    {
        if (time >= Stop) Ended = true;
        if (Ended) return;
        int first = FrameIn(start, time), end = FrameIn(Stop, time);
        if (first < end) Render(block, time, first, end);
    }

    /// <summary>How many samples the first sample comes after the exact start: between -0.5 and 0.5.</summary>
    protected double Lead(double time, int first) => (time + first * Step - start) * sampleRate;

    /// <summary>The sample closest to a moment, counted from the start of the block and limited to it.</summary>
    private int FrameIn(double moment, double blockTime)
    {
        // the small extra makes moments in the middle between two samples always go the same way, whatever the rounding errors
        double frame = Math.Floor(moment * sampleRate + 0.5 - 1e-6) - Math.Round(blockTime * sampleRate);
        return (int)Math.Clamp(frame, 0, Block.Size);
    }

    protected abstract void Render(Block block, double time, int first, int end);
}

/// <summary>What moves the pitch of a note: its envelope and its vibrato, in cents.</summary>
internal sealed class PitchModulation(double start, int sampleRate, Automation? envelope = null, Param? vibrato = null, Param? vibratoDepth = null)
{
    private double _phase; // of the vibrato, used when its speed changes

    /// <summary>The envelope. For sounds without a frequency, such as recordings, this is also what modulators of the pitch move.</summary>
    public Param Cents { get; } = new(0, sampleRate, envelope) { IsFrequency = true };
    public Param? Vibrato => vibrato;
    public Param? VibratoDepth => vibratoDepth;
    public bool Active => Cents.Moves || vibrato is not null;

    public void Fill(Span<double> cents, double time)
    {
        Cents.Read(time).CopyTo(cents);
        if (vibrato is null) return;
        var depths = vibratoDepth!.Read(time);
        if (!vibrato.Moves)
        {
            for (int i = 0; i < cents.Length; i++)
            {
                double t = time + (double)i / sampleRate - start;
                if (t > 0) cents[i] += Math.Sin(2 * Math.PI * vibrato.Value * t) * depths[i];
            }
            return;
        }
        var speeds = vibrato.Read(time);
        for (int i = 0; i < cents.Length; i++)
        {
            if (time + (double)i / sampleRate < start) continue;
            cents[i] += Math.Sin(2 * Math.PI * _phase) * depths[i];
            _phase += speeds[i] / sampleRate;
        }
    }
}

/// <summary>Reads a periodic wave at a changing frequency.</summary>
internal struct WaveReader(PeriodicWave wave, double phase, int sampleRate)
{
    private const int Step = 16; // samples between checks of which tables to use
    private double _phase = phase;

    public void Render(Span<float> output, ReadOnlySpan<double> frequencies)
    {
        for (int start = 0; start < output.Length; start += Step)
        {
            int end = Math.Min(output.Length, start + Step);
            if (wave.SinePhase is { } offset)
            {
                for (int i = start; i < end; i++)
                {
                    output[i] = wave.IsAudible(frequencies[i]) ? (float)Math.Sin(2 * Math.PI * (_phase + offset)) : 0;
                    Advance(frequencies[i]);
                }
                continue;
            }
            var (more, fewer, mix) = wave.TablesFor(frequencies[start]);
            int mask = wave.Size - 1;
            for (int i = start; i < end; i++)
            {
                double at = _phase * wave.Size;
                int index = (int)at;
                float x = (float)(at - index);
                int a = index & mask, b = index + 1 & mask;
                float first = more[a] + (more[b] - more[a]) * x, second = fewer[a] + (fewer[b] - fewer[a]) * x;
                output[i] = wave.IsAudible(frequencies[i]) ? first + (second - first) * mix : 0;
                Advance(frequencies[i]);
            }
        }
    }

    private void Advance(double frequency) => Skip(1, frequency);

    public void Skip(double samples, double frequency)
    {
        _phase += samples * frequency / sampleRate;
        _phase -= Math.Floor(_phase);
    }
}

/// <summary>A source with a pitch: works out the frequency of each sample.</summary>
internal abstract class PitchedSource(Param frequency, PitchModulation pitch, FrequencyModulation? fm, double start, double stop, int sampleRate)
    : Source(start, stop, sampleRate)
{
    private readonly double[] _frequencies = new double[Block.Size];

    protected ReadOnlySpan<double> Frequencies(double time, int first, int end)
    {
        frequency.Read(time).CopyTo(_frequencies);
        fm?.AddTo(_frequencies, time, first, end);
        if (pitch.Active)
        {
            Span<double> cents = stackalloc double[Block.Size];
            pitch.Fill(cents, time);
            for (int i = first; i < end; i++) _frequencies[i] *= Math.Pow(2, cents[i] / 1200);
        }
        return _frequencies.AsSpan(first, end - first);
    }
}

internal sealed class OscillatorSource(
    PeriodicWave wave, Param frequency, PitchModulation pitch, FrequencyModulation? fm, double start, double stop, int sampleRate)
    : PitchedSource(frequency, pitch, fm, start, stop, sampleRate)
{
    private WaveReader _reader = new(wave, 0, sampleRate);
    private bool _started;

    protected override void Render(Block block, double time, int first, int end)
    {
        var frequencies = Frequencies(time, first, end);
        if (!_started) _reader.Skip(Lead(time, first), frequencies[0]);
        _started = true;
        _reader.Render(block.Left.AsSpan(first, end - first), frequencies);
    }
}

internal static class Unison
{
    /// <summary>By what one of several voices multiplies the frequency, when they are spread over a number of semitones.</summary>
    public static double Ratio(int voice, int voices, double detune) =>
        voices < 2 ? 1 : Math.Pow(2, (voice * detune / (voices - 1) - detune / 2) / 12);
}

/// <summary>Several detuned sawtooth waves spread over both channels.</summary>
internal sealed class SupersawSource(
    int voices, Param detune, Param spread, Random random,
    Param frequency, PitchModulation pitch, FrequencyModulation? fm, double start, double stop, int sampleRate)
    : PitchedSource(frequency, pitch, fm, start, stop, sampleRate)
{
    private readonly double[] _phases = [.. Enumerable.Range(0, voices).Select(_ => random.NextDouble())];
    private readonly double[] _ratios = new double[voices];
    private double _lastDetune = double.NaN;

    protected override void Render(Block block, double time, int first, int end)
    {
        block.Stereo = true;
        var frequencies = Frequencies(time, first, end);
        var detunes = detune.Read(time);
        var spreads = spread.Read(time);
        for (int i = first; i < end; i++)
        {
            if (detunes[i] != _lastDetune)
            {
                _lastDetune = detunes[i];
                for (int v = 0; v < voices; v++) _ratios[v] = Unison.Ratio(v, voices, _lastDetune);
            }
            double share = voices > 1 ? Math.Clamp(spreads[i], 0, 1) * 0.5 + 0.5 : 0.5, left = 0, right = 0;
            for (int v = 0; v < voices; v++)
            {
                double step = frequencies[i - first] * _ratios[v] / SampleRate;
                step -= Math.Floor(step);
                double value = 2 * _phases[v] - 1 - Smooth(_phases[v], step);
                if (v % 2 == 0) left += value;
                else right += value;
                _phases[v] += step;
                if (_phases[v] >= 1) _phases[v] -= 1;
            }
            double near = Math.Sqrt(1 - share), far = Math.Sqrt(share);
            block.Left[i] = (float)(left * near + right * far);
            block.Right[i] = (float)(left * far + right * near);
        }
    }

    /// <summary>Rounds off the jump of a sawtooth, which would alias otherwise (polyBLEP).</summary>
    private static double Smooth(double phase, double step)
    {
        step = Math.Min(step, 1 - step);
        if (phase < step)
        {
            phase /= step;
            return 2 * phase - phase * phase - 1;
        }
        if (phase <= 1 - step) return 0;
        phase = (phase - 1) / step;
        return phase * phase + 2 * phase + 1;
    }
}

/// <summary>A pulse wave with adjustable width.</summary>
internal sealed class PulseSource(
    Param width,
    Param frequency, PitchModulation pitch, FrequencyModulation? fm, double start, double stop, int sampleRate)
    : PitchedSource(frequency, pitch, fm, start, stop, sampleRate)
{
    private double _phase = -Math.PI, _y0, _y1, _step, _envelope;

    protected override void Render(Block block, double time, int first, int end)
    {
        block.Stereo = true;
        var frequencies = Frequencies(time, first, end);
        var widths = width.Read(time);
        double decay = 1;
        for (int i = first; i < end; i++)
        {
            double frequency = frequencies[i - first], offset = (1 - Math.Clamp(widths[i], -0.99, 0.99)) * Math.PI;
            _step += 0.1 * (frequency * 2 * Math.PI / SampleRate - _step);
            decay *= 0.9998;
            _envelope += 0.1 * (decay - _envelope);
            double feedback = Math.Max(0, 2.3 * (1 - 0.0001 * frequency));
            _phase += _step;
            if (_phase >= Math.PI) _phase -= 2 * Math.PI;
            double a = Math.Cos(_phase + feedback * _y0);
            _y0 = 0.5 * (a + _y0);
            double b = Math.Cos(_phase + feedback * _y1 + offset);
            _y1 = 0.5 * (b + _y1);
            block.Left[i] = block.Right[i] = (float)(0.15 * (a - b) * _envelope);
        }
    }
}

/// <summary>Always 1, for shaping with effects.</summary>
internal sealed class ConstantSource(double start, double stop, int sampleRate) : Source(start, stop, sampleRate)
{
    protected override void Render(Block block, double time, int first, int end) => block.Left.AsSpan(first, end - first).Fill(1);
}

/// <summary>Plays recorded sound at a changing speed.</summary>
internal sealed class BufferSource(
    AudioBuffer buffer, double rate, double offset, (double Start, double End)? loop, PitchModulation? pitch,
    double start, double stop, int sampleRate)
    : Source(start, stop, sampleRate)
{
    private double _position = double.NaN;

    protected override void Render(Block block, double time, int first, int end)
    {
        double speed = rate * buffer.SampleRate / SampleRate;
        if (pitch is { Active: true })
        {
            Span<double> cents = stackalloc double[Block.Size];
            pitch.Fill(cents, time);
            speed *= Math.Pow(2, cents[first] / 1200);
        }
        int length = buffer.Length;
        double loopStart = 0, loopEnd = length;
        if (loop is { } l && l.End > l.Start && l.Start >= 0)
            (loopStart, loopEnd) = (Math.Min(l.Start * buffer.SampleRate, length), Math.Min(l.End * buffer.SampleRate, length));
        if (double.IsNaN(_position)) _position = Math.Round(offset * buffer.SampleRate) + Lead(time, first) * speed;

        float[] left = buffer.Channels[0], right = buffer.Channels[^1];
        block.Stereo = buffer.Channels.Length > 1;
        for (int i = first; i < end; i++, _position += speed)
        {
            if (loop is not null)
                while (_position >= loopEnd) _position -= Math.Max(1, loopEnd - loopStart);
            else if (_position >= length)
            {
                Ended = true;
                return;
            }
            int a = Math.Max(0, (int)_position), b = a + 1;
            if (loop is not null && b >= loopEnd) b = (int)loopStart;
            if (b >= length) b = a;
            float x = Math.Max(0, (float)(_position - a));
            block.Left[i] = left[a] + (left[b] - left[a]) * x;
            if (block.Stereo) block.Right[i] = right[a] + (right[b] - right[a]) * x;
        }
    }
}

/// <summary>A source with its own volume curve, optionally shaped and with a second sound mixed in.</summary>
internal sealed class MixSource(
    Source main, Automation? mainGain, Func<float, float>? shape, Source? other, Automation? otherGain,
    Automation? gain, double start, double stop, int sampleRate) : Source(start, stop, sampleRate)
{
    private readonly Block _other = new();

    protected override void Render(Block block, double time, int first, int end)
    {
        main.Render(block, time);
        if (shape is not null)
            for (int i = 0; i < Block.Size; i++) block.Left[i] = shape(block.Left[i]);
        Apply(mainGain, block);
        if (other is not null)
        {
            _other.Clear();
            other.Render(_other, time);
            Apply(otherGain, _other);
            for (int i = 0; i < Block.Size; i++) block.Left[i] += _other.Left[i];
        }
        Apply(gain, block);
        block.Left.AsSpan(end).Clear();
        if (main.Ended) Ended = true;

        void Apply(Automation? automation, Block target)
        {
            if (automation is null) return;
            Span<double> gains = stackalloc double[Block.Size];
            automation.Fill(gains, time, Step);
            for (int i = 0; i < Block.Size; i++) target.Left[i] *= (float)gains[i];
        }
    }
}

/// <summary>A sine wave whose pitch drops along a curve, for kick drums.</summary>
/// <param name="shift">Added to the frequency.</param>
internal sealed class DropSource(Param shift, double from, double to, double length, double curve, double start, double stop, int sampleRate)
    : Source(start, stop, sampleRate)
{
    private double _phase, _elapsed;

    protected override void Render(Block block, double time, int first, int end)
    {
        var shifts = shift.Read(time);
        double p = (1 - curve) * 0.006699687 + curve * 0.00001884606;
        for (int i = first; i < end; i++)
        {
            block.Left[i] = (float)Math.Sin(2 * Math.PI * _phase);
            _phase += shifts[i] / SampleRate;
            // like in Strudel, the pitch starts to move with the next block and drops to 0 at the end of the curve
            if (time <= Start || time >= Start + length) continue;
            _phase += (to + (from - to) / (1 + _elapsed / length / p)) / SampleRate;
            _elapsed += Step;
        }
    }
}
