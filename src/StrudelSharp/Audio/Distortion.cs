namespace StrudelSharp.Audio;

/// <summary>The curves of the <c>distort</c> control.</summary>
internal static class Distortion
{
    private static readonly (string Name, Func<double, double, double> Curve)[] Curves =
    [
        ("scurve", (x, k) => (1 + k) * x / (1 + k * Math.Abs(x))),
        ("soft", Soft),
        ("hard", (x, k) => Math.Clamp((1 + k) * x, -1, 1)),
        ("cubic", Cubic),
        ("diode", (x, k) => Diode(x, k, false)),
        ("asym", (x, k) => Diode(x, k, true)),
        ("fold", Fold),
        ("sinefold", (x, k) => Math.Sin(Math.PI / 2 * Fold(x, k))),
        ("chebyshev", Chebyshev),
    ];

    private static double Squash(double x) => x / (1 + x);
    private static double Soft(double x, double k) => Math.Tanh(x * (1 + k));
    private static double Fold(double x, double k) => 1 - Math.Abs(Values.Mod((1 + 0.5 * k) * x + 1, 4) - 2);

    private static double Cubic(double x, double k)
    {
        double t = Squash(Math.Log(1 + k));
        return Soft((x - t / 3 * x * x * x) / (1 - t / 3), k);
    }

    private static double Diode(double x, double k, bool asymmetric)
    {
        double gain = 1 + 2 * k, bias = 0.07 * Squash(Math.Log(1 + k));
        double y = Soft(x + bias, 2 * k) - Soft(asymmetric ? bias : -x + bias, 2 * k);
        double sech = 1 / Math.Cosh(gain * bias);
        return Soft(y / Math.Max(1e-8, (asymmetric ? 1 : 2) * gain * sech * sech), k);
    }

    private static double Chebyshev(double x, double k)
    {
        double kl = 10 * Math.Log(1 + k), previous = 1, beforeThat = x, y = x;
        for (int i = 2; i < 64; i++)
        {
            double current = 2 * x * previous - beforeThat;
            (beforeThat, previous) = (previous, current);
            if (i % 2 == 0) y += Math.Min(1.3 * kl / i, 2) * current;
        }
        return Soft(y, kl / 20);
    }

    public static Func<double, double, double> Find(object? type)
    {
        int index = type is string name && !Values.TryParseNumber(name, out _)
            ? Array.FindIndex(Curves, c => c.Name == name) : (int)Values.Mod(Values.ToNumber(type ?? 0.0), Curves.Length);
        if (index < 0) throw new ArgumentException($"unknown distortion \"{type}\", use one of {string.Join(", ", Curves.Select(c => c.Name))}");
        return Curves[index].Curve;
    }
}

internal sealed class DistortEffect(Param amount, Param volume, object? type) : Effect
{
    private readonly Func<double, double, double> _curve = Distortion.Find(type);

    public override void Process(Block block, double time)
    {
        var amounts = amount.Read(time);
        var volumes = volume.Read(time);
        double last = double.NaN, shape = 0;
        for (int i = 0; i < Block.Size; i++)
        {
            if (amounts[i] != last) shape = Math.Exp(last = amounts[i]) - 1;
            double gain = Math.Clamp(volumes[i], 0.001, 1);
            block.Left[i] = (float)(gain * _curve(block.Left[i], shape));
            if (block.Stereo) block.Right[i] = (float)(gain * _curve(block.Right[i], shape));
        }
    }
}
