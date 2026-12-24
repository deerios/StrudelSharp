using System.Buffers.Binary;

namespace StrudelSharp.Audio;

public static class WavFile
{
    /// <summary>Writes interleaved samples, stereo unless told otherwise, as a 16-bit WAV file. Samples beyond -1 and 1 are cut off.</summary>
    public static void Write(string path, ReadOnlySpan<float> samples, int sampleRate = 44100, int channels = 2)
    {
        var bytes = new byte[44 + samples.Length * 2];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], bytes.Length - 8);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], sampleRate * 2 * channels);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], (short)(2 * channels));
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], samples.Length * 2);
        for (int i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * 2)..], (short)Math.Clamp(MathF.Round(samples[i] * 32767), -32768, 32767));
        File.WriteAllBytes(path, bytes);
    }
}
