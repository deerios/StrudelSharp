using static StrudelSharp.Strudel;

namespace StrudelSharp.PlaybackExample;

/// <param name="Name">The name on the command line.</param>
/// <param name="Description">What there is to hear.</param>
/// <param name="Cps">The tempo in cycles per second.</param>
/// <param name="Cycles">How many cycles it takes until the song repeats.</param>
/// <param name="Pattern">Creates the pattern.</param>
internal sealed record Song(string Name, string Description, double Cps, double Cycles, Func<Pattern> Pattern)
{
    public double Seconds => Cycles / Cps;
}

internal static class Songs
{
    public static readonly Song[] All =
    [
        new("demo", "drums, bass and chords, all from built-in synthesizers", 0.5, 16, Demo),
        new("acid", "a bass line with a filter that opens and closes", 130 / 60.0 / 4, 8, Acid),
        new("piano", "chord symbols played on a piano", 0.4, 8, Piano),
    ];

    private static Pattern Demo() => Stack(
        S("~ white ~ white").Decay(.12).Sustain(0).Hpf(1500).Gain(.5).Room(.2),
        S("white*8").Decay(.03).Sustain(0).Hpf(7000).Gain("[.2 .4]*4").Pan(Sine.Slow(3).Range(.3, .7)),
        Note("<[c2 c3]*4 [ab1 ab2]*4 [bb1 bb2]*4 [g1 g2]*4>").S("sawtooth").Lpf(Sine.Range(300, 1500).Slow(4)).Lpq(6).Gain(.55).Orbit(2),
        S("sbd*4").Gain(.55).Duck(2).Duckattack(.18).Duckdepth(.6),
        Chord("<Cm7 Ab^7 Bb7 Gm7>").Voicing().S("supersaw").Attack(.2).Release(.4).Lpf(1800).Gain(.35).Room(.5).Orbit(2),
        N("0 [2 4] <3 5> [~ <4 1>]").Scale("C5:minor").S("triangle").Decay(.2).Sustain(.1).Delay(".5:.1875:.5").Gain(.5).Orbit(3)
            .SometimesBy(.3, x => x.Add(Note(12))));

    private static Pattern Acid() => Stack(
        N("0 0 [7 ~ 0] <3 5>, <0 ~> ~ 12? ~").Fast(2).Scale("A1:minor").S("sawtooth")
            .Lpf(300).Lpenv(Sine.Range(1, 5).Slow(8)).Lpd(.15).Lps(.1).Lpq(14).Ftype("ladder").Distort(".8:.4").Gain(.8),
        S("sbd*4").Gain(.6),
        S("[~ white]*4").Decay(.04).Sustain(0).Hpf(6000).Gain(.3));

    private static Pattern Piano() => Stack(
        Chord("<C^7 Am7 Dm9 G7>").Voicing().Struct("1 [~ 1] ~ 1").Velocity(Rand.Range(.6, .9)),
        M("<C^7 Am7 Dm9 G7>").RootNotes(2).Note().Struct("1 ~ [~ 1] ~")).S("piano").Release(.3).Room(.3);
}
