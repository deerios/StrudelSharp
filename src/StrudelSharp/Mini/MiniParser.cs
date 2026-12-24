using System.Globalization;

namespace StrudelSharp.Mini;

internal enum Layout { Sequence, Stack, RandomChoice, Feet, Polymeter, SlowSequence }

internal abstract record Node;
/// <summary>A word or number; <paramref name="Start"/> and <paramref name="End"/> are its position in the text.</summary>
internal sealed record Atom(string Text, int Start, int End) : Node;
internal sealed record Group(Layout Layout, List<Node> Children) : Node
{
    public int Seed { get; init; }
    /// <summary>Marked with ^: this group decides the step count of the whole pattern.</summary>
    public bool CountsSteps { get; init; }
    public Node? StepsPerCycle { get; set; }
}
internal sealed record Element(Node Source) : Node
{
    public double Weight { get; set; } = 1;
    public double Repeats { get; set; } = 1;
    public List<Modifier> Modifiers { get; } = [];
}

internal abstract record Modifier;
internal sealed record FastModifier(Node Amount) : Modifier;
internal sealed record SlowModifier(Node Amount) : Modifier;
internal sealed record ReplicateModifier(double Amount) : Modifier;
internal sealed record EuclidModifier(Node Pulses, Node Steps, Node? Rotation) : Modifier;
internal sealed record DegradeModifier(double Amount, int Seed) : Modifier;
internal sealed record TailModifier(Node Item) : Modifier;
internal sealed record RangeModifier(Node End) : Modifier;

/// <summary>Thrown when mini-notation can't be read.</summary>
public sealed class MiniNotationException(string message, string text, int position)
    : FormatException($"{message} at position {position + 1} of \"{text}\"")
{
    /// <summary>Index of the problem in the text.</summary>
    public int Position { get; } = position;
}

/// <summary>Reads mini-notation into a tree, following the grammar of Strudel's krill.pegjs.</summary>
internal sealed class MiniParser(string text)
{
    private int _pos;
    private int _seed; // every random element gets its own number, so they don't all make the same choices

    public Node Parse()
    {
        var result = ParseGroup();
        SkipSpace();
        if (_pos < text.Length) throw Error($"unexpected '{text[_pos]}'");
        return result;
    }

    private MiniNotationException Error(string message) => new(message, text, _pos);

    private char Peek => _pos < text.Length ? text[_pos] : '\0';

    private void SkipSpace()
    {
        while (Peek is ' ' or '\n' or '\r' or '\t' or '\u00a0') _pos++;
    }

    private bool TryTake(char c)
    {
        if (Peek != c || _pos >= text.Length) return false;
        _pos++;
        return true;
    }

    private void Expect(char c)
    {
        SkipSpace();
        if (!TryTake(c)) throw Error(_pos < text.Length ? $"expected '{c}' but found '{text[_pos]}'" : $"missing '{c}'");
    }

    /// <summary>Sequences separated by ',' (together), '|' (random choice) or '.' (one after another).</summary>
    private Node ParseGroup()
    {
        var first = ParseSequence();
        SkipSpace();
        char separator = Peek;
        if (separator is not (',' or '|' or '.')) return first;
        var children = new List<Node> { first };
        while (true)
        {
            SkipSpace();
            if (!TryTake(separator)) break;
            children.Add(ParseSequence());
        }
        return separator switch
        {
            ',' => new Group(Layout.Stack, children),
            '|' => new Group(Layout.RandomChoice, children) { Seed = _seed++ },
            _ => new Group(Layout.Feet, children) { Seed = _seed++ },
        };
    }

    private Group ParsePolymeter()
    {
        var children = new List<Node> { ParseSequence() };
        SkipSpace();
        while (TryTake(','))
        {
            children.Add(ParseSequence());
            SkipSpace();
        }
        return new(Layout.Polymeter, children);
    }

    private Group ParseSequence()
    {
        bool countsSteps = TryTake('^');
        var children = new List<Node>();
        while (TryParseSlice() is { } slice) children.Add(ParseModifiers(slice));
        if (children.Count == 0) throw Error(_pos < text.Length ? $"expected a sound, note or group but found '{text[_pos]}'" : "expected a sound, note or group");
        return new(Layout.Sequence, children) { CountsSteps = countsSteps };
    }

    private Node ParseSlice() => TryParseSlice() ?? throw Error("expected a value");

    private Node? TryParseSlice()
    {
        SkipSpace();
        Node result;
        switch (Peek)
        {
            case '[':
                _pos++;
                result = ParseGroup();
                Expect(']');
                break;
            case '<':
                _pos++;
                result = ParsePolymeter() with { Layout = Layout.SlowSequence };
                Expect('>');
                break;
            case '{':
                _pos++;
                var polymeter = ParsePolymeter();
                Expect('}');
                if (TryTake('%')) polymeter.StepsPerCycle = ParseSlice();
                result = polymeter;
                break;
            default:
                int start = _pos;
                while (_pos < text.Length && (char.IsLetter(text[_pos]) || text[_pos] is >= '0' and <= '9' or '~' or '-' or '#' or '.' or '^' or '_')) _pos++;
                string word = text[start.._pos];
                if (word is "" or "." or "_")
                {
                    _pos = start;
                    return null;
                }
                result = new Atom(word, start, _pos);
                break;
        }
        SkipSpace();
        return result;
    }

    private Element ParseModifiers(Node slice)
    {
        var element = new Element(slice);
        while (true)
        {
            int start = _pos;
            SkipSpace();
            switch (Peek)
            {
                case '@' or '_':
                    _pos++;
                    element.Weight += (TryParseNumber() ?? 2) - 1;
                    continue;
                case '!':
                    _pos++;
                    element.Repeats += (TryParseNumber() ?? 2) - 1;
                    element.Weight = element.Repeats;
                    element.Modifiers.RemoveAll(m => m is ReplicateModifier);
                    element.Modifiers.Add(new ReplicateModifier(element.Repeats));
                    continue;
                case '(':
                    _pos++;
                    var pulses = ParseModifiers(ParseSlice());
                    Expect(',');
                    var steps = ParseModifiers(ParseSlice());
                    SkipSpace();
                    TryTake(',');
                    var rotation = TryParseSlice() is { } r ? ParseModifiers(r) : null;
                    Expect(')');
                    element.Modifiers.Add(new EuclidModifier(pulses, steps, rotation));
                    continue;
                case '/':
                    _pos++;
                    element.Modifiers.Add(new SlowModifier(ParseSlice()));
                    continue;
                case '*':
                    _pos++;
                    element.Modifiers.Add(new FastModifier(ParseSlice()));
                    continue;
                case '?':
                    _pos++;
                    element.Modifiers.Add(new DegradeModifier(TryParseNumber() ?? 0.5, _seed++));
                    continue;
                case ':':
                    _pos++;
                    element.Modifiers.Add(new TailModifier(ParseSlice()));
                    continue;
                case '.' when _pos + 1 < text.Length && text[_pos + 1] == '.':
                    _pos += 2;
                    element.Modifiers.Add(new RangeModifier(ParseSlice()));
                    continue;
                default:
                    _pos = start;
                    return element;
            }
        }
    }

    private double? TryParseNumber()
    {
        int i = _pos;
        int Digits() { int start = i; while (i < text.Length && char.IsAsciiDigit(text[i])) i++; return i - start; }
        if (i < text.Length && text[i] == '-') i++;
        // a leading 0 stands alone: "007" is read as 0
        if (i < text.Length && text[i] == '0') i++;
        else if (Digits() == 0) return null;
        int end = i;
        if (i < text.Length && text[i] == '.')
        {
            i++;
            if (Digits() > 0) end = i;
        }
        i = end;
        if (i < text.Length && text[i] is ('e' or 'E'))
        {
            i++;
            if (i < text.Length && text[i] is ('-' or '+')) i++;
            if (Digits() > 0) end = i;
        }
        double value = double.Parse(text.AsSpan(_pos, end - _pos), NumberStyles.Float, CultureInfo.InvariantCulture);
        _pos = end;
        return value;
    }
}
