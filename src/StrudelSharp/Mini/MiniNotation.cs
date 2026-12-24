using static StrudelSharp.Values;

namespace StrudelSharp.Mini;

/// <summary>Turns mini-notation such as <c>"bd [hh hh]*2 &lt;sd cp&gt;"</c> into patterns.</summary>
public static class MiniNotation
{
    private const double SeedOffset = 0.0003;

    /// <exception cref="MiniNotationException">The text isn't valid mini-notation.</exception>
    public static Pattern Parse(string text) => Build(new MiniParser(text).Parse()).Pattern;

    /// <summary>A pattern under construction. <paramref name="CountsSteps"/> tells whether ^ was used inside.</summary>
    private readonly record struct Part(Pattern Pattern, Fraction Weight, bool CountsSteps);

    private static Part Build(Node node) => node switch
    {
        Atom atom => new(BuildAtom(atom), 1, false),
        Element element => BuildElement(element),
        Group group => BuildGroup(group),
        _ => throw new InvalidOperationException(),
    };

    private static Pattern BuildAtom(Atom atom) => atom.Text is "~" or "-"
        ? Strudel.Silence
        : Strudel.Pure(TryParseNumber(atom.Text, out double number) ? number : atom.Text).WithLocation(atom.Start, atom.End);

    private static Pattern PatternOf(Node node) => Build(node).Pattern;

    private static Part BuildElement(Element element)
    {
        var part = Build(element.Source);
        var pattern = part.Pattern;
        foreach (var modifier in element.Modifiers)
        {
            pattern = modifier switch
            {
                FastModifier m => pattern.Fast(PatternOf(m.Amount)),
                SlowModifier m => pattern.Slow(PatternOf(m.Amount)),
                ReplicateModifier m => pattern.RepeatCyclesBy(m.Amount).FastBy(m.Amount),
                EuclidModifier { Rotation: { } rotation } m => pattern.EuclidRot(PatternOf(m.Pulses), PatternOf(m.Steps), PatternOf(rotation)),
                EuclidModifier m => pattern.Euclid(PatternOf(m.Pulses), PatternOf(m.Steps)),
                DegradeModifier m => pattern.DegradeWith(Strudel.Rand.EarlyBy(SeedOffset * m.Seed), m.Amount),
                TailModifier m => pattern.AppLeft(PatternOf(m.Item), (a, b) => (object?[])[.. ToList(a), b]),
                RangeModifier m => pattern.SqueezeBind(a => PatternOf(m.End).Bind(b => Range(ToNumber(a), ToNumber(b)))),
                _ => throw new InvalidOperationException(),
            };
        }
        return part with { Pattern = pattern };
    }

    private static Pattern Range(double from, double to)
    {
        int count = (int)Math.Abs(to - from) + 1;
        return Strudel.Fastcat([.. Enumerable.Range(0, count).Select(i => (Arg)(from < to ? from + i : from - i))]);
    }

    private static Part BuildGroup(Group group)
    {
        var parts = group.Children.ConvertAll(Build);
        Arg[] patterns = [.. parts.Select(p => p.Pattern)];
        // when any part is marked with ^, only the marked parts decide the step count
        var marked = parts.Where(p => p.CountsSteps).ToList();
        var markedSteps = Fraction.Lcm(marked.Select(p => p.Pattern.StepCount));
        Part Finish(Pattern pattern) => new(marked.Count > 0 ? pattern.WithStepCount(markedSteps) : pattern, 1, marked.Count > 0);

        switch (group.Layout)
        {
            case Layout.Stack:
                return Finish(Strudel.Stack(patterns));
            case Layout.SlowSequence:
                return Finish(Strudel.Stack([.. parts.Select(p => (Arg)p.Pattern.SlowBy(p.Weight))]));
            case Layout.RandomChoice:
                return Finish(Strudel.ChooseFrom(Strudel.Rand.EarlyBy(SeedOffset * group.Seed).Segment(1), patterns).InnerJoin());
            case Layout.Polymeter:
                var speed = group.StepsPerCycle is { } steps ? PatternOf(steps) : Strudel.Pure(parts[0].Weight);
                return new(Strudel.Stack([.. parts.Select(p =>
                    (Arg)p.Pattern.Fast(speed.WithValue(x => ToFraction(x) / p.Weight)))]), 1, marked.Count > 0);
            case Layout.Feet:
                return new(Strudel.Fastcat(patterns), 1, marked.Count > 0);
            default:
                var weights = group.Children.ConvertAll(child => ((Element)child).Weight is not 0 and var w ? w : Fraction.One);
                var total = weights.Aggregate((a, b) => a + b);
                var sequence = Strudel.Timecat([.. weights.Zip(patterns)]);
                if (marked.Count > 0) sequence = sequence.WithStepCount(total * markedSteps);
                return new(sequence, total, marked.Count > 0 || group.CountsSteps);
        }
    }
}
