using static StrudelSharp.Values;

namespace StrudelSharp;

public sealed partial class Pattern
{
    // ---- putting patterns together, starting with this one ----

    /// <summary>Plays the other patterns at the same time.</summary>
    public Pattern Stack(params Arg[] others) => Strudel.Stack([this, .. others]);
    /// <summary>Plays this pattern and the others in turn, one per cycle.</summary>
    public Pattern Cat(params Arg[] others) => Strudel.Slowcat([this, .. others]);
    /// <inheritdoc cref="Cat"/>
    public Pattern Slowcat(params Arg[] others) => Cat(others);
    /// <summary>Squeezes this pattern and the others into one cycle.</summary>
    public Pattern Fastcat(params Arg[] others) => Strudel.Fastcat([this, .. others]);
    /// <inheritdoc cref="Fastcat"/>
    public Pattern Sequence(params Arg[] others) => Fastcat(others);
    /// <inheritdoc cref="Fastcat"/>
    public Pattern Seq(params Arg[] others) => Fastcat(others);
    /// <inheritdoc cref="Strudel.Polymeter"/>
    public Pattern Polymeter(params Arg[] others) => Strudel.Polymeter([this, .. others]);
    /// <inheritdoc cref="Strudel.Zip"/>
    public Pattern Zip(params Arg[] others) => Strudel.Zip([this, .. others]);
    /// <inheritdoc cref="Strudel.Xfade"/>
    public Pattern Xfade(Arg position, Arg other) => Strudel.Xfade(this, position, other);
    /// <inheritdoc cref="Strudel.StackLeft"/>
    public Pattern StackLeft(params Arg[] others) => Strudel.StackLeft([this, .. others]);
    /// <inheritdoc cref="Strudel.StackRight"/>
    public Pattern StackRight(params Arg[] others) => Strudel.StackRight([this, .. others]);
    /// <inheritdoc cref="Strudel.StackCentre"/>
    public Pattern StackCentre(params Arg[] others) => Strudel.StackCentre([this, .. others]);
    /// <inheritdoc cref="Strudel.StackRepeat"/>
    public Pattern StackRepeat(params Arg[] others) => Strudel.StackRepeat([this, .. others]);
    /// <summary>Plays the other patterns one after another, again and again, with this one moving from their end to their start.</summary>
    public Pattern Tour(params Arg[] others)
    {
        var parts = new List<Arg>();
        for (int i = others.Length; i >= 0; i--) parts.AddRange([.. others[..i], this, .. others[i..]]);
        return Strudel.Stepcat([.. parts]);
    }

    // ---- time ----

    /// <summary>Sets the speed in cycles per minute, whatever the tempo of the player.</summary>
    public Pattern Cpm(Arg cyclesPerMinute) => Patternify(cyclesPerMinute, x =>
        new Pattern(state => FastBy(ToNumber(x) / 60 / (state.Cps ?? 1))._query(state), StepCount));

    /// <summary>Plays the values of the pattern on beat <paramref name="time"/> of <paramref name="beats"/>.</summary>
    public Pattern Beat(Arg time, Arg beats) => Patternify(time, beats, (t, n) =>
    {
        Fraction count = ToFraction(n), begin = ToFraction(t).Mod(count);
        return WithValue(v => CreatePure(v).CompressTo(begin / count, (begin + 1) / count)).InnerJoin();
    });

    /// <summary>Cuts each cycle into as many equal parts as <paramref name="rhythm"/> has events, and plays them at the times of those events.</summary>
    public Pattern Isobite(Arg rhythm)
    {
        var cycle = rhythm.Pattern.WithQueryArc(arc => arc.Begin.WholeCycle());
        List<Hap> Onsets(State state) => [.. cycle._query(state).Where(h => IsTruthy(h.Value)).OrderBy(h => h.WholeOrPart.Begin)];
        var count = new Pattern(state => [new(state.Arc.Begin.WholeCycle(), state.Arc, (double)Onsets(state).Count)]).SplitQueries();
        var order = new Pattern(state => [.. Onsets(state).Select((hap, i) => (hap, i)).SelectMany(x =>
            state.Arc.Intersection(x.hap.Part) is { } part ? (Hap[])[x.hap with { Part = part, Value = (double)x.i }] : [])]).SplitQueries();
        return Fast(count).Bite(count, order);
    }

    /// <summary>Repeats every event, giving the function the original and the number of the repeat (from 1) each time.</summary>
    public Pattern PlyForEach(Arg factor, Func<Pattern, int, Pattern> f) => Patternify(factor, n =>
        WithValue(v => Strudel.Cat([CreatePure(v), .. Count(ToInt(n) - 1).Select(i => (Arg)f(CreatePure(v), i + 1))]).FastBy(ToFraction(n)))
            .SqueezeJoin().WithStepCount(StepCount * ToFraction(n)));

    /// <summary>
    /// A euclidean rhythm that can be made more even: with <paramref name="evenness"/> 0 it is that of <see cref="Euclid"/>, with 1 all
    /// pulses have the same distance.
    /// </summary>
    public Pattern Euclidish(Arg pulses, Arg steps, Arg evenness) => Patternify(pulses, steps, evenness, (p, s, e) =>
        Struct(Strudel.Morph(
            [.. Euclidean.Rhythm(ToInt(p), ToInt(s)).Select(x => (object?)x)],
            [.. Count(Math.Abs(ToInt(p))).Select(_ => (object?)true)],
            ToFraction(e))).WithStepCount(ToFraction(s)));

    /// <summary>A euclidean rhythm from one value: "3:8" or "3:8:2".</summary>
    public Pattern Bjork(Arg rhythm) => Patternify(rhythm, x =>
    {
        int[] numbers = Array.ConvertAll(ToList(x), ToInt);
        return EuclidBy(numbers[0], numbers.Length > 1 ? numbers[1] : numbers[0], numbers.Length > 2 ? numbers[2] : 0);
    });

    /// <summary>
    /// Starts the pattern from its beginning whenever the number of the timeline changes. Timeline 0 is the normal time. A player remembers
    /// when each timeline started, so it goes on when the pattern is replaced; the negative number starts it again.
    /// </summary>
    public Pattern Timeline(Arg number) => new(state =>
    {
        var haps = new List<Hap>();
        foreach (var hap in number.Pattern._query(state))
        {
            double id = ToNumber(hap.Value);
            var arc = hap.WholeOrPart;
            if (id == 0 || state.Timelines?.TryGetValue(id, out var offset) != true)
                // first heard in its second half, it waits for the next one
                offset = id == 0 ? 0 : state.Timelines is null || state.Arc.Begin < (arc.Begin + arc.End) / 2 ? arc.Begin : arc.End;
            if (state.Timelines is { } timelines && id != 0)
            {
                timelines[id] = offset;
                timelines.Remove(-id);
            }
            foreach (var inner in LateBy(offset)._query(state.WithArc(hap.Part)))
                haps.Add(inner with { Context = HapContext.Combine(inner.Context, hap.Context) });
        }
        return haps;
    }, StepCount);

    /// <summary>Moves smoothly from each value to the next. Sample it with <see cref="Segment"/> or use it for a control.</summary>
    public Pattern Smooth() => new(state =>
    {
        var haps = DiscreteOnly()._query(state);
        if (haps.Count == 0) return haps;
        var last = haps.Max(h => h.Whole!.Value.End);
        List<Hap> following = [.. haps, .. DiscreteOnly()._query(state.WithArc(new(last, last)))];
        return haps.ConvertAll(hap =>
        {
            var whole = hap.Whole!.Value;
            double from, to;
            var context = hap.Context;
            if (hap.Value is object?[] { Length: > 1 } ramp) (from, to) = (ToNumber(ramp[0]), ToNumber(ramp[1]));
            else
            {
                from = to = ToNumber(hap.Value);
                if (following.FindLast(h => h.Whole!.Value.Begin == whole.End) is { } next)
                {
                    to = ToNumber(ToList(next.Value)[0]);
                    context = HapContext.Combine(context, next.Context);
                }
            }
            double progress = Math.Max(0, ((state.Arc.Begin - whole.Begin) / whole.Duration).ToDouble());
            return new Hap(whole, hap.Part, from + (to - from) * progress, context);
        });
    });

    // ---- events ----

    /// <summary>Gathers events with the same times into one whose value is a list of them.</summary>
    public Pattern Collect() => WithHaps((haps, _) =>
    {
        var groups = new List<List<Hap>>();
        foreach (var hap in haps)
        {
            if (groups.Find(g => g[0].Whole == hap.Whole && g[0].Part == hap.Part) is { } group) group.Add(hap);
            else groups.Add([hap]);
        }
        return groups.ConvertAll(g => new Hap(g[0].Whole, g[0].Part, g.ToArray<object?>()));
    });

    /// <summary>Chooses notes of each chord with a function that gets its events and returns a pattern of them.</summary>
    public Pattern ArpWith(Func<IReadOnlyList<Hap>, Pattern> f) =>
        Collect().WithValue(haps => f([.. ((object?[])haps!).Cast<Hap>()])).InnerJoin().WithHap(h =>
            h.Value is Hap note ? h with { Value = note.Value, Context = HapContext.Combine(h.Context, note.Context) } : h);

    /// <summary>Keeps the events that pass the test.</summary>
    public Pattern Filter(Func<Hap, bool> test) => FilterHaps(test).WithStepCount(StepCount);
    /// <summary>Keeps the events whose start, in cycles, passes the test.</summary>
    public Pattern FilterWhen(Func<Fraction, bool> test) => Filter(h => test(h.WholeOrPart.Begin));
    /// <summary>Adds a word to the events that <see cref="HapContext.Tags"/> then contains.</summary>
    public Pattern Tag(string tag) => WithContext(c => c with { Tags = [.. c.Tags, tag] });

    /// <summary>The events of the first cycle.</summary>
    public List<Hap> FirstCycle() => QueryArc(0, 1);
    /// <summary>Sorts the events of each query by time.</summary>
    public Pattern SortHapsByPart() => WithHaps((haps, _) =>
        [.. haps.OrderBy(h => h.Part.Begin).ThenBy(h => h.Part.End).ThenBy(h => h.WholeOrPart.Begin).ThenBy(h => h.WholeOrPart.End)]);

    /// <summary>Puts events back together that were cut into parts.</summary>
    public Pattern DefragmentHaps() => DiscreteOnly().WithHaps((haps, _) =>
    {
        var result = new List<Hap>();
        while (haps.Count > 0)
        {
            var hap = haps[0];
            haps = haps[1..];
            while (haps.FindIndex(h => h.Whole == hap.Whole && (h.Part.End == hap.Part.Begin || h.Part.Begin == hap.Part.End) && AreEqual(h.Value, hap.Value))
                is >= 0 and var i)
            {
                var part = haps[i].Part;
                hap = hap with { Part = new(Fraction.Min(hap.Part.Begin, part.Begin), Fraction.Max(hap.Part.End, part.End)) };
                haps.RemoveAt(i);
            }
            result.Add(hap);
        }
        return result;
    });

    public Pattern PolyBind(Func<object?, Pattern> f) => WithValue(f).PolyJoin();
    public Pattern StepBind(Func<object?, Pattern> f) => WithValue(f).StepJoin();

    // ---- functions from a list ----

    /// <summary>Applies one of the functions, picked by the values of <paramref name="indices"/>.</summary>
    public Pattern PickF(Arg indices, Func<Pattern, Pattern>[] functions, bool wrap = false) =>
        indices.Pattern.Pick(functions.Select(f => (Arg)f(this)).ToArray(), wrap);
    /// <summary>Applies one of the functions, picked by name.</summary>
    public Pattern PickF(Arg names, Dictionary<string, Func<Pattern, Pattern>> functions)
    {
        var lookup = new Lookup();
        foreach (var (name, f) in functions) lookup[name] = f(this);
        return names.Pattern.Pick(lookup);
    }

    /// <summary>Applies the function to every event, for trying out the others such as <see cref="Sometimes"/>.</summary>
    public Pattern Always(Func<Pattern, Pattern> f) => f(this);
    /// <summary>Does not apply the function.</summary>
    public Pattern Never(Func<Pattern, Pattern> f) => this;

    // ---- stepwise ----

    /// <summary>The patterns that <see cref="Shrink"/> plays one after another.</summary>
    public List<Pattern> Shrinklist(Fraction amount, int? times = null) => Shrinking(amount, times);
    /// <summary>The patterns of <see cref="Shrinklist"/> in reverse order.</summary>
    public List<Pattern> Growlist(Fraction amount, int? times = null) => [.. Enumerable.Reverse(Shrinking(amount, times))];

    // ---- sound ----

    /// <summary>Like <see cref="JuxBy"/>, but the sides change places every cycle.</summary>
    public Pattern JuxFlipBy(Arg width, Func<Pattern, Pattern> f) => Patternify(width, w => JuxBy(Strudel.Slowcat(ToNumber(w), -ToNumber(w)), f));
    /// <inheritdoc cref="JuxFlipBy"/>
    public Pattern JuxFlip(Func<Pattern, Pattern> f) => JuxFlipBy(1, f);

    /// <summary>Like <see cref="LoopAt"/> for a given tempo.</summary>
    public Pattern LoopAtCps(Arg cycles, Arg cps) => Patternify(cycles, cps, (c, tempo) =>
        Speed(1 / ToNumber(c) * ToNumber(tempo)).Unit("c").SlowBy(ToFraction(c)));

    /// <summary>Like <see cref="Echo"/> with another order of arguments.</summary>
    public Pattern Stut(Arg times, Arg feedback, Arg time) => Patternify(times, feedback, time, (n, fb, t) =>
        Echo(Arg.Literal(n), Arg.Literal(t), Arg.Literal(fb)));

    private Pattern DistortBy(string type, Arg amount) =>
        Distort(amount.Pattern.WithValue(v => v is object?[] list ? [.. list, type] : (object?[])[v, 1.0, type]));

    /// <summary>Distorts with one kind of curve. The value is the amount, or "amount:volume".</summary>
    public Pattern Soft(Arg amount) => DistortBy("soft", amount);
    /// <inheritdoc cref="Soft"/>
    public Pattern Hard(Arg amount) => DistortBy("hard", amount);
    /// <inheritdoc cref="Soft"/>
    public Pattern Cubic(Arg amount) => DistortBy("cubic", amount);
    /// <inheritdoc cref="Soft"/>
    public Pattern Diode(Arg amount) => DistortBy("diode", amount);
    /// <inheritdoc cref="Soft"/>
    public Pattern Asym(Arg amount) => DistortBy("asym", amount);
    /// <inheritdoc cref="Soft"/>
    public Pattern Fold(Arg amount) => DistortBy("fold", amount);
    /// <inheritdoc cref="Soft"/>
    public Pattern Sinefold(Arg amount) => DistortBy("sinefold", amount);
    /// <inheritdoc cref="Soft"/>
    public Pattern Chebyshev(Arg amount) => DistortBy("chebyshev", amount);

    /// <summary>Sets the control <c>color</c> from hue, saturation and lightness, each from 0 to 1.</summary>
    public Pattern Hsl(Arg hue, Arg saturation, Arg lightness) => Patternify(hue, saturation, lightness, (h, s, l) =>
        Color(Arg.Literal($"hsl({Format(h)}turn,{Percent(s)},{Percent(l)})")));
    /// <summary>Like <see cref="Hsl"/> with an opacity from 0 to 1.</summary>
    public Pattern Hsla(Arg hue, Arg saturation, Arg lightness, Arg alpha) => Patternify(hue, saturation, lightness, (h, s, l) => Patternify(alpha, a =>
        Color(Arg.Literal($"hsla({Format(h)}turn,{Percent(s)},{Percent(l)},{Format(a)})"))));
    private static string Percent(object? value) => Format(ToNumber(value) * 100) + "%";

    /// <summary>Keeps all events, but jumps to the start of the cycle at each event of the other pattern.</summary>
    public Pattern ResetAll(Arg other) => Keep(other, Align.Reset);
    /// <summary>Keeps all events, but jumps to the start of the first cycle at each event of the other pattern.</summary>
    public Pattern RestartAll(Arg other) => Keep(other, Align.Restart);

    // ---- other names from Strudel ----

    /// <inheritdoc cref="Slow"/>
    public Pattern Sparsity(Arg factor) => Slow(factor);
    /// <inheritdoc cref="Segment"/>
    public Pattern Seg(Arg rate) => Segment(rate);
    /// <inheritdoc cref="Invert"/>
    public Pattern Inv() => Invert();
    /// <inheritdoc cref="Ribbon"/>
    public Pattern Rib(Arg offset, Arg cycles) => Ribbon(offset, cycles);
    /// <summary>Silences the pattern.</summary>
    public Pattern Hush() => Strudel.Silence;
    /// <inheritdoc cref="Chunk"/>
    public Pattern SlowChunk(Arg n, Func<Pattern, Pattern> f) => Chunk(n, f);
    /// <inheritdoc cref="EchoWith"/>
    public Pattern StutWith(Arg times, Arg time, Func<Pattern, int, Pattern> f) => EchoWith(times, time, f);
    /// <inheritdoc cref="Isobite"/>
    public Pattern Cyclestruct(Arg rhythm) => Isobite(rhythm);
    /// <inheritdoc cref="Euclidish"/>
    public Pattern Eish(Arg pulses, Arg steps, Arg evenness) => Euclidish(pulses, steps, evenness);
    /// <inheritdoc cref="Pace"/>
    public Pattern Steps(Arg steps) => Pace(steps);
    /// <inheritdoc cref="JuxFlip"/>
    public Pattern Flux(Func<Pattern, Pattern> f) => JuxFlip(f);
    /// <inheritdoc cref="JuxFlipBy"/>
    public Pattern FluxBy(Arg width, Func<Pattern, Pattern> f) => JuxFlipBy(width, f);
    /// <inheritdoc cref="Transpose"/>
    public Pattern Trans(Arg amount) => Transpose(amount);
    /// <inheritdoc cref="ScaleTranspose"/>
    public Pattern ScaleTrans(Arg steps) => ScaleTranspose(steps);
    /// <inheritdoc cref="ScaleTranspose"/>
    public Pattern Strans(Arg steps) => ScaleTranspose(steps);
    /// <inheritdoc cref="Inhabit"/>
    public Pattern PickSqueeze(Lookup lookup, bool wrap = false) => Inhabit(lookup, wrap);
    public Pattern ZoomArc(TimeArc arc) => ZoomTo(arc.Begin, arc.End);
    public Pattern CompressSpan(TimeArc arc) => CompressTo(arc.Begin, arc.End);
    public Pattern FocusSpan(TimeArc arc) => FocusArc(arc);
}
