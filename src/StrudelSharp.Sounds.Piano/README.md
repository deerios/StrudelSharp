# StrudelSharp.Sounds.Piano

A grand piano for [StrudelSharp](https://github.com/deerios/StrudelSharp), as the sound `piano`.

```sh
dotnet add package StrudelSharp.Sounds.Piano
```

```csharp
using StrudelSharp.Audio;
using static StrudelSharp.Strudel;

SoundBank.Default.AddPiano();
WavFile.Write("out.wav", StrudelPlayer.Render(Note("c3 e3 g3 c4").S("piano"), cps: 0.5, seconds: 4));
```

## License

The recordings are from the [Salamander Grand Piano V3](https://archive.org/details/SalamanderGrandPianoV3) by Alexander Holm, licensed under [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). They are the MP3 versions of one velocity layer from [dough-samples](https://github.com/felixroos/dough-samples), unchanged.

The code in this package is licensed under AGPL-3.0-or-later, like StrudelSharp.
