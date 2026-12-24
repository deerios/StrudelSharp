namespace StrudelSharp.Audio;

/// <summary>The settings of a note that modulators can move, by the name of the control.</summary>
internal sealed class ModulationTargets
{
    private readonly Dictionary<string, List<Param>> _params = [];

    /// <summary>Adds a setting. Two under the same name, such as those of a double filter, move together.</summary>
    public void Add(string control, Param param)
    {
        if (!_params.TryGetValue(control, out var list)) _params[control] = list = [];
        list.Add(param);
    }

    public List<Param>? Find(string control) => _params.GetValueOrDefault(control switch
    {
        "s" or "freq" => "note",
        "tremolosync" => "tremolo",
        "lpsync" or "hpsync" or "bpsync" or "wtsync" or "warpsync" => control[..^4] + "rate",
        "lpdepthfrequency" or "hpdepthfrequency" or "bpdepthfrequency" => control[..^9],
        "delaysync" => "delaytime",
        "distorttype" => "distort",
        _ => control,
    });
}

/// <summary>Sets up the modulators of a note: the controls <c>lfo</c>, <c>env</c> and <c>bmod</c>.</summary>
internal static class ModulatorFactory
{
    public static void Connect(ControlReader controls, int index, ModulationTargets[] targets, Playback playback, double end)
    {
        foreach (var type in (string[])["lfo", "env", "bmod"])
        {
            if (controls[type] is not ControlMap modulators) continue;
            foreach (var (id, settings) in modulators)
            {
                try
                {
                    if (settings is ControlMap map) Connect(type, id, new(map), index, targets, playback, end);
                }
                catch (Exception e)
                {
                    playback.Warn(e.Message); // the note still plays, as in Strudel
                }
            }
        }
    }

    private static void Connect(string type, string id, ControlReader c, int index, ModulationTargets[] targets, Playback playback, double end)
    {
        string control = c.Text("control") ?? "lfo";
        int chain = c["fxi"] is null ? index : c.Text("fxi") == "main" ? targets.Length - 1 : (int)c.Number("fxi", -1);
        if (chain < 0 || chain >= targets.Length) throw new ArgumentException($"there is no entry {Values.Format(c["fxi"])} in FX for \"{type}\" to modulate");

        string? part = c.Text("subControl");
        string kind = control.Split('_')[0];
        // a modulator of another modulator names it by its id, and what to move by the second name
        string name = kind switch
        {
            "lfo" => $"{control}.{part switch { "depth" or "depthabs" => "depth", "skew" or "curve" or "dcoffset" => part, _ => "rate" }}",
            "env" => $"{control}.{(part is "attack" or "decay" or "sustain" or "release" ? part : "depth")}",
            "bmod" => $"{control}.depth",
            _ => control,
        };
        if ((targets[chain].Find(name) ?? targets[^1].Find(name)) is not { } moved)
            throw new ArgumentException($"\"{control}\" cannot be modulated because the note does not use it, or because it is fixed while a note plays");

        double current = moved[0].Value == 0 ? 1 : moved[0].Value, depth = c.Number("depthabs") ?? c.Number("depth", 1) * current;
        // low frequencies are those of LFOs, which have no limits
        (double Min, double Max)? range = moved[0].IsFrequency && current >= 30 ? (20 - current, 24000 - current) : null;
        double start = playback.Start;
        int rate = playback.SampleRate;
        var main = targets[^1];
        Modulator modulator;
        switch (type)
        {
            case "lfo":
                var lfo = new Lfo(start, end, rate, c.Number("sync") * playback.Cps ?? c.Number("rate", 1), depth,
                    c.Number("retrig") > 0.5 ? 0 : playback.Cycle / playback.Cps, c["shape"], c.Number("skew"), c.Number("dcoffset"), c.Number("curve"),
                    range?.Min, range?.Max);
                main.Add($"lfo_{id}.rate", lfo.Frequency);
                main.Add($"lfo_{id}.depth", lfo.Depth);
                main.Add($"lfo_{id}.skew", lfo.Skew);
                main.Add($"lfo_{id}.curve", lfo.Curve);
                main.Add($"lfo_{id}.dcoffset", lfo.Offset);
                modulator = lfo;
                break;
            case "env":
                var envelope = new EnvelopeModulator(start, end, rate, c.Number("attack", 0.005), c.Number("decay", 0.14), c.Number("sustain", 0),
                    c.Number("release", 0.1), c.Number("acurve", 0), c.Number("dcurve", 0), c.Number("rcurve", 0), depth, range?.Min ?? -1e9, range?.Max ?? 1e9);
                main.Add($"env_{id}.attack", envelope.Attack);
                main.Add($"env_{id}.decay", envelope.Decay);
                main.Add($"env_{id}.sustain", envelope.Sustain);
                main.Add($"env_{id}.release", envelope.Release);
                main.Add($"env_{id}.depth", envelope.Depth);
                modulator = envelope;
                break;
            default:
                var bus = new BusModulator(playback.FindBus(c["bus"]), start, end, rate, c.Number("dc", 0), depth);
                main.Add($"bmod_{id}.depth", bus.Depth);
                modulator = bus;
                break;
        }
        foreach (var param in moved) param.Add(modulator);
    }
}
