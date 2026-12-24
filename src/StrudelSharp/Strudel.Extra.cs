using static StrudelSharp.Values;

namespace StrudelSharp;

public static partial class Strudel
{
    // ---- modulators and effects without a sound, to be added with Set or FX ----

    /// <inheritdoc cref="Pattern.Lfo"/>
    public static Pattern Lfo(Settings settings) => Pure(ControlMap.Empty).Lfo(settings);
    /// <inheritdoc cref="Pattern.Env"/>
    public static Pattern Env(Settings settings) => Pure(ControlMap.Empty).Env(settings);
    /// <inheritdoc cref="Pattern.Bmod"/>
    public static Pattern Bmod(Settings settings) => Pure(ControlMap.Empty).Bmod(settings);

    private static Pattern Empty => Pure(ControlMap.Empty);

    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Soft(Arg amount) => Empty.Soft(amount);
    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Hard(Arg amount) => Empty.Hard(amount);
    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Cubic(Arg amount) => Empty.Cubic(amount);
    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Diode(Arg amount) => Empty.Diode(amount);
    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Asym(Arg amount) => Empty.Asym(amount);
    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Fold(Arg amount) => Empty.Fold(amount);
    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Sinefold(Arg amount) => Empty.Sinefold(amount);
    /// <inheritdoc cref="Pattern.Soft"/>
    public static Pattern Chebyshev(Arg amount) => Empty.Chebyshev(amount);

    // ---- lists ----

    /// <summary>Joins patterns into one whose values are lists.</summary>
    public static Pattern Parray(params Arg[] patterns) =>
        patterns.Aggregate(Pure(Array.Empty<object?>()), (list, p) => list.AppBoth(p.Pattern, (items, x) => (object?[])[.. (object?[])items!, x]));

    /// <summary>One argument may already hold lists ("1:0:.3"); several are the elements of one.</summary>
    internal static Pattern ListOf(Arg[] items) => items.Length == 1 ? items[0].Pattern.WithValue(ToList) : Parray(items);

    /// <summary>The digits of a number, highest first.</summary>
    /// <param name="number">The number.</param>
    /// <param name="radix">10 by default, for the decimal digits.</param>
    /// <param name="digits">Keeps only that many of the last digits.</param>
    public static Pattern Base(Arg number, Arg? radix = null, Arg? digits = null) =>
        (digits ?? 0).Pattern.SqueezeBind(count => (radix ?? 10).Pattern.SqueezeBind(b => number.Pattern.SqueezeBind(n =>
        {
            var list = new List<double>();
            for (double value = ToNumber(n), r = ToNumber(b); value > 0; value = Math.Floor(value / r)) list.Insert(0, value % r);
            if (ToInt(count) is > 0 and var limit && list.Count > limit) list.RemoveRange(0, list.Count - limit);
            return Sequence([.. list.Select(d => (Arg)d)]);
        })));

    /// <summary>The binary digits of a number as one list, highest first.</summary>
    public static Pattern BinaryL(Arg number) => BinaryNL(number, number.Pattern.Log2().Floor().Add(1));
    /// <inheritdoc cref="BinaryL"/>
    public static Pattern BinaryNL(Arg number, Arg? bits = null) => number.Pattern.AppLeft((bits ?? 16).Pattern, (n, count) =>
        Enumerable.Range(0, ToInt(count)).Reverse().Select(i => (object?)(double)((int)ToNumber(n) >> i & 1)).ToArray());

    // ---- putting patterns together ----

    /// <inheritdoc cref="Fastcat"/>
    public static Pattern Seq(params Arg[] patterns) => Fastcat(patterns);
    /// <inheritdoc cref="Stack"/>
    public static Pattern Polyrhythm(params Arg[] patterns) => Stack(patterns);
    /// <inheritdoc cref="Stack"/>
    public static Pattern Pr(params Arg[] patterns) => Stack(patterns);
    /// <inheritdoc cref="Polymeter"/>
    public static Pattern Pm(params Arg[] patterns) => Polymeter(patterns);

    /// <summary>Plays one pattern per cycle, leaving out the cycles in which the others play. <see cref="Slowcat"/> leaves out none.</summary>
    public static Pattern SlowcatPrime(params Arg[] patterns)
    {
        if (patterns.Length == 0) return Silence;
        var pats = Array.ConvertAll(patterns, p => p.Pattern);
        return new(state => [.. state.Arc.Cycles().SelectMany(arc =>
            pats[(int)arc.Begin.Floor().Mod(pats.Length).ToDouble()].Query(state.WithArc(arc)))]);
    }

    /// <summary>Plays each pattern from one cycle to another, and repeats that when the last one given ends.</summary>
    public static Pattern SeqPLoop(params (Fraction Begin, Fraction End, Arg Pattern)[] parts)
    {
        if (parts.Length == 0) return Silence;
        var total = parts[^1].End;
        return Stack([.. parts.Select(p => (Arg)Pure(p.Pattern.Pattern).CompressTo(p.Begin / total, p.End / total))]).SlowBy(total).InnerJoin();
    }

    /// <summary>Plays the elements of each group in turn, one group after another. Every element gets as much time as it has steps.</summary>
    public static Pattern Stepalt(params Arg[][] groups)
    {
        var filled = groups.Where(g => g.Length > 0).ToList();
        if (Fraction.Lcm(filled.Select(g => (Fraction?)g.Length)) is not { } cycles) return Nothing;
        return Stepcat([.. Enumerable.Range(0, (int)cycles.ToDouble()).SelectMany(i => filled.Select(g => g[i % g.Length]))
            .Where(p => p.Pattern.StepCount > 0)]);
    }

    private static Pattern Pad(Arg[] patterns, Func<Pattern, Fraction, Pattern> pad)
    {
        if (patterns.Length < 2) return Stack(patterns);
        var steps = LongestOf(patterns);
        return Stack([.. patterns.Select(p => p.Pattern.StepCount == steps ? p : pad(p.Pattern, steps - p.Pattern.StepCount!.Value))]);
    }

    private static Fraction LongestOf(Arg[] patterns) => patterns
        .Select(p => p.Pattern.StepCount ?? throw new InvalidOperationException("this needs patterns with a known step count")).Max();

    /// <summary>Plays patterns at the same time with steps of the same length; shorter ones are followed by silence.</summary>
    public static Pattern StackLeft(params Arg[] patterns) => Pad(patterns, (p, missing) => Stepcat(p, Gap(missing)));
    /// <summary>Like <see cref="StackLeft"/>, with the silence before the shorter patterns.</summary>
    public static Pattern StackRight(params Arg[] patterns) => Pad(patterns, (p, missing) => Stepcat(Gap(missing), p));
    /// <summary>Like <see cref="StackLeft"/>, with the silence on both sides.</summary>
    public static Pattern StackCentre(params Arg[] patterns) => Pad(patterns, (p, missing) => Stepcat(Gap(missing / 2), p, Gap(missing / 2)));
    /// <summary>Like <see cref="StackLeft"/>, but the shorter patterns repeat instead.</summary>
    public static Pattern StackRepeat(params Arg[] patterns) => StackBy("repeat", patterns);

    /// <summary>Plays patterns at the same time. Shorter ones are aligned "left", "right" or "centre", or made to fit by "expand" or "repeat".</summary>
    public static Pattern StackBy(Arg how, params Arg[] patterns)
    {
        if (patterns.Length == 0) return Silence;
        var steps = LongestOf(patterns);
        return how.Pattern.InnerBind(name => name switch
        {
            "left" => StackLeft(patterns),
            "right" => StackRight(patterns),
            "centre" or "center" => StackCentre(patterns),
            "expand" => Stack(patterns),
            "repeat" => Polymeter(patterns).PaceTo(steps),
            _ => throw new ArgumentException($"cannot align patterns by {Format(name)} (known: left, right, centre, expand, repeat)"),
        }).WithStepCount(steps);
    }

    /// <summary>Asks for the pattern again in every query, so it may change from outside.</summary>
    public static Pattern Ref(Func<Arg> get) => new(state => get().Pattern.Query(state));

    /// <summary>A rhythm between two others, given as lists such as "1:0:0:1:0". Both should have the same number of events.</summary>
    /// <param name="from">The rhythm when <paramref name="position"/> is 0.</param>
    /// <param name="to">The rhythm when <paramref name="position"/> is 1.</param>
    /// <param name="position">From 0 to 1.</param>
    public static Pattern Morph(Arg from, Arg to, Arg position) =>
        from.Pattern.InnerBind(a => to.Pattern.InnerBind(b => position.Pattern.InnerBind(p => Morph(ToList(a), ToList(b), ToFraction(p)))));

    internal static Pattern Morph(object?[] from, object?[] to, Fraction position)
    {
        static IEnumerable<Fraction> Onsets(object?[] list) => list.Index().Where(x => IsTruthy(x.Item)).Select(x => new Fraction(x.Index, list.Length));
        var length = new Fraction(1, Math.Max(1, from.Length));
        var arcs = Onsets(from).Zip(Onsets(to), (a, b) => position * (b.ToDouble() - a.ToDouble()) + a).Select(t => new TimeArc(t, t + length)).ToList();
        return new(state => [.. state.Arc.Cycles().SelectMany(arc =>
        {
            var cycle = arc.Begin.Sam();
            var query = arc.WithTime(t => t - cycle);
            return arcs.SelectMany(whole => whole.Intersection(query) is { } part
                ? (Hap[])[new(whole.WithTime(t => t + cycle), part.WithTime(t => t + cycle), true)] : []);
        })]);
    }
}
