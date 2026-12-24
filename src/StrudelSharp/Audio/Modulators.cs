namespace StrudelSharp.Audio;

/// <summary>Something that moves a <see cref="Param"/> while a note plays. Its own settings can be moved as well.</summary>
internal abstract class Modulator(double begin, double end)
{
    private readonly double[] _output = new double[Block.Size];
    private double _time = double.NaN;
    private bool _active;

    public double Begin => begin;
    public double End => end;

    /// <summary>What to add for the samples of one block; empty outside of the time in which it works. Like in Strudel, it starts with a new block.</summary>
    public ReadOnlySpan<double> Read(double time)
    {
        if (time != _time)
        {
            _time = time;
            _active = time > begin && time < end;
            if (_active) Render(_output, time);
        }
        return _active ? _output : default;
    }

    protected abstract void Render(Span<double> output, double time);
}

/// <summary>A slow wave.</summary>
internal sealed class Lfo : Modulator
{
    private readonly double _time, _step, _min, _max;
    private double _phase = double.NaN;

    public Param Frequency { get; }
    public Param Depth { get; }
    public Param Skew { get; }
    public Param Curve { get; }
    /// <summary>Added before scaling with the depth. The wave itself goes from 0 to 1.</summary>
    public Param Offset { get; }
    public Param Shape { get; }
    public double PhaseOffset { get; init; }

    /// <param name="time">The time in seconds that decides where in its period the wave starts.</param>
    public Lfo(double begin, double end, int sampleRate, double frequency, double depth, double? time = null, object? shape = null,
        double? skew = null, double? offset = null, double? curve = null, double? min = null, double? max = null) : base(begin, end)
    {
        (_time, _step) = (time ?? begin, 1.0 / sampleRate);
        double dc = offset ?? -0.5;
        (_min, _max) = (min ?? dc * depth, max ?? dc * depth + depth);
        Frequency = new(frequency, sampleRate) { IsFrequency = true };
        Depth = new(depth, sampleRate);
        Skew = new(skew ?? 0.5, sampleRate);
        Curve = new(curve ?? 1, sampleRate);
        Offset = new(dc, sampleRate);
        Shape = new(ShapeIndex(shape), sampleRate);
    }

    private static int ShapeIndex(object? shape) => shape switch
    {
        null => 0,
        string name when !Values.TryParseNumber(name, out _) => name switch { "sine" => 1, "ramp" => 2, "saw" => 3, "square" => 4, _ => 0 },
        _ => (int)Values.Mod(Values.ToNumber(shape), 5),
    };

    protected override void Render(Span<double> output, double time)
    {
        double frequency = Frequency.First(time), depth = Depth.First(time), skew = Skew.First(time);
        double curve = Curve.First(time), offset = Offset.First(time);
        int shape = (int)Values.Mod(Shape.First(time), 5);
        if (double.IsNaN(_phase))
        {
            double phase = _time * frequency + PhaseOffset;
            _phase = phase - Math.Truncate(phase);
        }
        for (int i = 0; i < output.Length; i++)
        {
            double wave = shape switch
            {
                0 => _phase >= skew ? (1 - _phase) / (1 - skew) : _phase / skew,
                1 => Math.Sin(2 * Math.PI * _phase) * 0.5 + 0.5,
                2 => _phase,
                3 => 1 - _phase,
                _ => _phase >= skew ? 0 : 1,
            };
            wave = (wave + offset) * depth;
            if (curve != 1) wave = Math.Pow(wave, curve);
            output[i] = double.IsNaN(wave) ? 0 : Math.Min(Math.Max(wave, _min), _max);
            _phase += frequency * _step;
            if (_phase > 1) _phase -= 1;
        }
    }
}

/// <summary>Attack, decay, sustain and release for any setting. It moves in steps of one block.</summary>
internal sealed class EnvelopeModulator(
    double begin, double end, int sampleRate, double attack, double decay, double sustain, double release,
    double attackCurve, double decayCurve, double releaseCurve, double depth, double min, double max) : Modulator(begin, end)
{
    private int _state = 1; // 0 is after the end, then attack, decay, sustain and release
    private double _value;

    public Param Attack { get; } = new(attack, sampleRate);
    public Param Decay { get; } = new(decay, sampleRate);
    public Param Sustain { get; } = new(sustain, sampleRate);
    public Param Release { get; } = new(release, sampleRate);
    public Param Depth { get; } = new(depth, sampleRate);

    /// <summary>Bends a straight line. Positive curves move fast at first, negative ones slowly.</summary>
    private static double Bend(double x, double curve) =>
        x is 0 or 1 ? x : curve > 0 ? 1 - Math.Pow(1 - x, 1 + 8 * curve) : Math.Pow(x, 1 - 8 * curve);

    protected override void Render(Span<double> output, double time)
    {
        ReadOnlySpan<double> attacks = Attack.Read(time), decays = Decay.Read(time), sustains = Sustain.Read(time);
        ReadOnlySpan<double> releases = Release.Read(time), depths = Depth.Read(time);
        double elapsed = time - Begin, hold = End - Begin;
        for (int i = 0; i < output.Length; i++)
        {
            double a = Math.Max(0, attacks[i]), d = Math.Max(0, decays[i]), s = Math.Clamp(sustains[i], 0, 1), r = Math.Max(0, releases[i]);
            double EndOf(int state) => state switch { 0 => double.PositiveInfinity, 1 => a, 2 => a + d, 3 => hold, _ => hold + r };
            var (from, to, curve) = _state switch
            {
                0 => (0.0, 0.0, 0.0),
                1 => (0, 1, attackCurve),
                2 => (1, s, decayCurve),
                3 => (s, s, 0),
                _ => (s, 0, releaseCurve),
            };
            double length = EndOf(_state);
            _value = length == 0 || from == to ? to : from + (to - from) * Bend(Math.Min(1, elapsed / length), Math.Clamp(curve, -1, 1));
            while (elapsed >= EndOf(_state)) _state = (_state + 1) % 5;
            output[i] = Math.Min(Math.Max(_value * depths[i], min), max);
        }
    }
}

/// <summary>The sound on a bus as a modulator.</summary>
internal sealed class BusModulator(Bus bus, double begin, double end, int sampleRate, double offset, double depth) : Modulator(begin, end)
{
    public Param Depth { get; } = new(depth, sampleRate);

    protected override void Render(Span<double> output, double time)
    {
        var sound = bus.Read(time);
        var depths = Depth.Read(time);
        // a note at the usual level reaches 0.3, which counts as the full depth
        for (int i = 0; i < output.Length; i++) output[i] = ((sound.Left[i] + sound.Right[i]) / 2 + offset) * depths[i] / 0.3;
    }
}
