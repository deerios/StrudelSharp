using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StrudelSharp.Tonal;

/// <summary>A note name split into its musical parts. <paramref name="Octave"/> is null for names such as "Bb".</summary>
internal readonly partial record struct NoteName(int Step, int Alteration, int? Octave)
{
    private static readonly int[] Semitones = [0, 2, 4, 5, 7, 9, 11];

    [GeneratedRegex(@"^([a-gA-G])(#+|b+|x+|)(-?\d+|)$")]
    private static partial Regex Pattern();

    public static NoteName? TryParse(string text)
    {
        var match = Pattern().Match(text);
        if (!match.Success) return null;
        string accidentals = match.Groups[2].Value.Replace("x", "##");
        return new(
            (char.ToUpperInvariant(text[0]) - 'A' + 5) % 7,
            accidentals.StartsWith('b') ? -accidentals.Length : accidentals.Length,
            match.Groups[3].Length > 0 ? int.Parse(match.Groups[3].Value) : null);
    }

    public static NoteName Parse(string text) => TryParse(text) ?? throw new FormatException($"not a note: \"{text}\"");

    public string PitchClass => "CDEFGAB"[Step] + new string(Alteration < 0 ? 'b' : '#', Math.Abs(Alteration));
    public int Chroma => ((Semitones[Step] + Alteration) % 12 + 12) % 12;
    public int Midi => Semitones[Step] + Alteration + 12 * ((Octave ?? 3) + 1);

    public NoteName Transpose(Interval interval)
    {
        int steps = Step + interval.Steps, octaves = (int)Math.Floor(steps / 7.0), step = steps - octaves * 7;
        int alteration = Semitones[Step] + Alteration + interval.Semitones - Semitones[step] - 12 * octaves;
        return new(step, alteration, Octave + octaves);
    }

    public override string ToString() => PitchClass + Octave;
}

/// <summary>An interval such as "3M" or "-5P", as a number of note letters and a number of semitones.</summary>
internal readonly partial record struct Interval(int Steps, int Semitones)
{
    private static readonly int[] Sizes = [0, 2, 4, 5, 7, 9, 11];
    private static readonly int[] StepsBySemitone = [0, 1, 1, 2, 2, 3, 4, 4, 5, 5, 6, 6];

    [GeneratedRegex(@"^(?:(?<n>[-+]?\d+)(?<q>d+|m|M|P|A+)|(?<q>d+|m|M|P|A+)(?<n>[-+]?\d+))$")]
    private static partial Regex Pattern();

    public static Interval? TryParse(string text)
    {
        var match = Pattern().Match(text);
        if (!match.Success || int.Parse(match.Groups["n"].Value) is not (not 0 and var number)) return null;
        string quality = match.Groups["q"].Value;
        int steps = Math.Abs(number) - 1, sign = Math.Sign(number);
        bool perfect = (steps % 7) is 0 or 3 or 4;
        if (perfect ? quality is "m" or "M" : quality == "P") return null;
        int alteration = quality[0] switch
        {
            'A' => quality.Length,
            'd' => perfect ? -quality.Length : -quality.Length - 1,
            'm' => -1,
            _ => 0,
        };
        return new(sign * steps, sign * (Sizes[steps % 7] + alteration + 12 * (steps / 7)));
    }

    public static Interval Parse(string text) => TryParse(text) ?? throw new FormatException($"not an interval: \"{text}\"");

    public static Interval FromSemitones(int semitones)
    {
        int n = Math.Abs(semitones), sign = semitones < 0 ? -1 : 1;
        return new(sign * (StepsBySemitone[n % 12] + 7 * (n / 12)), semitones);
    }

    public Interval AddOctaves(int octaves) => new(Steps + 7 * octaves, Semitones + 12 * octaves);
}

/// <summary>A scale such as "C:minor" or "F#4:major pentatonic".</summary>
internal sealed record ScaleInfo(NoteName? Tonic, Interval[] Intervals)
{
    private static readonly Dictionary<string, Interval[]> Types = LoadTypes();
    private static readonly Dictionary<string, ScaleInfo> Cache = [];

    private sealed record ScaleEntry(string[] Names, string[] Intervals);

    private static Dictionary<string, Interval[]> LoadTypes()
    {
        var types = new Dictionary<string, Interval[]>();
        foreach (var entry in TonalData.Load<ScaleEntry[]>("scales.json"))
            foreach (var name in entry.Names)
                types.TryAdd(name, Array.ConvertAll(entry.Intervals, Interval.Parse));
        return types;
    }

    public static ScaleInfo Get(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var scale)) return scale;
            string text = name.Replace(':', ' ').Trim();
            int space = text.IndexOf(' ');
            var tonic = space < 0 ? NoteName.TryParse(text) : NoteName.TryParse(text[..space]);
            if (tonic is not null && space < 0)
                throw new FormatException($"Scale name \"{name}\" is incomplete. Add the type of scale, for example \"{name}:major\"");
            string type = tonic is null ? text : text[(space + 1)..];
            if (!Types.TryGetValue(type.ToLowerInvariant(), out var intervals)) throw new FormatException($"Invalid scale name \"{name}\"");
            return Cache[name] = new(tonic, intervals);
        }
    }

    private NoteName Root => Tonic ?? new(0, 0, null);

    /// <summary>The note at a step of the scale, where step 0 is the tonic. Octave 3 unless the tonic names one.</summary>
    public NoteName NoteAt(int step)
    {
        int octave = (int)Math.Floor((double)step / Intervals.Length);
        return (Root with { Octave = Root.Octave ?? 3 }).Transpose(Intervals[step - octave * Intervals.Length].AddOctaves(octave));
    }

    /// <summary>The scale note closest to a MIDI number; the higher one when two are equally close.</summary>
    public NoteName Nearest(double midi)
    {
        var root = Root with { Octave = 0 };
        int octaves = (int)Math.Floor((midi - root.Midi) / 12);
        return Intervals.Append(new(7, 12)).Select(i => root.Transpose(i.AddOctaves(octaves)))
            .Reverse().MinBy(note => Math.Abs(note.Midi - midi));
    }

    /// <summary>Moves a scale note up or down by a number of scale steps.</summary>
    public NoteName Offset(NoteName note, int offset)
    {
        var root = Root;
        int index = Array.FindIndex(Intervals, i => root.Transpose(i).PitchClass == note.PitchClass);
        if (index < 0) throw new InvalidOperationException($"note \"{note}\" is not in the scale");
        int target = index + offset, octaves = (int)Math.Floor((double)target / Intervals.Length);
        // work relative to the note itself, so its octave is kept
        var from = Intervals[index];
        var to = Intervals[target - octaves * Intervals.Length].AddOctaves(octaves);
        return (note with { Octave = note.Octave ?? 3 }).Transpose(new(to.Steps - from.Steps, to.Semitones - from.Semitones));
    }

    /// <summary>MIDI number of a step, counted from the scale note closest to the anchor.</summary>
    public int StepFromAnchor(int step, int anchor)
    {
        int distance = (int)Values.Mod(anchor - (Root with { Octave = Root.Octave ?? 3 }).Midi, 12), zero = 0;
        for (int i = 1; i < Intervals.Length; i++)
            if (Math.Abs(Intervals[i].Semitones - distance) < Math.Abs(Intervals[zero].Semitones - distance)) zero = i;
        step += zero;
        int octave = (int)Math.Floor((double)step / Intervals.Length);
        return Intervals[step - octave * Intervals.Length].Semitones + anchor - distance + octave * 12;
    }
}

internal static class TonalData
{
    public static T Load<T>(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file)!;
        return JsonSerializer.Deserialize<T>(stream, JsonSerializerOptions.Web)!;
    }
}
