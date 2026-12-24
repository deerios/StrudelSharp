namespace StrudelSharp.Audio;

/// <summary>Reads the controls of an event. Controls that were not set, or that hold something else, are null.</summary>
internal readonly struct ControlReader(ControlMap map)
{
    public ControlMap Map => map;
    public object? this[string name] => map[name];
    public string? Text(string name) => map[name] as string;

    public double? Number(string name) => map[name] switch
    {
        null => null,
        double d => double.IsNaN(d) ? null : d,
        object?[] => null,
        var value => Values.TryToNumber(value, out double number) && !double.IsNaN(number) ? number : null,
    };

    /// <summary>The entries of FX: more sets of effects that the note passes through first.</summary>
    public IEnumerable<ControlReader> Chain => (map["FX"] as object?[] ?? []).OfType<ControlMap>().Select(fx => new ControlReader(fx));

    /// <summary>Whether anything in the note may be moved by modulators.</summary>
    public bool Modulates => map["FX"] is not null || map["lfo"] is not null || map["env"] is not null || map["bmod"] is not null;

    public double Number(string name, double fallback) => Number(name) ?? fallback;

    /// <summary>A list of numbers; a single number counts as a list of one.</summary>
    public double[]? Numbers(string name) => map[name] switch
    {
        null => null,
        object?[] list => [.. list.Select(Values.ToNumber)],
        var value => [Values.ToNumber(value)],
    };

    /// <summary>The note as a MIDI number, or null when neither a note nor a frequency was set.</summary>
    public double? Midi => Number("freq") is { } frequency ? Notes.FrequencyToMidi(frequency) : NoteNumber;

    private double? NoteNumber => map["note"] switch
    {
        null => null,
        string name when Notes.TryToMidi(name, out int midi) => midi,
        string name when !Values.TryParseNumber(name, out _) => throw new FormatException($"\"{name}\" is not a note"),
        _ => Number("note"),
    };

    public double Frequency(double defaultNote = 36)
    {
        double note = NoteNumber is { } n && (n != 0 || map["note"] is string) ? n : defaultNote; // like Strudel, which takes 0 as not set
        double frequency = Number("freq") is { } f && f != 0 ? f : Notes.MidiToFrequency(note);
        return frequency * Math.Pow(2, Number("octave", 0));
    }

    public Adsr Envelope(Adsr? defaults = null) =>
        Adsr.From(Number("attack"), Number("decay"), Number("sustain"), Number("release"), defaults);
}

internal static class SynthNames
{
    public static string Resolve(string name) => name switch
    {
        "tri" => "triangle",
        "sqr" => "square",
        "saw" => "sawtooth",
        "sin" => "sine",
        _ => name,
    };
}
