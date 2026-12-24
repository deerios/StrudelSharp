namespace StrudelSharp.Audio;

/// <summary>A setting of a source or an effect. It can follow a schedule, and modulators can move it, like an AudioParam in Web Audio.</summary>
internal sealed class Param(double value, int sampleRate, Automation? automation = null)
{
    private readonly double[] _values = new double[Block.Size];
    private List<Modulator>? _modulators;
    private double _time = double.NaN;
    private bool _filled;

    /// <summary>The value before anything moves it. The depth of a modulator is relative to this.</summary>
    public double Value => value;
    /// <summary>Set for frequencies, which modulators keep within the range of hearing.</summary>
    public bool IsFrequency { get; init; }
    /// <summary>False when the value stays the same all the time.</summary>
    public bool Moves => automation is not null || _modulators is not null;
    public bool IsModulated => _modulators is not null;

    public Param Add(Modulator modulator)
    {
        (_modulators ??= []).Add(modulator);
        return this;
    }

    /// <summary>The values for the samples of one block. The time must not go back between calls.</summary>
    public ReadOnlySpan<double> Read(double time)
    {
        if (!Moves)
        {
            if (!_filled) Array.Fill(_values, value);
            _filled = true;
            return _values;
        }
        if (time == _time) return _values;
        (_time, _filled) = (time, false);
        if (automation is null) Array.Fill(_values, value);
        else automation.Fill(_values, time, 1.0 / sampleRate);
        if (_modulators is null) return _values;
        foreach (var modulator in _modulators)
        {
            var moves = modulator.Read(time);
            for (int i = 0; i < moves.Length; i++) _values[i] += moves[i];
        }
        _modulators.RemoveAll(m => time >= m.End);
        if (_modulators.Count == 0) _modulators = null;
        return _values;
    }

    /// <summary>The value at the start of a block, for settings that change only between blocks.</summary>
    public double First(double time) => Moves ? Read(time)[0] : value;
}
