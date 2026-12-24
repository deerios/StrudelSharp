using System.Buffers.Binary;
using NLayer;
using NVorbis;

namespace StrudelSharp.Audio;

/// <summary>Recorded sound, one array of samples per channel.</summary>
public sealed class AudioBuffer
{
    private AudioBuffer? _reversed;

    public float[][] Channels { get; }
    public int SampleRate { get; }
    public int Length => Channels[0].Length;
    /// <summary>Length in seconds.</summary>
    public double Duration => (double)Length / SampleRate;

    public AudioBuffer(float[][] channels, int sampleRate)
    {
        if (channels.Length == 0 || channels.Any(c => c.Length != channels[0].Length))
            throw new ArgumentException("expected at least one channel, all of the same length", nameof(channels));
        (Channels, SampleRate) = (channels, sampleRate);
    }

    internal AudioBuffer Reversed => _reversed ??= new([.. Channels.Select(c => c.Reverse().ToArray())], SampleRate) { _reversed = this };

    /// <summary>Reads a WAV, MP3 or Ogg Vorbis file.</summary>
    public static AudioBuffer Decode(byte[] file)
    {
        if (file.AsSpan().StartsWith("RIFF"u8)) return DecodeWav(file);
        if (file.AsSpan().StartsWith("OggS"u8)) return DecodeOgg(file);
        if (file.AsSpan().StartsWith("ID3"u8) || file.Length > 2 && file[0] == 0xFF && (file[1] & 0xE0) == 0xE0) return DecodeMp3(file);
        throw new InvalidDataException("the sound is not a WAV, MP3 or Ogg Vorbis file");
    }

    private static AudioBuffer DecodeWav(byte[] file)
    {
        int format = 0, channels = 0, rate = 0, bits = 0;
        for (int at = 12; at + 8 <= file.Length;)
        {
            var id = file.AsSpan(at, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            var body = file.AsSpan(at + 8, (int)Math.Min(size, file.Length - at - 8));
            if (id.SequenceEqual("fmt "u8))
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (format == 0xFFFE && body.Length >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (channels == 0) throw new InvalidDataException("the WAV file has no format before its data");
                int width = bits / 8, frames = body.Length / (width * channels);
                var data = new float[channels][];
                for (int c = 0; c < channels; c++)
                {
                    data[c] = new float[frames];
                    for (int i = 0; i < frames; i++) data[c][i] = ReadSample(body[((i * channels + c) * width)..], format, bits);
                }
                return new(data, rate);
            }
            at = (int)Math.Min(int.MaxValue - 16, at + 8 + size + (size & 1));
        }
        throw new InvalidDataException("the WAV file has no data");
    }

    private static float ReadSample(ReadOnlySpan<byte> bytes, int format, int bits) => (format, bits) switch
    {
        (1, 8) => (bytes[0] - 128) / 128f,
        (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32768f,
        (1, 24) => (bytes[0] << 8 | bytes[1] << 16 | bytes[2] << 24) / 2147483648f,
        (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(bytes) / 2147483648f,
        (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(bytes),
        (3, 64) => (float)BinaryPrimitives.ReadDoubleLittleEndian(bytes),
        _ => throw new InvalidDataException($"WAV files with format {format} and {bits} bits are not supported"),
    };

    private static AudioBuffer DecodeMp3(byte[] file)
    {
        using var mp3 = new MpegFile(new MemoryStream(file));
        return Deinterleave((buffer, count) => mp3.ReadSamples(buffer, 0, count), mp3.Channels, mp3.SampleRate);
    }

    private static AudioBuffer DecodeOgg(byte[] file)
    {
        using var ogg = new VorbisReader(new MemoryStream(file), true);
        return Deinterleave((buffer, count) => ogg.ReadSamples(buffer, 0, count), ogg.Channels, ogg.SampleRate);
    }

    private static AudioBuffer Deinterleave(Func<float[], int, int> read, int channels, int sampleRate)
    {
        var samples = new List<float>();
        var buffer = new float[8192 * channels];
        for (int count; (count = read(buffer, buffer.Length)) > 0;) samples.AddRange(buffer.AsSpan(0, count));
        var data = new float[channels][];
        for (int c = 0; c < channels; c++)
        {
            data[c] = new float[samples.Count / channels];
            for (int i = 0; i < data[c].Length; i++) data[c][i] = samples[i * channels + c];
        }
        return new(data, sampleRate);
    }

    /// <summary>Converts to another sample rate.</summary>
    public AudioBuffer Resample(int sampleRate)
    {
        if (sampleRate == SampleRate) return this;
        const int zeros = 16, steps = 512; // the filter spans 16 zero crossings on each side
        double ratio = (double)SampleRate / sampleRate, cutoff = Math.Min(1, 1 / ratio) * 0.97, reach = zeros / cutoff;
        var kernel = new float[zeros * steps + 2];
        for (int i = 0; i < kernel.Length; i++)
        {
            double x = (double)i / steps, w = Math.Min(1, x / zeros);
            double window = 0.42 + 0.5 * Math.Cos(Math.PI * w) + 0.08 * Math.Cos(2 * Math.PI * w);
            kernel[i] = (float)((x == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x)) * window * cutoff);
        }
        int length = (int)Math.Ceiling(Length / ratio);
        return new([.. Channels.Select(source =>
        {
            var result = new float[length];
            Parallel.For(0, length / 4096 + 1, chunk =>
            {
                for (int i = chunk * 4096; i < Math.Min(length, (chunk + 1) * 4096); i++)
                {
                    double center = i * ratio;
                    int first = Math.Max(0, (int)Math.Ceiling(center - reach)), last = Math.Min(source.Length - 1, (int)Math.Floor(center + reach));
                    float sum = 0;
                    for (int j = first; j <= last; j++)
                    {
                        double x = Math.Abs(j - center) * cutoff * steps;
                        int k = (int)x;
                        sum += source[j] * (kernel[k] + (float)(x - k) * (kernel[k + 1] - kernel[k]));
                    }
                    result[i] = sum;
                }
            });
            return result;
        })], sampleRate);
    }
}
