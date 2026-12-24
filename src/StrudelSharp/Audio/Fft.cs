namespace StrudelSharp.Audio;

/// <summary>In-place Fourier transform for one power-of-two size.</summary>
internal sealed class Fft
{
    private readonly int[] _reversed;
    private readonly float[] _cos, _sin;

    public int Size { get; }

    public Fft(int size)
    {
        if (!System.Numerics.BitOperations.IsPow2(size)) throw new ArgumentException("the size must be a power of two", nameof(size));
        Size = size;
        int bits = System.Numerics.BitOperations.Log2((uint)size);
        _reversed = new int[size];
        for (int i = 1; i < size; i++) _reversed[i] = _reversed[i >> 1] >> 1 | (i & 1) << bits - 1;
        _cos = new float[size / 2];
        _sin = new float[size / 2];
        for (int i = 0; i < size / 2; i++) (_sin[i], _cos[i]) = ((float, float))Math.SinCos(2 * Math.PI * i / size);
    }

    /// <summary>Computes the sum of x[n] * e^(-2πikn/N) for each k. Swapping the arguments gives the (unscaled) inverse.</summary>
    public void Transform(float[] re, float[] im)
    {
        for (int i = 0; i < Size; i++)
        {
            int j = _reversed[i];
            if (j <= i) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }
        for (int half = 1; half < Size; half *= 2)
        {
            int stride = Size / (2 * half);
            for (int start = 0; start < Size; start += 2 * half)
                for (int k = 0, t = 0; k < half; k++, t += stride)
                {
                    int a = start + k, b = a + half;
                    float c = _cos[t], s = _sin[t];
                    float x = re[b] * c + im[b] * s, y = im[b] * c - re[b] * s;
                    re[b] = re[a] - x;
                    im[b] = im[a] - y;
                    re[a] += x;
                    im[a] += y;
                }
        }
    }
}
