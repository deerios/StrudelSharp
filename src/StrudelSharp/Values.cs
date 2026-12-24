using System.Collections;
using System.Globalization;
using System.Text;

namespace StrudelSharp;

/// <summary>
/// The named parameters of a sound event, in insertion order. Patterns share instances, so it never changes after creation.
/// </summary>
public sealed class ControlMap : IEnumerable<KeyValuePair<string, object?>>
{
    public static readonly ControlMap Empty = new([]);

    private readonly KeyValuePair<string, object?>[] _items;

    private ControlMap(KeyValuePair<string, object?>[] items) => _items = items;

    public static ControlMap Of(string key, object? value) => new([new(key, value)]);

    public static ControlMap From(IEnumerable<KeyValuePair<string, object?>> items)
    {
        var map = Empty;
        foreach (var (key, value) in items) map = map.With(key, value);
        return map;
    }

    public int Count => _items.Length;
    public bool ContainsKey(string key) => IndexOf(key) >= 0;

    /// <summary>The value of a control, or null when it isn't set.</summary>
    public object? this[string key] => IndexOf(key) is >= 0 and var i ? _items[i].Value : null;

    public ControlMap With(string key, object? value)
    {
        int i = IndexOf(key);
        var items = new KeyValuePair<string, object?>[i < 0 ? _items.Length + 1 : _items.Length];
        _items.CopyTo(items, 0);
        items[i < 0 ? ^1 : i] = new(key, value);
        return new(items);
    }

    public ControlMap Without(params ReadOnlySpan<string> keys)
    {
        var items = new List<KeyValuePair<string, object?>>(_items.Length);
        foreach (var item in _items)
            if (!keys.Contains(item.Key)) items.Add(item);
        return items.Count == _items.Length ? this : new([.. items]);
    }

    /// <summary>All controls of both maps; <paramref name="combine"/> decides the value of controls in both.</summary>
    public ControlMap Union(ControlMap other, Func<object?, object?, object?> combine)
    {
        var items = new List<KeyValuePair<string, object?>>(_items.Length + other._items.Length);
        foreach (var (key, value) in _items)
            items.Add(new(key, other.IndexOf(key) is >= 0 and var i ? combine(value, other._items[i].Value) : value));
        foreach (var item in other._items)
            if (IndexOf(item.Key) < 0) items.Add(item);
        return new([.. items]);
    }

    private int IndexOf(string key)
    {
        for (int i = 0; i < _items.Length; i++)
            if (_items[i].Key == key) return i;
        return -1;
    }

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _items.AsEnumerable().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public override string ToString() => Values.Format(this);
}

/// <summary>
/// Conversions between event values. A value is a double, string, bool, <see cref="Fraction"/>, object?[] (from "a:b"),
/// <see cref="ControlMap"/> or null.
/// </summary>
public static class Values
{
    /// <summary>Turns other number types into double, so patterns only ever hold the types listed above.</summary>
    public static object? Normalize(object? value) => value switch
    {
        int or long or float or short or byte or uint or decimal => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        double[] a => a.Select(x => (object?)x).ToArray(),
        int[] a => a.Select(x => (object?)(double)x).ToArray(),
        string[] a => a.Cast<object?>().ToArray(),
        _ => value,
    };

    public static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        double d => d != 0 && !double.IsNaN(d),
        string s => s.Length > 0,
        _ => true,
    };

    /// <summary>Parses number literals the way mini-notation atoms are read ("3", ".5", "1e3").</summary>
    public static bool TryParseNumber(string text, out double number)
    {
        text = text.Trim();
        number = 0;
        // double.TryParse also accepts words such as "nan"; those are sound names here
        return text.Length > 0 && (char.IsAsciiDigit(text[0]) || text[0] is '-' or '+' or '.')
            && (text.Length < 2 || !char.IsLetter(text[1]) || text[1] is 'e' or 'E')
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>The number in a value; note names give their MIDI number.</summary>
    public static double ToNumber(object? value) => TryToNumber(value, out var number)
        ? number
        : throw new FormatException($"cannot parse as numeral: \"{Format(value)}\"");

    public static bool TryToNumber(object? value, out double number)
    {
        switch (value)
        {
            case double d: number = d; return true;
            case bool b: number = b ? 1 : 0; return true;
            case Fraction f: number = f.ToDouble(); return true;
            case string s when TryParseNumber(s, out number): return true;
            case string s when Notes.TryToMidi(s, out int midi): number = midi; return true;
            case object?[] { Length: 1 } a: return TryToNumber(a[0], out number);
            default: number = double.NaN; return false;
        }
    }

    public static Fraction ToFraction(object? value) => value is Fraction f ? f : Fraction.FromDouble(ToNumber(value));

    internal static int ToInt(object? value) => (int)Math.Floor(ToNumber(value));
    internal static object?[] ToList(object? value) => value as object?[] ?? [value];

    /// <summary>Rounds halves up, like JavaScript.</summary>
    internal static double Round(double x) => Math.Floor(x + 0.5);
    internal static double Mod(double n, double m) => (n % m + m) % m;

    internal static bool AreEqual(object? a, object? b)
    {
        if (a is object?[] x && b is object?[] y) return x.Length == y.Length && x.Zip(y).All(p => AreEqual(p.First, p.Second));
        if (a is ControlMap m && b is ControlMap n)
            return m.Count == n.Count && m.All(kv => n.ContainsKey(kv.Key) && AreEqual(kv.Value, n[kv.Key]));
        if (a is string s && b is string t) return s == t;
        if (a is null || b is null) return a is null && b is null;
        return TryToNumber(a, out var p) && TryToNumber(b, out var q) ? p == q : Equals(a, b);
    }

    /// <summary>Applies an operator to two values, control by control when either one is a <see cref="ControlMap"/>.</summary>
    internal static object? Compose(object? a, object? b, Func<object?, object?, object?> op)
    {
        if (a is not ControlMap && b is not ControlMap) return op(a, b);
        var left = a as ControlMap ?? ControlMap.Of("value", a);
        var right = b as ControlMap ?? ControlMap.Of("value", b);
        // a bare number can't be combined with a control pattern: there is no telling which control is meant
        return right.Count == 1 && right.ContainsKey("value") ? left : left.Union(right, op);
    }

    /// <summary>Writes a value as JSON.</summary>
    public static string Format(object? value)
    {
        var text = new StringBuilder();
        Write(text, value);
        return text.ToString();
    }

    private static void Write(StringBuilder text, object? value)
    {
        switch (value)
        {
            case null: text.Append("null"); break;
            case bool b: text.Append(b ? "true" : "false"); break;
            case double d: text.Append(double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : "null"); break;
            case Fraction f: Write(text, f.ToDouble()); break;
            case object?[] list:
                text.Append('[');
                for (int i = 0; i < list.Length; i++)
                {
                    if (i > 0) text.Append(',');
                    Write(text, list[i]);
                }
                text.Append(']');
                break;
            case ControlMap map:
                text.Append('{');
                bool first = true;
                foreach (var (key, item) in map)
                {
                    if (!first) text.Append(',');
                    first = false;
                    text.Append(System.Text.Json.JsonSerializer.Serialize(key)).Append(':');
                    Write(text, item);
                }
                text.Append('}');
                break;
            default: text.Append(System.Text.Json.JsonSerializer.Serialize(value.ToString())); break;
        }
    }
}
