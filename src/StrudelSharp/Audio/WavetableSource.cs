namespace StrudelSharp.Audio;

/// <summary>Plays the short waves of a table and moves between them. The warp bends the way through each wave.</summary>
internal sealed class WavetableSource : PitchedSource
{
    private static readonly string[] Modes =
    [
        "none", "asym", "mirror", "bendp", "bendm", "bendmp", "sync", "quant", "fold", "pwm", "orbit", "spin", "chaos", "primes",
        "binary", "brownian", "reciprocal", "wormhole", "logistic", "sigmoid", "fractal", "flip",
    ];

    private readonly float[] _table;
    private readonly int _length, _frames, _voices, _mode;
    private readonly double[] _phases, _ratios;
    private double _lastDetune = double.NaN;

    /// <summary>Which wave to play, from 0 to 1.</summary>
    public Param Position { get; }
    public Param Warp { get; }
    public Param Detune { get; }
    public Param Spread { get; }

    public WavetableSource(AudioBuffer table, int frameLength, Param position, Param warp, object? mode, int voices, Param detune, Param spread,
        bool randomPhase, Random random, Param frequency, PitchModulation pitch, FrequencyModulation? fm, double start, double stop, int sampleRate)
        : base(frequency, pitch, fm, start, stop, sampleRate)
    {
        (_table, _length, _voices, Position, Warp, Detune, Spread) = (table.Channels[0], frameLength, voices, position, warp, detune, spread);
        _length = Math.Min(frameLength, _table.Length);
        _frames = Math.Max(1, _table.Length / frameLength);
        _mode = mode switch
        {
            null => 0,
            string name when !Values.TryParseNumber(name, out _) => Math.Max(0, Array.IndexOf(Modes, name.ToLowerInvariant())),
            _ => (int)Values.ToNumber(mode),
        };
        _phases = [.. Enumerable.Range(0, voices).Select(_ => randomPhase ? random.NextDouble() : 0)];
        _ratios = new double[voices];
    }

    protected override void Render(Block block, double time, int first, int end)
    {
        block.Stereo = true;
        var frequencies = Frequencies(time, first, end);
        ReadOnlySpan<double> positions = Position.Read(time), warps = Warp.Read(time), detunes = Detune.Read(time), spreads = Spread.Read(time);
        double level = 1 / Math.Sqrt(_voices);
        for (int i = first; i < end; i++)
        {
            if (detunes[i] != _lastDetune)
            {
                _lastDetune = detunes[i];
                for (int v = 0; v < _voices; v++) _ratios[v] = Unison.Ratio(v, _voices, _lastDetune);
            }
            double at = Math.Clamp(positions[i], 0, 1) * (_frames - 1), warp = Math.Clamp(warps[i], 0, 1);
            int frame = (int)at, next = Math.Min(_frames - 1, frame + 1);
            double mix = at - frame, even = 0, odd = 0;
            for (int v = 0; v < _voices; v++)
            {
                double phase = Bend(_phases[v], warp, _mode);
                double a = Sample(frame, phase), value = a + (Sample(next, phase) - a) * mix;
                if (_mode == 21 && _phases[v] < warp) value = -value;
                if (v % 2 == 0) even += value;
                else odd += value;
                double moved = _phases[v] + frequencies[i - first] * _ratios[v] / SampleRate;
                _phases[v] = moved - Math.Floor(moved);
            }
            double spread = _voices > 1 ? Math.Clamp(spreads[i], 0, 1) / 2 : 0;
            double near = Math.Sqrt(0.5 - spread) * level, far = Math.Sqrt(0.5 + spread) * level;
            block.Left[i] = (float)(even * near + odd * far);
            block.Right[i] = (float)(even * far + odd * near);
        }
    }

    private double Sample(int frame, double phase)
    {
        double at = phase * _length;
        int i = (int)at, start = frame * _length;
        if ((uint)i >= (uint)_length) i = 0;
        float a = _table[start + i], b = _table[start + (i + 1 < _length ? i + 1 : 0)];
        return a + (b - a) * (at - (int)at);
    }

    /// <summary>The 22 ways of Strudel to warp a phase from 0 to 1.</summary>
    internal static double Bend(double x, double warp, int mode)
    {
        static double Fraction(double x) => x - Math.Floor(x);
        static double Wave(double x, double times) => Math.Sin(2 * Math.PI * times * x);
        static int Round(double x) => (int)(x + 0.5);
        static double Bits(double warp, double min, double max = 12) => max + (min - max) * warp;
        static int Steps(double bits) => Round(Math.Pow(2, bits));

        switch (mode)
        {
            case 1:
                double middle = 0.01 + 0.99 * warp;
                return x < middle ? 0.5 * x / middle : 0.5 + 0.5 * (x - middle) / (1 - middle);
            case 2:
                return 1 - Math.Abs(2 * Bend(x, warp, 1) - 1);
            case 3:
                return Math.Pow(x, 1 + 3 * warp);
            case 4:
                return Math.Pow(x, 1 / (1 + 3 * warp));
            case 5:
                return warp < 0.5 ? Bend(x, 1 - 2 * warp, 3) : Bend(x, 2 * warp - 1, 2);
            case 6:
                return x * Math.Pow(16, warp * warp) % 1;
            case 7:
                int steps = Steps(Bits(warp, 2));
                return (int)(x * steps) / (double)steps;
            case 8:
                int folds = 1 + Math.Max(1, Round(7 * warp));
                return Math.Abs(Fraction(folds * x) - 0.5) * 2;
            case 9:
                double width = Math.Clamp(0.5 + 0.49 * (2 * warp - 1), 0, 1);
                return x < width ? x / width * 0.5 : 0.5 + (x - width) / (1 - width) * 0.5;
            case 10:
                return Fraction(x + 0.5 * warp * Wave(x, 3));
            case 11:
                return Fraction(x + 0.5 * warp * Wave(x, Steps(Bits(warp, 1, 6))));
            case 12:
                return Math.Clamp((1 - warp) * x + warp * (3.7 + 0.3 * warp) * x * (1 - x), 0, 1);
            case 13:
                int prime = Steps(Bits(warp, 3));
                while (!IsPrime(prime)) prime++;
                return (int)(x * prime) / (double)prime;
            case 14:
                int bits = Round(Bits(warp, 3)), count = 1 << bits, index = (int)(x * count), reversed = 0;
                for (int b = 0; b < bits; b++, index >>= 1) reversed = reversed << 1 | index & 1;
                return reversed / (double)count;
            case 15:
                return Fraction(x + 0.25 * warp * Brownian(64 * x));
            case 16:
                double g = 2 + 4 * warp, below = x + (1 - x) * g;
                return below > 1e-12 ? Math.Clamp(x * g / below, 0, 1) : 0;
            case 17:
                double gap = Math.Clamp(0.8 * warp, 0, 1), from = 0.5 * (1 - gap), to = 0.5 * (1 + gap);
                return x < from ? x / from * 0.5 : x > to ? 0.5 * (1 + (x - to) / (1 - to)) : 0.5;
            case 18:
                for (int i = Round(2 * warp); i >= 0; i--) x = (3.6 + 0.4 * warp) * x * (1 - x);
                return Math.Clamp(x, 0, 1);
            case 19:
                double k = 1 + 10 * warp, low = 1 / (1 + Math.Exp(0.5 * k)), high = 1 / (1 + Math.Exp(-0.5 * k));
                return (1 / (1 + Math.Exp(-k * (x - 0.5))) - low) / (high - low);
            case 20:
                return Fraction(x + 0.5 * Wave(x, 1) * warp);
            default:
                return x;
        }
    }

    private static bool IsPrime(int n)
    {
        if (n < 2 || n % 2 == 0) return n == 2;
        for (int d = 3; d * d <= n; d += 2)
            if (n % d == 0) return false;
        return true;
    }

    private static double Brownian(double x)
    {
        double level = 0.5, sum = 0, total = 0;
        for (int octave = 0; octave < 4; octave++, level /= 2, x *= 2)
        {
            double whole = Math.Floor(x), a = Hash((uint)whole);
            sum += level * (a + (Hash((uint)whole + 1) - a) * (x - whole));
            total += level;
        }
        return sum / total * 2 - 1;
    }

    private static double Hash(uint u)
    {
        unchecked
        {
            u = u + 0x7ed55d16 + (u << 12);
            u = u ^ 0xc761c23c ^ u >> 19;
            u = u + 0x165667b1 + (u << 5);
            u = u + 0xd3a2646c ^ u << 9;
            u = u + 0xfd7046c5 + (u << 3);
            u = u ^ 0xb55a4f09 ^ u >> 16;
            return (u >> 8) / (double)0x01000000;
        }
    }
}
