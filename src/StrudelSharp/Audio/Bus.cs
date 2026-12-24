namespace StrudelSharp.Audio;

/// <summary>The sum of the notes that were sent to it with the control <c>bus</c>.</summary>
internal sealed class Bus
{
    private readonly List<(Voice Voice, Param Gain)> _inputs = [];
    private Block _sum = new() { Stereo = true }, _next = new() { Stereo = true };
    private double _time = double.NaN;

    public void Add(Voice voice, Param gain) => _inputs.Add((voice, gain));
    public void Remove(Voice voice) => _inputs.RemoveAll(input => input.Voice == voice);

    /// <summary>The sound of a block. When the bus feeds back into itself, that part is one block old.</summary>
    public Block Read(double time)
    {
        if (time == _time) return _sum;
        _time = time;
        _next.Clear();
        _next.Stereo = true;
        foreach (var (voice, gain) in _inputs)
        {
            voice.Render(time);
            voice.Output.AddTo(_next, gain, time);
        }
        (_sum, _next) = (_next, _sum);
        return _sum;
    }
}

/// <summary>Plays what was sent to a bus.</summary>
internal sealed class BusSource(Bus bus, double start, double stop, int sampleRate) : Source(start, stop, sampleRate)
{
    protected override void Render(Block block, double time, int first, int end)
    {
        var sound = bus.Read(time);
        block.Stereo = true;
        sound.Left.AsSpan(first, end - first).CopyTo(block.Left.AsSpan(first));
        sound.Right.AsSpan(first, end - first).CopyTo(block.Right.AsSpan(first));
    }
}
