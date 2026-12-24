namespace StrudelSharp;

/// <summary>Note names such as "c", "eb4" or "f#-1". Notes without an octave are in octave 3; "c4" is MIDI note 60.</summary>
public static class Notes
{
    public static bool TryToMidi(string name, out int midi, int defaultOctave = 3)
    {
        midi = 0;
        if (name.Length == 0) return false;
        int chroma = char.ToLowerInvariant(name[0]) switch
        {
            'c' => 0, 'd' => 2, 'e' => 4, 'f' => 5, 'g' => 7, 'a' => 9, 'b' => 11, _ => -1,
        };
        if (chroma < 0) return false;
        int i = 1;
        for (; i < name.Length; i++)
        {
            int offset = name[i] switch { '#' or 's' => 1, 'b' or 'f' => -1, _ => 0 };
            if (offset == 0) break;
            chroma += offset;
        }
        int octave = defaultOctave;
        if (i < name.Length)
        {
            if (name[i..] != "-" && (name[i] == '+' || !int.TryParse(name.AsSpan(i), System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out octave))) return false;
        }
        midi = (octave + 1) * 12 + chroma;
        return true;
    }

    public static bool IsNote(string name) => TryToMidi(name, out _);

    public static int ToMidi(string name, int defaultOctave = 3) =>
        TryToMidi(name, out int midi, defaultOctave) ? midi : throw new FormatException($"not a note: \"{name}\"");

    public static double MidiToFrequency(double midi) => Math.Pow(2, (midi - 69) / 12) * 440;
    public static double FrequencyToMidi(double frequency) => 12 * Math.Log2(frequency / 440) + 69;
}
