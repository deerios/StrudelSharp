using static StrudelSharp.Audio.SoundBank;

namespace StrudelSharp.Audio;

/// <summary>Sets up the source of a note and its volume envelope, and registers what modulators can move.</summary>
internal static class SourceFactory
{
    public static (Source, Automation) Create(ControlReader c, LoadedSound loaded, Playback playback, ModulationTargets targets)
    {
        var (start, duration, random, rate) = (playback.Start, playback.Duration, playback.Random, playback.SampleRate);
        double end = playback.End, stop = end;
        Param? frequencyParam = null;
        switch (loaded.Sound)
        {
            case InstrumentSound:
            {
                var zone = loaded.Zone!;
                var env = c.Envelope();
                double speed = Math.Pow(2, (100 * (c.Midi ?? 48) - zone.Pitch) / 1200);
                return (new BufferSource(loaded.Buffer!, speed, 0, zone.Loop, Pitch(inCents: true), start, end + env.Release + 0.01, rate),
                    new Automation(0).Adsr(env, 0, 0.3, start, end));
            }
            case SampleSound { FrameLength: { } frame }:
                return Wavetable(loaded.Buffer!, frame);
            case SampleSound:
            {
                var env = c.Envelope();
                var buffer = loaded.Buffer!;
                double speed = Math.Abs(c.Number("speed", 1)) * Math.Pow(2, ((c.Midi ?? 36) - loaded.BaseMidi) / 12);
                if (c.Text("unit") == "c") speed *= buffer.Duration;
                double begin = c.Number("begin", 0), length = buffer.Duration;
                bool loops = Values.IsTruthy(c["loop"] ?? false);
                // the sound plays to its end, unless the length of the event was asked for
                if (c["clip"] is null && c["loop"] is null && c["release"] is null) end = start + (c.Number("end", 1) - begin) * length / speed;
                return (new BufferSource(c.Number("speed") < 0 ? buffer.Reversed : buffer, speed, begin * length,
                        loops ? (c.Number("loopBegin", 0) * length, c.Number("loopEnd", 1) * length) : null,
                        Pitch(inCents: true), start + c.Number("nudge", 0), end + env.Release + 0.01, rate),
                    new Automation(c.Number("nudge") < 0 ? 1 : 0).Adsr(env, 0, 1, start, end));
            }
        }

        var name = ((SynthSound)loaded.Sound).Name;
        if (name == "sbd") return (Kick(), new(1));
        if (name == "goabd") return (GoaKick(), new(1));
        if (Zzfx.Names.Contains(name))
        {
            var buffer = Zzfx.Create(c, name, duration, random, rate);
            var pitch = new PitchModulation(start, rate);
            targets.Add("note", pitch.Cents);
            return (new BufferSource(buffer, 1, 0, null, pitch, start, start + buffer.Duration, rate), new(1));
        }

        var adsr = c.Envelope(new(0.001, 0.05, name == "bus" ? 1 : 0.6, 0.01));
        stop = end + adsr.Release + 0.01;
        Automation Volume(double level) => new Automation(0).Adsr(adsr, 0, level, start, end);
        if (name == "bus") return (new BusSource(playback.FindBus(c["n"] ?? 0.0), start, stop, rate), Volume(1));
        if (Noise.Types.Contains(name))
        {
            var pitch = new PitchModulation(start, rate);
            targets.Add("note", pitch.Cents);
            return (new BufferSource(Noise.Get(name, rate, c.Number("density", 0.02)), 1, 0, (0, 2), pitch, start, stop, rate), Volume(0.3));
        }

        Param P(double value) => new(value, rate);
        Param Frequency(double defaultNote = 36)
        {
            if (frequencyParam is null) targets.Add("note", frequencyParam = new(c.Frequency(defaultNote), rate) { IsFrequency = true });
            return frequencyParam;
        }
        switch (name)
        {
            case "one":
                return (new ConstantSource(start, stop, rate), Volume(0.3));
            case "bytebeat":
                var formula = c["byteBeatExpression"] switch
                {
                    null => ByteBeat.Formulas[(int)Values.Mod(c.Number("n", 0), ByteBeat.Formulas.Length)],
                    Func<double, double> f => f,
                    var other => throw new NotSupportedException(
                        $"byte beats are C# functions here, for example ByteBeatExpression(t => t * 2), not text such as {Values.Format(other)}"),
                };
                return (new ByteBeatSource(formula, c.Number("byteBeatStartTime"), Frequency(), start, stop, rate), Volume(1));
            case "supersaw":
            {
                double unison = Math.Clamp(c.Number("unison", 5), 1, 100);
                Param detune = P(c.Number("detune") ?? c.Number("n", 0.18)), spread = P(Math.Clamp(c.Number("spread", 0.6), 0, 1));
                targets.Add("detune", detune);
                targets.Add("spread", spread);
                return (new SupersawSource((int)Math.Ceiling(unison), detune, spread, random, Frequency(), Pitch(), Fm(), start, stop, rate),
                    Volume(0.3 / Math.Sqrt(unison)));
            }
            case "pulse":
            {
                var width = P(c.Number("pw", 0.5));
                double sweep = c.Number("pwsweep") ?? (c.Number("pwrate") is null ? 0 : 0.3);
                targets.Add("pw", width);
                if (sweep != 0)
                {
                    var lfo = new Lfo(start, stop, rate, c.Number("pwrate", 1), sweep);
                    targets.Add("pwrate", lfo.Frequency);
                    targets.Add("pwsweep", lfo.Depth);
                    width.Add(lfo);
                }
                return (new PulseSource(width, Frequency(), Pitch(), Fm(), start, stop, rate), Volume(1));
            }
        }

        Source source = new OscillatorSource(Wave(name), Frequency(), Pitch(), Fm(), start, stop, rate);
        if (c.Number("noise") is { } noise && noise != 0)
        {
            static double Share(double x) => x < 0.5 ? 1 : 1 - (x - 0.5) / 0.5;
            source = new MixSource(source, new(Share(noise)), null, new BufferSource(Noise.Get("pink", rate), 1, 0, (0, 2), null, start, stop, rate),
                new(Share(1 - noise)), null, start, stop, rate);
        }
        return (source, Volume(0.3));

        PeriodicWave Wave(string type)
        {
            var partials = c["partials"] is null && c.Number("n") is { } count
                ? [.. Enumerable.Repeat(1.0, Math.Max(0, (int)count))] : c.Numbers("partials") ?? [];
            if (type == "user" && partials.Length == 0) type = "triangle";
            return partials.Length == 0 || type == "sine"
                ? PeriodicWave.Basic(type, rate) : PeriodicWave.FromPartials(type, partials, c.Numbers("phases") ?? [], rate);
        }

        FrequencyModulation? Fm()
        {
            var fm = FrequencyModulation.Create(c, Frequency().Value, start, end, stop, rate);
            for (int i = 1; i <= 8; i++)
                if (fm?.Settings(i) is var (speed, amount))
                {
                    string suffix = i == 1 ? "" : i.ToString();
                    targets.Add("fmh" + suffix, speed);
                    targets.Add("fmi" + suffix, amount);
                }
            return fm;
        }

        // sounds without a frequency can still be moved in cents
        PitchModulation Pitch(bool inCents = false)
        {
            Automation? envelope = null;
            double? a = c.Number("pattack"), d = c.Number("pdecay"), s = c.Number("psustain"), r = c.Number("prelease"), amount = c.Number("penv");
            if ((a ?? d ?? s ?? r ?? amount) is not null)
            {
                var env = Adsr.From(a, d, s, r, new(0.2, 0.001, 1, 0.001));
                double cents = (amount ?? 1) * 100, anchor = c.Number("panchor") ?? env.Sustain;
                envelope = new Automation(0).Adsr(env, -cents * anchor, cents - cents * anchor, start, end, c.Number("pcurve") == 1);
            }
            Param? vibrato = null, depth = null;
            if (c.Number("vib") is { } vib and > 0)
            {
                targets.Add("vib", vibrato = new(vib, rate) { IsFrequency = true });
                targets.Add("vibmod", depth = new(c.Number("vibmod", 0.5) * 100, rate));
            }
            var pitch = new PitchModulation(start, rate, envelope, vibrato, depth);
            if (inCents) targets.Add("note", pitch.Cents);
            return pitch;
        }

        (Source, Automation) Wavetable(AudioBuffer table, int frame)
        {
            var env = c.Envelope();
            // the clip counts twice, as in Strudel
            if (c.Number("clip") is { } clip) end = Math.Min(start + clip * duration, end);
            stop = end + env.Release + 0.01;
            Param position = Moved("wt"), warp = Moved("warp");
            Param detune = new(c.Number("detune", 0.18), rate), spread = new(c.Number("spread", 0.7), rate);
            targets.Add("detune", detune);
            targets.Add("spread", spread);
            double unison = Math.Max(c.Number("unison", 1), 1);
            var source = new WavetableSource(table, frame, position, warp, c["warpmode"], (int)Math.Ceiling(unison), detune, spread,
                c["wtphaserand"] is { } randomPhase ? Values.IsTruthy(randomPhase) : unison > 1, random, Frequency(), Pitch(), Fm(), start, stop, rate);
            return (source, new Automation(0).Adsr(env, 0, 0.3, start, end));

            Param Moved(string name)
            {
                double offset = c.Number(name, 0);
                double? a = c.Number(name + "attack"), d = c.Number(name + "decay"), s = c.Number(name + "sustain"), r = c.Number(name + "release");
                double amount = c.Number(name + "env") ?? ((a ?? d ?? s ?? r) is null ? 0 : 0.5);
                var param = new Param(offset, rate, amount == 0 ? null
                    : new Automation(offset).Adsr(Adsr.From(a, d, s, r, new(0, 0.5, 0, 0.1)), offset, offset + amount, start, end));
                targets.Add(name, param);

                double? speed = c.Number(name + "sync") * playback.Cps ?? c.Number(name + "rate"), skew = c.Number(name + "skew");
                object? shape = c[name + "shape"];
                double depth = c.Number(name + "depth") ?? ((speed ?? skew) is null && shape is null ? 0 : 0.5);
                if (depth == 0) return param;
                var lfo = new Lfo(start, end + env.Release, rate, speed ?? 1, depth, shape: shape, skew: skew, offset: c.Number(name + "dc", 0));
                targets.Add(name + "rate", lfo.Frequency);
                targets.Add(name + "depth", lfo.Depth);
                targets.Add(name + "skew", lfo.Skew);
                targets.Add(name + "dc", lfo.Offset);
                return param.Add(lfo);
            }
        }

        Source Kick()
        {
            double decay = c.Number("decay", 0.5), detune = c.Number("penv", 36) * 100;
            double stop = start + decay + 0.01;
            if (c.Number("clip") is { } clip) stop = Math.Min(start + clip * duration, stop);
            var pitch = new Automation(detune).Set(detune, start).ExponentialTo(0.001, start + c.Number("pdecay", 0.5));
            return new MixSource(
                new OscillatorSource(PeriodicWave.Basic("triangle", rate), Frequency(29), new(start, rate, pitch), null, start, stop, rate),
                new Automation(1).Set(1, start + 0.02).ExponentialTo(0.001, start + 0.02 + decay),
                x => MathF.Tanh(2 * x),
                new BufferSource(Noise.Get("brown", rate), 1, 0, (0, 2), null, start, stop, rate),
                new Automation(1).Set(1.2, start).ExponentialTo(0.001, start + 0.025),
                new Automation(1).Set(1, stop - 0.01).LinearTo(0, stop), start, stop, rate);
        }

        Source GoaKick()
        {
            const double level = 0.5;
            double attack = c.Number("attack", 0), hold = c.Number("hold", 0.2), sustain = c.Number("sustain", 0), release = c.Number("release", 0);
            double length = attack + hold + c.Number("decay", 0.25), to = c.Frequency(24);
            if (sustain > 0) length = Math.Max(length, duration) + release;
            var gain = new Automation(level);
            if (attack > 0) gain.Set(0.0001, start).ExponentialTo(level, start + attack);
            else gain.Set(level, start);
            if (hold > 0) gain.Set(level, start + attack + hold);
            gain.ExponentialTo(Math.Max(0.0001, sustain), start + length - release).ExponentialTo(0.0001, start + length);
            double stop = start + (c.Number("clip") is { } clip ? Math.Min(clip * duration, length) : length);
            var shift = new Param(0, rate) { IsFrequency = true };
            targets.Add("note", shift);
            var drop = new DropSource(shift, to * Math.Pow(2, c.Number("penv", 84) / 12), to, c.Number("pdecay", 1), c.Number("pcurve", 0.85), start, stop, rate);
            return new MixSource(drop, gain, null, null, null, new Automation(1).Set(1, stop - 0.01).LinearTo(0, stop), start, stop, rate);
        }
    }
}
