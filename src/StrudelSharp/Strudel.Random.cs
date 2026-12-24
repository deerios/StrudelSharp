using static StrudelSharp.Values;

namespace StrudelSharp;

/// <summary>Strudel's random numbers. They depend only on the time, so a pattern sounds the same on every run.</summary>
internal static class RandomSource
{
    private static int Xorwise(int x)
    {
        int a = (x << 13) ^ x, b = (a >> 17) ^ a;
        return (b << 5) ^ b;
    }

    private static int Seed(double t)
    {
        double x = t / 300;
        return Xorwise((int)Math.Truncate((x - Math.Truncate(x)) * 536870912));
    }

    private static double Scale(int seed) => (double)(seed % 536870912) / 536870912;

    public static double At(double t, State state) => state.PreciseRandom ? Precise(t, 0, state.RandomSeed) : Math.Abs(Scale(Seed(t + state.RandomSeed)));

    /// <summary>Several numbers for the same time. As in Strudel, they are from -1 to 1 unless <see cref="State.PreciseRandom"/> is set.</summary>
    public static double[] At(double t, int count, State state)
    {
        var result = new double[count];
        int seed = Seed(t + state.RandomSeed);
        for (int i = 0; i < count; i++, seed = Xorwise(seed)) result[i] = state.PreciseRandom ? Precise(t, i, state.RandomSeed) : Scale(seed);
        return result;
    }

    /// <summary>Hashes the time with MurmurHash's last step.</summary>
    private static double Precise(double t, int index, double seed)
    {
        unchecked
        {
            long time = (long)Math.Floor(t * 536870912);
            uint x = (uint)time ^ ((uint)(time >> 32) ^ 0x85ebca6b) * 0xc2b2ae35;
            x ^= ((uint)index ^ 0x7f4a7c15) * 0x9e3779b9;
            x ^= ((uint)(long)seed ^ 0x165667b1) * 0x27d4eb2d;
            x = (x ^ x >> 16) * 0x85ebca6b;
            x = (x ^ x >> 13) * 0xc2b2ae35;
            return (x ^ x >> 16) / 4294967296.0;
        }
    }
}

public static partial class Strudel
{
    private static Pattern Random(Func<double, State, double> f) =>
        new(state => [new(null, state.Arc, f(state.Arc.Begin.ToDouble(), state))]);

    /// <summary>Continuous random numbers from 0 to 1.</summary>
    public static readonly Pattern Rand = Random(RandomSource.At);
    public static readonly Pattern Rand2 = Rand.ToBipolar();

    /// <summary>Smooth noise from 0 to 1 that changes direction every cycle.</summary>
    public static readonly Pattern Perlin = Random((t, state) =>
    {
        double begin = Math.Floor(t), x = t - begin;
        double a = RandomSource.At(begin, state), b = RandomSource.At(begin + 1, state);
        return a + (6 * Math.Pow(x, 5) - 15 * Math.Pow(x, 4) + 10 * Math.Pow(x, 3)) * (b - a);
    });

    /// <summary>Random ramps that rise during each cycle.</summary>
    public static readonly Pattern Berlin = Random((t, state) =>
    {
        double begin = Math.Floor(t);
        return (RandomSource.At(begin, state) + (t - begin) * RandomSource.At(begin + 1, state)) / 2;
    });

    /// <summary>Continuous random whole numbers from 0 to n - 1.</summary>
    public static Pattern IRand(Arg n) => Pattern.Patternify(n, x => Rand.WithValue(r => Math.Truncate(ToNumber(r) * ToNumber(x))));
    /// <summary>Continuous random true or false, true with the given probability.</summary>
    public static Pattern BRandBy(Arg probability) => Pattern.Patternify(probability, p => Rand.WithValue(r => ToNumber(r) < ToNumber(p)));
    public static readonly Pattern BRand = BRandBy(0.5);

    /// <summary>The numbers 0 to n - 1 in random order, different in each cycle.</summary>
    public static Pattern RandRun(int n) => new Pattern(state =>
    {
        var t = state.Arc.Begin;
        var numbers = RandomSource.At(t.Floor().ToDouble() + 0.5, n, state);
        var order = Enumerable.Range(0, n).OrderBy(i => numbers[i]).ToList();
        return [new(null, state.Arc, (double)order[(int)(t.CyclePos() * n).Floor().ToDouble() % n])];
    }).Segment(n);

    internal static Pattern ChooseFrom(Pattern position, IReadOnlyList<Arg> choices) => choices.Count == 0
        ? Silence
        : position.WithValue(x => choices[(int)Math.Clamp(Math.Floor(ToNumber(x) * choices.Count), 0, choices.Count - 1)].Pattern);

    /// <summary>Continuously picks a random element.</summary>
    public static Pattern Choose(params Arg[] choices) => ChooseFrom(Rand, choices).OuterJoin();
    /// <summary>Plays a randomly picked pattern in each cycle.</summary>
    public static Pattern ChooseCycles(params Arg[] choices) => ChooseFrom(Rand.Segment(1), choices).InnerJoin();
    /// <summary>Continuously picks a random element, taking event times from the picked pattern.</summary>
    public static Pattern ChooseIn(params Arg[] choices) => ChooseFrom(Rand, choices).InnerJoin();
    /// <summary>Continuously picks a random element; higher weights are picked more often.</summary>
    public static Pattern Choose(params (Arg Pattern, Arg Weight)[] choices) => ChooseFrom(Rand, choices).OuterJoin();
    /// <summary>Plays a randomly picked pattern in each cycle; higher weights are picked more often.</summary>
    public static Pattern ChooseCycles(params (Arg Pattern, Arg Weight)[] choices) => ChooseFrom(Rand.Segment(1), choices).InnerJoin();
    /// <inheritdoc cref="ChooseCycles(Arg[])"/>
    public static Pattern Randcat(params Arg[] choices) => ChooseCycles(choices);
    /// <inheritdoc cref="ChooseCycles(ValueTuple{Arg, Arg}[])"/>
    public static Pattern Wrandcat(params (Arg Pattern, Arg Weight)[] choices) => ChooseCycles(choices);

    private static Pattern ChooseFrom(Pattern position, (Arg Pattern, Arg Weight)[] choices)
    {
        var weights = Parray([.. choices.Select(c => c.Weight)]);
        return position.Bind(x => weights.WithValue(list =>
        {
            double[] numbers = Array.ConvertAll((object?[])list!, ToNumber);
            double find = numbers.Sum() * ToNumber(x), sum = 0;
            int index = Array.FindIndex(numbers, weight => (sum += weight) > find);
            return index < 0 ? Silence : choices[index].Pattern.Pattern;
        }));
    }

    /// <summary>Lists of n random numbers from 0 to 1.</summary>
    public static Pattern RandL(Arg n) => new Pattern(state => [new(null, state.Arc, state)])
        .AppLeft(n.Pattern, (state, count) => (State)state! is var s ? Array.ConvertAll(RandomSource.At(s.Arc.Begin.ToDouble(), ToInt(count), s), Math.Abs) : null);
}

public sealed partial class Pattern
{
    /// <summary>Uses this pattern's values (0 to 1) to pick from a list.</summary>
    public Pattern Choose(params Arg[] choices) => Strudel.ChooseFrom(this, choices).OuterJoin();

    /// <summary>Like <see cref="Choose(Arg[])"/> with values from -1 to 1.</summary>
    public Pattern Choose2(params Arg[] choices) => FromBipolar().Choose(choices);
    /// <summary>Like <see cref="Choose(Arg[])"/>, but takes event times from the picked pattern.</summary>
    public Pattern ChooseIn(params Arg[] choices) => Strudel.ChooseFrom(this, choices).InnerJoin();

    /// <summary>Changes the random numbers used inside the pattern.</summary>
    public Pattern Seed(Arg seed) => Patternify(seed, s => WithSeed(_ => ToNumber(s)));
    /// <summary>Changes the random numbers used inside the pattern, starting from the seed set around it (0 when there is none).</summary>
    public Pattern WithSeed(Func<double, double> f) => new(state => _query(state with { RandomSeed = f(state.RandomSeed) }), StepCount);
    /// <summary>
    /// Uses Strudel's newer random numbers inside the pattern, like <c>useRNG('precise')</c>. The default ones repeat after 300 cycles.
    /// </summary>
    public Pattern PreciseRandom(bool on = true) => new(state => _query(state with { PreciseRandom = on }), StepCount);

    internal Pattern DegradeWith(Pattern random, double amount) =>
        AppLeft(random.FilterValues(r => ToNumber(r) > amount), (a, _) => a);

    /// <summary>Keeps the events for which <paramref name="random"/> is greater than the amount.</summary>
    public Pattern DegradeByWith(Arg random, Arg amount) => Patternify(amount, x => DegradeWith(random.Pattern, ToNumber(x))).WithStepCount(null);

    private static readonly Pattern InverseRand = Strudel.Rand.WithValue(r => 1 - ToNumber(r));

    /// <summary>Removes events at random, with the given probability.</summary>
    public Pattern DegradeBy(Arg probability) =>
        Patternify(probability, x => DegradeWith(Strudel.Rand, ToNumber(x))).WithStepCount(StepCount);
    public Pattern Degrade() => DegradeBy(0.5);
    /// <summary>Keeps exactly the events that <see cref="DegradeBy"/> removes with the opposite probability.</summary>
    public Pattern UndegradeBy(Arg probability) =>
        Patternify(probability, x => DegradeWith(InverseRand, ToNumber(x))).WithStepCount(StepCount);
    public Pattern Undegrade() => UndegradeBy(0.5);

    /// <summary>Applies a function to random events.</summary>
    public Pattern SometimesBy(Arg probability, Func<Pattern, Pattern> f) =>
        Patternify(probability, x => Strudel.Stack(DegradeBy(ToNumber(x)), f(UndegradeBy(1 - ToNumber(x))))).WithStepCount(null);
    /// <summary>Applies a function in random cycles.</summary>
    public Pattern SomeCyclesBy(Arg probability, Func<Pattern, Pattern> f) => Patternify(probability, x => Strudel.Stack(
        DegradeWith(Strudel.Rand.Segment(1), ToNumber(x)),
        f(DegradeWith(InverseRand.Segment(1), 1 - ToNumber(x))))).WithStepCount(null);
    public Pattern SomeCycles(Func<Pattern, Pattern> f) => SomeCyclesBy(0.5, f);
    public Pattern Sometimes(Func<Pattern, Pattern> f) => SometimesBy(0.5, f);
    public Pattern Often(Func<Pattern, Pattern> f) => SometimesBy(0.75, f);
    public Pattern Rarely(Func<Pattern, Pattern> f) => SometimesBy(0.25, f);
    public Pattern AlmostAlways(Func<Pattern, Pattern> f) => SometimesBy(0.9, f);
    public Pattern AlmostNever(Func<Pattern, Pattern> f) => SometimesBy(0.1, f);

    /// <summary>Cuts each cycle into n parts and plays them in random order, each once.</summary>
    public Pattern Shuffle(Arg n) => Patternify(n, x => Rearrange(ToInt(x), Strudel.RandRun(ToInt(x))));
    /// <summary>Cuts each cycle into n parts and plays random ones.</summary>
    public Pattern Scramble(Arg n) => Patternify(n, x => Rearrange(ToInt(x), Strudel.IRand(ToInt(x)).Segment(ToInt(x))));

    private Pattern Rearrange(int n, Pattern order)
    {
        var parts = Count(n).Select(i => ZoomTo(new(i, n), new(i + 1, n)).RepeatCyclesBy(n).FastBy(n)).ToArray();
        return order.WithValue(i => parts[ToInt(i)]).InnerJoin();
    }
}
