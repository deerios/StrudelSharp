using StrudelSharp.Tonal;
using Xunit;
using static StrudelSharp.Strudel;

namespace StrudelSharp.Tests;

/// <summary>What the comparison with Strudel does not cover, mostly because the port differs on purpose.</summary>
public class PatternTests
{
    private static string Values(Pattern pattern, int cycles = 1) => string.Join(' ', pattern.QueryArc(0, cycles).Select(h => StrudelSharp.Values.Format(h.Value)));

    [Fact]
    public void Modulators_can_be_added_with_Set()
    {
        // Strudel adds one more modulator in each cycle here
        var pattern = S("a").Set(Lfo(new() { ["c"] = "lpf", ["r"] = 2 }));
        Assert.Equal("""{"s":"a","lfo":{"0":{"control":"cutoff","rate":2}}}""", Values(pattern.Late(3)));
        Assert.Equal(Values(pattern), Values(pattern));
    }

    [Fact]
    public void Unknown_settings_of_modulators_are_refused() =>
        Assert.Contains("no setting \"speed\"", Assert.Throws<ArgumentException>(() => S("a").Lfo(new() { ["speed"] = 2 })).Message);

    [Fact]
    public void Colors_from_numbers()
    {
        // these throw an error in Strudel
        Assert.Equal("""{"s":"a","color":"hsl(0.25turn,50%,75%)"}""", Values(S("a").Hsl(.25, .5, .75)));
        Assert.Equal("""{"s":"a","color":"hsla(0.25turn,50%,75%,1)"}""", Values(S("a").Hsla(.25, .5, .75, "<1 0>")));
    }

    [Fact]
    public void Cpm_does_not_depend_on_the_tempo_of_the_player()
    {
        var haps = S("a").Cpm(120).Query(new(new(0, 1)) { Cps = 0.5 });
        Assert.Equal(4, haps.Count); // two per second, and the cycle lasts two seconds
    }

    [Fact]
    public void Ref_follows_changes()
    {
        double value = 1;
        var pattern = Ref(() => value);
        Assert.Equal("1", Values(pattern));
        value = 2;
        Assert.Equal("2", Values(pattern));
    }

    [Fact]
    public void Edo_scales_also_go_down() => Assert.Equal(
        [220, 440 * Math.Pow(2, 11 / 12.0) / 4, 110], N("0 -1 -7").EdoScale("A3:LLsLLLs:2:1").QueryArc(0, 1).Select(h => (double)((ControlMap)h.Value!)["freq"]!),
        (a, b) => Math.Abs(a - b) < 0.001);

    [Fact]
    public void Own_voicings_stay_in_their_range()
    {
        Voicings.Register("test", new() { ["x"] = ["1P 5P", "5P 8P"] });
        Voicings.SetRange("test", "C5", "C6");
        Assert.Equal("\"C5\" \"G5\" \"D5\" \"A5\"", Values(M("Cx Dx").Voicings("test")));
        Assert.Throws<FormatException>(() => M("Cy").Voicings("test").QueryArc(0, 1));
    }

    [Fact]
    public void Shrinklist_returns_each_part() =>
        Assert.Equal(["\"a\" \"b\" \"c\"", "\"b\" \"c\"", "\"c\""], M("a b c").Shrinklist(1, 3).Select(p => Values(p)));
}
