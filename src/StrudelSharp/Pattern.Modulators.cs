using static StrudelSharp.Values;

namespace StrudelSharp;

/// <summary>
/// The settings of a modulator, by name: <c>new() { ["control"] = "lpf", ["rate"] = "2 4" }</c>. The short names of Strudel work too.
/// </summary>
public sealed class Settings : System.Collections.IEnumerable
{
    private readonly List<(string Name, Pattern Value)> _items = [];

    public Arg this[string name] { set => _items.Add((name, value.Pattern)); }

    /// <summary>The settings under their main names, the control first because the others may depend on it.</summary>
    internal IEnumerable<(string Name, Pattern Value)> Resolve(string type) => _items
        .Select(x => (Name: Find(type, x.Name), x.Value)).OrderBy(x => x.Name != "control");

    public System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();

    // main name, then the aliases
    private static readonly Dictionary<string, string[][]> Names = new()
    {
        ["lfo"] = [["control", "c"], ["subControl", "sc"], ["rate", "r"], ["depth", "dep", "dr"], ["depthabs", "da"], ["dcoffset", "dc"],
            ["shape", "sh"], ["skew", "sk"], ["curve", "cu"], ["sync", "s"], ["retrig", "rt"], ["fxi"]],
        ["env"] = [["control", "c"], ["subControl", "sc"], ["attack", "att", "a"], ["decay", "dec", "d"], ["sustain", "sus", "s"],
            ["release", "rel", "r"], ["depth", "dep", "dr"], ["depthabs", "da"], ["acurve", "ac"], ["dcurve", "dc"], ["rcurve", "rc"], ["fxi"]],
        ["bmod"] = [["bus", "b"], ["control", "c"], ["subControl", "sc"], ["depth", "dep", "dr"], ["depthabs", "da"], ["dc"], ["fxi"]],
    };

    private static string Find(string type, string name) =>
        Names[type].FirstOrDefault(n => n.Contains(name, StringComparer.OrdinalIgnoreCase))?[0]
        ?? throw new ArgumentException($"\"{type}\" has no setting \"{name}\" (known: {string.Join(", ", Names[type].Select(n => n[0]))})");
}

public sealed partial class Pattern
{
    /// <summary>
    /// Moves a control up and down while a note plays. Settings: <c>control</c> (by default the one set just before), <c>rate</c> in Hz
    /// or <c>sync</c> in cycles, <c>depth</c> (relative) or <c>depthabs</c>, <c>dcoffset</c>, <c>shape</c>, <c>skew</c>, <c>curve</c>,
    /// <c>retrig</c>, <c>subControl</c> to move a setting of another modulator, and <c>fxi</c> for an entry of <see cref="FX"/>.
    /// </summary>
    /// <param name="settings">For example <c>new() { ["control"] = "lpf", ["rate"] = 4 }</c>.</param>
    /// <param name="id">Names the modulator, so that it can be changed further on in the pattern.</param>
    public Pattern Lfo(Settings settings, Arg? id = null) => Modulate("lfo", settings, id);

    /// <summary>
    /// Moves a control along an envelope. Settings: <c>control</c>, <c>attack</c>, <c>decay</c>, <c>sustain</c>, <c>release</c>,
    /// <c>depth</c> or <c>depthabs</c>, <c>acurve</c>, <c>dcurve</c>, <c>rcurve</c>, <c>subControl</c> and <c>fxi</c>.
    /// </summary>
    /// <inheritdoc cref="Lfo" path="/param"/>
    public Pattern Env(Settings settings, Arg? id = null) => Modulate("env", settings, id);

    /// <summary>
    /// Moves a control with the sound that other notes send to a <see cref="Bus"/>. Settings: <c>bus</c>, <c>control</c>, <c>depth</c> or
    /// <c>depthabs</c>, <c>dc</c>, <c>subControl</c> and <c>fxi</c>.
    /// </summary>
    /// <inheritdoc cref="Lfo" path="/param"/>
    public Pattern Bmod(Settings settings, Arg? id = null) => Modulate("bmod", settings, id);

    private sealed record Modulated(ControlMap Controls, string Id);

    private Pattern Modulate(string type, Settings settings, Arg? idArg)
    {
        var result = AppLeft(idArg?.Pattern ?? CreatePure(null), (value, id) =>
        {
            var map = Map(value);
            var modulators = map[type] as ControlMap ?? ControlMap.Empty;
            string name = id is null ? modulators.Count.ToString() : id as string ?? Format(id);
            if (!modulators.ContainsKey(name))
            {
                var target = LastControl(map);
                modulators = modulators.With(name, target is null ? ControlMap.Empty : ControlMap.Of("control", target));
            }
            return new Modulated(map.With(type, modulators), name);
        });
        foreach (var (name, setting) in settings.Resolve(type))
        {
            result = result.AppLeft(setting, (value, x) =>
            {
                var (map, id) = (Modulated)value!;
                var modulators = (ControlMap)map[type]!;
                if (x is string control && name is "control" or "subControl") x = Controls.Resolve(control);
                return new Modulated(map.With(type, modulators.With(id, ((ControlMap)modulators[id]!).With(name, x))), id);
            });
        }
        return result.WithValue(value => ((Modulated)value!).Controls);
    }

    /// <summary>The control that was set last; for a modulator its name and id, like "lfo_0".</summary>
    private static string? LastControl(ControlMap map)
    {
        if (map.Count == 0) return null;
        var (name, value) = map.Last();
        return name is "lfo" or "env" or "bmod" && value is ControlMap { Count: > 0 } modulators ? $"{name}_{modulators.Last().Key}" : Controls.Resolve(name);
    }

    /// <summary>
    /// Adds another set of effects behind those of the note: <c>FX(Strudel.Control("lpf", 500).Distort(2), Strudel.Control("room", .5))</c>.
    /// </summary>
    public Pattern FX(params Arg[] effects) => AppLeft(Strudel.Parray(effects), (value, added) =>
        Map(value) is var map ? map.With("FX", (object?[])[.. map["FX"] as object?[] ?? [], .. (object?[])added!]) : value);

    /// <summary>The formula of the sound "bytebeat": from a number that counts up to a number whose lowest 8 bits are the sample.</summary>
    public Pattern ByteBeatExpression(Func<double, double> formula) => Control("byteBeatExpression", Arg.Literal(formula));

    /// <summary>
    /// How much oscillator <paramref name="from"/> moves the frequency of oscillator <paramref name="to"/> (1 to 8). 0 is the note itself.
    /// </summary>
    public Pattern Fm(int from, int to, Arg amount) => Control($"fmi{from}{to}", amount);
}
