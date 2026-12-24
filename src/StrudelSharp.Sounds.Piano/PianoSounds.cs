namespace StrudelSharp.Audio;

public static class PianoSounds
{
    /// <summary>Adds the sound "piano", a grand piano.</summary>
    public static SoundBank AddPiano(this SoundBank sounds) => sounds.AddSamples(typeof(PianoSounds).Assembly, "strudel.json");
}
