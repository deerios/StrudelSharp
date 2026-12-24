namespace StrudelSharp.Audio;

/// <summary>Turns the lowest eight bits of a formula of the time into sound.</summary>
internal sealed class ByteBeatSource(Func<double, double> formula, double? startTime, Param frequency, double start, double stop, int sampleRate)
    : PitchedSource(frequency, new(start, sampleRate), null, start, stop, sampleRate)
{
    private readonly double _offset = Math.Floor(startTime ?? 0);
    private double _samples = startTime is null ? start * sampleRate : 0;

    protected override void Render(Block block, double time, int first, int end)
    {
        var frequencies = Frequencies(time, first, end);
        for (int i = first; i < end; i++, _samples++)
        {
            double t = 256.0 / SampleRate * frequencies[i - first] * _samples + _offset;
            block.Left[i] = (float)(((ByteBeat.Int(formula(t)) & 255) / 127.5 - 1) * 0.2);
        }
    }
}

internal static class ByteBeat
{
    /// <summary>The whole number with 32 bits that JavaScript uses for bit operations.</summary>
    internal static int Int(double x) =>
        Math.Abs(x) < int.MaxValue ? (int)x : double.IsFinite(x) ? unchecked((int)(uint)Values.Mod(Math.Truncate(x), 4294967296)) : 0;

    /// <summary>The formulas of Strudel, picked by the control <c>n</c>.</summary>
    public static readonly Func<double, double>[] Formulas =
    [
        t => t % 255 >= t / 255 % 255 ? 255 : 0,
        t => (Int(t) | Int(t * 4 % 512 < 256 ? -t : 0)) + t / 400,
        t => t,
        t => t * (Int(t) >> 10 ^ Int(t)),
        t => Int(t) & 128,
        t => Int(t) & Int(t) >> 8,
        t => (t % 255 + t % 128 + t % 64 + t % 32 + t % 16 + t % 127.8 + t % 64.8 + t % 32.8 + t % 16.8) / 3,
        t => (t % 64 + t % 63.8 + t % 64.15 + t % 64.35 + t % 63.5) / 1.25,
        t => Int(t) & Int((Int(t) >> 7) - t),
        t => Math.Sin(t * Math.PI / 128) * 127 + 127,
        t => (Int(t) ^ Int(t / 2 + t + 64 * (Math.Sin(t * Math.PI / 64 + t * Math.PI / 32768) + 64))) % 128 * 2,
        t => (Int(t) ^ Int(t / 2 + t)) % 127.85 * 2,
        t => (Int(t) ^ Int(t / 2 + t + 64)) % 128 * 2,
        t => (Int(t * .25) ^ Int(t * .25 / 100 + t * .25)) % 128 * 2,
        t => (Int(t) ^ Int(t / 2 + t + 64)) % 7 * 24,
    ];
}
