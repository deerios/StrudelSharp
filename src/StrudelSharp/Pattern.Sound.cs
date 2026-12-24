using static StrudelSharp.Values;

namespace StrudelSharp;

public sealed partial class Pattern
{
    /// <summary>Sets a control by its Strudel name or alias, for example <c>Control("lpf", 800)</c>.</summary>
    public Pattern Control(string name, Arg value) => Set(value.Pattern.WithValue(Controls.Setter(name)));

    /// <summary>Uses this pattern's values as the named controls: <c>M("c3:.5").As("note:velocity")</c>.</summary>
    public Pattern As(string controls)
    {
        var names = Array.ConvertAll(controls.Split(':'), Controls.Resolve);
        return WithValue(value =>
        {
            var list = ToList(value);
            var map = ControlMap.Empty;
            for (int i = 0; i < names.Length && i < list.Length; i++)
                if (list[i] is not null) map = map.With(names[i], list[i]);
            return map;
        });
    }

    /// <summary>Uses the plain values of this pattern as notes: <c>M("c3 e3").Note()</c> is the same as <c>Note("c3 e3")</c>.</summary>
    public Pattern Note() => Strudel.Note(this);
    /// <summary>Uses the plain values of this pattern as sample numbers or scale steps.</summary>
    public Pattern N() => Strudel.N(this);
    /// <summary>Uses the plain values of this pattern as names of sounds.</summary>
    public Pattern S() => Strudel.S(this);

    private static ControlMap Map(object? value) => value as ControlMap
        ?? throw new InvalidOperationException($"expected a pattern of controls, but found {Format(value)}. Add .Note() or .S() first");

    /// <summary>Sets attack, decay, sustain and release from "a:d:s:r".</summary>
    public Pattern Adsr(Arg values) => SetEach(values, "attack", "decay", "sustain", "release");
    private Pattern SetEach(Arg values, params string[] names) => Patternify(values, v =>
        Set(ControlMap.From(ToList(v).Take(names.Length).Select((x, i) => new KeyValuePair<string, object?>(names[i], x)))));
    /// <summary>Sets attack and decay from "a:d"; the decay defaults to the attack.</summary>
    public Pattern Ad(Arg values) => Patternify(values, v => Attack(Arg.Literal(ToList(v)[0])).Decay(Arg.Literal(ToList(v)[^1])));
    /// <summary>Sets attack and release from "a:r"; the release defaults to the attack.</summary>
    public Pattern Ar(Arg values) => Patternify(values, v => Attack(Arg.Literal(ToList(v)[0])).Release(Arg.Literal(ToList(v)[^1])));

    /// <summary>Sets decay and sustain from "d:s"; the sustain defaults to 0.</summary>
    public Pattern Ds(Arg values) => Patternify(values, v =>
        Set(ControlMap.Of("decay", ToList(v)[0]).With("sustain", ToList(v) is [_, var s, ..] ? s : 0.0)));

    /// <summary>The weights of the overtones of a synth sound.</summary>
    public Pattern Partials(params double[] weights) => WithValue(v => Map(v).With("partials", Normalize(weights)));
    /// <summary>The weights of the overtones, as patterns, or as one pattern of lists: <c>Partials(RandL(20))</c>.</summary>
    public Pattern Partials(params Arg[] weights) => Set(Strudel.Partials(weights));
    /// <summary>The start phases of the overtones, from 0 to 1.</summary>
    public Pattern Phases(params double[] phases) => WithValue(v => Map(v).With("phases", Normalize(phases)));
    /// <inheritdoc cref="Phases(double[])"/>
    public Pattern Phases(params Arg[] phases) => Set(Strudel.Phases(phases));

    /// <summary>Plays the original on the left and the changed pattern on the right.</summary>
    public Pattern Jux(Func<Pattern, Pattern> f) => JuxBy(1, f);
    /// <summary>Like <see cref="Jux"/> with adjustable width.</summary>
    public Pattern JuxBy(Arg width, Func<Pattern, Pattern> f) => Patternify(width, w =>
    {
        Pattern Shift(double by) => WithValue(v => Map(v) is var map
            ? map.With("pan", (map["pan"] is { } pan ? ToNumber(pan) : 0.5) + by) : v);
        return Strudel.Stack(Shift(-ToNumber(w) / 2), f(Shift(ToNumber(w) / 2)));
    });

    /// <summary>Speeds up the pattern and its samples.</summary>
    public Pattern Hurry(Arg factor) => Patternify(factor, r => FastBy(ToFraction(r)).Mul(ControlMap.Of("speed", r)));

    // ---- cutting samples ----

    /// <summary>Cuts each sample into n parts that play one after another.</summary>
    public Pattern Chop(Arg n) => Patternify(n, x =>
    {
        int count = ToInt(x);
        return SqueezeBind(v => Strudel.Sequence([.. Count(count).Select(i =>
        {
            var map = Map(v);
            double begin = map["begin"] is { } b ? ToNumber(b) : 0, length = (map["end"] is { } e ? ToNumber(e) : 1) - begin;
            return (Arg)map.With("begin", begin + (double)i / count * length).With("end", begin + (double)(i + 1) / count * length);
        })])).WithStepCount(StepCount * (Fraction)count);
    });

    /// <summary>Cuts samples into n parts and plays one part per repeat of the pattern.</summary>
    public Pattern Striate(Arg n) => Patternify(n, x =>
    {
        int count = ToInt(x);
        var parts = Strudel.Slowcat([.. Count(count).Select(i =>
            (Arg)ControlMap.Of("begin", (double)i / count).With("end", (double)(i + 1) / count))]);
        return Set(parts).FastBy(count).WithStepCount(StepCount * (Fraction)count);
    });

    /// <summary>Cuts samples into n parts and plays the parts picked by <paramref name="indices"/>.</summary>
    public Pattern Slice(Arg n, Arg indices) => n.Pattern.InnerBind(count => indices.Pattern.OuterBind(i => OuterBind(v =>
    {
        var map = v as ControlMap ?? ControlMap.Of("s", v);
        double begin, end;
        if (count is object?[] points) (begin, end) = (ToNumber(points[ToInt(i)]), ToNumber(points[ToInt(i) + 1]));
        else (begin, end) = (ToNumber(i) / ToNumber(count), (ToNumber(i) + 1) / ToNumber(count));
        return CreatePure(ControlMap.Of("begin", begin).With("end", end).With("_slices", count).Union(map, (_, own) => own));
    }))).WithStepCount(indices.Pattern.StepCount);

    private const double DefaultCps = 0.5;

    /// <summary>Like <see cref="Slice"/>, but changes the speed so each part fills its event.</summary>
    public Pattern Splice(Arg n, Arg indices) => Slice(n, indices).WithHaps((haps, state) => haps.ConvertAll(hap =>
    {
        var map = Map(hap.Value);
        double speed = (state.Cps ?? 1) / ToNumber(map["_slices"]) / hap.WholeOrPart.Duration.ToDouble();
        return hap with { Value = map.With("speed", map["speed"] is { } own ? own : speed).With("unit", map["unit"] ?? "c") };
    }));

    /// <summary>Changes the speed of samples so that they fill their events.</summary>
    public Pattern Fit() => WithHaps((haps, state) => haps.ConvertAll(hap =>
    {
        var map = Map(hap.Value);
        double length = (map["end"] is { } e ? ToNumber(e) : 1) - (map["begin"] is { } b ? ToNumber(b) : 0);
        return hap with { Value = map.With("speed", (state.Cps ?? 1) / hap.WholeOrPart.Duration.ToDouble() * length).With("unit", "c") };
    }));

    /// <summary>Makes a sample last the given number of cycles.</summary>
    public Pattern LoopAt(Arg cycles) => Patternify(cycles, c => new Pattern(
        state => Speed(1 / ToNumber(c) * (state.Cps ?? DefaultCps)).Unit("c").SlowBy(ToFraction(c))._query(state),
        StepCount / ToFraction(c)));

    /// <summary>Plays samples from changing positions, like moving a tape by hand. "position:speed" also sets the speed.</summary>
    public Pattern Scrub(Arg position) => position.Pattern.OuterBind(v => ToList(v) is var list
        ? Begin(ToNumber(list[0])).Mul(ControlMap.Of("speed", list.Length > 1 ? list[1] : 1.0)).Clip(1) : this);
}
