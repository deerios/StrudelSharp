namespace StrudelSharp.Audio;

/// <summary>The sound effect generator ZzFX by Frank Force, in the version that Strudel uses.</summary>
internal static class Zzfx
{
    public static readonly string[] Names = ["zzfx", "z_sine", "z_sawtooth", "z_triangle", "z_square", "z_tan", "z_noise"];

    /// <summary>Makes the whole sound for an event. The control <c>zzfx</c> holds all settings in the order of ZzFX and replaces the others.</summary>
    public static AudioBuffer Create(ControlReader c, string name, double duration, Random random, int sampleRate)
    {
        if (c.Numbers("zzfx") is { } list)
        {
            double[] defaults = [1, 0.05, 220, 0, 0, 0.1, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0];
            return Create([.. list.Select((x, i) => double.IsNaN(x) && i < 20 ? defaults[i] : x), .. defaults.Skip(list.Length)], random, sampleRate);
        }
        double attack = c.Number("attack", 0), decay = c.Number("decay", 0);
        double frequency = c.Number("freq") is { } f && f != 0 ? f : Notes.MidiToFrequency(c.Midi ?? 36);
        // names that are not in the list, such as z_square, use the triangle
        int shape = Array.IndexOf(["z_sine", "z_triangle", "z_sawtooth", "z_tan", "z_noise"], name) is >= 0 and var i ? i : 1;
        return Create(
        [
            0.25, c.Number("zrand", 0), frequency, attack, Math.Max(duration - attack - decay, 0), c.Number("release", 0.1), shape,
            name == "z_square" ? 0 : c.Number("curve", 1), c.Number("slide", 0), c.Number("deltaSlide", 0), c.Number("pitchJump", 0),
            c.Number("pitchJumpTime", 0), c.Number("lfo", 0), c.Number("znoise", 0), c.Number("zmod", 0), c.Number("zcrush", 0),
            c.Number("zdelay", 0), c.Number("sustain", 0.8), decay, c.Number("tremolo", 0),
        ], random, sampleRate);
    }

    private static AudioBuffer Create(double[] p, Random random, int sampleRate)
    {
        const double tau = 2 * Math.PI;
        double volume = p[0], shapeCurve = p[7], noise = p[13], sustainVolume = p[17], tremolo = p[19], perSample = tau / sampleRate;
        double frequency = p[2] * (1 + p[1] * 2 * random.NextDouble() - p[1]) * perSample, startFrequency = frequency;
        double slide = p[8] * 500 * perSample / sampleRate, startSlide = slide, slideChange = p[9] * 500 * perSample / sampleRate / sampleRate;
        double attack = p[3] * sampleRate + 9, sustain = p[4] * sampleRate, release = p[5] * sampleRate, decay = p[18] * sampleRate;
        double jump = p[10] * perSample, jumpTime = p[11] * sampleRate, modulation = p[14] * perSample, delay = p[16] * sampleRate;
        int repeat = (int)(p[12] * sampleRate), shape = (int)Math.Ceiling(p[6]), hold = (int)(p[15] * 100);
        int length = (int)Math.Clamp(attack + decay + sustain + release + delay, 1, 60.0 * sampleRate);

        var samples = new float[length];
        double phase = 0, s = 0;
        int sinceStart = 0;
        bool jumps = true;
        int jumpCount = 1;
        for (int i = 0; i < length; i++)
        {
            if (hold == 0 || (i + 1) % hold == 0)
            {
                s = shape switch
                {
                    <= 0 => Math.Sin(phase),
                    1 => 1 - 4 * Math.Abs(Values.Round(phase / tau) - phase / tau),
                    2 => 1 - (2 * phase / tau % 2 + 2) % 2,
                    3 => Math.Clamp(Math.Tan(phase), -1, 1),
                    _ => Math.Sin(Math.Pow(phase % tau, 3)),
                };
                double envelope = i < attack ? i / attack
                    : i < attack + decay ? 1 - (i - attack) / decay * (1 - sustainVolume)
                    : i < attack + decay + sustain ? sustainVolume
                    : i < length - delay ? (length - i - delay) / release * sustainVolume
                    : 0;
                s = (repeat != 0 ? 1 - tremolo + tremolo * Math.Sin(tau * i / repeat) : 1)
                    * (s > 0 ? 1 : -1) * Math.Pow(Math.Abs(s), shapeCurve) * volume * envelope;
                if (delay != 0)
                    s = s / 2 + (delay > i ? 0 : (i < length - delay ? 1 : (length - i) / delay) * samples[(int)(i - delay)] / 2);
            }
            samples[i] = (float)s;

            slide += slideChange;
            frequency += slide;
            double step = frequency * Math.Cos(modulation * i);
            phase += step - step * noise * (1 - (Math.Sin(i) + 1) * 1e9 % 2);

            if (jumps && ++jumpCount > jumpTime)
            {
                frequency += jump;
                startFrequency += jump;
                jumps = false;
            }
            if (repeat != 0 && ++sinceStart % repeat == 0)
            {
                (frequency, slide) = (startFrequency, startSlide);
                if (!jumps) (jumps, jumpCount) = (true, 1);
            }
        }
        return new([samples], sampleRate);
    }
}
