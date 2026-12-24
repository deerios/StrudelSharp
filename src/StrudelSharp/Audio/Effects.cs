namespace StrudelSharp.Audio;

/// <summary>One step in the effect chain of a single note.</summary>
internal abstract class Effect
{
    /// <summary>Changes the block, whose first sample is at the given time.</summary>
    public abstract void Process(Block block, double time);
}

/// <summary>Changes the volume.</summary>
internal sealed class GainEffect(Param gain) : Effect
{
    public override void Process(Block block, double time)
    {
        var gains = gain.Read(time);
        for (int i = 0; i < Block.Size; i++)
        {
            block.Left[i] *= (float)gains[i];
            block.Right[i] *= (float)gains[i];
        }
    }
}

/// <summary>An effect that treats each sample on its own, with settings that stay the same during a block.</summary>
internal abstract class ShaperEffect : Effect
{
    protected abstract Func<float, float> Curve(double time);

    public override void Process(Block block, double time)
    {
        var curve = Curve(time);
        for (int i = 0; i < Block.Size; i++) block.Left[i] = curve(block.Left[i]);
        if (!block.Stereo) return;
        for (int i = 0; i < Block.Size; i++) block.Right[i] = curve(block.Right[i]);
    }
}

/// <summary>Lowers the resolution to a number of bits.</summary>
internal sealed class CrushEffect(Param bits) : ShaperEffect
{
    protected override Func<float, float> Curve(double time)
    {
        float steps = (float)Math.Pow(2, Math.Max(1, bits.First(time)) - 1);
        return x => MathF.Floor(x * steps + 0.5f) / steps;
    }
}

internal sealed class ShapeEffect(Param amount, Param volume) : ShaperEffect
{
    protected override Func<float, float> Curve(double time)
    {
        double shape = Math.Min(amount.First(time), 1 - 4e-10);
        float k = (float)(2 * shape / (1 - shape)), gain = (float)Math.Clamp(volume.First(time), 0.001, 1);
        return x => (1 + k) * x / (1 + k * Math.Abs(x)) * gain;
    }
}

/// <summary>Repeats samples to lower the sample rate.</summary>
internal sealed class CoarseEffect(Param amount) : Effect
{
    public override void Process(Block block, double time)
    {
        double coarse = Math.Max(1, amount.First(time));
        for (int i = 1; i < Block.Size; i++)
        {
            if (i % coarse < 1) continue;
            block.Left[i] = block.Left[i - 1];
            block.Right[i] = block.Right[i - 1];
        }
    }
}

internal enum FilterType { Lowpass, Highpass, Bandpass, Notch }

/// <summary>The memory of a second-order filter for one channel.</summary>
internal struct BiquadState
{
    private double _x1, _x2, _y1, _y2;

    public double Next(double x, in BiquadCoefficients c)
    {
        double y = c.B0 * x + c.B1 * _x1 + c.B2 * _x2 - c.A1 * _y1 - c.A2 * _y2;
        (_x2, _x1, _y2, _y1) = (_x1, x, _y1, Math.Abs(y) < 1e-20 ? 0 : y);
        return y;
    }
}

internal readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A1, double A2)
{
    /// <summary>The formulas of the Web Audio API. <paramref name="q"/> is in decibels for lowpass and highpass.</summary>
    public static BiquadCoefficients For(FilterType type, double frequency, double q, double sampleRate)
    {
        BiquadCoefficients pass = new(1, 0, 0, 0, 0), block = default;
        double cutoff = Math.Clamp(frequency / (sampleRate / 2), 0, 1);
        if (cutoff is 0 or 1)
            return type switch
            {
                FilterType.Lowpass => cutoff == 1 ? pass : block,
                FilterType.Highpass => cutoff == 1 ? block : pass,
                FilterType.Bandpass => block,
                _ => pass,
            };
        if (q <= 0 && type is (FilterType.Bandpass or FilterType.Notch)) return type == FilterType.Bandpass ? pass : block;

        var (sin, cos) = Math.SinCos(Math.PI * cutoff);
        double alpha = sin / (2 * (type is FilterType.Lowpass or FilterType.Highpass ? Math.Pow(10, q / 20) : q));
        double a0 = 1 + alpha, a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
        return type switch
        {
            FilterType.Lowpass => new((1 - cos) / 2 / a0, (1 - cos) / a0, (1 - cos) / 2 / a0, a1, a2),
            FilterType.Highpass => new((1 + cos) / 2 / a0, -(1 + cos) / a0, (1 + cos) / 2 / a0, a1, a2),
            FilterType.Bandpass => new(alpha / a0, 0, -alpha / a0, a1, a2),
            _ => new(1 / a0, -2 * cos / a0, 1 / a0, a1, a2),
        };
    }
}

/// <param name="cents">Moves the frequency by a number of cents.</param>
internal sealed class FilterEffect(FilterType type, Param frequency, Param q, int sampleRate, Param? cents = null) : Effect
{
    private BiquadState _left, _right;
    private BiquadCoefficients _coefficients = BiquadCoefficients.For(type, frequency.Value, q.Value, sampleRate);

    public override void Process(Block block, double time)
    {
        bool moves = frequency.Moves || q.Moves || cents is { Moves: true };
        // samples between updates: a schedule is slow, but a modulator may be a sound
        int step = !moves ? Block.Size : frequency.IsModulated || q.IsModulated ? 1 : 8;
        var frequencies = frequency.Read(time);
        var qs = q.Read(time);
        var shifts = cents is null ? default : cents.Read(time);
        for (int start = 0; start < Block.Size; start += step)
        {
            if (moves)
                _coefficients = BiquadCoefficients.For(type, frequencies[start] * (cents is null ? 1 : Math.Pow(2, shifts[start] / 1200)), qs[start], sampleRate);
            for (int i = start; i < start + step; i++) block.Left[i] = (float)_left.Next(block.Left[i], _coefficients);
            if (!block.Stereo) continue;
            for (int i = start; i < start + step; i++) block.Right[i] = (float)_right.Next(block.Right[i], _coefficients);
        }
    }
}

/// <summary>The "ladder" lowpass, modelled after an analog synthesizer.</summary>
internal sealed class LadderEffect(Param frequency, Param resonance, double drive, int sampleRate) : Effect
{
    private readonly double[][] _states = [new double[7], new double[7]];

    private static double Tanh(double x) => x * (27 + x * x) / (27 + 9 * x * x);

    public override void Process(Block block, double time)
    {
        double cutoff = Math.Min(1, frequency.First(time) * 2 * Math.PI / sampleRate);
        double gain = Math.Clamp(Math.Exp(drive), 0.1, 2000), k = Math.Min(8, resonance.First(time) * 0.13);
        double makeup = 1 / gain * Math.Min(1.75, 1 + k);
        Run(block.Left, _states[0]);
        if (block.Stereo) Run(block.Right, _states[1]);

        void Run(float[] samples, double[] p)
        {
            for (int i = 0; i < Block.Size; i++)
            {
                double output = p[3] * 0.360891 + p[4] * 0.41729 + p[5] * 0.177896 + p[6] * 0.0439725;
                (p[6], p[5], p[4]) = (p[5], p[4], p[3]);
                p[0] += (Tanh(samples[i] * gain - k * output) - Tanh(p[0])) * cutoff;
                p[1] += (Tanh(p[0]) - Tanh(p[1])) * cutoff;
                p[2] += (Tanh(p[1]) - Tanh(p[2])) * cutoff;
                p[3] += (Tanh(p[2]) - Tanh(p[3])) * cutoff;
                samples[i] = (float)(output * makeup);
            }
        }
    }
}

/// <summary>Five bandpass filters side by side that make a sound resemble a vowel.</summary>
internal sealed class VowelEffect : Effect
{
    private static readonly Dictionary<string, (double[] Frequencies, double[] Gains, double[] Qs)> Formants = new()
    {
        ["a"] = ([660, 1120, 2750, 3000, 3350], [1, 0.5012, 0.0708, 0.0631, 0.0126], [80, 90, 120, 130, 140]),
        ["e"] = ([440, 1800, 2700, 3000, 3300], [1, 0.1995, 0.1259, 0.1, 0.1], [70, 80, 100, 120, 120]),
        ["i"] = ([270, 1850, 2900, 3350, 3590], [1, 0.0631, 0.0631, 0.0158, 0.0158], [40, 90, 100, 120, 120]),
        ["o"] = ([430, 820, 2700, 3000, 3300], [1, 0.3162, 0.0501, 0.0794, 0.01995], [40, 80, 100, 120, 120]),
        ["u"] = ([370, 630, 2750, 3000, 3400], [1, 0.1, 0.0708, 0.0316, 0.01995], [40, 60, 100, 120, 120]),
        ["ae"] = ([650, 1515, 2400, 3000, 3350], [1, 0.5, 0.1008, 0.0631, 0.0126], [80, 90, 120, 130, 140]),
        ["aa"] = ([560, 900, 2570, 3000, 3300], [1, 0.5, 0.0708, 0.0631, 0.0126], [80, 90, 120, 130, 140]),
        ["oe"] = ([500, 1430, 2300, 3000, 3300], [1, 0.2, 0.0708, 0.0316, 0.01995], [40, 60, 100, 120, 120]),
        ["ue"] = ([250, 1750, 2150, 3200, 3300], [1, 0.1, 0.0708, 0.0316, 0.01995], [40, 60, 100, 120, 120]),
        ["y"] = ([400, 1460, 2400, 3000, 3300], [1, 0.2, 0.0708, 0.0316, 0.02995], [40, 60, 100, 120, 120]),
        ["uh"] = ([600, 1250, 2100, 3100, 3500], [1, 0.3, 0.0608, 0.0316, 0.01995], [40, 70, 100, 120, 130]),
        ["un"] = ([500, 1240, 2280, 3000, 3500], [1, 0.1, 0.1708, 0.0216, 0.02995], [40, 60, 100, 120, 120]),
        ["en"] = ([600, 1480, 2450, 3200, 3300], [1, 0.15, 0.0708, 0.0316, 0.02995], [40, 60, 100, 120, 120]),
        ["an"] = ([700, 1050, 2500, 3000, 3300], [1, 0.1, 0.0708, 0.0316, 0.02995], [40, 60, 100, 120, 120]),
        ["on"] = ([500, 1080, 2350, 3000, 3300], [1, 0.1, 0.0708, 0.0316, 0.02995], [40, 60, 100, 120, 120]),
    };

    private readonly FilterEffect[] _filters;
    private readonly double[] _gains;
    private readonly Block _part = new(), _sum = new();

    /// <summary>The frequencies of the five filters.</summary>
    public Param[] Frequencies { get; }

    public VowelEffect(string vowel, int sampleRate)
    {
        vowel = vowel switch { "æ" => "ae", "ø" or "ö" => "oe", "ɑ" or "å" => "aa", "ü" => "ue", "ı" => "y", _ => vowel };
        if (!Formants.TryGetValue(vowel, out var formant)) throw new ArgumentException($"unknown vowel \"{vowel}\"");
        _gains = formant.Gains;
        Frequencies = [.. formant.Frequencies.Select(f => new Param(f, sampleRate) { IsFrequency = true })];
        _filters = [.. Frequencies.Select((f, i) => new FilterEffect(FilterType.Bandpass, f, new(formant.Qs[i], sampleRate), sampleRate))];
    }

    public override void Process(Block block, double time)
    {
        _sum.Clear();
        for (int f = 0; f < _filters.Length; f++)
        {
            block.Left.CopyTo(_part.Left, 0);
            block.Right.CopyTo(_part.Right, 0);
            _part.Stereo = block.Stereo;
            _filters[f].Process(_part, time);
            _part.AddTo(_sum, (float)(_gains[f] * 8));
        }
        _sum.Left.CopyTo(block.Left, 0);
        _sum.Right.CopyTo(block.Right, 0);
    }
}

/// <summary>Places the sound between left (-1) and right (1) without changing its power.</summary>
internal sealed class PanEffect(Param position) : Effect
{
    public override void Process(Block block, double time)
    {
        var positions = position.Read(time);
        var (left, right) = (block.Left, block.Right);
        double pan = double.NaN;
        float sin = 0, cos = 0;
        for (int i = 0; i < Block.Size; i++)
        {
            if (positions[i] != pan)
            {
                pan = Math.Clamp(positions[i], -1, 1);
                (sin, cos) = ((float, float))Math.SinCos((!block.Stereo ? (pan + 1) / 2 : pan <= 0 ? pan + 1 : pan) * Math.PI / 2);
            }
            if (!block.Stereo) (left[i], right[i]) = (left[i] * cos, left[i] * sin);
            else if (pan <= 0) (left[i], right[i]) = (left[i] + right[i] * cos, right[i] * sin);
            else (left[i], right[i]) = (left[i] * cos, right[i] + left[i] * sin);
        }
        block.Stereo = true;
    }
}

/// <summary>A delay inside the effects of one note.</summary>
internal sealed class DelayEffect(Param time, Param feedback, Param wet, double dry, int sampleRate) : Effect
{
    private readonly Delay _delay = new(time, feedback, sampleRate);
    private readonly Block _echoes = new();

    public override void Process(Block block, double time)
    {
        block.MakeStereo();
        _echoes.Clear();
        _echoes.Stereo = true;
        _delay.Process(block, _echoes, time);
        Mix(block, _echoes, wet.Read(time), dry);
    }

    public static void Mix(Block block, Block other, ReadOnlySpan<double> wet, double dry)
    {
        for (int i = 0; i < Block.Size; i++)
        {
            block.Left[i] = (float)(block.Left[i] * dry + other.Left[i] * wet[i]);
            block.Right[i] = (float)(block.Right[i] * dry + other.Right[i] * wet[i]);
        }
    }
}

/// <summary>A reverb inside the effects of one note.</summary>
internal sealed class ReverbEffect : Effect
{
    private readonly Convolver _left, _right;
    private readonly Param _wet;
    private readonly double _dry;
    private readonly Block _reverb = new();

    public ReverbEffect(Room room, Param wet, double dry, int sampleRate)
    {
        var channels = room.Response(sampleRate).Channels;
        (_left, _right, _wet, _dry) = (new(channels[0]), new(channels[^1]), wet, dry);
    }

    public override void Process(Block block, double time)
    {
        block.MakeStereo();
        _reverb.Clear();
        _left.Process(block.Left, _reverb.Left);
        _right.Process(block.Right, _reverb.Right);
        DelayEffect.Mix(block, _reverb, _wet.Read(time), _dry);
    }
}

/// <summary>Makes the start of each sound stronger or weaker, and what comes after it.</summary>
internal sealed class TransientEffect(double attack, double sustain, double begin, double end, int sampleRate) : Effect
{
    private const double Scaling = 1;

    private readonly double[] _fast = new double[2], _slow = new double[2];
    private readonly double _attack = Math.Clamp(attack, -1, 1), _sustain = Math.Clamp(sustain, -1, 1);
    private readonly double _fastRate = Rate(0.003, sampleRate), _slowRate = Rate(0.08, sampleRate), _averageRate = Rate(0.2, sampleRate);
    private double _average = 1;

    private static double Rate(double seconds, int sampleRate) => 1 - Math.Exp(-1 / (seconds * sampleRate));

    public override void Process(Block block, double time)
    {
        if (time <= begin || time >= end)
        {
            Array.Clear(block.Left);
            Array.Clear(block.Right);
            return;
        }
        for (int channel = 0; channel < (block.Stereo ? 2 : 1); channel++)
        {
            var samples = channel == 0 ? block.Left : block.Right;
            double fast = _fast[channel], slow = _slow[channel];
            for (int i = 0; i < Block.Size; i++)
            {
                double sample = samples[i], level = Math.Abs(sample);
                fast += (level - fast) * _fastRate;
                slow += (level - slow) * _slowRate;
                double peak = Math.Clamp(Scaling * (fast - slow) / (slow + 1e-6), -1.5, 1.5);
                double decibels = _attack * Math.Max(peak, 0) * 18 + _sustain * Math.Max(-peak, 0) * 36;
                double gain = Math.Min(Math.Pow(10, decibels / 20), 8);
                _average += (gain - _average) * _averageRate;
                double y = sample * gain * (_average > 1e-3 ? 1 / _average : 1);
                samples[i] = (float)(y / (1 + Math.Abs(y)));
            }
            (_fast[channel], _slow[channel]) = (fast, slow);
        }
    }
}
