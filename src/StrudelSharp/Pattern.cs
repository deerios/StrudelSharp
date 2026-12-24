namespace StrudelSharp;

/// <summary>
/// A pattern: a function from a time span to the events in it. Patterns are immutable; every method returns a new one.
/// </summary>
public sealed partial class Pattern
{
    private readonly Func<State, List<Hap>> _query;
    private readonly object? _pure;
    private readonly SourceLocation? _pureLocation;

    public Pattern(Func<State, List<Hap>> query, Fraction? steps = null) : this(query, steps, null, null) { }

    private Pattern(Func<State, List<Hap>> query, Fraction? steps, object? pure, SourceLocation? pureLocation) =>
        (_query, StepCount, _pure, _pureLocation) = (query, steps, pure, pureLocation);

    /// <summary>Number of steps per cycle, used by the stepwise functions. Null when it isn't known.</summary>
    public Fraction? StepCount { get; }

    internal bool IsPure => _pure is not null;

    /// <summary>A constant that repeats every cycle.</summary>
    internal static Pattern CreatePure(object? value)
    {
        value = Values.Normalize(value);
        return new(state =>
        {
            var haps = new List<Hap>();
            foreach (var arc in state.Arc.Cycles()) haps.Add(new(arc.Begin.WholeCycle(), arc, value));
            return haps;
        }, 1, value, null);
    }

    // ---- querying ----

    public List<Hap> Query(State state) => _query(state);

    /// <summary>The events between two times, given in cycles.</summary>
    public List<Hap> QueryArc(Fraction begin, Fraction end) => _query(new(new(begin, end)));

    // ---- changing events and queries ----

    /// <summary>A copy with another step count.</summary>
    public Pattern WithStepCount(Fraction? steps) => steps == StepCount ? this : new(_query, steps, _pure, _pureLocation);

    /// <summary>Applies a function to every value.</summary>
    public Pattern WithValue(Func<object?, object?> f) => WithHap(hap => hap with { Value = Values.Normalize(f(hap.Value)) });

    public Pattern WithHap(Func<Hap, Hap> f) => new(state => _query(state).ConvertAll(h => f(h)), StepCount);
    public Pattern WithHaps(Func<List<Hap>, State, List<Hap>> f) => new(state => f(_query(state), state), StepCount);

    public Pattern WithContext(Func<HapContext, HapContext> f) =>
        new(state => _query(state).ConvertAll(h => h with { Context = f(h.Context) }), StepCount, _pure, _pureLocation);

    internal Pattern WithLocation(int start, int end)
    {
        SourceLocation location = new(start, end);
        var result = WithContext(c => c with { Locations = [.. c.Locations, location] });
        return new(result._query, StepCount, _pure, location);
    }

    public Pattern WithQueryArc(Func<TimeArc, TimeArc> f) => new(state => _query(state.WithArc(f(state.Arc))));
    public Pattern WithQueryTime(Func<Fraction, Fraction> f) => WithQueryArc(arc => arc.WithTime(f));
    public Pattern WithHapArc(Func<TimeArc, TimeArc> f) => new(state => _query(state).ConvertAll(h => h.WithArc(f)));
    public Pattern WithHapTime(Func<Fraction, Fraction> f) => WithHapArc(arc => arc.WithTime(f));

    public Pattern FilterHaps(Func<Hap, bool> test) => new(state => _query(state).FindAll(h => test(h)));
    public Pattern FilterValues(Func<object?, bool> test) => FilterHaps(h => test(h.Value)).WithStepCount(StepCount);
    public Pattern OnsetsOnly() => FilterHaps(h => h.HasOnset);
    public Pattern DiscreteOnly() => FilterHaps(h => h.Whole is not null);

    /// <summary>Splits queries at cycle boundaries, so the query function only ever sees one cycle.</summary>
    private Pattern SplitQueries() => new(state =>
    {
        if (state.Arc.End <= state.Arc.Begin.NextSam()) return _query(state);
        var haps = new List<Hap>();
        foreach (var arc in state.Arc.Cycles()) haps.AddRange(_query(state.WithArc(arc)));
        return haps;
    }, StepCount);

    // ---- combining two patterns ----

    /// <summary>Combines values where both patterns have events; event times come from the overlap.</summary>
    public Pattern AppBoth(Pattern other, Func<object?, object?, object?> combine) => new(state =>
    {
        var haps = new List<Hap>();
        var right = other._query(state);
        foreach (var a in _query(state))
            foreach (var b in right)
                if (a.Part.Intersection(b.Part) is { } part)
                    haps.Add(new(Overlap(a.Whole, b.Whole), part, Values.Normalize(combine(a.Value, b.Value)), HapContext.Combine(b.Context, a.Context)));
        return haps;
    }, Fraction.Lcm([other.StepCount, StepCount]));

    /// <summary>Combines values, keeping the event times of this pattern.</summary>
    public Pattern AppLeft(Pattern other, Func<object?, object?, object?> combine) => new(state =>
    {
        var haps = new List<Hap>();
        foreach (var a in _query(state))
            foreach (var b in other._query(state.WithArc(a.WholeOrPart)))
                if (a.Part.Intersection(b.Part) is { } part)
                    haps.Add(new(a.Whole, part, Values.Normalize(combine(a.Value, b.Value)), HapContext.Combine(b.Context, a.Context)));
        return haps;
    }, StepCount);

    /// <summary>Combines values, keeping the event times of the other pattern.</summary>
    public Pattern AppRight(Pattern other, Func<object?, object?, object?> combine) => new(state =>
    {
        var haps = new List<Hap>();
        foreach (var b in other._query(state))
            foreach (var a in _query(state.WithArc(b.WholeOrPart)))
                if (a.Part.Intersection(b.Part) is { } part)
                    haps.Add(new(b.Whole, part, Values.Normalize(combine(a.Value, b.Value)), HapContext.Combine(b.Context, a.Context)));
        return haps;
    }, other.StepCount);

    private static TimeArc? Overlap(TimeArc? a, TimeArc? b) => a is { } x && b is { } y
        ? x.Intersection(y) ?? throw new InvalidOperationException("time spans do not intersect")
        : null;

    // ---- patterns of patterns ----

    private Pattern BindWhole(Func<TimeArc?, TimeArc?, TimeArc?> whole, Func<object?, Pattern> f) => new(state =>
    {
        var haps = new List<Hap>();
        foreach (var outer in _query(state))
            foreach (var inner in f(outer.Value)._query(state.WithArc(outer.Part)))
                haps.Add(new(whole(outer.Whole, inner.Whole), inner.Part, inner.Value, HapContext.Combine(outer.Context, inner.Context)));
        return haps;
    });

    private static Pattern Inner(object? value) =>
        value as Pattern ?? throw new InvalidOperationException($"expected a pattern of patterns, but found {Values.Format(value)}");

    public Pattern Bind(Func<object?, Pattern> f) => BindWhole(Overlap, f);
    public Pattern InnerBind(Func<object?, Pattern> f) => BindWhole((_, b) => b, f);
    public Pattern OuterBind(Func<object?, Pattern> f) => BindWhole((a, _) => a, f).WithStepCount(StepCount);
    public Pattern SqueezeBind(Func<object?, Pattern> f) => WithValue(f).SqueezeJoin();

    public Pattern Join() => Bind(Inner);
    /// <summary>Flattens, taking event times from the inner patterns.</summary>
    public Pattern InnerJoin() => InnerBind(Inner);
    /// <summary>Flattens, taking event times from the outer pattern.</summary>
    public Pattern OuterJoin() => OuterBind(Inner);
    /// <summary>Flattens, restarting the cycle of the inner pattern at each outer event.</summary>
    public Pattern ResetJoin() => ResetJoin(restart: false);
    /// <summary>Flattens, restarting the inner pattern from cycle 0 at each outer event.</summary>
    public Pattern RestartJoin() => ResetJoin(restart: true);

    private Pattern ResetJoin(bool restart) => new(state =>
    {
        var haps = new List<Hap>();
        foreach (var outer in _query(state))
        {
            if (outer.Whole is not { } outerWhole) continue;
            var offset = restart ? outerWhole.Begin : outerWhole.Begin.CyclePos();
            foreach (var inner in Inner(outer.Value).LateBy(offset)._query(state))
                if (inner.Part.Intersection(outer.Part) is { } part)
                    haps.Add(new(inner.Whole?.Intersection(outerWhole), part, inner.Value, HapContext.Combine(outer.Context, inner.Context)));
        }
        return haps;
    });

    /// <summary>Flattens, fitting a cycle of the inner pattern into each outer event.</summary>
    public Pattern SqueezeJoin() => new(state =>
    {
        var haps = new List<Hap>();
        foreach (var outer in _query(state))
        {
            if (outer.Whole is not { } outerWhole) continue;
            foreach (var inner in Inner(outer.Value).FocusArc(outerWhole)._query(state.WithArc(outer.Part)))
            {
                var whole = inner.Whole?.Intersection(outerWhole);
                if (inner.Whole is not null && whole is null) continue;
                if (inner.Part.Intersection(outer.Part) is { } part)
                    haps.Add(new(whole, part, inner.Value, HapContext.Combine(inner.Context, outer.Context)));
            }
        }
        return haps;
    });

    /// <summary>Flattens, matching the steps of the inner patterns to those of this one.</summary>
    public Pattern PolyJoin() => WithValue(p => Inner(p) is { StepCount: { } inner } pattern && StepCount is { } outer
        ? pattern.ExtendBy(outer / inner)
        : throw new InvalidOperationException("PolyJoin needs patterns with a known step count")).OuterJoin();

    // ---- arguments that are patterns ----

    /// <summary>Calls <paramref name="f"/> with each value of an argument. Constants are passed straight through.</summary>
    internal static Pattern Patternify(Arg a, Func<object?, Pattern> f, Func<Pattern, Pattern>? join = null)
    {
        var p = a.Pattern;
        if (!p.IsPure) return (join ?? (x => x.InnerJoin()))(p.WithValue(f));
        return Locate(f(p._pure), p);
    }

    internal static Pattern Patternify(Arg a, Arg b, Func<object?, object?, Pattern> f)
    {
        Pattern p = a.Pattern, q = b.Pattern;
        if (!p.IsPure || !q.IsPure) return p.AppLeft(q, f).InnerJoin();
        return Locate(f(p._pure, q._pure), p, q);
    }

    internal static Pattern Patternify(Arg a, Arg b, Arg c, Func<object?, object?, object?, Pattern> f)
    {
        Pattern p = a.Pattern, q = b.Pattern, r = c.Pattern;
        if (!p.IsPure || !q.IsPure || !r.IsPure)
            return p.AppLeft(q, (x, y) => (x, y)).AppLeft(r, (xy, z) => { var (x, y) = ((object?, object?))xy!; return f(x, y, z); }).InnerJoin();
        return Locate(f(p._pure, q._pure, r._pure), p, q, r);
    }

    /// <summary>Adds the source positions of constant arguments to the events they affect.</summary>
    private static Pattern Locate(Pattern result, params ReadOnlySpan<Pattern> args)
    {
        var locations = new List<SourceLocation>();
        foreach (var arg in args)
            if (arg._pureLocation is { } location) locations.Add(location);
        if (locations.Count == 0) return result;
        return result.WithContext(c => c with { Locations = [.. c.Locations, .. locations] });
    }
}
