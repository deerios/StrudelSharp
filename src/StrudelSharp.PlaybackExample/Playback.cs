using NAudio.Wave;
using NAudio.Wave.Alsa;
using StrudelSharp.Audio;

namespace StrudelSharp.PlaybackExample;

internal static class Playback
{
    /// <summary>Renders a song to a file. Without a length, it gets the whole song.</summary>
    public static void WriteWav(Song song, FileInfo file, double? seconds)
    {
        double length = seconds ?? song.Seconds;
        float[] samples = StrudelPlayer.Render(song.Pattern(), song.Cps, length, warning: Console.Error.WriteLine);
        WavFile.Write(file.FullName, samples);
        Console.WriteLine($"Wrote {length:0.0} seconds of \"{song.Name}\" to {file}");
    }

    /// <summary>Plays a song through the speakers until the time is over, Enter is pressed or the token is cancelled.</summary>
    public static async Task PlayAsync(Song song, double? seconds, string alsaDevice, CancellationToken cancellation)
    {
        var player = new StrudelPlayer(song.Pattern(), song.Cps);
        player.Warning += Console.Error.WriteLine;

        Console.WriteLine("Loading sounds...");
        await player.LoadAsync((seconds ?? song.Seconds) * song.Cps).WaitAsync(cancellation);

        using var output = OpenOutput(alsaDevice);
        var stopped = new TaskCompletionSource();
        output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is null) stopped.TrySetResult();
            else stopped.TrySetException(e.Exception);
        };
        output.Init(new StrudelSampleProvider(player, seconds));
        output.Play();
        Console.WriteLine($"Playing \"{song.Name}\": {song.Description}");

        await (await Task.WhenAny(stopped.Task, WaitForEnterAsync(), Task.Delay(Timeout.Infinite, cancellation)));
        output.Stop();
    }

    private static IWavePlayer OpenOutput(string alsaDevice)
    {
        if (OperatingSystem.IsWindows()) return new WaveOut();
        if (OperatingSystem.IsLinux()) return new AlsaOut(alsaDevice);
        throw new PlatformNotSupportedException("This example plays sound on Windows and Linux only. Use --wav elsewhere.");
    }

    /// <summary>Never completes when there is no keyboard to read from.</summary>
    private static Task WaitForEnterAsync()
    {
        if (Console.IsInputRedirected) return Task.Delay(Timeout.Infinite);
        Console.WriteLine("Press Enter to stop.");
        return Task.Run(Console.ReadLine);
    }
}
