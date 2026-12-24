namespace StrudelSharp.Audio;

/// <summary>A mixer channel. The notes of an orbit share one delay, one reverb and one DJ filter.</summary>
/// <param name="channels">The output channels it plays on, counted from 0. They get its left and right side in turn.</param>
internal sealed class Orbit(int sampleRate, int[] channels)
{
    public readonly Block Dry = new() { Stereo = true }, DelayInput = new() { Stereo = true }, RoomInput = new() { Stereo = true };

    private readonly Automation _gain = new(1);
    private Delay? _delay;
    private readonly Automation _delayTimes = new(0), _feedbacks = new(0), _djfValues = new(0);
    private double _lastTime, _lastFeedback;
    private readonly double[] _djfStates = new double[4];
    private Room? _room;
    private Convolver[] _convolvers = [];

    public Param? DelayTime { get; private set; }
    public Param? DelayFeedback { get; private set; }
    public Param? Djf { get; private set; }

    public void SetDelay(double time, double feedback, double at)
    {
        if (_delay is null)
        {
            _delayTimes.Set(time, 0);
            _feedbacks.Set(feedback, 0);
            _delay = new(DelayTime = new(time, sampleRate, _delayTimes), DelayFeedback = new(feedback, sampleRate, _feedbacks), sampleRate);
        }
        else
        {
            if (time != _lastTime) _delayTimes.Set(time, at);
            if (feedback != _lastFeedback) _feedbacks.Set(feedback, at);
        }
        (_lastTime, _lastFeedback) = (time, feedback);
    }

    public void SetDjf(double value, double at)
    {
        if (Djf is null) _djfValues.Set(value, 0);
        Djf ??= new(value, sampleRate, _djfValues);
        _djfValues.Set(value, at);
    }

    public void SetRoom(double? size, double? fade, double? lowpass, double? dim, AudioBuffer? sound, double? speed, double? begin)
    {
        static bool Changed(double? now, double before) => now is { } value && value != before;
        if (_room is { } r && !Changed(size, r.Size) && !Changed(fade, r.Fade) && !Changed(lowpass, r.Lowpass) && !Changed(dim, r.Dim)
            && !Changed(speed, r.Speed) && !Changed(begin, r.Begin) && sound == r.Sound) return;
        _room = Room.Create(size, fade, lowpass, dim, sound, speed, begin);
        var channels = _room.Response(sampleRate).Channels;
        _convolvers = [new(channels[0]), new(channels[^1])];
    }

    /// <summary>Turns the orbit down for a moment.</summary>
    public void Duck(double time, double onset, double attack, double depth)
    {
        double current = _gain.HoldAt(time - 0.01);
        double low = Math.Min(Math.Max(1 - Math.Sqrt(depth), 0.01), current);
        _gain.ExponentialTo(low, time + onset).ExponentialTo(1, time + onset + attack);
    }

    /// <summary>Adds the block to the mix and gets ready for the next one.</summary>
    public void Render(float[][] mix, double time)
    {
        _delay?.Process(DelayInput, Dry, time);
        if (_convolvers.Length > 0)
        {
            _convolvers[0].Process(RoomInput.Left, Dry.Left);
            _convolvers[1].Process(RoomInput.Right, Dry.Right);
        }
        Span<double> values = stackalloc double[Block.Size];
        if (Djf is not null) Filter(Math.Clamp(Djf.First(time), 0, 1));
        _gain.Fill(values, time, 1.0 / sampleRate);
        for (int c = 0; c < channels.Length; c++)
        {
            float[] target = mix[channels[c]], samples = c % 2 == 0 ? Dry.Left : Dry.Right;
            for (int i = 0; i < Block.Size; i++) target[i] += samples[i] * (float)values[i];
        }
        foreach (var block in (ReadOnlySpan<Block>)[Dry, DelayInput, RoomInput])
        {
            block.Clear();
            block.Stereo = true;
        }
    }

    /// <summary>Lowpass below 0.5, highpass above.</summary>
    private void Filter(double value)
    {
        if (value is >= 0.49 and <= 0.51) return;
        bool highpass = value > 0.5;
        double cutoff = Math.Min(Math.Pow((highpass ? (value - 0.5) * 2 : value * 2) * 11, 4), sampleRate / 2.0 - 1);
        double c = Math.Clamp(2 * Math.Sin(cutoff * Math.PI / sampleRate), 0, 1.14), damping = 1 - Math.Pow(0.5, 8 * 0.1 + 1) * c;
        for (int channel = 0; channel < 2; channel++)
        {
            var samples = channel == 0 ? Dry.Left : Dry.Right;
            ref double band = ref _djfStates[2 * channel], low = ref _djfStates[2 * channel + 1];
            for (int i = 0; i < Block.Size; i++)
            {
                band = damping * band - c * low + c * samples[i];
                low = damping * low + c * band;
                samples[i] = (float)(highpass ? samples[i] - low : low);
            }
        }
    }
}

/// <summary>Repeats a sound, each time more quietly.</summary>
internal sealed class Delay(Param time, Param feedback, int sampleRate)
{
    private readonly float[] _left = new float[sampleRate + 2 * Block.Size], _right = new float[sampleRate + 2 * Block.Size];
    private readonly float[] _loopLeft = new float[Block.Size], _loopRight = new float[Block.Size];
    private int _write;

    public void Process(Block input, Block output, double start)
    {
        var times = time.Read(start);
        var feedbacks = feedback.Read(start);
        for (int i = 0; i < Block.Size; i++)
        {
            double position = _write - Math.Clamp(times[i] * sampleRate, 1, sampleRate); // the limit in Strudel is one second
            if (position < 0) position += _left.Length;
            int a = (int)position, b = (a + 1) % _left.Length;
            float x = (float)(position - a), gain = (float)feedbacks[i];
            float left = _left[a] + (_left[b] - _left[a]) * x, right = _right[a] + (_right[b] - _right[a]) * x;
            // as in Web Audio, the sound takes one block longer on its way back to the start
            (_left[_write], _right[_write]) = (input.Left[i] + _loopLeft[i] * gain, input.Right[i] + _loopRight[i] * gain);
            (_loopLeft[i], _loopRight[i]) = (left, right);
            output.Left[i] += left;
            output.Right[i] += right;
            _write = (_write + 1) % _left.Length;
        }
    }
}
