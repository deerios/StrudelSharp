namespace StrudelSharp.Audio;

/// <summary>Sets up the effects of a note, or of one entry of its FX chain, and registers what modulators can move.</summary>
internal sealed class EffectFactory(ControlReader c, ControlReader note, Playback playback, double releaseEnd, ModulationTargets targets)
{
    private readonly int _sampleRate = playback.SampleRate;

    private Param Target(string name, double value, bool isFrequency = false)
    {
        var param = new Param(value, _sampleRate) { IsFrequency = isFrequency };
        targets.Add(name, param);
        return param;
    }

    public void AddTo(List<Effect> effects)
    {
        var (start, cps, curve) = (playback.Start, playback.Cps, playback.GainCurve);
        if (c.Number("stretch") is { } stretch) effects.Add(new StretchEffect(Target("stretch", stretch), _sampleRate));
        if (c.Number("transient") is { } transient)
            effects.Add(new TransientEffect(transient, c.Number("transsustain", 0), start, releaseEnd, _sampleRate));
        effects.Add(new GainEffect(Target("gain", curve(c.Number("gain", 0.8)) * curve(c.Number("velocity", 1)))));

        AddFilter(FilterType.Lowpass, "cutoff", "resonance", "lp");
        AddFilter(FilterType.Highpass, "hcutoff", "hresonance", "hp");
        AddFilter(FilterType.Bandpass, "bandf", "bandq", "bp");
        if (c.Text("vowel") is { } vowel)
        {
            var filter = new VowelEffect(vowel, _sampleRate);
            foreach (var frequency in filter.Frequencies) targets.Add("vowel", frequency);
            effects.Add(filter);
        }
        if (c.Number("coarse") is { } coarse) effects.Add(new CoarseEffect(Target("coarse", coarse)));
        if (c.Number("crush") is { } crush) effects.Add(new CrushEffect(Target("crush", crush)));
        if (c.Number("shape") is { } shape)
            effects.Add(new ShapeEffect(Target("shape", shape), Target("shapevol", curve(c.Number("shapevol", 1)))));
        if (c.Number("distort") is { } distort)
            effects.Add(new DistortEffect(Target("distort", distort), Target("distortvol", curve(c.Number("distortvol", 1))), c["distorttype"]));

        if ((c.Number("tremolosync") * cps ?? c.Number("tremolo")) is { } tremolo)
        {
            double depth = curve(c.Number("tremolodepth", 1));
            var lfo = new Lfo(start, releaseEnd, _sampleRate, tremolo, depth, playback.Cycle / cps, c["tremoloshape"],
                c.Number("tremoloskew") ?? (c["tremoloshape"] is null ? 1 : 0.5), 0, 1.5, 0, 1) { PhaseOffset = c.Number("tremolophase", 0) };
            targets.Add("tremolo", lfo.Frequency);
            targets.Add("tremoloskew", lfo.Skew);
            targets.Add("tremoloshape", lfo.Shape);
            effects.Add(new GainEffect(Target("tremolodepth", Math.Max(1 - depth, 0)).Add(lfo)));
        }
        if (c.Number("compressor") is { } threshold)
            effects.Add(new CompressorEffect(Target("compressor", threshold), Target("compressorRatio", c.Number("compressorRatio", 10)),
                Target("compressorKnee", c.Number("compressorKnee", 10)), Target("compressorAttack", c.Number("compressorAttack", 0.005)),
                Target("compressorRelease", c.Number("compressorRelease", 0.05)), _sampleRate));
        if (c.Number("pan") is { } pan) effects.Add(new PanEffect(Target("pan", 2 * pan - 1)));
        if (c.Number("phaserrate") is { } phaser && c.Number("phaserdepth", 0.75) is > 0 and var phaserDepth)
        {
            var lfo = new Lfo(start, releaseEnd, _sampleRate, phaser, c.Number("phasersweep", 2000) * 2);
            targets.Add("phaserrate", lfo.Frequency);
            targets.Add("phasersweep", lfo.Depth);
            effects.Add(new FilterEffect(FilterType.Notch, Target("phasercenter", c.Number("phasercenter", 1000) + 282, isFrequency: true),
                Target("phaserdepth", 2 - Math.Clamp(phaserDepth * 2, 0, 1.9)), _sampleRate, new Param(0, _sampleRate).Add(lfo)));
        }

        void AddFilter(FilterType type, string frequencyName, string qName, string prefix)
        {
            if (c.Number(frequencyName) is not { } frequency) return;
            string model = (c["ftype"] ?? note["ftype"]) switch
            {
                null => "12db",
                string text when !Values.TryParseNumber(text, out _) => text,
                var number => ((string[])["12db", "ladder", "24db"])[(int)Values.Mod(Math.Floor(Values.ToNumber(number)), 3)],
            };
            for (int i = 0; i < (model == "24db" ? 2 : 1); i++)
            {
                var moving = new Param(frequency, _sampleRate, Envelope()) { IsFrequency = true };
                targets.Add(frequencyName, moving);
                var q = Target(qName, c.Number(qName, 1));
                if (FilterLfo() is { } lfo)
                {
                    targets.Add(prefix + "rate", lfo.Frequency);
                    targets.Add(prefix + "depth", lfo.Depth);
                    targets.Add(prefix + "shape", lfo.Shape);
                    targets.Add(prefix + "dc", lfo.Offset);
                    targets.Add(prefix + "skew", lfo.Skew);
                    moving.Add(lfo);
                }
                effects.Add(model == "ladder" && type == FilterType.Lowpass
                    ? new LadderEffect(moving, q, c.Number("drive", 0.69), _sampleRate) : new FilterEffect(type, moving, q, _sampleRate));
            }

            Automation? Envelope()
            {
                double? a = c.Number(prefix + "attack"), d = c.Number(prefix + "decay"), s = c.Number(prefix + "sustain"), r = c.Number(prefix + "release");
                double? amount = c.Number(prefix + "env");
                if ((a ?? d ?? s ?? r ?? amount) is null) return null;
                double octaves = Math.Abs(amount ?? 1), offset = octaves * c.Number("fanchor", 0);
                double min = Math.Clamp(Math.Pow(2, -offset) * frequency, 0, 20000), max = Math.Clamp(Math.Pow(2, octaves - offset) * frequency, 0, 20000);
                if (amount < 0) (min, max) = (max, min);
                return new Automation(frequency).Adsr(Adsr.From(a, d, s, r, new(0.005, 0.14, 0, 0.1)), min, max, start, playback.End, exponential: true);
            }

            Lfo? FilterLfo()
            {
                double? rate = c.Number(prefix + "sync") * cps ?? c.Number(prefix + "rate");
                double? depth = c.Number(prefix + "depth"), depthFrequency = c.Number(prefix + "depthfrequency"), skew = c.Number(prefix + "skew");
                object? shape = c[prefix + "shape"];
                if ((rate ?? depth ?? depthFrequency ?? skew) is null && shape is null) return null;
                double amount = depthFrequency ?? (depth ?? 1) * frequency;
                return amount == 0 ? null : new(start, playback.End, _sampleRate, rate ?? cps, amount, playback.Cycle / cps, shape, skew,
                    c.Number(prefix + "dc"), min: 30 - frequency, max: 20000 - frequency);
            }
        }
    }

    /// <summary>Adds the delay and the reverb of an entry of FX. Those of the note itself belong to its orbit instead.</summary>
    public bool AddSpaceTo(List<Effect> effects, AudioBuffer? recording)
    {
        double dry = c.Number("dry", 1), delay = c.Number("delay", 0), feedback = c.Number("delayfeedback", 0.5);
        double time = c.Number("delaytime") ?? c.Number("delaysync", 3.0 / 16) / playback.Cps;
        bool any = false;
        if (delay > 0 && time > 0 && feedback > 0)
        {
            effects.Add(new DelayEffect(Target("delaytime", time), Target("delayfeedback", Math.Min(feedback, 0.98)), Target("delay", delay), dry, _sampleRate));
            any = true;
        }
        if (c.Number("room") is { } room and > 0)
        {
            effects.Add(new ReverbEffect(Room.Create(c.Number("roomsize"), c.Number("roomfade"), c.Number("roomlp"), c.Number("roomdim"),
                recording, c.Number("irspeed"), c.Number("irbegin")), Target("room", room), dry, _sampleRate));
            any = true;
        }
        return any;
    }
}
