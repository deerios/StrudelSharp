using static StrudelSharp.Values;

namespace StrudelSharp;

/// <summary>Which side an operator takes its event times from.</summary>
public enum Align
{
    /// <summary>Keep the times of the left pattern.</summary>
    In,
    /// <summary>Use the times of the right pattern.</summary>
    Out,
    /// <summary>Use the overlap of both.</summary>
    Mix,
    /// <summary>Fit a cycle of the right pattern into each event of the left one.</summary>
    Squeeze,
    /// <summary>Fit a cycle of the left pattern into each event of the right one.</summary>
    SqueezeOut,
    /// <summary>Restart the cycle of the left pattern at each event of the right one.</summary>
    Reset,
    /// <summary>Restart the left pattern from its first cycle at each event of the right one.</summary>
    Restart,
    /// <summary>Repeat the right pattern so that its steps line up with the left one.</summary>
    Poly,
}

public sealed partial class Pattern
{
    private Pattern Operate(Arg other, Align align, Func<object?, object?, object?> op)
    {
        var right = other.Pattern;
        return align switch
        {
            Align.In => AppLeft(right, op),
            Align.Out => AppRight(right, op),
            Align.Mix => AppBoth(right, op),
            Align.Squeeze => WithValue(a => right.WithValue(b => op(a, b))).SqueezeJoin(),
            Align.SqueezeOut => right.WithValue(b => WithValue(a => op(a, b))).SqueezeJoin(),
            Align.Reset => right.WithValue(b => WithValue(a => op(a, b))).ResetJoin(),
            Align.Restart => right.WithValue(b => WithValue(a => op(a, b))).RestartJoin(),
            Align.Poly => WithValue(a => right.WithValue(b => op(b, a))).PolyJoin(),
            _ => throw new ArgumentOutOfRangeException(nameof(align)),
        };
    }

    private Pattern Composed(Arg other, Align align, Func<object?, object?, object?> op) =>
        Operate(other, align, (a, b) => Compose(a, b, op));

    private Pattern Numeric(Arg other, Align align, Func<double, double, double> op) =>
        Composed(other, align, (a, b) => op(ToNumber(a), ToNumber(b)));

    private Pattern Compared(Arg other, Align align, Func<int, bool> test) => Composed(other, align, (a, b) =>
        a is string s && b is string t ? test(string.CompareOrdinal(s, t))
        : TryToNumber(a, out var x) && TryToNumber(b, out var y) && !double.IsNaN(x) && !double.IsNaN(y) && test(x.CompareTo(y)));

    /// <summary>Takes the controls or value of the other pattern, keeping controls that only this pattern has.</summary>
    public Pattern Set(Arg other, Align align = Align.In) => Composed(other, align, (_, b) => b);
    /// <summary>Like <see cref="Set"/>, but this pattern wins where both have a value.</summary>
    public Pattern Keep(Arg other, Align align = Align.In) => Composed(other, align, (a, _) => a);
    /// <summary>Keeps the events where the other pattern is neither false, 0 nor empty.</summary>
    public Pattern KeepIf(Arg other, Align align = Align.In)
    {
        var dropped = new object();
        return Operate(other, align, (a, b) => IsTruthy(b) ? a : dropped).FilterValues(v => !ReferenceEquals(v, dropped) && v is not null);
    }

    public Pattern Add(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => a + b);
    public Pattern Sub(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => a - b);
    public Pattern Mul(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => a * b);
    public Pattern Div(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => a / b);
    public Pattern Mod(Arg other, Align align = Align.In) => Numeric(other, align, Values.Mod);
    public Pattern Pow(Arg other, Align align = Align.In) => Numeric(other, align, Math.Pow);
    public Pattern BitAnd(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => (int)a & (int)b);
    public Pattern BitOr(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => (int)a | (int)b);
    public Pattern BitXor(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => (int)a ^ (int)b);
    public Pattern ShiftLeft(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => (int)a << (int)b);
    public Pattern ShiftRight(Arg other, Align align = Align.In) => Numeric(other, align, (a, b) => (int)a >> (int)b);

    public Pattern LessThan(Arg other, Align align = Align.In) => Compared(other, align, c => c < 0);
    public Pattern GreaterThan(Arg other, Align align = Align.In) => Compared(other, align, c => c > 0);
    public Pattern LessOrEqual(Arg other, Align align = Align.In) => Compared(other, align, c => c <= 0);
    public Pattern GreaterOrEqual(Arg other, Align align = Align.In) => Compared(other, align, c => c >= 0);
    public Pattern EqualTo(Arg other, Align align = Align.In) => Composed(other, align, (a, b) => AreEqual(a, b));
    public Pattern NotEqualTo(Arg other, Align align = Align.In) => Composed(other, align, (a, b) => !AreEqual(a, b));
    public Pattern And(Arg other, Align align = Align.In) => Composed(other, align, (a, b) => IsTruthy(a) ? b : a);
    public Pattern Or(Arg other, Align align = Align.In) => Composed(other, align, (a, b) => IsTruthy(a) ? a : b);

    /// <summary>Plays this pattern's values at the times where the other pattern is on.</summary>
    public Pattern Struct(Arg other) => KeepIf(other, Align.Out);
    public Pattern StructAll(Arg other) => Keep(other, Align.Out);
    /// <summary>Silences this pattern where the other one is 0 or false.</summary>
    public Pattern Mask(Arg other) => KeepIf(other);
    public Pattern MaskAll(Arg other) => Keep(other);
    /// <summary>Jumps to the start of the cycle at each event of the other pattern.</summary>
    public Pattern Reset(Arg other) => KeepIf(other, Align.Reset);
    /// <summary>Jumps to the start of the first cycle at each event of the other pattern.</summary>
    public Pattern Restart(Arg other) => KeepIf(other, Align.Restart);

    // ---- one-value math ----

    private Pattern Math1(Func<double, double> f) => WithValue(v => f(ToNumber(v)));

    public Pattern AsNumber() => Math1(x => x);
    public Pattern Round() => Math1(Values.Round);
    public Pattern Floor() => Math1(Math.Floor);
    public Pattern Ceil() => Math1(Math.Ceiling);
    public Pattern Log2() => Math1(Math.Log2);
    /// <summary>Scales 0..1 to -1..1.</summary>
    public Pattern ToBipolar() => Math1(x => x * 2 - 1);
    /// <summary>Scales -1..1 to 0..1.</summary>
    public Pattern FromBipolar() => Math1(x => (x + 1) / 2);
    public Pattern Invert() => WithValue(v => !IsTruthy(v));

    /// <summary>Scales a 0..1 pattern to the given range.</summary>
    public Pattern Range(Arg min, Arg max) => Patternify(min, max, (a, b) => RangeBy(ToNumber(a), ToNumber(b)));
    private Pattern RangeBy(double min, double max) => Mul(max - min).Add(min);
    /// <summary>Scales a 0..1 pattern to the given range on an exponential curve, which suits frequencies.</summary>
    public Pattern RangeX(Arg min, Arg max) =>
        Patternify(min, max, (a, b) => RangeBy(Math.Log(ToNumber(a)), Math.Log(ToNumber(b))).Math1(Math.Exp));
    /// <summary>Scales a -1..1 pattern to the given range.</summary>
    public Pattern Range2(Arg min, Arg max) => FromBipolar().Range(min, max);
    /// <summary>Turns "3:2" into 3/2.</summary>
    public Pattern Ratio() => WithValue(v => v is object?[] list ? list.Skip(1).Aggregate(ToNumber(list[0]), (a, b) => a / ToNumber(b)) : v);
}
