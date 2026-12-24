using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace StrudelSharp.Audio;

/// <summary>
/// The sounds that <c>S</c> can play. The synthesizers are always there. Recordings come from the StrudelSharp.Sounds packages, or from your
/// own folders and sample maps, the JSON files that Strudel uses. Nothing is ever downloaded.
/// </summary>
public sealed class SoundBank
{
    private const int WavetableFrame = 2048;
    private static readonly string[] Synths =
        ["sine", "square", "sawtooth", "triangle", "user", "one", "supersaw", "pulse", "sbd", "goabd", "bus", "bytebeat", .. Noise.Types, .. Zzfx.Names];

    internal abstract record Sound;
    internal sealed record SynthSound(string Name) : Sound;
    /// <summary>An instrument with a recording for each range of notes, part of which repeats while a note is held.</summary>
    internal sealed record InstrumentSound(Zone[] Zones) : Sound;
    /// <param name="Low">The lowest MIDI note to use the recording for.</param>
    /// <param name="High">The highest MIDI note.</param>
    /// <param name="Pitch">The pitch of the recording in cents.</param>
    /// <param name="Loop">The part to repeat, in seconds.</param>
    internal sealed record Zone(double Low, double High, double Pitch, (double, double)? Loop, SoundFile File);
    /// <summary>Recordings by the note they were played at. A null note stands for recordings without a pitch.</summary>
    /// <param name="Notes">The files for each note.</param>
    /// <param name="FrameLength">For wavetables, the number of samples in each wave.</param>
    internal sealed record SampleSound((double? Midi, SoundFile[] Files)[] Notes, int? FrameLength = null) : Sound;

    private readonly ConcurrentDictionary<string, Sound> _sounds = new();
    private readonly List<Func<Task>> _pending = [];
    private Task _loading = Task.CompletedTask;

    /// <summary>A bank with only the synthesizers.</summary>
    public SoundBank()
    {
        foreach (var name in Synths) _sounds[name] = new SynthSound(name);
        foreach (var alias in (string[])["tri", "sqr", "saw", "sin"]) _sounds[alias] = new SynthSound(SynthNames.Resolve(alias));
    }

    /// <summary>The bank of every player that is not given another one. Sounds added to it can be used everywhere.</summary>
    public static SoundBank Default { get; } = new();

    /// <summary>
    /// Adds the sounds of a sample map, a JSON file with the recordings for each name. It is loaded when it is first needed. Sounds added
    /// later replace earlier ones of the same name. Sounds whose name starts with "wt_" become wavetables.
    /// </summary>
    /// <param name="map">The path of the JSON file.</param>
    /// <param name="folder">The folder with the recordings. By default it is the "_base" in the map, or else the folder of the map.</param>
    public SoundBank AddSamples(string map, string? folder = null) => Enqueue(() => LoadMapAsync(map, folder, null));

    /// <summary>Adds sounds from a list of files for each name.</summary>
    public SoundBank AddSamples(IReadOnlyDictionary<string, string[]> sounds, string folder = "")
    {
        foreach (var (name, files) in sounds) Add(name, NewSound(name, [(null, [.. files.Select(file => FileIn(folder, file))])], null));
        return this;
    }

    /// <summary>Adds the sounds of a sample map that is embedded in an assembly, together with its recordings.</summary>
    /// <param name="assembly">The assembly with the resources.</param>
    /// <param name="map">The name of the resource with the map. The files in it are names of resources too.</param>
    public SoundBank AddSamples(Assembly assembly, string map) => Enqueue(async () =>
        AddMap(await ReadJsonAsync(new(map, assembly)).ConfigureAwait(false), _ => name => new(name, assembly), null));

    /// <summary>Adds wavetables: WAV files of short waves, one after another, each with the same number of samples.</summary>
    /// <param name="map">The path of a JSON file with the files for each name.</param>
    /// <param name="frameLength">The number of samples in each wave.</param>
    /// <param name="folder">The folder with the files, as for <see cref="AddSamples(string, string?)"/>.</param>
    public SoundBank AddTables(string map, int frameLength = WavetableFrame, string? folder = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frameLength, 2);
        return Enqueue(() => LoadMapAsync(map, folder, frameLength));
    }

    private async Task LoadMapAsync(string path, string? folder, int? frameLength)
    {
        string home = Path.GetDirectoryName(path) ?? "";
        // the files in a map are written as in web addresses, for example with %20 for a space
        AddMap(await ReadJsonAsync(FileIn("", path)).ConfigureAwait(false),
            own => name => FileIn(folder ?? (own is null || IsWeb(own) ? own : Path.Combine(home, own)) ?? home, Uri.UnescapeDataString(name)), frameLength);
    }

    private static async Task<JsonElement> ReadJsonAsync(SoundFile file) => JsonDocument.Parse(await file.ReadAsync().ConfigureAwait(false)).RootElement;

    private static bool IsWeb(string path) =>
        path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    private static SoundFile FileIn(string folder, string file)
    {
        if (IsWeb(folder) || IsWeb(file))
            throw new NotSupportedException($"\"{(IsWeb(file) ? file : folder)}\" is a web address. Download the sounds and give the folder they are in.");
        return new(Path.Combine(folder, file));
    }

    /// <summary>Adds the recordings in a folder. Each folder inside it becomes a sound, as does each file directly in it.</summary>
    public SoundBank AddFolder(string path)
    {
        static bool IsSound(string file) => Path.GetExtension(file).ToLowerInvariant() is ".wav" or ".mp3" or ".ogg";
        foreach (var file in Directory.EnumerateFiles(path).Where(IsSound))
            Add(Path.GetFileNameWithoutExtension(file), NewSound(Path.GetFileNameWithoutExtension(file), [(null, [new(file)])], null));
        foreach (var folder in Directory.EnumerateDirectories(path))
        {
            SoundFile[] files = [.. Directory.EnumerateFiles(folder).Where(IsSound).Order(StringComparer.OrdinalIgnoreCase).Select(file => new SoundFile(file))];
            if (files.Length > 0) Add(Path.GetFileName(folder), NewSound(Path.GetFileName(folder), [(null, files)], null));
        }
        return this;
    }

    /// <summary>Gives banks of sounds shorter names, from a JSON file with the name of each bank and its alias or a list of them.</summary>
    public SoundBank AddBankAliases(string path) => Enqueue(async () =>
    {
        foreach (var bank in (await ReadJsonAsync(FileIn("", path)).ConfigureAwait(false)).EnumerateObject()) AliasBank(bank.Name, Texts(bank.Value));
    });

    /// <summary>Gives a bank of sounds other names, so that <c>Bank</c> finds it under them too. It includes only sounds added before.</summary>
    public SoundBank AddBankAlias(string bank, params string[] aliases) => Enqueue(() =>
    {
        AliasBank(bank, aliases);
        return Task.CompletedTask;
    });

    private void AliasBank(string bank, string[] aliases)
    {
        foreach (var (name, sound) in _sounds)
            if (name.Split('_') is [var start, var suffix, ..] && start.Equals(bank, StringComparison.OrdinalIgnoreCase))
                foreach (var alias in aliases) Add($"{alias}_{suffix}", sound);
    }

    /// <summary>Gives a sound a second name.</summary>
    public SoundBank AddAlias(string sound, string alias) => Enqueue(() =>
    {
        if (!_sounds.TryGetValue(sound.ToLowerInvariant(), out var found)) throw new KeyNotFoundException($"there is no sound \"{sound}\" to give another name");
        Add(alias, found);
        return Task.CompletedTask;
    });

    /// <summary>The length of a recording in seconds, for example to choose a tempo.</summary>
    public async Task<double> GetDurationAsync(string sound, int n = 0)
    {
        if (await FindAsync(sound).ConfigureAwait(false) is not SampleSound { Notes: [var (_, files), ..] })
            throw new KeyNotFoundException($"there is no recording \"{sound}\"");
        return (await files[(int)Values.Mod(n, files.Length)].LoadAsync(null).ConfigureAwait(false)).Duration;
    }

    private SoundBank Enqueue(Func<Task> load)
    {
        lock (_pending) _pending.Add(load);
        return this;
    }

    private void Add(string name, Sound sound) => _sounds[name.ToLowerInvariant().Replace(' ', '_')] = sound;

    private static SampleSound NewSound(string name, (double?, SoundFile[])[] notes, int? frameLength) =>
        new(notes, frameLength ?? (name.StartsWith("wt_") ? WavetableFrame : null));

    private static string[] Texts(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? [value.GetString()!] : [.. value.EnumerateArray().Select(text => text.GetString()!)];

    /// <param name="map">The sample map.</param>
    /// <param name="locate">Finds files by their name in the map, given the "_base" of the map.</param>
    /// <param name="frameLength">For wavetables, the number of samples in each wave.</param>
    private void AddMap(JsonElement map, Func<string?, Func<string, SoundFile>> locate, int? frameLength)
    {
        var find = locate(map.TryGetProperty("_base", out var all) ? all.GetString() : null);
        SoundFile[] Files(JsonElement value) => [.. Texts(value).Select(find)];
        foreach (var (name, value) in map.EnumerateObject().Select(entry => (entry.Name, entry.Value)))
        {
            if (name == "_base") continue;
            if (value.ValueKind != JsonValueKind.Object)
            {
                Add(name, NewSound(name, [(null, Files(value))], frameLength));
                continue;
            }
            // a sound can have its own base, which then counts for the ones after it too
            if (value.TryGetProperty("_base", out var own)) find = locate(own.GetString());
            Add(name, value.TryGetProperty("zones", out var zones)
                ? new InstrumentSound([.. zones.EnumerateArray().Select(zone => ReadZone(zone, find))])
                : NewSound(name, [.. value.EnumerateObject().Where(p => !p.Name.StartsWith('_')).Select(p => ((double?)Notes.ToMidi(p.Name), Files(p.Value)))], frameLength));
        }
    }

    private static Zone ReadZone(JsonElement zone, Func<string, SoundFile> find) => new(
        zone.GetProperty("low").GetDouble(), zone.GetProperty("high").GetDouble(), zone.GetProperty("pitch").GetDouble(),
        zone.TryGetProperty("loop", out var loop) ? (loop[0].GetDouble(), loop[1].GetDouble()) : null, find(zone.GetProperty("file").GetString()!));

    /// <summary>Finds a sound, loading the sample maps if it is not known yet. The result is null when there is no such sound.</summary>
    internal async ValueTask<Sound?> FindAsync(string name)
    {
        name = name.ToLowerInvariant();
        if (_sounds.TryGetValue(name, out var sound)) return sound;
        Task loading;
        lock (_pending)
        {
            if (_pending.Count > 0)
            {
                Func<Task>[] pending = [.. _pending];
                _pending.Clear();
                _loading = Load(_loading, pending);
            }
            loading = _loading;
        }
        await loading.ConfigureAwait(false);
        return _sounds.GetValueOrDefault(name);

        async Task Load(Task previous, Func<Task>[] pending)
        {
            await previous.ConfigureAwait(false);
            for (int i = 0; i < pending.Length; i++)
            {
                try
                {
                    await pending[i]().ConfigureAwait(false);
                }
                catch
                {
                    // keep what is left, so that the next attempt can continue
                    lock (_pending)
                    {
                        _pending.InsertRange(0, pending[i..]);
                        _loading = Task.CompletedTask;
                    }
                    throw;
                }
            }
        }
    }
}
