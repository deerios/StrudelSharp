namespace StrudelSharp;

/// <summary>A span of time measured in cycles (Strudel's TimeSpan).</summary>
public readonly record struct TimeArc(Fraction Begin, Fraction End)
{
    public Fraction Duration => End - Begin;

    /// <summary>The arc cut at every cycle boundary.</summary>
    public IEnumerable<TimeArc> Cycles()
    {
        var begin = Begin;
        if (begin == End)
        {
            yield return this;
            yield break;
        }
        while (End > begin)
        {
            var next = Fraction.Min(begin.NextSam(), End);
            yield return new(begin, next);
            begin = next;
        }
    }

    public TimeArc WithTime(Func<Fraction, Fraction> f) => new(f(Begin), f(End));

    /// <summary>Applies <paramref name="f"/> to both times relative to the cycle the arc begins in.</summary>
    public TimeArc WithCycle(Func<Fraction, Fraction> f)
    {
        var sam = Begin.Sam();
        return new(sam + f(Begin - sam), sam + f(End - sam));
    }

    /// <summary>The overlap of two arcs, or null. A zero-width overlap at the end of a non-empty arc doesn't count.</summary>
    public TimeArc? Intersection(TimeArc other)
    {
        var begin = Fraction.Max(Begin, other.Begin);
        var end = Fraction.Min(End, other.End);
        if (begin > end) return null;
        if (begin == end && (begin == End && Begin < End || begin == other.End && other.Begin < other.End)) return null;
        return new(begin, end);
    }

    public override string ToString() => $"{Begin} → {End}";
}
