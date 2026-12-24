using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;

namespace StrudelSharp.Audio;

/// <summary>The spectrum of an impulse response, cut into parts. The start uses short parts, so that the result has no delay.</summary>
internal sealed class ImpulseResponse
{
    private const int LongPart = 1024;

    internal readonly record struct Section(int PartSize, float[][] Re, float[][] Im);

    /// <summary>For each channel the short parts and the long parts.</summary>
    internal readonly (Section Short, Section Long)[] Channels;

    public ImpulseResponse(AudioBuffer buffer)
    {
        // the loudness correction of Chromium's ConvolverNode
        double power = Math.Sqrt(buffer.Channels.Sum(c => c.Sum(x => (double)x * x)) / (buffer.Channels.Length * (double)buffer.Length));
        double scale = 0.00125 / Math.Max(double.IsFinite(power) ? power : 0, 0.000125) * 44100 / buffer.SampleRate;
        Channels = [.. buffer.Channels.Select(samples => (
            Split(samples.AsSpan(0, Math.Min(LongPart, samples.Length)), Block.Size, scale),
            Split(samples.AsSpan(Math.Min(LongPart, samples.Length)), LongPart, scale)))];
    }

    private static Section Split(ReadOnlySpan<float> samples, int size, double scale)
    {
        int count = (samples.Length + size - 1) / size;
        var section = new Section(size, new float[count][], new float[count][]);
        var fft = new Fft(2 * size);
        for (int p = 0; p < count; p++)
        {
            float[] re = new float[2 * size], im = new float[2 * size];
            var part = samples[(p * size)..Math.Min(samples.Length, (p + 1) * size)];
            for (int i = 0; i < part.Length; i++) re[i] = (float)(part[i] * scale);
            fft.Transform(re, im);
            (section.Re[p], section.Im[p]) = (re[..(size + 1)], im[..(size + 1)]);
        }
        return section;
    }
}

/// <summary>Applies an impulse response to one channel.</summary>
internal sealed class Convolver((ImpulseResponse.Section Short, ImpulseResponse.Section Long) response)
{
    private readonly PartitionedConvolver _short = new(response.Short), _long = new(response.Long);
    private readonly float[] _input = new float[response.Long.PartSize], _output = new float[response.Long.PartSize];
    private int _position;

    /// <summary>Adds the response to one block of input to the output.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        _short.Process(input, output);
        // the long parts start one part later, so their result is ready just in time
        for (int i = 0; i < Block.Size; i++) output[i] += _output[_position + i];
        input.CopyTo(_input.AsSpan(_position));
        _position += Block.Size;
        if (_position < _input.Length) return;
        _position = 0;
        Array.Clear(_output);
        _long.Process(_input, _output);
    }
}

internal sealed class PartitionedConvolver
{
    private readonly ImpulseResponse.Section _response;
    private readonly int _size;
    private readonly Fft _fft;
    private readonly float[][] _re, _im; // spectra of the last inputs
    private readonly float[] _previous, _sumRe, _sumIm;
    private int _newest;

    public PartitionedConvolver(ImpulseResponse.Section response)
    {
        _response = response;
        _size = response.PartSize;
        _fft = new(2 * _size);
        _previous = new float[_size];
        (_sumRe, _sumIm) = (new float[2 * _size], new float[2 * _size]);
        _re = [.. response.Re.Select(_ => new float[2 * _size])];
        _im = [.. response.Re.Select(_ => new float[2 * _size])];
    }

    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        if (_re.Length == 0) return;
        _newest = (_newest + _re.Length - 1) % _re.Length;
        float[] re = _re[_newest], im = _im[_newest];
        _previous.CopyTo(re, 0);
        input.CopyTo(re.AsSpan(_size));
        input.CopyTo(_previous);
        Array.Clear(im);
        _fft.Transform(re, im);

        Array.Clear(_sumRe);
        Array.Clear(_sumIm);
        for (int p = 0; p < _re.Length; p++)
        {
            int at = (_newest + p) % _re.Length;
            MultiplyAdd(_re[at], _im[at], _response.Re[p], _response.Im[p], _sumRe, _sumIm, _size + 1);
        }
        for (int i = 1; i < _size; i++) (_sumRe[2 * _size - i], _sumIm[2 * _size - i]) = (_sumRe[i], -_sumIm[i]);
        _fft.Transform(_sumIm, _sumRe); // swapped arguments: inverse
        float scale = 1f / (2 * _size);
        for (int i = 0; i < _size; i++) output[i] += _sumRe[_size + i] * scale;
    }

    private static void MultiplyAdd(float[] aRe, float[] aIm, float[] bRe, float[] bIm, float[] re, float[] im, int count)
    {
        Span<Vector<float>> ar = Vectors(aRe), ai = Vectors(aIm), br = Vectors(bRe), bi = Vectors(bIm), r = Vectors(re), m = Vectors(im);
        for (int i = 0; i < ar.Length; i++)
        {
            r[i] += ar[i] * br[i] - ai[i] * bi[i];
            m[i] += ar[i] * bi[i] + ai[i] * br[i];
        }
        for (int i = ar.Length * Vector<float>.Count; i < count; i++)
        {
            re[i] += aRe[i] * bRe[i] - aIm[i] * bIm[i];
            im[i] += aRe[i] * bIm[i] + aIm[i] * bRe[i];
        }

        Span<Vector<float>> Vectors(float[] values) => MemoryMarshal.Cast<float, Vector<float>>(values.AsSpan(0, count));
    }
}

/// <summary>What the room controls ask for. The impulse response is either made up from noise or taken from a sound.</summary>
internal sealed record Room(double Size, double Fade, double Lowpass, double Dim, AudioBuffer? Sound, double Speed, double Begin)
{
    private static readonly ConcurrentDictionary<(Room, int), Lazy<ImpulseResponse>> Cache = new();

    public static Room Create(double? size, double? fade, double? lowpass, double? dim, AudioBuffer? sound, double? speed, double? begin) =>
        new(size ?? 2, fade ?? 0.1, lowpass ?? 15000, dim ?? 1000, sound, speed ?? 1, begin ?? 0);

    public ImpulseResponse Response(int sampleRate)
    {
        if (Cache.Count > 64) Cache.Clear();
        return Cache.GetOrAdd((this, sampleRate), _ => new(() => new(Sound is null ? Generate(sampleRate) : Cut(Sound, sampleRate)))).Value;
    }

    /// <summary>Noise that fades out over <see cref="Size"/> seconds and gets darker towards the end.</summary>
    private AudioBuffer Generate(int sampleRate)
    {
        int length = (int)Values.Round(Size * 1.5 * sampleRate), fade = (int)Values.Round(Fade * sampleRate);
        if (length < 1) return new([new float[1], new float[1]], sampleRate);
        double decay = Math.Pow(0.001, 1 / Values.Round(Size * sampleRate)), top = sampleRate / 2.0;
        double from = Math.Min(Lowpass, top), to = Math.Min(Dim, top);
        return new([.. Enumerable.Range(1, 2).Select(seed =>
        {
            var random = new Random(seed);
            var samples = new float[length];
            double level = 1;
            var filter = new BiquadState();
            var coefficients = default(BiquadCoefficients);
            for (int i = 0; i < length; i++, level *= decay)
            {
                double x = (random.NextDouble() * 2 - 1) * level * (i < fade ? (double)i / fade : 1);
                if (Lowpass != 0)
                {
                    if (i % 16 == 0)
                    {
                        double progress = Math.Min(1, i / (Size * sampleRate));
                        coefficients = BiquadCoefficients.For(FilterType.Lowpass, from + (to - from) * progress, 0.0001, sampleRate);
                    }
                    x = filter.Next(x, coefficients);
                }
                samples[i] = (float)x;
            }
            return samples;
        })], sampleRate);
    }

    private AudioBuffer Cut(AudioBuffer sound, int sampleRate)
    {
        int length = sound.Length, offset = (int)(Math.Clamp(Begin, 0, 1) * length);
        int count = (int)Math.Min(length, Math.Ceiling(sampleRate * Size));
        return new([.. sound.Channels.Select(source =>
        {
            var result = new float[length];
            for (int i = 0; i < count; i++)
            {
                int at = (int)((offset + i * Math.Abs(Speed)) % length);
                result[i] = source[Speed < 1 && at > 0 ? length - at : at];
            }
            return result;
        })], sampleRate);
    }
}
