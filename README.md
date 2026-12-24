# StrudelSharp

[Strudel](https://strudel.cc) for .NET, in managed C#.

```sh
dotnet add package StrudelSharp
dotnet add package StrudelSharp.Sounds.DrumKit       # recordings are in packages of their own
dotnet add package StrudelSharp.Sounds.GeneralMidi
```

It needs .NET 10 and runs on Windows and Linux.

```csharp
using StrudelSharp.Audio;
using static StrudelSharp.Strudel;

SoundBank.Default.AddDrumKit().AddGeneralMidi();

var pattern = Stack(
    S("bd*4, [~ hh]*4").Gain(.4),
    Note("<[c2 c3]*4 [ab1 ab2]*4>").S("sawtooth").Lpf(Sine.Range(400, 2000).Slow(4)).Gain(.4),
    Chord("<Cm7 Ab^7>").Voicing().S("gm_epiano1").Room(.4).Gain(.4));

foreach (var hap in pattern.QueryArc(0, 1)) Console.WriteLine(hap);   // the events of the first cycle

float[] samples = StrudelPlayer.Render(pattern, cps: 0.5, seconds: 8); // or straight to audio
WavFile.Write("song.wav", samples);
```

## Playing

```sh
dotnet run --project src/StrudelSharp.PlaybackExample -c Release -- demo
dotnet run --project src/StrudelSharp.PlaybackExample -c Release -- acid --wav acid.wav
```

The example has the songs `demo`, `acid` and `piano`; `--help` lists the options. It plays through NAudio: ALSA on Linux (needs `libasound`), WinMM on Windows. To use another audio library, call `StrudelPlayer.Read` from it. `Pattern` and `Cps` can be changed during playback.

For more than two output channels, give their number to the player. `.Channels("3:4")` then picks the channels of an orbit, or `MultiChannelOrbits` gives each orbit its own pair:

```csharp
var player = new StrudelPlayer(pattern, outputChannels: 4) { MultiChannelOrbits = true };
```

## Sounds

StrudelSharp itself has the synthesizers: `sine`, `sawtooth`, `supersaw`, `white`, `sbd`, `z_*` and the others. It never downloads anything. Recordings come in packages:

| Package | Sounds | Add with | License of the recordings |
|---|---|---|---|
| `StrudelSharp.Sounds.DrumKit` | `bd`, `sd`, `hh` and other drums | `AddDrumKit()` | Unlicense |
| `StrudelSharp.Sounds.GeneralMidi` | 125 instruments: `gm_piano`, `gm_violin`, ... | `AddGeneralMidi()` | MIT |
| `StrudelSharp.Sounds.Mridangam` | `mridangam_*`, a South Indian drum | `AddMridangam()` | CC BY-SA 4.0 |
| `StrudelSharp.Sounds.Piano` | `piano`, a grand piano | `AddPiano()` | CC BY 3.0 |

`SoundBank.Default` is used by every player. To keep sounds apart, fill a `new SoundBank()` and pass it to the player. Your own files are added with `AddFolder`, `AddSamples` and `AddTables`.

### Strudel's other sounds

The Strudel website has more recordings, which are not in these packages:

| Collection | Sounds | Why it is left out |
|---|---|---|
| [tidal-drum-machines](https://github.com/ritchse/tidal-drum-machines) | drum machines, for `Bank` | no license stated |
| [Dirt-Samples](https://github.com/tidalcycles/Dirt-Samples) | `casio`, `jazz`, `metal` and others | no license stated |
| [uzu-wavetables](https://github.com/tidalcycles/uzu-wavetables) | `wt_*` | no license stated |
| [VCSL](https://github.com/sgossner/VCSL) | orchestral instruments | free to use (CC0), but 2.6 GB |

You can download them yourself; whether you may use them is for you to check. For the drum machines:

```sh
git clone https://github.com/ritchse/tidal-drum-machines
curl -O https://strudel.b-cdn.net/tidal-drum-machines.json
curl -O https://strudel.b-cdn.net/tidal-drum-machines-alias.json
```

```csharp
SoundBank.Default
    .AddSamples("tidal-drum-machines.json", "tidal-drum-machines/machines")
    .AddBankAliases("tidal-drum-machines-alias.json");

var beat = S("bd*4, [~ hh]*4").Bank("RolandTR909");
```

The others work the same way, with `Dirt-Samples.json`, `uzu-wavetables.json` and `vcsl.json` and the folder of the repository.

## Coming from JavaScript

| Strudel | StrudelSharp |
|---|---|
| `"c3 e3".note()` | `M("c3 e3").Note()` or `Note("c3 e3")` |
| `note("c3").add.squeeze("0 7")` | `Note("c3").Add("0 7", Align.Squeeze)` |
| `x => x.fast(2)` | `x => x.Fast(2)` |
| `.partials([1, 0, .3])` | `.Partials(1, 0, .3)` |
| `timeCat([3, "a"], [1, "b"])` | `Timecat((3, "a"), (1, "b"))` |
| `"<x y>".pick({ x: "a b", y: "c" })` | `M("<x y>").Pick(new() { ["x"] = "a b", ["y"] = "c" })` |
| `.lfo({ c: 'lpf', r: 4 })`, also `env` and `bmod` | `.Lfo(new() { ["c"] = "lpf", ["r"] = 4 })` |
| `.FX(distort("2:.5"), lpf(600))` | `.FX(Control("distort", "2:.5"), Control("lpf", 600))` |
| `.fm12(3)` | `.Fm(1, 2, 3)` |
| `.bbexpr('t*2')` | `.ByteBeatExpression(t => t * 2)` |
| `.lt(3)`, `.gt(3)`, `.eq(3)`, `.band(3)` | `.LessThan(3)`, `.GreaterThan(3)`, `.EqualTo(3)`, `.BitAnd(3)` |
| `wchoose(["a", 3], ["b", 1])` | `Choose(("a", 3), ("b", 1))` |
| `useRNG('precise')` | `.PreciseRandom()` on the pattern |
| `setcps(.5)` | the `cps` argument of `StrudelPlayer` |

Text passed to a function is read as mini-notation, as double quotes are in Strudel. A number divided by a number needs a decimal point: `1.0 / 8`.

Errors are thrown rather than logged and ignored. During live playback they go to `StrudelPlayer.Warning`, and the event is left out.

## Not ported

- Visuals
- Loading sounds from web addresses, such as `samples('github:...')`: download them and use `AddSamples`
- MIDI, OSC, serial and other outputs, and speech (`speak`)
- Input from the mouse, the keyboard and controllers
- `worklet` and `rawdsp`, which run your own JavaScript or Kabelsalat code as a sound
- `setDefaultJoin`: pass an `Align` to the function instead

## How close it is

The tests compare the port with the original npm packages:

- Events of 258 patterns and mini-notation strings are identical.
- The loudness of 67 synthesizer and effect examples matches every 50 ms, within 2 to 5 % of the loudest moment.

Known differences in sound:

- Each `gm_*` instrument has one variant, from the FluidR3 soundfont. Strudel has several from different soundfonts, chosen with `n`.
- Noise, reverb and `supersaw` use other random numbers.
- An FM oscillator starts together with its note. In Strudel it starts when the note is scheduled, so its phase varies.
- Notes of `pulse`, `supersaw`, wavetables and `bytebeat` start on time. In Strudel they start up to 3 ms late.
- Ducking begins exactly 10 ms early. In Strudel a timer starts it, so the moment varies a little.
- An LFO follows Strudel's live playback. Strudel's export to a file starts it at another phase.

Mistakes in Strudel 1.4.0 that the port does not copy:

- `set(lfo(...))` adds one more modulator each cycle.
- `hsl` and `hsla` fail.
- `partials([...])` at the start of a pattern keeps only the first value.
- `degradeByWith` with a signal uses one value for the whole query.
- `edoScale` cannot handle negative steps.

## Development

```sh
dotnet test
dotnet pack -c Release -o artifacts
```

To release a version, push a tag such as `v0.1.0`. The workflow then publishes to NuGet with [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so there is no API key to store. The `StrudelSharp.Sounds` packages have their own version in their project files and are only published when it is new.

## Credits

- [Strudel](https://strudel.cc) by Felix Roos, Alex McLean and the other contributors, which this is a port of
- [strudel-cli](https://github.com/TudorAndrei/strudel-cli) by TudorAndrei, which checks Strudel files and lists their events without a browser

## License

AGPL-3.0-or-later, like Strudel. [THIRD-PARTY-NOTICES.md](https://github.com/deerios/StrudelSharp/blob/main/THIRD-PARTY-NOTICES.md) lists the other work it builds on. The recordings in the `StrudelSharp.Sounds` packages have their own licenses, given above and in the README of each package.
