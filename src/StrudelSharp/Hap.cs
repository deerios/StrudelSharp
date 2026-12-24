namespace StrudelSharp;

/// <summary>Position of a mini-notation atom inside the string it was written in.</summary>
public readonly record struct SourceLocation(int Start, int End);

/// <summary>Side information that travels with an event.</summary>
public sealed record HapContext
{
    public static readonly HapContext Empty = new();

    public SourceLocation[] Locations { get; init; } = [];
    public string[] Tags { get; init; } = [];
    /// <summary>The scale last applied by <see cref="Pattern.Scale"/>.</summary>
    public string? Scale { get; init; }

    /// <summary>Merges two contexts; <paramref name="b"/> wins where both have a value.</summary>
    public static HapContext Combine(HapContext a, HapContext b)
    {
        if (ReferenceEquals(b, Empty)) return a;
        if (ReferenceEquals(a, Empty)) return b;
        return new()
        {
            Locations = a.Locations.Length == 0 ? b.Locations : b.Locations.Length == 0 ? a.Locations : [.. a.Locations, .. b.Locations],
            Tags = b.Tags.Length > 0 ? b.Tags : a.Tags,
            Scale = b.Scale ?? a.Scale,
        };
    }
}

/// <summary>
/// An event ("happening"). <paramref name="Whole"/> is the full extent of the event, or null for continuous signals;
/// <paramref name="Part"/> is the portion of it inside the queried time.
/// </summary>
public sealed record Hap(TimeArc? Whole, TimeArc Part, object? Value, HapContext Context)
{
    public Hap(TimeArc? whole, TimeArc part, object? value) : this(whole, part, value, HapContext.Empty) { }

    public TimeArc WholeOrPart => Whole ?? Part;

    /// <summary>True when the queried part contains the start of the event.</summary>
    public bool HasOnset => Whole is { } w && w.Begin == Part.Begin;

    /// <summary>Length in cycles, after applying the <c>duration</c> and <c>clip</c> controls.</summary>
    public Fraction Duration
    {
        get
        {
            var controls = Value as ControlMap;
            var duration = controls?["duration"] is double d ? Fraction.FromDouble(d) : WholeOrPart.Duration;
            return controls?["clip"] is double clip ? duration * Fraction.FromDouble(clip) : duration;
        }
    }

    public Hap WithValue(Func<object?, object?> f) => this with { Value = f(Value) };
    public Hap WithArc(Func<TimeArc, TimeArc> f) => this with { Whole = Whole is { } w ? f(w) : null, Part = f(Part) };

    public override string ToString() => $"[{WholeOrPart} | {Values.Format(Value)}]";
}

/// <summary>What a pattern is asked for: a time span plus settings of the player.</summary>
public sealed record State(TimeArc Arc)
{
    /// <summary>Cycles per second, when the pattern is queried by a player.</summary>
    public double? Cps { get; init; }
    public double RandomSeed { get; init; }

    /// <summary>Uses Strudel's newer random numbers, which do not repeat after 300 cycles. See <see cref="Pattern.PreciseRandom"/>.</summary>
    public bool PreciseRandom { get; init; }

    /// <summary>When each timeline started, in cycles. A player keeps this between queries; see <see cref="Pattern.Timeline"/>.</summary>
    public IDictionary<double, Fraction>? Timelines { get; init; }

    public State WithArc(TimeArc arc) => arc == Arc ? this : this with { Arc = arc };
}
