namespace StrudelSharp.Audio;

public static class DrumKitSounds
{
    /// <summary>Adds an electronic drum kit: bd, sd, hh, oh, cp, rim and others, as in Strudel.</summary>
    public static SoundBank AddDrumKit(this SoundBank sounds) => sounds.AddSamples(typeof(DrumKitSounds).Assembly, "strudel.json");
}
