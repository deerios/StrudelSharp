using System.Collections.Concurrent;

namespace StrudelSharp.Audio;

/// <summary>
/// One period of a waveform, stored with fewer harmonics for higher notes so that none exceeds the audible range. Uses the layout and
/// the scaling of Chromium, where the loudest point of every waveform is 1.
/// </summary>
internal sealed class PeriodicWave
{
    private const int RangesPerOctave = 3;
    private static readonly ConcurrentDictionary<string, PeriodicWave> Cache = new();

    private readonly float[] _cosines, _sines; // the harmonics, starting with a constant that stays 0
    private readonly float[]?[] _tables;
    private readonly float _scale;
    private readonly double _lowestFrequency, _nyquist;

    /// <summary>Set when the wave is a plain sine: how far into the period it starts.</summary>
    public double? SinePhase { get; }
    public int Size { get; }

    private PeriodicWave(float[] cosines, float[] sines, int sampleRate)
    {
        (_cosines, _sines) = (cosines, sines);
        Size = sampleRate <= 24000 ? 2048 : sampleRate <= 88200 ? 4096 : 16384;
        _nyquist = sampleRate / 2.0;
        _lowestFrequency = _nyquist / (Size / 2);
        _tables = new float[]?[(int)(0.5 + RangesPerOctave * Math.Log2(Size))];
        if (cosines.Length == 2) SinePhase = Math.Atan2(cosines[1], sines[1]) / (2 * Math.PI);

        _scale = 1;
        var full = Table(0);
        float peak = full.Max(Math.Abs);
        if (peak <= 0) return;
        _scale = 1 / peak;
        _tables[0] = null;
    }

    public static PeriodicWave Basic(string type, int sampleRate) => Cache.GetOrAdd($"{type} {sampleRate}", _ =>
    {
        Func<int, double> harmonic = type switch
        {
            "sine" => n => n == 1 ? 1 : 0,
            "square" => n => n % 2 == 1 ? 1.0 / n : 0,
            "sawtooth" => n => (n % 2 == 1 ? 1.0 : -1.0) / n,
            "triangle" => n => n % 2 == 1 ? (n % 4 == 1 ? 1.0 : -1.0) / ((double)n * n) : 0,
            _ => throw new ArgumentException($"unknown wave type {type}"),
        };
        int count = type == "sine" ? 2 : sampleRate <= 24000 ? 1024 : sampleRate <= 88200 ? 2048 : 8192;
        return new(new float[count], [.. Enumerable.Range(0, count).Select(n => n == 0 ? 0 : (float)harmonic(n))], sampleRate);
    });

    /// <summary>
    /// The waveform with its harmonics scaled by <paramref name="partials"/> and shifted by <paramref name="phases"/> (1 is a full
    /// turn). For the type "user" all harmonics are equally loud to begin with.
    /// </summary>
    public static PeriodicWave FromPartials(string type, double[] partials, double[] phases, int sampleRate)
    {
        if (Cache.Count > 1000) Cache.Clear();
        return Cache.GetOrAdd($"{type} {sampleRate} {string.Join(' ', partials)} / {string.Join(' ', phases)}", _ =>
        {
            float[] cosines = new float[partials.Length + 1], sines = new float[partials.Length + 1];
            for (int n = 1; n <= partials.Length; n++)
            {
                (double re, double im) = type switch
                {
                    "sawtooth" => (0, -1.0 / n),
                    "square" => (0, n % 2 == 0 ? 0 : 1.0 / n),
                    "triangle" => (n % 2 == 0 ? 0 : 1.0 / ((double)n * n), 0.0),
                    "user" => (0, 1),
                    _ => throw new ArgumentException($"unknown wave type {type}"),
                };
                var (sin, cos) = Math.SinCos(2 * Math.PI * (n <= phases.Length ? phases[n - 1] : 0));
                cosines[n] = (float)(partials[n - 1] * (cos * re - sin * im));
                sines[n] = (float)(partials[n - 1] * (sin * re + cos * im));
            }
            return new(cosines, sines, sampleRate);
        });
    }

    private float[] Table(int range)
    {
        if (_tables[range] is { } existing) return existing;
        int allowed = (int)(Math.Pow(2, -(double)range / RangesPerOctave) * (Size / 2));
        int count = Math.Min(allowed, Math.Min(_cosines.Length - 1, Size / 2 - 1));
        // ranges that keep all harmonics share one table
        if (range > 0 && count == _cosines.Length - 1) return _tables[range] = Table(0);

        float[] re = new float[Size], im = new float[Size];
        for (int n = 1; n <= count; n++) (re[n], im[n]) = (_cosines[n] * _scale, _sines[n] * _scale);
        new Fft(Size).Transform(re, im);
        return _tables[range] = re;
    }

    /// <summary>The two tables to mix for a frequency, and how much of the one with fewer harmonics to use.</summary>
    public (float[] More, float[] Fewer, float Mix) TablesFor(double frequency)
    {
        double ratio = frequency > 0 ? Math.Abs(frequency) / _lowestFrequency : 0.5;
        double range = Math.Clamp(1 + Math.Log2(ratio) * RangesPerOctave, 0, _tables.Length - 1);
        int first = (int)range, second = Math.Min(first + 1, _tables.Length - 1);
        return (Table(first), Table(second), (float)(range - first));
    }

    public bool IsAudible(double frequency) => Math.Abs(frequency) < _nyquist;
}
