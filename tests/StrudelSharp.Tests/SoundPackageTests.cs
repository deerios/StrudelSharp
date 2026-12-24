using StrudelSharp.Audio;
using Xunit;
using static StrudelSharp.Strudel;

namespace StrudelSharp.Tests;

public class SoundPackageTests
{
    private static readonly SoundBank All = new SoundBank().AddDrumKit().AddPiano().AddMridangam().AddGeneralMidi();

    [Theory]
    [InlineData(typeof(DrumKitSounds))]
    [InlineData(typeof(PianoSounds))]
    [InlineData(typeof(MridangamSounds))]
    [InlineData(typeof(GeneralMidiSounds))]
    public async Task Every_recording_can_be_decoded(Type package)
    {
        string[] names = [.. package.Assembly.GetManifestResourceNames().Where(name => name != "strudel.json")];
        Assert.NotEmpty(names);
        await Parallel.ForEachAsync(names, async (name, _) =>
        {
            var sound = AudioBuffer.Decode(await new SoundFile(name, package.Assembly).ReadAsync());
            Assert.True(sound.Channels[0].Any(x => Math.Abs(x) > 0.001), name);
        });
    }

    [Theory]
    [InlineData(typeof(DrumKitSounds))]
    [InlineData(typeof(PianoSounds))]
    [InlineData(typeof(MridangamSounds))]
    [InlineData(typeof(GeneralMidiSounds))]
    public async Task The_map_lists_exactly_the_recordings(Type package)
    {
        var map = System.Text.Json.JsonDocument.Parse(await new SoundFile("strudel.json", package.Assembly).ReadAsync()).RootElement;
        var used = new HashSet<string>();
        foreach (var name in map.EnumerateObject().Select(p => p.Name))
        {
            var found = await All.FindAsync(name);
            used.UnionWith(found switch
            {
                SoundBank.InstrumentSound instrument => instrument.Zones.Select(zone => zone.File.Path),
                SoundBank.SampleSound sample => sample.Notes.SelectMany(note => note.Files).Select(file => file.Path),
                _ => throw new InvalidOperationException($"{name} is {found}"),
            });
        }
        Assert.Equal(package.Assembly.GetManifestResourceNames().Where(name => name != "strudel.json").Order(), used.Order());
    }

    [Theory]
    [InlineData("bd")]
    [InlineData("piano")]
    [InlineData("mridangam_ta")]
    [InlineData("gm_epiano1")]
    public void The_sounds_play(string name) =>
        Assert.Contains(StrudelPlayer.Render(Note("c3").S(name), 0.5, 0.3, sounds: All), x => Math.Abs(x) > 0.01);

    [Theory]
    [InlineData("gm_violin", 440)]
    [InlineData("piano", 440)]
    public void Notes_have_the_right_pitch(string name, double frequency)
    {
        // a sound repeats after its period, so it differs least from itself moved by that much
        var samples = StrudelPlayer.Render(Note("a4").S(name), 0.5, 1, sounds: All);
        double Difference(int lag) => Enumerable.Range(22050, 4410).Sum(i => Math.Pow(samples[i * 2] - samples[(i + lag) * 2], 2));
        Assert.Equal(44100 / frequency, Enumerable.Range(60, 80).MinBy(Difference), 2.0);
    }

    [Fact]
    public async Task Web_addresses_are_refused()
    {
        await Assert.ThrowsAsync<NotSupportedException>(async () => await new SoundBank().AddSamples("https://example.com/strudel.json").FindAsync("x"));
        Assert.Throws<NotSupportedException>(() => new SoundBank().AddSamples(new Dictionary<string, string[]> { ["x"] = ["a.wav"] }, "https://example.com/"));
    }

    [Fact]
    public async Task A_map_made_for_the_web_works_with_a_folder()
    {
        string home = Directory.CreateTempSubdirectory("strudelsharp-test").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(home, "files", "a b"));
            WavFile.Write(Path.Combine(home, "files", "a b", "c#.wav"), new float[8820], 44100);
            string map = Path.Combine(home, "map.json");
            File.WriteAllText(map, """{ "_base": "https://example.com/", "x": ["a%20b/c%23.wav"] }""");
            await Assert.ThrowsAsync<NotSupportedException>(() => new SoundBank().AddSamples(map).GetDurationAsync("x"));
            Assert.Equal(0.1, await new SoundBank().AddSamples(map, Path.Combine(home, "files")).GetDurationAsync("x"), 3);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void The_library_cannot_use_the_network() =>
        Assert.DoesNotContain(typeof(SoundBank).Assembly.GetReferencedAssemblies(), a => a.Name!.StartsWith("System.Net"));
}
