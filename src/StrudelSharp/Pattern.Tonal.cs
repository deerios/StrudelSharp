using StrudelSharp.Tonal;
using static StrudelSharp.Values;

namespace StrudelSharp;

public sealed partial class Pattern
{
    /// <summary>
    /// Reads numbers as steps of a scale, for example <c>N("0 2 4").Scale("C:minor")</c>. Note names move to the closest scale note.
    /// </summary>
    public Pattern Scale(Arg scale) => Patternify(scale, s =>
    {
        string name = string.Join(' ', ToList(s));
        var info = ScaleInfo.Get(name);
        return WithHap(hap =>
        {
            var map = hap.Value as ControlMap;
            var step = map is null ? hap.Value : map["note"] ?? map["n"] ?? map["value"];
            object note;
            if (step is string text && NoteName.TryParse(text) is not null)
                note = info.Nearest(ToNumber(step)).ToString();
            else
            {
                var (number, accidentals) = SplitStep(step);
                if (map?["anchor"] is { } anchor)
                    note = (double)info.StepFromAnchor(number, anchor is string a ? Notes.ToMidi(a) : ToInt(anchor)) + accidentals;
                else
                {
                    var name = info.NoteAt(number);
                    note = (accidentals == 0 ? name : name.Transpose(Interval.FromSemitones(accidentals))).ToString();
                }
            }
            return hap with
            {
                Value = map is null ? note : map.Without("note", "n", "value").With("note", note),
                Context = hap.Context with { Scale = name },
            };
        });
    }).WithStepCount(StepCount);

    /// <summary>Splits steps such as "2#" into the number and the semitones to add.</summary>
    private static (int Step, int Accidentals) SplitStep(object? step)
    {
        if (step is not string text || TryParseNumber(text, out _)) return ((int)Math.Ceiling(ToNumber(step)), 0);
        string number = text.TrimEnd('#', 's', 'b', 'f');
        if (!int.TryParse(number, out int value))
            throw new FormatException($"invalid scale step \"{text}\", expected a number that may end in # or b");
        return (value, text[number.Length..].Sum(c => c is '#' or 's' ? 1 : -1));
    }

    /// <summary>Moves notes by a number of semitones or by an interval such as "3M".</summary>
    public Pattern Transpose(Arg amount) => Patternify(amount, by => WithHap(hap =>
    {
        var map = hap.Value as ControlMap;
        var note = map?["note"] ?? hap.Value;
        object moved;
        if (note is double midi)
            moved = midi + (TryParseInterval(by) is { } interval ? interval.Semitones : ToNumber(by));
        else if (note is string text && NoteName.TryParse(text) is { } name)
            moved = name.Transpose(TryParseInterval(by) ?? Interval.FromSemitones(ToInt(by))).ToString();
        else
            return hap;
        return hap with { Value = map is null ? moved : map.With("note", moved) };
    }));

    private static Interval? TryParseInterval(object? value) => value is string text ? Interval.TryParse(text) : null;

    /// <summary>Moves notes by steps of the scale set with <see cref="Scale"/>.</summary>
    public Pattern ScaleTranspose(Arg steps) => Patternify(steps, by => WithHap(hap =>
    {
        var map = hap.Value as ControlMap;
        if (hap.Context.Scale is not { } scale) throw new InvalidOperationException("ScaleTranspose only works after Scale");
        if ((map is null ? hap.Value : map["note"]) is not string note) throw new InvalidOperationException("ScaleTranspose only works on notes");
        string moved = ScaleInfo.Get(scale).Offset(NoteName.Parse(note), ToInt(by)).ToString();
        return hap with { Value = map is null ? moved : map.With("note", moved) };
    }));

    /// <summary>
    /// Plays chord symbols: <c>Chord("C^7 Am7").Voicing()</c>. Set <c>Dict</c>, <c>Anchor</c>, <c>Mode</c> and <c>Offset</c> to change
    /// how they are laid out, and <c>N</c> to play single notes of the chord.
    /// </summary>
    public Pattern Voicing() => WithValue(value =>
    {
        var map = value as ControlMap ?? ControlMap.Of("chord", value);
        var rest = map.Without("dictionary", "chord", "anchor", "offset", "mode", "n", "octaves");
        return Strudel.Stack([.. Tonal.Voicings.Render(map).Select(note =>
            (Arg)CreatePure(ControlMap.Of("note", note).Union(rest, (_, b) => b)))]);
    }).OuterJoin();

    /// <summary>The root notes of chord symbols, in the given octave.</summary>
    public Pattern RootNotes(Arg octave) => Patternify(octave, o => WithValue(value =>
    {
        var map = value as ControlMap;
        string note = Tonal.Voicings.RootOf((string)(map?["chord"] ?? value)!) + ToInt(o);
        return map is null ? note : ControlMap.Of("note", note);
    }));

    /// <summary>
    /// Plays plain chord symbols close to the chord before: <c>M("&lt;C^7 Am7&gt;").Voicings("lefthand").Note()</c>.
    /// <see cref="Voicing"/> can do more, and does not depend on the order in which the cycles are asked for.
    /// </summary>
    public Pattern Voicings(Arg dictionary)
    {
        NoteName[]? last = null;
        return Patternify(dictionary, name => WithValue(chord =>
        {
            var notes = Tonal.Voicings.Closest((string)chord!, (string)name!, last);
            if (notes.Length > 0) last = notes;
            return Strudel.Stack([.. notes.Select(n => (Arg)CreatePure(n.ToString()))]);
        }).OuterJoin()).WithStepCount(null);
    }

    /// <summary>
    /// Reads numbers as steps of a scale that divides the octave into equal parts, for example <c>N("0 2 4").EdoScale("C3:LLsLLLs:3:1")</c>:
    /// the root, the order of large, medium (M) and small steps, and the sizes of the large and the small ones. Sets <c>freq</c>, and
    /// <c>degree</c>, <c>root</c> and <c>edo</c> for information. Plain numbers become notes.
    /// </summary>
    public Pattern EdoScale(Arg scale) => Patternify(scale, definition =>
    {
        var parts = ToList(definition);
        if (parts is not [string rootName, string sequence, _, _, ..]) throw new FormatException($"expected a scale like \"C3:LLsLLLs:2:1\", but found {Format(definition)}");
        double large = ToNumber(parts[2]), small = ToNumber(parts[3]), root = Notes.MidiToFrequency(Notes.ToMidi(rootName)), edo = 0;
        var positions = new List<double>();
        foreach (char size in sequence)
        {
            positions.Add(edo);
            edo += size is 'L' or 'M' ? large : small;
        }
        return WithValue(value =>
        {
            var map = value as ControlMap;
            var n = map is null ? value : map["n"];
            if (n is string text && !TryParseNumber(text, out _) && Notes.IsNote(text)) return map is null ? n : map.Without("n").With("note", n);
            int step = (int)Values.Round(ToNumber(n)), octave = (int)Math.Floor((double)step / positions.Count), degree = step - octave * positions.Count;
            double frequency = root * Math.Pow(2, octave + positions[degree] / edo);
            return map is null
                ? Math.Round(Notes.FrequencyToMidi(frequency), 4)
                : map.Without("n").With("degree", degree + 1.0).With("root", Math.Round(root, 4)).With("freq", Math.Round(frequency, 3)).With("edo", edo);
        });
    }).WithStepCount(StepCount);
}
