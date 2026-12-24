using System.Text.Json;
using StrudelSharp.Audio;
using Xunit;
using static StrudelSharp.Strudel;

namespace StrudelSharp.Tests;

/// <summary>These tests only use built-in synthesizers and files they write themselves.</summary>
public class AudioTests
{
    private const int Rate = 44100;

    private static readonly JsonElement Expected =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "audio-expected.json"))).RootElement;

    /// <summary>The patterns whose loudness in the original Strudel is in audio-expected.json.</summary>
    private static readonly Dictionary<string, Func<Pattern>> Patterns = new()
    {
        ["triangle"] = () => Note("c3 e3 g3 c4"),
        ["square"] = () => Note("c2 e4 g5 c7").S("square"),
        ["sawtooth"] = () => Note("c1 e3 g4 c6").S("sawtooth"),
        ["adsr"] = () => Note("c3 e5").S("sine").Attack(.1).Decay(.2).Sustain(.3).Release(.4),
        ["partials"] = () => Note("c3 e4").S("user").Partials(1, 0, .5, .2).Phases(0, .2, .3, .1),
        ["penv"] = () => Note("c3 e4").S("sawtooth").Penv(12).Pattack(.2).Pdecay(.2).Psustain(.5).Lpf(300),
        ["vibrato"] = () => Note("c4").S("sine").Vib(5).Vibmod(2).Lpf(200),
        ["fm"] = () => Note("c3").S("sine").Fm(2).Fmi2(1.5).Fmh2(1.41).Fmwave("triangle").Fmdecay(.3).Fmsustain(.2),
        ["lpf"] = () => Note("c2 e3").S("sawtooth").Lpf(800).Lpq(8),
        ["lpenv"] = () => Note("c2 e3").S("sawtooth").Lpf(300).Lpenv(4).Lpa(.1).Lpd(.2).Lps(.2),
        ["filters24"] = () => Note("c2 e3").S("sawtooth").Lpf(800).Ftype("24db").Hpf(200),
        ["ladder"] = () => Note("c2 e3").S("sawtooth").Lpf(800).Lpq(10).Ftype("ladder"),
        ["lplfo"] = () => Note("c2 e3").S("sawtooth").Lpf(800).Lprate(4).Lpdepth(.8),
        ["bpf"] = () => Note("c2 e3").S("sawtooth").Bpf(1000).Bpq(5),
        ["vowel"] = () => Note("c2").S("sawtooth").Vowel("a").Gain(2),
        ["coarseCrush"] = () => Note("c3 e4").S("sine").Coarse(8).Crush(4),
        ["shape"] = () => Note("c3 e4").S("sine").Shape(.6),
        ["distort"] = () => Note("c3*8").S("sine").Distort("2:.5").Distorttype("0 1 2 3 4 5 6 7"),
        ["tremolo"] = () => Note("c3 e4").S("sine").Tremolo(6).Tremolodepth(.7),
        ["tremoloShape"] = () => Note("c3 e4").S("sine").Tremolosync(8).Tremoloshape("square"),
        ["compressor"] = () => Note("c3").S("sawtooth").Gain(2).Compressor("-20:8:10:.01:.1"),
        ["pan"] = () => Note("c3 e4").S("sine").Pan("0.2 0.9"),
        ["phaser"] = () => Note("c2 e3").S("sawtooth").Phaser(4),
        ["pulse"] = () => Note("c3").S("pulse").Pw(.3),
        ["goabd"] = () => S("goabd*2"),
        ["djf"] = () => Note("c2*4").S("sawtooth").Djf("<.3 .7>*4"),
        ["cps"] = () => Note("c3 e3 g3 c4").Control("cps", "<.5 1>"),
        ["lfoFilter"] = () => Note("~ c2 e3 ~").S("sawtooth").Hpf(800).Lfo(new() { ["rate"] = 6, ["depth"] = .8 }),
        ["lfoGain"] = () => Note("~ c3 e3 g3").S("sine").Gain(.6).Lfo(new() { ["sync"] = 8, ["depth"] = .7, ["shape"] = "<0 1 2 3>*4", ["skew"] = .3 }),
        ["lfoPitch"] = () => Note("~ c4 c4 ~").S("sine").Lpf(300).Lfo(new() { ["c"] = "note", ["r"] = 6, ["da"] = "100 200" }),
        ["lfoLfo"] = () => Note("~ c3").S("sawtooth").Hpf(800).Lfo(new() { ["r"] = 3, ["dep"] = .8, ["rt"] = 1 }).Lfo(new() { ["r"] = 2, ["dep"] = 1 }),
        ["lfoCurve"] = () => Note("~ c3 e3 g3").S("sine").Pan(.5).Lfo(new() { ["r"] = 4, ["dep"] = 1, ["dcoffset"] = 0, ["curve"] = 2, ["rt"] = 1 }),
        ["lfoWaveshape"] = () => Note("~ c3 e3 g3").S("sine").Shape(.4).Lfo(new() { ["r"] = 6, ["da"] = .4 }),
        ["envFilter"] = () => Note("~ c2 e3 ~").S("sawtooth").Hpf(300).Env(new() { ["a"] = .1, ["d"] = .1, ["s"] = .3, ["r"] = .1, ["da"] = 3000 }),
        ["envGain"] = () => Note("~ c3 e3 g3").S("sine").Gain(.2).Env(new() { ["a"] = .1, ["d"] = .1, ["s"] = .5, ["dep"] = 3, ["ac"] = 2, ["dc"] = -2 }),
        ["delay"] = () => Note("c4 ~ e4 ~").S("triangle").Clip(.3).Delay(".5:.1875:.5"),
        ["delayOrbits"] = () => Note("c4 ~ ~ ~").S("sine").Clip(.3).Delay(.6).Delaytime("<.1 .2>").Orbit("<1 2>"),
        ["fxChain"] = () => Note("~ c2 e3 ~").S("sawtooth").Lpf(2000).FX(Control("distort", "2:.5").Lpf(600), Gain(.5).Hpf(200)),
        ["fxDelay"] = () => Note("~ c4 ~ ~ ~ ~ ~ ~").S("sine").Clip(.4).FX(Control("delay", .5).Delaytime(.1).Delayfeedback(.5)).FXrelease(.6),
        ["fxLfo"] = () => Note("~ c2 e3 ~").S("sawtooth").FX(Control("hpf", 800)).Lfo(new() { ["c"] = "hpf", ["r"] = 6, ["dep"] = .8, ["fxi"] = 0 }),
        ["stretch"] = () => Note("~ c4 e4 ~").S("sine").Stretch("<1.5 .7>*4").Lpf(400),
        ["stretchChord"] = () => Note("~ [c3,e3,g3]").S("sawtooth").Stretch(1.25),
        ["transient"] = () => S("~ goabd goabd ~").Transient("1:-.5 -1:.5"),
        ["wavetable"] = () => Note("~ c3 e4 ~").S("testtable").Wt("0 .3 .8 1"),
        ["wtMoves"] = () => Note("~ c3 e3 ~").S("testtable").Wt(.1).Wtenv(.8).Wtattack(.2).Wtdecay(.1).Lpf(500),
        ["wtLfo"] = () => Note("~ c3 e3 ~").S("testtable").Wt(.4).Wtrate(5).Wtdepth(.4).Lpf(400),
        ["warpA"] = () => Note("c3*8").S("testtable").Wt(.4).Warp(.4).Warpmode("1 2 3 4 5 6 ~ ~").Attack(.02).Hpf(500),
        ["warpB"] = () => Note("c3*8").S("testtable").Wt(.4).Warp(.6).Warpmode("7 8 9 10 11 12 ~ ~").Attack(.02).Hpf(500),
        ["warpC"] = () => Note("c3*8").S("testtable").Wt(.4).Warp(.7).Warpmode("13 14 15 17 18 ~ ~ ~").Warpenv(.2).Attack(.02).Hpf(500),
        ["warpD"] = () => Note("c3*8").S("testtable").Wt(.4).Warp(.3).Warpmode("19 20 21 ~ asym flip ~ ~").Warprate(5).Attack(.02).Hpf(500),
        ["wtUnison"] = () => Note("~ c3").S("testtable").Wt(.4).Unison(3).Detune(.3).Spread(.5).Wtphaserand(0),
        ["bytebeatA"] = () => Note("c3*8").S("bytebeat").N("0 1 2 3 4 ~ ~ ~"),
        ["bytebeatB"] = () => Note("c3*8").S("bytebeat").N("5 6 7 8 9 ~ ~ ~"),
        ["bytebeatC"] = () => Note("c3*8").S("bytebeat").N("10 11 12 13 14 ~ ~ ~"),
        ["bytebeatStart"] = () => Note("~ c3 e4 ~").S("bytebeat").N(5).Bbst(3000),
        ["bytebeatOwn"] = () => Note("~ c3 e4 ~").S("bytebeat").ByteBeatExpression(t => t * ((int)t >> 9 & 3)),
        ["zzfxShapes"] = () => Note("c3*8").S("z_sine z_sawtooth z_triangle z_square z_tan z_noise ~ ~").Lpf(4000),
        ["zzfxSettings"] = () => Note("c3 e3 g3 c4").S("z_sawtooth").Slide("<2 -1>*2").Curve(1.5).PitchJump(200).PitchJumpTime(.05)
            .Attack(.03).Decay(.05).Sustain(.4),
        ["zzfxEffects"] = () => Note("c3 e3 g3 c4").S("z_square z_triangle").Zmod("0 5").Zcrush("0 .3").Zdelay(.05).Tremolo("2 4"),
        ["zzfxList"] = () => S("zzfx").Control("zzfx", new double[] { 1.2, 0, 400, .01, .1, .2, 1, 1.5, -2, 0, 100, .05, .1, 0, 0, .1, .02, .6, .05, .2 }),
        ["soft"] = () => Note("c3*8").S("sine").Distort("1:.5:soft 2:.5:hard 3:.5:cubic 2:.5:diode 2:.5:asym 1:.5:fold 1:.5:sinefold 1:.5:chebyshev"),
        ["gainStages"] = () => Note("c3 e3").S("sine").Velocity(.5).Postgain("1 .5").Dry(.8),
        ["fmFeedback"] = () => Note("c3").S("sine").Fm(1).Fm(1, 1, .5),
        ["fmLoop"] = () => Note("c3").S("sine").Fm(1).Fmh(2).Fmi2(1).Fm(1, 2, .5),
        ["fmMatrix"] = () => Note("c3").S("sine").Fm(1.5).Fmh(2).Fmi2(1).Fmh2(3).Fm(2, 0, .8).Lpf(900),
        ["pulseSweep"] = () => Note("c3").S("pulse").Pw(.4).Pwrate(3).Pwsweep(.3),
        ["bus"] = () => Stack(Note("~ c3 ~ ~").S("saw").Bus(1).Dry(0), S("~ bus:1 ~ ~").Lpf(500)),
    };

    /// <summary>The built-in sounds and "testtable", the wavetable that the original was given too.</summary>
    private static readonly SoundBank Sounds = new Func<SoundBank>(() =>
    {
        string folder = Directory.CreateTempSubdirectory("strudelsharp-test").FullName;
        var table = new float[4 * 2048];
        for (int i = 0; i < table.Length; i++)
        {
            double x = 2 * Math.PI * i / 2048, mix = i / 2048 / 3.0;
            table[i] = (float)(0.8 * ((1 - mix) * Math.Sin(x) + mix * Math.Sin(5 * x)));
        }
        WavFile.Write(Path.Combine(folder, "table.wav"), table, Rate, channels: 1);
        File.WriteAllText(Path.Combine(folder, "tables.json"), """{ "testtable": "table.wav" }""");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Directory.Delete(folder, recursive: true);
        return new SoundBank().AddTables(Path.Combine(folder, "tables.json"));
    })();

    public static TheoryData<string> Names => new(Expected.EnumerateObject().Select(p => p.Name));

    [Theory]
    [MemberData(nameof(Names))]
    public void Sounds_as_loud_as_Strudel_at_every_moment(string name)
    {
        var samples = StrudelPlayer.Render(Patterns[name](), 0.5, 1.5, Rate, Sounds, warning: message => Assert.Fail(message));
        // Chromium starts these sounds up to 128 samples late, and ignores the pitch envelope for as long
        bool late = name.StartsWith("w") || name.StartsWith("bytebeat") || name.StartsWith("pulse");
        double tolerance = late ? 0.03 : name == "penv" ? 0.05 : 0.02;
        for (int channel = 0; channel < 2; channel++)
        {
            double[] expected = [.. Expected.GetProperty(name)[channel].EnumerateArray().Select(x => x.GetDouble())];
            double loudest = expected.Max();
            for (int i = 0; i < expected.Length; i++)
            {
                double Difference(int delay) => Loudness(samples, i * 0.05 - (double)delay / Rate, (i + 1) * 0.05 - (double)delay / Rate, channel) - expected[i];
                double difference = (late && i > 0 ? [0, 32, 64, 96, 128] : (int[])[0]).Select(Difference).MinBy(Math.Abs);
                // at the very beginning the delay leaves a gap instead
                double extra = late && i == 0 ? loudest * 0.05 : 0;
                Assert.True(Math.Abs(difference) < loudest * tolerance + extra + 0.0002, $"channel {channel} at {i * 0.05:0.00} s: {expected[i] + difference:0.0000} instead of {expected[i]:0.0000}");
            }
        }
    }

    [Fact]
    public void The_size_of_the_reads_makes_no_difference()
    {
        var pattern = Note("c3 e3*2").S("sawtooth").Delay(.5).Room(.3);
        var whole = StrudelPlayer.Render(pattern, 0.5, 1);
        var player = new StrudelPlayer(pattern) { WaitForSounds = true };
        var parts = new float[whole.Length];
        for (int i = 0, size = 2; i < parts.Length; i += size, size = size * 3 % 1000 / 2 * 2 + 2)
            player.Read(parts.AsSpan(i, size = Math.Min(size, parts.Length - i)));
        Assert.Equal(whole, parts);
        Assert.Equal(1, player.Position, 6);
    }

    [Fact]
    public void Delay_repeats_the_sound_more_quietly()
    {
        var samples = StrudelPlayer.Render(Note("c4 ~ ~ ~ ~ ~ ~ ~").S("sine").Clip(.2).Delay(".5:.3:.5"), 0.5, 1.2);
        double first = Loudness(samples, 0, .05), second = Loudness(samples, .3, .35), third = Loudness(samples, .6, .65);
        Assert.Equal(0.5, second / first, 2);
        Assert.Equal(0.25, third / first, 1);
        Assert.True(Loudness(samples, .15, .25) < 0.0001);
    }

    [Fact]
    public void Reverb_fades_out_over_its_size()
    {
        var samples = StrudelPlayer.Render(S("white ~ ~ ~ ~ ~ ~ ~").Clip(.2).Room(1).Roomsize(1), 0.25, 2.5);
        double early = Loudness(samples, .3, .4), late = Loudness(samples, .8, .9);
        Assert.InRange(20 * Math.Log10(early / late), 20, 45); // about 30 dB per half second, and a bit more because it gets darker
        Assert.True(Loudness(samples, 2, 2.5) < 0.0001);
    }

    [Fact]
    public void Convolution_equals_the_direct_sum()
    {
        var random = new Random(5);
        float[] impulse = [.. Enumerable.Range(0, 5000).Select(_ => random.NextSingle() - 0.5f)], input = [.. Enumerable.Range(0, 128 * 70).Select(_ => random.NextSingle() - 0.5f)];
        var convolver = new Convolver(new ImpulseResponse(new([impulse], Rate)).Channels[0]);
        var output = new float[input.Length];
        for (int i = 0; i < input.Length; i += 128) convolver.Process(input.AsSpan(i, 128), output.AsSpan(i, 128));
        double scale = 0.00125 / Math.Sqrt(impulse.Average(x => (double)x * x));
        foreach (int at in (int[])[0, 1, 127, 128, 1023, 1024, 1025, 3000, 6100, 8959])
        {
            double sum = 0;
            for (int j = 0; j <= Math.Min(at, impulse.Length - 1); j++) sum += impulse[j] * input[at - j];
            Assert.Equal(sum * scale, output[at], 4);
        }
    }

    [Fact]
    public void Ducking_turns_the_other_orbit_down()
    {
        var pattern = Stack(Note("c3").S("sawtooth").Orbit(2), S("~ sine").Gain(0).Duck(2).Duckattack(.3).Duckdepth(1));
        var samples = StrudelPlayer.Render(pattern, 0.5, 1.9);
        double before = Loudness(samples, .5, .9);
        Assert.True(Loudness(samples, 1, 1.02) < before * 0.05);
        Assert.Equal(1, Loudness(samples, 1.4, 1.8) / before, 1);
    }

    [Fact]
    public void Plays_recordings_from_a_folder()
    {
        string folder = Directory.CreateTempSubdirectory("strudelsharp-test").FullName;
        try
        {
            var ramp = new float[Rate];
            for (int i = 0; i < ramp.Length; i++) ramp[i] = i / 2 / (float)Rate;
            Directory.CreateDirectory(Path.Combine(folder, "ramp"));
            WavFile.Write(Path.Combine(folder, "ramp", "0.wav"), ramp, Rate);
            var sounds = new SoundBank().AddFolder(folder);

            double At(float[] samples, double time) => samples[(int)(time * Rate) * 2];
            var normal = StrudelPlayer.Render(S("ramp").Gain(1), 0.5, 0.6, sounds: sounds);
            Assert.Equal(0.2, At(normal, 0.2), 3);
            Assert.Equal(0, At(normal, 0.55), 3);
            Assert.Equal(0.4, At(StrudelPlayer.Render(S("ramp").Gain(1).Speed(2), 0.5, 0.6, sounds: sounds), 0.2), 3);
            Assert.Equal(0.3, At(StrudelPlayer.Render(S("ramp").Gain(1).Speed(-1), 0.5, 0.6, sounds: sounds), 0.2), 3);
            Assert.Equal(0.45, At(StrudelPlayer.Render(S("ramp").Gain(1).Begin(.5), 0.5, 0.6, sounds: sounds), 0.2), 3);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Problems_are_thrown_offline_but_only_reported_live()
    {
        var pattern = Stack(S("nothing-like-this"), Note("c3").S("sine"));
        var sounds = new SoundBank();
        Assert.Throws<KeyNotFoundException>(() => StrudelPlayer.Render(pattern, 0.5, 0.1, sounds: sounds));

        var warnings = new List<string>();
        var player = new StrudelPlayer(pattern, sounds: sounds);
        player.Warning += warnings.Add;
        var samples = new float[Rate * 2 * 3];
        player.Read(samples);
        Assert.StartsWith("there is no sound \"nothing-like-this\"", Assert.Single(warnings));
        Assert.True(Loudness(samples, 0.1, 0.5) > 0.05);
    }

    [Fact]
    public void Pattern_and_tempo_can_change_while_playing()
    {
        var player = new StrudelPlayer(S("sine").Freq(100).Gain(1)) { WaitForSounds = true };
        var second = new float[Rate * 2];
        player.Read(second);
        Assert.True(Loudness(second, 0, 1) > 0.05);
        player.Pattern = Silence;
        player.Read(second);
        player.Read(second);
        Assert.True(Loudness(second, 0.5, 1) < 0.0001);
        player.Pattern = S("sine*4").Clip(.1);
        player.Cps = 2; // eight short notes per second
        player.Read(second);
        player.Read(second);
        int starts = 0;
        for (int i = 1; i < 100; i++)
            if (Loudness(second, i / 100.0, (i + 1) / 100.0) > 0.01 && Loudness(second, (i - 1) / 100.0, i / 100.0) <= 0.01) starts++;
        Assert.InRange(starts, 7, 8);
    }

    [Fact]
    public void Byte_beats_equal_those_of_JavaScript()
    {
        // the lowest 8 bits of each formula of Strudel, worked out by Node.js
        double[] times = [0, 1.5, 100.25, 333.3, 5000.7, 123456.78, 3e9 + .5];
        int[][] expected =
        [
            [255, 255, 255, 255, 255, 0, 255], [0, 0, 100, 77, 4, 116, 224], [0, 1, 100, 77, 136, 64, 0], [0, 1, 41, 140, 14, 33, 0],
            [0, 0, 0, 0, 128, 0, 0], [0, 0, 0, 1, 0, 64, 0], [0, 4, 133, 100, 81, 53, 110], [0, 6, 145, 54, 150, 66, 119], [0, 1, 4, 5, 136, 0, 0],
            [127, 131, 206, 247, 100, 253, 128], [0, 14, 102, 12, 238, 146, 94], [0, 6, 228, 124, 146, 44, 94], [128, 134, 100, 252, 10, 194, 128],
            [0, 0, 0, 14, 24, 168, 192], [24, 96, 72, 120, 120, 0, 184],
        ];
        Assert.Equal(expected, ByteBeat.Formulas.Select(f => times.Select(t => ByteBeat.Int(f(t)) & 255).ToArray()));
    }

    [Fact]
    public void Orbits_play_on_the_output_channels_that_are_asked_for()
    {
        float[] Play(Pattern pattern, bool eachOrbit = false) =>
            new StrudelPlayer(pattern, outputChannels: 4) { WaitForSounds = true, MultiChannelOrbits = eachOrbit }.Render(.5);
        bool[] Heard(float[] samples) => [.. Enumerable.Range(0, 4).Select(c => Enumerable.Range(0, samples.Length / 4).Any(i => Math.Abs(samples[4 * i + c]) > 0.01))];

        var note = Note("c3").S("sine");
        Assert.Equal([true, true, false, false], Heard(Play(note.Orbit(2))));
        Assert.Equal([false, false, true, true], Heard(Play(note.Orbit(2), eachOrbit: true)));
        Assert.Equal([false, true, true, false], Heard(Play(note.Channels("2:3"))));
        Assert.Equal([true, true, true, true], Heard(Play(Stack(note, note.Orbit(2)), eachOrbit: true)));
    }

    [Fact]
    public void Player_settings_change_all_notes()
    {
        double Level(Action<StrudelPlayer>? change, Pattern? pattern = null)
        {
            var player = new StrudelPlayer(pattern ?? Note("c3").S("sine").Gain(.5)) { WaitForSounds = true };
            change?.Invoke(player);
            return Loudness(player.Render(1), .5, .9);
        }
        double normal = Level(null);
        Assert.Equal(0.5, Level(p => p.GainCurve = x => x * x) / normal, 2);
        Assert.True(Level(p => p.Defaults = ControlMap.Of("sustain", 0.0)) < 0.0001);
        Assert.Equal(1, Level(p => p.Defaults = ControlMap.Of("gain", 0.1)) / normal, 3); // the note has its own gain
        // the older of two notes fades out when only one may play
        var two = Stack(Note("c3").S("sine").Gain(.8), Note("c5").S("sine").Gain(.1).Late(.01));
        Assert.Equal(1.0 / 8, Level(p => p.MaxPolyphony = 1, two) / Level(null, Note("c3").S("sine").Gain(.8)), 0.001);
    }

    [Fact]
    public void Modulators_without_a_target_are_reported_and_the_note_still_plays()
    {
        var warnings = new List<string>();
        var samples = StrudelPlayer.Render(Note("c3").S("sine").Lfo(new() { ["control"] = "lpf" }), 0.5, 0.5, warning: warnings.Add);
        Assert.Contains("\"cutoff\" cannot be modulated", Assert.Single(warnings));
        Assert.Equal(Loudness(StrudelPlayer.Render(Note("c3").S("sine"), 0.5, 0.5), 0, .5), Loudness(samples, 0, .5), 6);
    }

    [Fact]
    public void Stretching_moves_the_pitch_and_not_the_time()
    {
        var samples = StrudelPlayer.Render(S("sine").Freq(440).Stretch(.5), 0.5, 1); // 0 leaves the pitch as it is
        int crossings = 0;
        for (int i = Rate / 5; i < Rate * 4 / 5; i++)
            if (samples[2 * i - 2] < 0 && samples[2 * i] >= 0) crossings++;
        Assert.Equal(660, crossings / 0.6, 5.0);
        Assert.True(Loudness(samples, 0, .05) > 0.05); // even the first note is not late
    }

    [Fact]
    public void A_bus_can_move_a_control_of_another_note()
    {
        // "one" puts a constant on the bus: 0.3 * 0.6 (its sustain) * its gain, and a bus counts as full at 0.3
        var pattern = Stack(S("one").Gain(.5).Bus(2).Dry(0), Note("c4").S("sine").Gain(.5).Bmod(new() { ["bus"] = 2, ["depthabs"] = 1 }));
        double plain = Loudness(StrudelPlayer.Render(Note("c4").S("sine").Gain(.5), 0.5, 1), .5, .9);
        Assert.Equal((0.5 + 0.6 * 0.5) / 0.5, Loudness(StrudelPlayer.Render(pattern, 0.5, 1), .5, .9) / plain, 0.01);
    }

    [Fact]
    public void Text_as_a_byte_beat_is_refused_with_a_hint() => Assert.Contains("C# functions",
        Assert.Throws<NotSupportedException>(() => StrudelPlayer.Render(S("bytebeat").Control("bbexpr", Pure("t*2")), 0.5, 0.1)).Message);

    [Fact]
    public async Task Sounds_and_banks_can_have_other_names()
    {
        string folder = Directory.CreateTempSubdirectory("strudelsharp-test").FullName;
        try
        {
            WavFile.Write(Path.Combine(folder, "a.wav"), [.. Enumerable.Repeat(0.5f, Rate * 2)], Rate);
            File.WriteAllText(Path.Combine(folder, "strudel.json"), """{ "LongBank_bd": ["a.wav"] }""");
            var sounds = new SoundBank().AddSamples(Path.Combine(folder, "strudel.json")).AddBankAlias("LongBank", "lb").AddAlias("LongBank_bd", "kick");
            double Level(Pattern pattern) => Loudness(StrudelPlayer.Render(pattern, 0.5, .5, sounds: sounds), .1, .4);
            Assert.True(Level(S("bd").Bank("LongBank")) > 0.1);
            Assert.Equal(Level(S("bd").Bank("LongBank")), Level(S("bd").Bank("lb")));
            Assert.Equal(Level(S("bd").Bank("LongBank")), Level(S("kick")));
            Assert.Equal(1, await sounds.GetDurationAsync("kick"), 3);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Timelines_go_on_when_the_pattern_is_replaced()
    {
        // the pattern has a sound in its second cycle only
        var pattern = S("<~ sine ~ ~ ~ ~ ~ ~>").Clip(.5);
        var player = new StrudelPlayer(pattern.Timeline(1), cps: 2) { WaitForSounds = true };
        Assert.True(Loudness(player.Render(1), .5, .7) > 0.05);
        player.Pattern = pattern.Timeline("1");
        Assert.True(Loudness(player.Render(1), 0, 1) < 0.0001);
        player.Pattern = pattern.Timeline(-1); // starts again
        Assert.True(Loudness(player.Render(1), .5, .7) > 0.05);
    }

    private static double Loudness(float[] samples, double from, double to, int channel = 0)
    {
        int first = (int)Math.Round(from * Rate), last = (int)Math.Round(to * Rate);
        double sum = 0;
        for (int i = first; i < last; i++) sum += (double)samples[2 * i + channel] * samples[2 * i + channel];
        return Math.Sqrt(sum / (last - first));
    }
}
