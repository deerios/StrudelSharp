namespace StrudelSharp.Audio;

public static class GeneralMidiSounds
{
    /// <summary>Adds the General MIDI instruments, such as gm_piano, gm_epiano1 and gm_violin.</summary>
    public static SoundBank AddGeneralMidi(this SoundBank sounds) => sounds.AddSamples(typeof(GeneralMidiSounds).Assembly, "strudel.json");
}
