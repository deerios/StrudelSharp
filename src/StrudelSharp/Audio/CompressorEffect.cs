namespace StrudelSharp.Audio;

/// <summary>Evens out the volume. A port of Chromium's DynamicsCompressorNode, including its 6 ms delay and its makeup gain.</summary>
internal sealed class CompressorEffect(Param threshold, Param ratio, Param knee, Param attack, Param release, int sampleRate) : Effect
{
    private const int Division = 32;

    private readonly double _saturationReleaseFrames = 0.0025 * sampleRate;
    private readonly float[] _delayLeft = new float[(int)(0.006 * sampleRate)], _delayRight = new float[(int)(0.006 * sampleRate)];
    private (double Threshold, double Ratio, double Knee, double Attack, double Release) _settings = (double.NaN, 0, 0, 0, 0);
    private double _linearThreshold, _slope, _k, _kneeThresholdDb, _kneeThreshold, _kneeOutputDb, _makeup, _attackFrames;
    private double[] _release = []; // polynomial for the release time
    private int _write;
    private double _detector, _gain = 1, _maxAttackDb = -1;

    private static double ToLinear(double db) => Math.Pow(10, db / 20);
    private static double ToDb(double linear) => linear == 0 ? -1000 : 20 * Math.Log10(linear);

    private void Update(double time)
    {
        var settings = (threshold.First(time), ratio.First(time), knee.First(time), attack.First(time), release.First(time));
        if (settings == _settings) return;
        _settings = settings;
        Set(settings.Item1, settings.Item2, settings.Item3, settings.Item4, settings.Item5);
    }

    private void Set(double threshold, double ratio, double knee, double attack, double release)
    {
        _linearThreshold = ToLinear(threshold);
        _slope = 1 / Math.Clamp(ratio, 1, 20);
        _k = FindK(threshold + knee, _slope);
        _kneeThresholdDb = threshold + knee;
        _kneeThreshold = ToLinear(_kneeThresholdDb);
        _kneeOutputDb = ToDb(Knee(_kneeThreshold, _k));
        _makeup = Math.Pow(1 / Saturate(1), 0.6);
        _attackFrames = Math.Max(0.001, attack) * sampleRate;

        double r = release * sampleRate, y1 = r * 0.09, y2 = r * 0.16, y3 = r * 0.42, y4 = r * 0.98;
        _release =
        [
            y1,
            -1.5788320352845888 * y1 + 2.3305837032074286 * y2 - 0.9141194204840429 * y3 + 0.1623677525612032 * y4,
            0.5334142869106424 * y1 - 1.272736789213631 * y2 + 0.9258856042207512 * y3 - 0.18656310191776226 * y4,
            0.08783463138207234 * y1 - 0.1694162967925622 * y2 + 0.08588057951595272 * y3 - 0.00429891410546283 * y4,
            -0.042416883008123074 * y1 + 0.1115693827987602 * y2 - 0.09764676325265872 * y3 + 0.028494263462021576 * y4,
        ];
    }

    private double Knee(double x, double k) =>
        x < _linearThreshold ? x : _linearThreshold + (1 - Math.Exp(-k * (x - _linearThreshold))) / k;

    private double Saturate(double x) => x < _kneeThreshold ? Knee(x, _k) : ToLinear(_kneeOutputDb + _slope * (ToDb(x) - _kneeThresholdDb));

    /// <summary>Finds the bend of the knee that reaches the wanted slope at its end.</summary>
    private double FindK(double endDb, double slope)
    {
        double x = ToLinear(endDb), min = 0.1, max = 10000, k = 5;
        for (int i = 0; i < 15; i++)
        {
            double x2 = x * 1.001;
            double actual = x < _linearThreshold ? 1 : (ToDb(Knee(x2, k)) - ToDb(Knee(x, k))) / (ToDb(x2) - ToDb(x));
            if (actual < slope) max = k;
            else min = k;
            k = Math.Sqrt(min * max);
        }
        return k;
    }

    public override void Process(Block block, double time)
    {
        Update(time);
        for (int start = 0; start < Block.Size; start += Division)
        {
            double wanted = Math.Asin(_detector) / (Math.PI / 2);
            bool releasing = wanted > _gain;
            double difference = wanted == 0 ? (releasing ? -1 : 1) : ToDb(_gain / wanted), rate;
            if (releasing)
            {
                _maxAttackDb = -1;
                double x = 0.25 * (Math.Clamp(difference, -12, 0) + 12);
                double frames = _release[0] + x * (_release[1] + x * (_release[2] + x * (_release[3] + x * _release[4])));
                rate = ToLinear(5 / frames);
            }
            else
            {
                if (_maxAttackDb < difference) _maxAttackDb = difference;
                rate = 1 - Math.Pow(0.25 / Math.Max(0.5, _maxAttackDb), 1 / _attackFrames);
            }

            for (int i = start; i < start + Division; i++)
            {
                float left = block.Left[i], right = block.Stereo ? block.Right[i] : left;
                double level = Math.Max(Math.Abs(left), Math.Abs(right));
                double attenuation = level <= 0.0001 ? 1 : Saturate(level) / level;
                double saturationRate = ToLinear(Math.Max(2, -ToDb(attenuation)) / _saturationReleaseFrames) - 1;
                _detector = Math.Min(1, _detector + (attenuation - _detector) * (attenuation > _detector ? saturationRate : 1));
                _gain = rate < 1 ? _gain + (wanted - _gain) * rate : Math.Min(1, _gain * rate);

                float gain = (float)(_makeup * Math.Sin(Math.PI / 2 * _gain));
                block.Left[i] = _delayLeft[_write] * gain;
                block.Right[i] = _delayRight[_write] * gain;
                (_delayLeft[_write], _delayRight[_write]) = (left, right);
                _write = (_write + 1) % _delayLeft.Length;
            }
        }
    }
}
