using System.Text.RegularExpressions;

namespace StrudelSharp.Tonal;

/// <summary>Which note of a chord is lined up with the anchor note.</summary>
public enum VoicingMode
{
    /// <summary>The top note is at or below the anchor.</summary>
    Below,
    /// <summary>Like <see cref="Below"/>, but leaves out the anchor note itself.</summary>
    Duck,
    /// <summary>The bottom note is at or above the anchor.</summary>
    Above,
    /// <summary>The first voicing, with its bottom note at or above the anchor.</summary>
    Root,
}

/// <summary>Collections of ways to play each chord symbol. Every voicing is a list of intervals, like "3m 5P 7m".</summary>
public static partial class Voicings
{
    private sealed record Dictionary(Dictionary<string, string[]> Chords, VoicingMode Mode, string Anchor, string Low = "D3", string High = "A4");

    private static readonly Dictionary<string, Dictionary> All = CreateAll();

    private static Dictionary<string, Dictionary> CreateAll()
    {
        var ireal = TonalData.Load<Dictionary<string, Dictionary<string, string[]>>>("voicings.json");
        Dictionary<string, string[]> triads = new()
        {
            [""] = ["1P 3M 5P", "3M 5P 8P", "5P 8P 10M"], ["M"] = ["1P 3M 5P", "3M 5P 8P", "5P 8P 10M"],
            ["m"] = ["1P 3m 5P", "3m 5P 8P", "5P 8P 10m"], ["o"] = ["1P 3m 5d", "3m 5d 8P", "5d 8P 10m"],
            ["aug"] = ["1P 3m 5A", "3m 5A 8P", "5A 8P 10m"],
        };
        Dictionary<string, string[]> lefthand = new()
        {
            ["m7"] = ["3m 5P 7m 9M", "7m 9M 10m 12P"], ["7"] = ["3M 6M 7m 9M", "7m 9M 10M 13M"],
            ["^7"] = ["3M 5P 7M 9M", "7M 9M 10M 12P"], ["69"] = ["3M 5P 6A 9M"], ["m7b5"] = ["3m 5d 7m 8P", "7m 8P 10m 12d"],
            ["7b9"] = ["3M 6m 7m 9m", "7m 9m 10M 13m"], ["7b13"] = ["3M 6m 7m 9m", "7m 9m 10M 13m"],
            ["o7"] = ["1P 3m 5d 6M", "5d 6M 8P 10m"], ["7#11"] = ["7m 9M 11A 13A"], ["7#9"] = ["3M 7m 9A"],
            ["mM7"] = ["3m 5P 7M 9M", "7M 9M 10m 12P"], ["m6"] = ["3m 5P 6M 9M", "6M 9M 10m 12P"],
        };
        string[] minor = ["3m 7m", "7m 10m"], dominant = ["3M 7m", "7m 10M"], major = ["3M 7M", "7M 10M"], sixth = ["3m 6M", "6M 10m"];
        Dictionary<string, string[]> guidetones = new()
        {
            ["m7"] = minor, ["m9"] = minor, ["m7b5"] = minor, ["7"] = dominant, ["7b9"] = dominant, ["7b13"] = dominant,
            ["7#11"] = dominant, ["7#9"] = dominant, ["^7"] = major, ["^9"] = major, ["69"] = ["3M 6M"], ["6"] = ["3M 6M", "6M 10M"],
            ["o7"] = sixth, ["m6"] = sixth, ["mM7"] = ["3m 7M", "7M 10m"],
        };
        return new()
        {
            ["ireal"] = new(ireal["ireal"], VoicingMode.Below, "c5"),
            ["ireal-ext"] = new(ireal["ireal-ext"], VoicingMode.Below, "c5"),
            ["triads"] = new(triads, VoicingMode.Below, "a4"),
            ["lefthand"] = new(lefthand, VoicingMode.Below, "a4", Low: "F3"),
            ["guidetones"] = new(guidetones, VoicingMode.Above, "a4"),
            ["legacy"] = new(new(triads.Concat(lefthand)), VoicingMode.Below, "a4"),
        };
    }

    /// <summary>Adds a dictionary that can be chosen with <c>.Dict("name")</c>. Keys are chord symbols without the root, like "m7".</summary>
    public static void Register(string name, Dictionary<string, string[]> chords, VoicingMode mode = VoicingMode.Below, string anchor = "c5") =>
        All[name] = new(chords, mode, anchor);

    /// <summary>The dictionary for chords that do not name one.</summary>
    public static string Default { get; set; } = "ireal";

    /// <summary>Sets the lowest and the highest note that <see cref="Pattern.Voicings"/> may use from a dictionary, by default D3 and A4.</summary>
    public static void SetRange(string name, string low, string high) => All[name] = Find(name) with { Low = low, High = high };

    private static Dictionary Find(string name) =>
        All.TryGetValue(name, out var dictionary) ? dictionary : throw new KeyNotFoundException($"unknown voicing dictionary \"{name}\"");

    private static (NoteName Root, string[] Voicings) FindChord(string chord, Dictionary dictionary) =>
        ChordPattern().Match(chord) is { Success: true } match && dictionary.Chords.TryGetValue(match.Groups[2].Value, out var voicings)
            ? (NoteName.Parse(match.Groups[1].Value), voicings)
            : throw new FormatException($"unknown chord \"{chord}\"");

    /// <summary>The voicing in the range of the dictionary whose top note is closest to that of the last one. Empty when none fits.</summary>
    internal static NoteName[] Closest(string chord, string dictionaryName, NoteName[]? last)
    {
        var dictionary = Find(dictionaryName);
        var (root, options) = FindChord(chord, dictionary);
        int low = Notes.ToMidi(dictionary.Low), high = Notes.ToMidi(dictionary.High);
        var voicings = new List<NoteName[]>();
        foreach (var option in options)
        {
            var intervals = Array.ConvertAll(option.Split(' '), Interval.Parse);
            var bottom = (root with { Octave = 0 }).Transpose(intervals[0]);
            for (var octave = Interval.FromSemitones(12); bottom.Midi <= high; bottom = bottom.Transpose(octave))
            {
                var notes = Array.ConvertAll(intervals, i => bottom.Transpose(new(i.Steps - intervals[0].Steps, i.Semitones - intervals[0].Semitones)));
                if (bottom.Midi >= low && notes[^1].Midi <= high) voicings.Add(notes);
            }
        }
        return voicings.Count == 0 ? [] : last is not { Length: > 0 } ? voicings[0] : voicings.MinBy(v => Math.Abs(v[^1].Midi - last[^1].Midi))!;
    }

    [GeneratedRegex("^([A-G][b#]*)([^/]*)/?([A-G][b#]*)?$")]
    private static partial Regex ChordPattern();

    private static readonly string[] Names = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];

    /// <summary>The notes for a control map with a chord, and optionally n, anchor, mode, offset, octaves and dictionary.</summary>
    internal static object?[] Render(ControlMap controls)
    {
        string chord = controls["chord"] as string ?? throw new FormatException("no chord to voice");
        var dictionary = Find(controls["dictionary"] as string ?? Default);
        var (rootNote, options) = FindChord(chord, dictionary);
        int root = rootNote.Chroma;
        int anchor = controls["anchor"] switch
        {
            null => Notes.ToMidi(dictionary.Anchor, 4),
            string name => Notes.ToMidi(name, 4),
            var number => (int)Values.ToNumber(number),
        };
        var mode = controls["mode"] is string text ? Enum.Parse<VoicingMode>(text, ignoreCase: true) : dictionary.Mode;
        int offset = controls["offset"] is { } o ? Values.ToInt(o) : 0;

        var voicings = Array.ConvertAll(options, v => Array.ConvertAll(v.Split(' '), i => Interval.Parse(i).Semitones));
        bool fromTop = mode is VoicingMode.Below or VoicingMode.Duck;
        int Target(int[] voicing) => fromTop ? voicing[^1] : voicing[0];
        // how far the note that is lined up ends up from the anchor
        var distances = Array.ConvertAll(voicings, v => (int)Values.Mod((anchor - Target(v) - root) * (fromTop ? 1 : -1), 12));
        int best = mode == VoicingMode.Root ? 0 : Array.IndexOf(distances, distances.Min());
        int index = (int)Values.Mod(best + offset, voicings.Length);
        int octave = (int)Math.Ceiling((double)offset / voicings.Length) * 12;
        int target = anchor - distances[index] * (fromTop ? 1 : -1) + octave;
        var notes = Array.ConvertAll(voicings[index], v => target - Target(voicings[index]) + v);
        if (mode == VoicingMode.Duck) notes = Array.FindAll(notes, note => note != anchor);

        if (controls["n"] is { } n)
        {
            int step = Values.ToInt(n), turns = (int)Math.Floor((double)step / notes.Length);
            int octaves = controls["octaves"] is { } x ? Values.ToInt(x) : 1;
            return [(double)notes[step - turns * notes.Length] + turns * octaves * 12];
        }
        return Array.ConvertAll(notes, midi => (object?)(Names[(midi % 12 + 12) % 12] + (int)(Math.Floor(midi / 12.0) - 1)));
    }

    internal static string RootOf(string chord) => ChordPattern().Match(chord) is { Success: true } match
        ? match.Groups[1].Value
        : throw new FormatException($"unknown chord \"{chord}\"");
}
