# StrudelSharp.Sounds.DrumKit

An electronic drum kit for [StrudelSharp](https://github.com/deerios/StrudelSharp), the one Strudel plays by default: `bd`, `cb`, `cp`, `cr`, `hh`, `ht`, `lt`, `misc`, `mt`, `oh`, `rd`, `rim`, `sd`, `sh`, `tb`.

```sh
dotnet add package StrudelSharp.Sounds.DrumKit
```

```csharp
using StrudelSharp.Audio;
using static StrudelSharp.Strudel;

SoundBank.Default.AddDrumKit();
WavFile.Write("out.wav", StrudelPlayer.Render(S("bd*4, [~ hh]*4, ~ cp"), cps: 0.5, seconds: 4));
```

## License

The recordings are [uzu-drumkit](https://github.com/tidalcycles/uzu-drumkit) by Mot4i, Switch Angel and Ludens, in the public domain ([Unlicense](https://unlicense.org)). Its drum loop `brk` is left out, because it is made from a commercial record.

The code in this package is licensed under AGPL-3.0-or-later, like StrudelSharp.
