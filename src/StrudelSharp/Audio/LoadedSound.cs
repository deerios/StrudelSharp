using static StrudelSharp.Audio.SoundBank;

namespace StrudelSharp.Audio;

/// <summary>Everything an event needs that has to be read from files first.</summary>
/// <param name="Rooms">The recordings for the reverbs: one for each entry of FX and one for the event itself.</param>
internal sealed record LoadedSound(Sound Sound, AudioBuffer?[] Rooms, AudioBuffer? Buffer = null, Zone? Zone = null, double BaseMidi = 36)
{
    public static async ValueTask<LoadedSound> LoadAsync(ControlReader controls, SoundBank sounds, int sampleRate)
    {
        string name = Name(controls);
        var sound = await sounds.FindAsync(name).ConfigureAwait(false) ?? throw new KeyNotFoundException(
            $"there is no sound \"{name}\"; recordings have to be added to the SoundBank, from the StrudelSharp.Sounds packages or your own files");
        ControlReader[] chain = [.. controls.Chain, controls];
        var rooms = new AudioBuffer?[chain.Length];
        for (int i = 0; i < chain.Length; i++)
            if (chain[i].Text("ir") is { } ir && chain[i].Number("room") > 0)
                rooms[i] = await RoomFile(await sounds.FindAsync(ir).ConfigureAwait(false), ir, chain[i]).LoadAsync(sampleRate).ConfigureAwait(false);
        double number = controls.Number("n", 0);
        switch (sound)
        {
            case InstrumentSound { Zones: var zones }:
                double note = controls.Midi ?? 48;
                var zone = zones.FirstOrDefault(z => z.Low <= note && note <= z.High + 1)
                    ?? throw new InvalidOperationException($"the instrument \"{name}\" has no sound for note {note}");
                return new(sound, rooms, await zone.File.LoadAsync(sampleRate).ConfigureAwait(false), zone);
            case SampleSound { Notes: var notes, FrameLength: var frame }:
                double midi = controls.Midi ?? 36;
                var (closest, files) = notes.MinBy(n => Math.Abs((n.Midi ?? 36) - midi));
                // the waves of a table have a fixed number of samples, so they are used as they are
                var buffer = await files[Index(number, files.Length)].LoadAsync(frame is null ? sampleRate : null).ConfigureAwait(false);
                return new(sound, rooms, buffer, BaseMidi: closest ?? 36);
            default:
                return new(sound, rooms);
        }
    }

    public static string Name(ControlReader controls)
    {
        string name = controls.Text("s") ?? "triangle";
        return controls.Text("bank") is { Length: > 0 } bank ? $"{bank}_{name}" : name;
    }

    private static int Index(double n, int count) => (int)Values.Mod(Values.Round(n), count);

    private static SoundFile RoomFile(Sound? sound, string name, ControlReader controls)
    {
        if (sound is not SampleSound { Notes: var notes }) throw new KeyNotFoundException($"there is no recording \"{name}\" to use as a room");
        SoundFile[] files = [.. notes.SelectMany(n => n.Files)];
        return files[Index(controls.Number("i", 1), files.Length)];
    }
}
