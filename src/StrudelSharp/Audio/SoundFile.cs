using System.Collections.Concurrent;
using System.Reflection;

namespace StrudelSharp.Audio;

/// <summary>A file on disk, or a resource when there is an assembly.</summary>
internal readonly record struct SoundFile(string Path, Assembly? Assembly = null)
{
    private static readonly ConcurrentDictionary<(SoundFile, int?), Lazy<Task<AudioBuffer>>> Sounds = new();

    public async Task<byte[]> ReadAsync()
    {
        if (Assembly is null) return await File.ReadAllBytesAsync(Path).ConfigureAwait(false);
        using var stream = Assembly.GetManifestResourceStream(Path) ?? throw new FileNotFoundException($"{Assembly.GetName().Name} has no resource \"{Path}\"");
        var data = new byte[stream.Length];
        await stream.ReadExactlyAsync(data).ConfigureAwait(false);
        return data;
    }

    /// <summary>The sound in the file, converted to the sample rate unless that is null. Each is kept in memory.</summary>
    public Task<AudioBuffer> LoadAsync(int? sampleRate)
    {
        var file = this;
        var entry = Sounds.GetOrAdd((file, sampleRate), _ => new(() => Task.Run(async () =>
            AudioBuffer.Decode(await file.ReadAsync().ConfigureAwait(false)) is var sound && sampleRate is { } rate ? sound.Resample(rate) : sound)));
        if (entry.Value.IsFaulted) Sounds.TryRemove(new((file, sampleRate), entry)); // so that the next attempt tries again
        return entry.Value;
    }
}
