namespace StrudelSharp.Audio;

/// <summary>
/// Changes the pitch but not the speed. It works on the spectrum of the last 2048 samples: each peak moves together with what is around it.
/// The result is about 40 ms late, which is why such notes start earlier.
/// </summary>
internal sealed class StretchEffect(Param amount, int sampleRate) : Effect
{
    private const int Size = 2048, Bins = Size / 2 + 1, Overlaps = Size / Block.Size;
    public const double Latency = 0.04;

    private static readonly float[] Window =
        [.. Enumerable.Range(0, Size).Select(i => (float)(0.5 * (1 - Math.Cos(2 * Math.PI * i / Size)) * 1.62))];

    private readonly Fft _fft = new(Size);
    private readonly float[][] _inputs = [new float[Size], new float[Size]], _outputs = [new float[Size], new float[Size]];
    private readonly float[] _re = new float[Size], _im = new float[Size], _shiftedRe = new float[Size], _shiftedIm = new float[Size];
    private readonly double[] _power = new double[Bins];
    private readonly List<int> _peaks = [];

    public override void Process(Block block, double time)
    {
        if (block.SourceEnded)
        {
            block.Clear();
            return;
        }
        double factor = amount.First(time);
        factor = Math.Max(0, (factor < 0 ? factor * 0.25 : factor) + 1);
        // the phases have to fit to those of the block before, so they follow the time
        double samples = Math.Round(time * sampleRate);
        Process(block.Left, 0);
        if (block.Stereo) Process(block.Right, 1);

        void Process(float[] data, int channel)
        {
            float[] input = _inputs[channel], output = _outputs[channel];
            input.AsSpan(Block.Size).CopyTo(input);
            data.CopyTo(input, Size - Block.Size);
            for (int i = 0; i < Size; i++) _re[i] = input[i] * Window[i];
            Array.Clear(_im);
            _fft.Transform(_re, _im);
            FindPeaks();
            Shift(factor, samples);
            _fft.Transform(_shiftedIm, _shiftedRe); // swapped arguments: inverse
            for (int i = 0; i < Size; i++) output[i] += _shiftedRe[i] * Window[i] / (Size * Overlaps);
            output.AsSpan(0, Block.Size).CopyTo(data);
            output.AsSpan(Block.Size).CopyTo(output);
            output.AsSpan(Size - Block.Size).Clear();
        }
    }

    private void FindPeaks()
    {
        for (int i = 0; i < Bins; i++) _power[i] = (double)_re[i] * _re[i] + (double)_im[i] * _im[i];
        _peaks.Clear();
        for (int i = 2; i < Bins - 2; i++)
        {
            double power = _power[i];
            if (_power[i - 1] >= power || _power[i - 2] >= power || _power[i + 1] >= power || _power[i + 2] >= power) continue;
            _peaks.Add(i++);
        }
    }

    private void Shift(double factor, double time)
    {
        Array.Clear(_shiftedRe);
        Array.Clear(_shiftedIm);
        for (int p = 0; p < _peaks.Count; p++)
        {
            int peak = _peaks[p], target = (int)(peak * factor + 0.5);
            if (target > Bins) break;
            int first = p > 0 ? peak - (int)((peak - _peaks[p - 1]) / 2.0 + 0.5) : 0;
            int end = p < _peaks.Count - 1 ? peak + (int)((_peaks[p + 1] - peak) / 2.0 + 1) : Bins;
            var (sin, cos) = Math.SinCos(2 * Math.PI / Size * (target - peak) * time);
            for (int from = Math.Max(first, peak - target); from < end; from++)
            {
                int to = from + target - peak;
                if (to >= Bins) break;
                _shiftedRe[to] += (float)(_re[from] * cos - _im[from] * sin);
                _shiftedIm[to] += (float)(_re[from] * sin + _im[from] * cos);
            }
        }
        // the other half of the spectrum of a real signal is the mirror image
        for (int i = 1; i < Size / 2; i++) (_shiftedRe[Size - i], _shiftedIm[Size - i]) = (_shiftedRe[i], -_shiftedIm[i]);
    }
}
