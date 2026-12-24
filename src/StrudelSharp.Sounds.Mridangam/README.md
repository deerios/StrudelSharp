# StrudelSharp.Sounds.Mridangam

The strokes of a mridangam, a South Indian drum, for [StrudelSharp](https://github.com/deerios/StrudelSharp): `mridangam_gumki`, `mridangam_ka`, `mridangam_nam`, `mridangam_ta`, `mridangam_ki`, `mridangam_dhin`, `mridangam_na`, `mridangam_chaapu`, `mridangam_dhum`, `mridangam_ardha`, `mridangam_thom`, `mridangam_dhi`, `mridangam_tha`.

```sh
dotnet add package StrudelSharp.Sounds.Mridangam
```

```csharp
using StrudelSharp.Audio;
using static StrudelSharp.Strudel;

SoundBank.Default.AddMridangam();
WavFile.Write("out.wav", StrudelPlayer.Render(S("mridangam_dhin mridangam_ta*2"), cps: 0.5, seconds: 4));
```

## License

[Samples](https://github.com/yaxu/mrid) © Arthur Carabott 2022, performed by Harishankar V Menon, licensed under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). They were converted from WAV to Ogg Vorbis for this package.

The code in this package is licensed under AGPL-3.0-or-later, like StrudelSharp.
