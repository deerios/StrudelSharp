using static StrudelSharp.Values;

namespace StrudelSharp;

/// <summary>
/// Entry points for writing patterns. Add <c>using static StrudelSharp.Strudel;</c> and write patterns much like in Strudel:
/// <code>Stack(S("bd*4"), Note("c2 e2").S("sawtooth").Lpf(800))</code>
/// </summary>
public static partial class Strudel
{
    /// <summary>A pattern without events, one step long.</summary>
    public static readonly Pattern Silence = new(_ => [], 1);
    /// <summary>A pattern without events or steps.</summary>
    public static readonly Pattern Nothing = new(_ => [], 0);

    /// <summary>Silence that takes up the given number of steps.</summary>
    public static Pattern Gap(Fraction steps) => new(_ => [], steps);

    /// <summary>A value that repeats every cycle. Strings are not read as mini-notation.</summary>
    public static Pattern Pure(object? value) => Pattern.CreatePure(value);

    /// <summary>Reads mini-notation, for example <c>M("c3 [e3 g3]*2")</c>.</summary>
    public static Pattern M(string mini) => Mini.MiniNotation.Parse(mini);

    /// <summary>A pattern that sets one control by name, for controls without a method of their own.</summary>
    public static Pattern Control(string name, Arg value) => value.Pattern.WithValue(Controls.Setter(name));

    // ---- putting patterns together ----

    /// <summary>Plays patterns at the same time.</summary>
    public static Pattern Stack(params Arg[] patterns)
    {
        var pats = Array.ConvertAll(patterns, p => p.Pattern);
        return new(state =>
        {
            var haps = new List<Hap>();
            foreach (var pat in pats) haps.AddRange(pat.Query(state));
            return haps;
        }, Fraction.Lcm(pats.Select(p => p.StepCount)));
    }

    /// <summary>Plays one pattern per cycle.</summary>
    public static Pattern Slowcat(params Arg[] patterns)
    {
        if (patterns.Length == 0) return Silence;
        if (patterns.Length == 1) return patterns[0].Pattern;
        var pats = Array.ConvertAll(patterns, p => p.Pattern);
        List<Hap> Query(State state)
        {
            var haps = new List<Hap>();
            foreach (var arc in state.Arc.Cycles())
            {
                var cycle = arc.Begin.Sam();
                var pat = pats[(int)cycle.Mod(pats.Length).ToDouble()];
                // each pattern continues where it left off, instead of skipping the cycles the others played
                var offset = cycle - (arc.Begin / pats.Length).Floor();
                foreach (var hap in pat.Query(state.WithArc(arc.WithTime(t => t - offset))))
                    haps.Add(offset.IsZero ? hap : hap.WithArc(a => a.WithTime(t => t + offset)));
            }
            return haps;
        }
        return new(Query, Fraction.Lcm(pats.Select(p => p.StepCount)));
    }

    /// <inheritdoc cref="Slowcat"/>
    public static Pattern Cat(params Arg[] patterns) => Slowcat(patterns);

    /// <summary>Squeezes all patterns into one cycle.</summary>
    public static Pattern Fastcat(params Arg[] patterns) => patterns.Length > 1
        ? Slowcat(patterns).FastBy(patterns.Length).WithStepCount(patterns.Length)
        : Slowcat(patterns);

    /// <inheritdoc cref="Fastcat"/>
    public static Pattern Sequence(params Arg[] patterns) => Fastcat(patterns);

    /// <summary>Squeezes patterns into one cycle, each with its own share of the time.</summary>
    public static Pattern Timecat(params (Fraction Time, Arg Pattern)[] parts) =>
        Stepcat([.. parts.Select(p => ((Fraction?)p.Time, p.Pattern))]);

    /// <summary>Squeezes patterns into one cycle, giving each as much time as it has steps.</summary>
    public static Pattern Stepcat(params Arg[] patterns) => Stepcat([.. patterns.Select(p => (p.Pattern.StepCount ?? 1, p))]);

    internal static Pattern Stepcat(List<(Fraction? Time, Arg Pattern)> parts)
    {
        if (parts.Count == 0) return Nothing;
        var known = parts.Where(p => p.Time is not null).Select(p => p.Time!.Value).ToList();
        if (known.Count == 0) return Fastcat([.. parts.Select(p => p.Pattern)]);
        var sum = known.Aggregate((a, b) => a + b);
        var times = parts.ConvertAll(p => p.Time ?? sum / known.Count);
        if (parts.Count == 1) return parts[0].Pattern.Pattern.WithStepCount(times[0]);

        var total = times.Aggregate((a, b) => a + b);
        var pats = new List<Arg>();
        var begin = Fraction.Zero;
        for (int i = 0; i < parts.Count; i++)
        {
            if (times[i].IsZero) continue;
            var end = begin + times[i];
            pats.Add(parts[i].Pattern.Pattern.CompressTo(begin / total, end / total));
            begin = end;
        }
        return Stack([.. pats]).WithStepCount(total);
    }

    /// <summary>Plays each section for a number of cycles.</summary>
    public static Pattern Arrange(params (int Cycles, Arg Pattern)[] sections) =>
        Timecat([.. sections.Select(s => ((Fraction)s.Cycles, (Arg)s.Pattern.Pattern.FastBy(s.Cycles)))]).SlowBy(sections.Sum(s => s.Cycles));

    /// <summary>Plays patterns at the same time, sped up so that their steps line up.</summary>
    public static Pattern Polymeter(params Arg[] patterns)
    {
        var pats = patterns.Select(p => p.Pattern).Where(p => p.StepCount is not null).ToList();
        if (Fraction.Lcm(pats.Select(p => p.StepCount)) is not { } steps) return Silence;
        return steps.IsZero ? Nothing : Stack([.. pats.Select(p => (Arg)p.PaceTo(steps))]).WithStepCount(steps);
    }

    /// <summary>Plays the steps of all patterns one by one, taking turns.</summary>
    public static Pattern Zip(params Arg[] patterns)
    {
        var pats = patterns.Select(p => p.Pattern).Where(p => p.StepCount is not null).ToList();
        if (Fraction.Lcm(pats.Select(p => p.StepCount)) is not { } steps) return Silence;
        return Slowcat([.. pats.Select(p => (Arg)p.SlowBy(p.StepCount!.Value))]).FastBy(steps).WithStepCount(steps);
    }

    /// <summary>Fades from one pattern to another as <paramref name="position"/> goes from 0 to 1.</summary>
    public static Pattern Xfade(Arg a, Arg position, Arg b)
    {
        static object? Gain(double p) => ControlMap.Of("gain", p < 0.5 ? 1.0 : 1 - (p - 0.5) / 0.5);
        return Stack(
            a.Pattern.Mul(position.Pattern.WithValue(p => Gain(ToNumber(p)))),
            b.Pattern.Mul(position.Pattern.WithValue(p => Gain(1 - ToNumber(p)))));
    }

    // ---- signals ----

    /// <summary>A continuous pattern computed from the time in cycles.</summary>
    public static Pattern Signal(Func<Fraction, object?> f) => new(state => [new(null, state.Arc, Normalize(f(state.Arc.Begin)))]);
    private static Pattern Wave(Func<double, double> f) => Signal(t => f(t.CyclePos().ToDouble()));

    /// <summary>A continuous pattern with one value.</summary>
    public static Pattern Steady(object? value) => Signal(_ => value);

    public static readonly Pattern Saw = Wave(t => t);
    public static readonly Pattern Saw2 = Saw.ToBipolar();
    public static readonly Pattern ISaw = Wave(t => 1 - t);
    public static readonly Pattern ISaw2 = ISaw.ToBipolar();
    public static readonly Pattern Sine2 = Wave(t => Math.Sin(2 * Math.PI * t));
    public static readonly Pattern Sine = Sine2.FromBipolar();
    public static readonly Pattern Cosine2 = Sine2.EarlyBy(new(1, 4));
    public static readonly Pattern Cosine = Sine.EarlyBy(new(1, 4));
    public static readonly Pattern Square = Wave(t => t < 0.5 ? 0 : 1);
    public static readonly Pattern Square2 = Square.ToBipolar();
    public static readonly Pattern Tri = Fastcat(Saw, ISaw);
    public static readonly Pattern Tri2 = Fastcat(Saw2, ISaw2);
    /// <summary>The current time in cycles.</summary>
    public static readonly Pattern Time = Signal(t => t.ToDouble());

    /// <summary>The opposite of <see cref="Square"/>.</summary>
    public static readonly Pattern ISquare = Wave(t => t < 0.5 ? 1 : 0);
    public static readonly Pattern ISquare2 = ISquare.ToBipolar();
    /// <summary>The opposite of <see cref="Tri"/>.</summary>
    public static readonly Pattern ITri = Fastcat(ISaw, Saw);
    public static readonly Pattern ITri2 = Fastcat(ISaw2, Saw2);
    /// <summary>Rises from 0 to 1 in the first cycle and stays there.</summary>
    public static readonly Pattern Open = Signal(t => Math.Min(t.ToDouble(), 1));
    /// <summary>Falls from 1 to 0 in the first cycle and stays there.</summary>
    public static readonly Pattern Close = Signal(t => Math.Max(1 - t.ToDouble(), 0));

    private static Pattern OfLength(Func<double, State, double> f) => new(state => [new(null, state.Arc, f(state.Arc.Duration.ToDouble(), state))]);

    /// <summary>The length in cycles of the events it is used for: <c>S("a [b c]").Room(CyclesPer)</c>.</summary>
    public static readonly Pattern CyclesPer = OfLength((length, _) => length);
    /// <summary>The length in seconds of the events it is used for.</summary>
    public static readonly Pattern SecondsPer = OfLength((length, state) => length / (state.Cps ?? 0.5));
    /// <inheritdoc cref="SecondsPer"/>
    public static readonly Pattern Sper = SecondsPer;
    /// <summary>How many events of that length fit into a cycle.</summary>
    public static readonly Pattern Per = OfLength((length, _) => 1 / length);
    /// <inheritdoc cref="Per"/>
    public static readonly Pattern PerCycle = Per;
    /// <summary>Like <see cref="Per"/>, but 1 more for each halving of the length.</summary>
    public static readonly Pattern Perx = OfLength((length, _) => 1 - Math.Log2(length));

    /// <summary>The whole numbers from 0 to n - 1.</summary>
    public static Pattern Run(Arg n) => Saw.Range(0, n).Round().Segment(n);

    /// <summary>The binary digits of a number, highest first.</summary>
    public static Pattern Binary(Arg n) => BinaryN(n, n.Pattern.Log2().Floor().Add(1));
    /// <summary>The last binary digits of a number, highest first.</summary>
    public static Pattern BinaryN(Arg n, Arg bits)
    {
        var position = Run(bits).Mul(-1).Add(bits.Pattern.Sub(1));
        return n.Pattern.Segment(bits).ShiftRight(position).BitAnd(1);
    }
}

public static partial class Strudel
{
    // ---- starting from a control ----

    /// <summary>Sounds by name; "bd:3" picks sound number 3.</summary>
    public static Pattern S(Arg sound) => Control("s", sound);
    /// <inheritdoc cref="S"/>
    public static Pattern Sound(Arg sound) => S(sound);
    /// <summary>Notes, as names ("eb4") or MIDI numbers.</summary>
    public static Pattern Note(Arg note) => Control("note", note);
    /// <summary>Numbers that pick a sound of a bank, or a step of a scale.</summary>
    public static Pattern N(Arg number) => Control("n", number);
    public static Pattern Freq(Arg hertz) => Control("freq", hertz);
    public static Pattern Chord(Arg symbol) => Control("chord", symbol);
    public static Pattern Gain(Arg gain) => Control("gain", gain);
    /// <summary>The weights of the overtones of a synth sound, as numbers or patterns, or as one pattern of lists.</summary>
    public static Pattern Partials(params Arg[] weights) => Control("partials", ListOf(weights));
    /// <summary>The start phases of the overtones, from 0 to 1.</summary>
    public static Pattern Phases(params Arg[] phases) => Control("phases", ListOf(phases));
}
