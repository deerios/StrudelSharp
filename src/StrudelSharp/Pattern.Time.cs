using static StrudelSharp.Strudel;
using static StrudelSharp.Values;

namespace StrudelSharp;

public sealed partial class Pattern
{
    // ---- building blocks with fixed amounts ----

    internal Pattern FastBy(Fraction factor) => factor.IsZero
        ? Silence.WithStepCount(StepCount)
        : WithQueryTime(t => t * factor).WithHapTime(t => t / factor).WithStepCount(StepCount);

    internal Pattern SlowBy(Fraction factor) => factor.IsZero ? Silence : FastBy(Fraction.One / factor);
    internal Pattern EarlyBy(Fraction offset) => WithQueryTime(t => t + offset).WithHapTime(t => t - offset).WithStepCount(StepCount);
    internal Pattern LateBy(Fraction offset) => EarlyBy(-offset);

    /// <summary>Fits a cycle into the given arc and repeats it, before and after the arc too.</summary>
    internal Pattern FocusArc(TimeArc arc)
    {
        Fraction factor = Fraction.One / arc.Duration, back = arc.Begin.Sam(), begin = arc.Begin;
        return new Pattern(state => _query(state.WithArc(state.Arc.WithTime(t => (t - begin) * factor + back)))
            .ConvertAll(h => h.WithArc(a => a.WithTime(t => (t - back) / factor + begin))), StepCount);
    }

    internal Pattern CompressTo(Fraction begin, Fraction end) =>
        begin > end || begin > 1 || end > 1 || begin < 0 || end < 0 ? Silence : FastGapBy(Fraction.One / (end - begin)).LateBy(begin);

    internal Pattern FastGapBy(Fraction factor) => new Pattern(state =>
    {
        var arc = state.Arc;
        var cycle = arc.Begin.Sam();
        var begin = Fraction.Min((arc.Begin - cycle) * factor, 1);
        var end = Fraction.Min((arc.End - cycle) * factor, 1);
        if (begin >= 1) return [];
        return _query(state.WithArc(new(cycle + begin, cycle + end))).ConvertAll(hap =>
        {
            var sam = hap.Part.Begin.Sam();
            TimeArc part = new(
                sam + Fraction.Min((hap.Part.Begin - sam) / factor, 1),
                sam + Fraction.Min((hap.Part.End - sam) / factor, 1));
            TimeArc? whole = hap.Whole is { } w
                ? new(part.Begin - (hap.Part.Begin - w.Begin) / factor, part.End + (w.End - hap.Part.End) / factor)
                : null;
            return hap with { Whole = whole, Part = part };
        });
    }).SplitQueries();

    internal Pattern ZoomTo(Fraction begin, Fraction end)
    {
        if (begin >= end) return Nothing;
        var d = end - begin;
        return WithQueryArc(arc => arc.WithCycle(t => t * d + begin))
            .WithHapArc(arc => arc.WithCycle(t => (t - begin) / d))
            .SplitQueries().WithStepCount(StepCount * d);
    }

    internal Pattern RepeatCyclesBy(Fraction n) => new Pattern(state =>
    {
        var cycle = state.Arc.Begin.Sam();
        var delta = cycle - (cycle / n).Sam();
        return _query(state.WithArc(state.Arc.WithTime(t => t - delta))).ConvertAll(h => h.WithArc(a => a.WithTime(t => t + delta)));
    }, StepCount).SplitQueries();

    private static IEnumerable<int> Count(int n) => Enumerable.Range(0, Math.Max(0, n));

    // ---- speed and position ----

    public Pattern Fast(Arg factor) => Patternify(factor, f => FastBy(ToFraction(f))).WithStepCount(StepCount);
    public Pattern Slow(Arg factor) => Patternify(factor, f => SlowBy(ToFraction(f)));
    /// <summary>Shifts the pattern back in time, in cycles.</summary>
    public Pattern Early(Arg cycles) => Patternify(cycles, c => EarlyBy(ToFraction(c))).WithStepCount(StepCount);
    /// <summary>Shifts the pattern forward in time, in cycles.</summary>
    public Pattern Late(Arg cycles) => Patternify(cycles, c => LateBy(ToFraction(c))).WithStepCount(StepCount);
    /// <summary>Squeezes each cycle into part of it, leaving a gap.</summary>
    public Pattern Compress(Arg begin, Arg end) => Patternify(begin, end, (b, e) => CompressTo(ToFraction(b), ToFraction(e)));
    /// <summary>Speeds up the pattern but plays it once per cycle, leaving a gap.</summary>
    public Pattern FastGap(Arg factor) => Patternify(factor, f => FastGapBy(ToFraction(f)));
    /// <summary>Like <see cref="Compress"/>, but fills the gaps by repeating.</summary>
    public Pattern Focus(Arg begin, Arg end) => Patternify(begin, end, (b, e) => FocusArc(new(ToFraction(b), ToFraction(e))));
    /// <summary>Plays only part of each cycle, stretched to a full cycle.</summary>
    public Pattern Zoom(Arg begin, Arg end) => Patternify(begin, end, (b, e) => ZoomTo(ToFraction(b), ToFraction(e)));
    /// <summary>Repeats each cycle the given number of times.</summary>
    public Pattern RepeatCycles(Arg n) => Patternify(n, x => RepeatCyclesBy(ToFraction(x))).WithStepCount(StepCount);

    /// <summary>Repeats every event within its own time.</summary>
    public Pattern Ply(Arg factor) => Patternify(factor, f =>
        WithValue(v => CreatePure(v).FastBy(ToFraction(f))).SqueezeJoin().WithStepCount(StepCount * ToFraction(f)));

    /// <summary>Repeats every event, applying the function once more on each repeat.</summary>
    public Pattern PlyWith(Arg factor, Func<Pattern, Pattern> f) => Patternify(factor, n =>
        WithValue(v => Strudel.Cat([.. Count(ToInt(n)).Select(i => (Arg)CreatePure(v).ApplyN(i, f))]).FastBy(ToFraction(n)))
            .SqueezeJoin().WithStepCount(StepCount * ToFraction(n)));

    /// <summary>Cuts each cycle into n parts and plays the parts picked by <paramref name="indices"/>.</summary>
    public Pattern Bite(Arg n, Arg indices) => indices.Pattern.AppLeft(n.Pattern, (i, count) =>
    {
        var begin = (ToFraction(i) / ToFraction(count)).Mod(1);
        return ZoomTo(begin, begin + Fraction.One / ToFraction(count));
    }).SqueezeJoin();

    /// <summary>Repeats the first part of each cycle to fill it. Negative amounts take the last part.</summary>
    public Pattern Linger(Arg amount) => Patternify(amount, a =>
    {
        var t = ToFraction(a);
        return t.IsZero ? Silence : t < 0 ? ZoomTo(t + 1, 1).SlowBy(t) : ZoomTo(0, t).SlowBy(t);
    }).WithStepCount(StepCount);

    /// <summary>Samples the pattern at a fixed rate, which turns a continuous signal into events.</summary>
    public Pattern Segment(Arg rate) => Patternify(rate, r => Struct(CreatePure(true).FastBy(ToFraction(r))).WithStepCount(ToFraction(r)));

    /// <summary>Delays every second of n slices per cycle.</summary>
    public Pattern SwingBy(Arg amount, Arg n) => Patternify(amount, x =>
        Inside(n, p => p.Late(Strudel.Stack(Strudel.Sequence(0, Silence), Strudel.Sequence(Silence, ToNumber(x) / 2).LateBy(ToNumber(x) / 2)))));
    public Pattern Swing(Arg n) => SwingBy(1.0 / 3, n);

    /// <summary>Loops a section of the pattern, starting at cycle <paramref name="offset"/>.</summary>
    public Pattern Ribbon(Arg offset, Arg cycles) => Patternify(offset, cycles, (o, c) =>
        EarlyBy(ToFraction(o)).Restart(CreatePure(1).SlowBy(ToFraction(c))));

    /// <summary>Reverses each cycle.</summary>
    public Pattern Rev() => new Pattern(state =>
    {
        var cycle = state.Arc.Begin.Sam();
        var mirror = cycle + state.Arc.Begin.NextSam();
        TimeArc Reflect(TimeArc arc) => new(mirror - arc.End, mirror - arc.Begin);
        return _query(state.WithArc(Reflect(state.Arc))).ConvertAll(h => h.WithArc(Reflect));
    }, StepCount).SplitQueries();

    /// <summary>Reverses the whole pattern around cycle 0.</summary>
    public Pattern Revv()
    {
        static TimeArc Negate(TimeArc arc) => new(-arc.End, -arc.Begin);
        return WithQueryArc(Negate).WithHapArc(Negate);
    }

    /// <summary>Plays every second cycle in reverse.</summary>
    public Pattern Palindrome() => LastOf(2, p => p.Rev()).WithStepCount(StepCount);
    /// <summary>Squeezes and delays every second cycle, like a breakbeat.</summary>
    public Pattern Brak() => When(Strudel.Slowcat(false, true), p => Strudel.Fastcat(p, Silence).LateBy(new(1, 4)));
    /// <summary>Starts each event later, within its own time.</summary>
    public Pattern PressBy(Arg amount) => Patternify(amount, r => WithValue(v => CreatePure(v).CompressTo(ToFraction(r), 1)).SqueezeJoin());
    public Pattern Press() => PressBy(0.5);

    // ---- applying functions ----

    public Pattern Apply(Func<Pattern, Pattern> f) => f(this);

    public Pattern ApplyN(int n, Func<Pattern, Pattern> f)
    {
        var result = this;
        for (int i = 0; i < n; i++) result = f(result);
        return result;
    }

    /// <summary>Applies a function to the slowed down pattern, then speeds it back up.</summary>
    public Pattern Inside(Arg factor, Func<Pattern, Pattern> f) => Patternify(factor, x => f(SlowBy(ToFraction(x))).FastBy(ToFraction(x)));
    /// <summary>Applies a function to the sped up pattern, then slows it back down.</summary>
    public Pattern Outside(Arg factor, Func<Pattern, Pattern> f) => Patternify(factor, x => f(FastBy(ToFraction(x))).SlowBy(ToFraction(x)));

    /// <summary>Applies a function while the condition is on.</summary>
    public Pattern When(Arg condition, Func<Pattern, Pattern> f) => Patternify(condition, on => IsTruthy(on) ? f(this) : this);

    /// <summary>Applies a function in the first of every n cycles.</summary>
    public Pattern FirstOf(Arg n, Func<Pattern, Pattern> f) => Patternify(n, x => EveryNth(ToInt(x), 0, f));
    /// <inheritdoc cref="FirstOf"/>
    public Pattern Every(Arg n, Func<Pattern, Pattern> f) => FirstOf(n, f);
    /// <summary>Applies a function in the last of every n cycles.</summary>
    public Pattern LastOf(Arg n, Func<Pattern, Pattern> f) => Patternify(n, x => EveryNth(ToInt(x), ToInt(x) - 1, f));

    private Pattern EveryNth(int n, int which, Func<Pattern, Pattern> f)
    {
        if (n < 1) throw new ArgumentOutOfRangeException(nameof(n), n, "must be at least 1");
        var changed = f(this);
        return new Pattern(state =>
            ((state.Arc.Begin.Sam() - which).Mod(n).IsZero ? changed : this)._query(state)).SplitQueries();
    }

    /// <summary>Adds a changed copy, shifted in time.</summary>
    public Pattern Off(Arg cycles, Func<Pattern, Pattern> f) => Strudel.Stack(this, f(Late(cycles)));
    /// <summary>Adds changed copies on top of the pattern.</summary>
    public Pattern Superimpose(params Func<Pattern, Pattern>[] functions) => Strudel.Stack([this, .. functions.Select(f => (Arg)f(this))]);
    /// <summary>Plays only the changed copies.</summary>
    public Pattern Layer(params Func<Pattern, Pattern>[] functions) => Strudel.Stack([.. functions.Select(f => (Arg)f(this))]);

    /// <summary>Stacks delayed copies; the function gets each copy and its number.</summary>
    public Pattern EchoWith(Arg times, Arg time, Func<Pattern, int, Pattern> f) => Patternify(times, time, (n, t) =>
        Strudel.Stack([.. Count(ToInt(n)).Select(i => (Arg)f(LateBy(ToFraction(t) * i), i))]));
    /// <summary>Stacks delayed copies that get quieter.</summary>
    public Pattern Echo(Arg times, Arg time, Arg feedback) => Patternify(times, time, feedback, (n, t, fb) =>
        EchoWith(Arg.Literal(n), Arg.Literal(t), (p, i) => p.Gain(Math.Pow(ToNumber(fb), i))));

    /// <summary>Applies a function to the events that start in part of the cycle.</summary>
    public Pattern Within(double begin, double end, Func<Pattern, Pattern> f)
    {
        bool Inside(Hap h) => h.WholeOrPart.Begin.CyclePos().ToDouble() is var t && t >= begin && t <= end;
        return Strudel.Stack(f(FilterHaps(Inside).WithStepCount(StepCount)), FilterHaps(h => !Inside(h)).WithStepCount(StepCount));
    }

    // ---- parts of the pattern ----

    /// <summary>Shifts the pattern by 1/n of a cycle every cycle.</summary>
    public Pattern Iter(Arg n) => Patternify(n, x => IterBy(ToInt(x), back: false)).WithStepCount(StepCount);
    public Pattern IterBack(Arg n) => Patternify(n, x => IterBy(ToInt(x), back: true)).WithStepCount(StepCount);
    private Pattern IterBy(int n, bool back) =>
        Strudel.Slowcat([.. Count(n).Select(i => (Arg)(back ? LateBy(new(i, n)) : EarlyBy(new(i, n))))]);

    /// <summary>Applies a function to one of n parts, moving on by one part each cycle.</summary>
    public Pattern Chunk(Arg n, Func<Pattern, Pattern> f) => Patternify(n, x => ChunkBy(ToInt(x), f, false, false)).WithStepCount(StepCount);
    public Pattern ChunkBack(Arg n, Func<Pattern, Pattern> f) => Patternify(n, x => ChunkBy(ToInt(x), f, true, false)).WithStepCount(StepCount);
    /// <summary>Like <see cref="Chunk"/>, but the pattern keeps moving instead of repeating each cycle n times.</summary>
    public Pattern FastChunk(Arg n, Func<Pattern, Pattern> f) => Patternify(n, x => ChunkBy(ToInt(x), f, false, true)).WithStepCount(StepCount);

    private static Pattern OneOf(int n) => Strudel.Sequence([.. Count(n).Select(i => (Arg)(i == 0))]);

    private Pattern ChunkBy(int n, Func<Pattern, Pattern> f, bool back, bool fast) =>
        (fast ? this : RepeatCyclesBy(n)).When(OneOf(n).IterBy(n, !back), f);

    /// <summary>Cuts this pattern along the events of <paramref name="pieces"/> and changes the pieces that are on.</summary>
    public Pattern Into(Arg pieces, Func<Pattern, Pattern> f) => pieces.Pattern.WithHap(hap => hap with
    {
        Value = IsTruthy(hap.Value) ? f(Ribbon(hap.WholeOrPart.Begin, hap.WholeOrPart.Duration)) : this,
    }).InnerJoin();

    public Pattern ChunkInto(Arg n, Func<Pattern, Pattern> f) => Patternify(n, x => Into(OneOf(ToInt(x)).IterBy(ToInt(x), back: true), f));
    public Pattern ChunkBackInto(Arg n, Func<Pattern, Pattern> f) =>
        Patternify(n, x => Into(OneOf(ToInt(x)).IterBy(ToInt(x), back: false).EarlyBy(1), f));

    /// <summary>Silences the pattern while the condition is on.</summary>
    public Pattern Bypass(Arg on) => Patternify(on, x => ToNumber(x) != 0 ? Silence : this).WithStepCount(StepCount);

    /// <summary>Plays the notes of each chord one after another; the indices choose the notes.</summary>
    public Pattern Arp(Arg indices) => ArpWith(haps => indices.Pattern.WithValue(i => haps[(int)Values.Mod(ToNumber(i), haps.Count)]));

    // ---- euclidean rhythms ----

    /// <summary>Spreads <paramref name="pulses"/> as evenly as possible over <paramref name="steps"/>.</summary>
    public Pattern Euclid(Arg pulses, Arg steps) => Patternify(pulses, steps, (p, s) => EuclidBy(ToInt(p), ToInt(s), 0));
    public Pattern EuclidRot(Arg pulses, Arg steps, Arg rotation) =>
        Patternify(pulses, steps, rotation, (p, s, r) => EuclidBy(ToInt(p), ToInt(s), ToInt(r)));
    /// <summary>A euclidean rhythm where each note is held until the next.</summary>
    public Pattern EuclidLegato(Arg pulses, Arg steps) => Patternify(pulses, steps, (p, s) => EuclidBy(ToInt(p), -ToInt(s), 0));
    public Pattern EuclidLegatoRot(Arg pulses, Arg steps, Arg rotation) =>
        Patternify(pulses, steps, rotation, (p, s, r) => EuclidBy(ToInt(p), -ToInt(s), ToInt(r)));

    private Pattern EuclidBy(int pulses, int steps, int rotation)
    {
        if (steps == 0 || pulses == 0) return Silence;
        // more pulses than steps spill over into extra cycles
        int cycles = (int)Math.Ceiling((double)Math.Abs(pulses) / Math.Abs(steps)), total = cycles * Math.Abs(steps);
        var rhythm = Euclidean.Rhythm(pulses, total);
        var source = FastBy(cycles);
        if (steps > 0)
            return source.Struct(Strudel.Sequence([.. Euclidean.Rotate(rhythm, -rotation).Select(x => (Arg)(x ? 1 : 0))])).SlowBy(cycles);

        int first = Array.IndexOf(rhythm, true);
        var lengths = new List<int>();
        foreach (bool on in Euclidean.Rotate(rhythm, first))
        {
            if (on) lengths.Add(1);
            else lengths[^1]++;
        }
        var legato = Timecat([.. lengths.Select(n => ((Fraction)n, (Arg)true))]).LateBy(new Fraction(rotation + first) / total);
        return source.Struct(legato).SlowBy(cycles);
    }

    // ---- stepwise functions ----

    internal Pattern ExtendBy(Fraction factor) => FastBy(factor).WithStepCount(StepCount * factor);

    /// <summary>Changes the speed so that the given number of steps fits into a cycle.</summary>
    public Pattern Pace(Arg steps) => Patternify(steps, s => PaceTo(ToFraction(s)));
    internal Pattern PaceTo(Fraction steps) => StepCount is not { } own ? this
        : own.IsZero ? Nothing
        : FastBy(steps / own).WithStepCount(steps);

    /// <summary>Changes the step count without changing the sound.</summary>
    public Pattern Expand(Arg factor) => Stepwise(factor, f => WithStepCount(StepCount * f));
    public Pattern Contract(Arg factor) => Stepwise(factor, f => WithStepCount(StepCount / f));
    /// <summary>Speeds up and expands, so the pattern repeats within the same step length.</summary>
    public Pattern Extend(Arg factor) => Stepwise(factor, ExtendBy);
    public Pattern Replicate(Arg factor) => Stepwise(factor, f => RepeatCyclesBy(f).ExtendBy(f));
    /// <summary>Keeps the first steps, or the last ones when negative.</summary>
    public Pattern Take(Arg steps) => Stepwise(steps, TakeSteps);
    /// <summary>Drops the first steps, or the last ones when negative.</summary>
    public Pattern Drop(Arg steps) => Stepwise(steps, n => StepCount is not { } own ? Nothing : TakeSteps(n < 0 ? own + n : n - own));

    private static Pattern Stepwise(Arg arg, Func<Fraction, Pattern> f) => Patternify(arg, x => f(ToFraction(x)), p => p.StepJoin());

    private Pattern TakeSteps(Fraction n)
    {
        if (StepCount is not { } own || own <= 0 || n.IsZero) return Nothing;
        var part = n.Abs() / own;
        return part >= 1 ? this : n < 0 ? ZoomTo(1 - part, 1) : ZoomTo(0, part);
    }

    /// <summary>Joins inner patterns one after another, giving each as much time as it has steps.</summary>
    public Pattern StepJoin()
    {
        static Pattern Concatenate(List<Hap> haps)
        {
            var times = haps.SelectMany(h => new[] { h.Part.Begin, h.Part.End }).Append(0).Append(1).Distinct().Order().ToList();
            var parts = new List<(Fraction?, Arg)>();
            for (int i = 0; i + 1 < times.Count; i++)
            {
                TimeArc slice = new(times[i], times[i + 1]);
                var pattern = Strudel.Stack([.. haps.Where(h => slice.Intersection(h.Part) is not null).Select(outer =>
                    (Arg)Inner(outer.Value).WithContext(c => HapContext.Combine(c, outer.Context)))]);
                parts.Add((pattern.StepCount, pattern));
            }
            return Stepcat(parts);
        }
        return new Pattern(state =>
        {
            var shift = state.Arc.Begin.Sam();
            var haps = EarlyBy(shift)._query(state.WithArc(new(0, 1)));
            return Concatenate(haps)._query(state);
        }, Concatenate(QueryArc(0, 1)).StepCount).SplitQueries();
    }

    private List<Pattern> Shrinking(Fraction amount, int? times)
    {
        if (StepCount is not { } own || amount.IsZero || times == 0) return [this];
        var parts = new List<Pattern>();
        int count = times ?? (int)Math.Ceiling(own.ToDouble());
        for (int i = 0; i < count; i++)
        {
            var cut = amount.Abs() / own * i;
            if (cut > 1) break;
            parts.Add(amount > 0 ? ZoomTo(cut, 1) : ZoomTo(0, 1 - cut));
        }
        return parts;
    }

    private static Pattern JoinSteps(List<Pattern> parts) =>
        Stepcat([.. parts.Select(p => (Arg)p)]).WithStepCount(parts.Aggregate(Fraction.Zero, (sum, p) => sum + (p.StepCount ?? 0)));

    /// <summary>Plays the pattern again and again with steps removed each time. "a:b" does it b times.</summary>
    public Pattern Shrink(Arg amount) => Patternify(amount, a =>
        StepCount is null ? Nothing : JoinSteps(ShrinkList(a, 1)), p => p.StepJoin());
    /// <summary>The opposite of <see cref="Shrink"/>: starts with few steps and adds more each time.</summary>
    public Pattern Grow(Arg amount) => Patternify(amount, a =>
        StepCount is null ? Nothing : JoinSteps([.. Enumerable.Reverse(ShrinkList(a, -1))]), p => p.StepJoin());

    private List<Pattern> ShrinkList(object? amount, int sign)
    {
        var list = ToList(amount);
        return Shrinking(ToFraction(list[0]) * sign, list.Length > 1 ? ToInt(list[1]) : null);
    }
}
