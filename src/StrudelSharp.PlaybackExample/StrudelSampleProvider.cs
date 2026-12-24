using NAudio.Wave;
using StrudelSharp.Audio;

namespace StrudelSharp.PlaybackExample;

/// <summary>Lets NAudio play a pattern. Ends after the given time, or never.</summary>
internal sealed class StrudelSampleProvider(StrudelPlayer player, double? seconds = null) : ISampleProvider
{
    private long _left = seconds is { } s ? (long)(s * player.SampleRate) * player.OutputChannels : long.MaxValue;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(player.SampleRate, player.OutputChannels);

    public int Read(Span<float> buffer)
    {
        int count = (int)Math.Min(buffer.Length / player.OutputChannels * player.OutputChannels, _left);
        player.Read(buffer[..count]);
        _left -= count;
        return count;
    }
}
