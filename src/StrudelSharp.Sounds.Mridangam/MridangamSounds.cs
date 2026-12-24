namespace StrudelSharp.Audio;

public static class MridangamSounds
{
    /// <summary>Adds the strokes of a mridangam, a South Indian drum: mridangam_ta, mridangam_dhin and others.</summary>
    public static SoundBank AddMridangam(this SoundBank sounds) => sounds.AddSamples(typeof(MridangamSounds).Assembly, "strudel.json");
}
