using System.Globalization;
using static StrudelSharp.Values;

namespace StrudelSharp;

/// <summary>Patterns to pick from by name or by position.</summary>
public sealed class Lookup : System.Collections.IEnumerable
{
    private readonly Dictionary<string, Pattern> _byName = [];
    private readonly List<Pattern>? _byIndex;

    public Lookup() { }
    private Lookup(IEnumerable<Arg> items) => _byIndex = [.. items.Select(x => x.Pattern)];

    /// <summary>Adds a named pattern: <c>new() { ["a"] = "c3 e3" }</c>.</summary>
    public Arg this[string name] { set => _byName[name] = value.Pattern; }

    public static implicit operator Lookup(Arg[] items) => new(items);
    public static implicit operator Lookup(string[] items) => new(items.Select(x => (Arg)x));

    internal Pattern Find(object? key, bool wrap)
    {
        if (_byIndex is not null)
        {
            if (_byIndex.Count == 0) return Strudel.Silence;
            double index = Round(ToNumber(key));
            return _byIndex[(int)(wrap ? Values.Mod(index, _byIndex.Count) : Math.Clamp(index, 0, _byIndex.Count - 1))];
        }
        string name = key is double d ? d.ToString("R", CultureInfo.InvariantCulture) : key?.ToString() ?? "";
        return _byName.TryGetValue(name, out var pattern)
            ? pattern
            : throw new KeyNotFoundException($"there is no pattern named \"{name}\" to pick (known: {string.Join(", ", _byName.Keys)})");
    }

    public System.Collections.IEnumerator GetEnumerator() => _byName.GetEnumerator();
}

public sealed partial class Pattern
{
    private Pattern PickFrom(Lookup lookup, bool wrap) => WithValue(key => lookup.Find(key, wrap));

    /// <summary>
    /// Uses this pattern's values as names or indices into <paramref name="lookup"/>. Picked patterns keep their own timing.
    /// Indices outside the list are limited to its ends, or start over when <paramref name="wrap"/> is set.
    /// </summary>
    public Pattern Pick(Lookup lookup, bool wrap = false) => PickFrom(lookup, wrap).InnerJoin();
    /// <summary>Like <see cref="Pick"/>, but takes event times from this pattern.</summary>
    public Pattern PickOut(Lookup lookup, bool wrap = false) => PickFrom(lookup, wrap).OuterJoin();
    /// <summary>Like <see cref="Pick"/>, but restarts the picked pattern at each event.</summary>
    public Pattern PickRestart(Lookup lookup, bool wrap = false) => PickFrom(lookup, wrap).RestartJoin();
    /// <summary>Like <see cref="Pick"/>, but restarts the cycle of the picked pattern at each event.</summary>
    public Pattern PickReset(Lookup lookup, bool wrap = false) => PickFrom(lookup, wrap).ResetJoin();
    /// <summary>Like <see cref="Pick"/>, but squeezes a cycle of the picked pattern into each event.</summary>
    public Pattern Inhabit(Lookup lookup, bool wrap = false) => PickFrom(lookup, wrap).SqueezeJoin();
}
