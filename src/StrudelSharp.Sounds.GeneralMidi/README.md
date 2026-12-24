# StrudelSharp.Sounds.GeneralMidi

125 General MIDI instruments for [StrudelSharp](https://github.com/deerios/StrudelSharp), with the names Strudel uses: `gm_piano`, `gm_epiano1`, `gm_violin` and so on.

```sh
dotnet add package StrudelSharp.Sounds.GeneralMidi
```

```csharp
using StrudelSharp.Audio;
using static StrudelSharp.Strudel;

SoundBank.Default.AddGeneralMidi();
WavFile.Write("out.wav", StrudelPlayer.Render(Chord("<Cm7 Ab^7>").Voicing().S("gm_epiano1"), cps: 0.5, seconds: 4));
```

Every instrument comes from one soundfont, so many sound different from the ones Strudel picks, and `n` does not choose between variants.

## License

The recordings are from FluidR3, Copyright (c) 2000-2002, 2008 Frank Wen, in the version of [WebAudioFont](https://github.com/surikov/webaudiofont), under the MIT license:

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

The code in this package is licensed under AGPL-3.0-or-later, like StrudelSharp.
