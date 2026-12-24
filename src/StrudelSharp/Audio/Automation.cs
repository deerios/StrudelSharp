namespace StrudelSharp.Audio;

/// <summary>A value that changes over time through scheduled jumps and ramps, like an AudioParam of the Web Audio API.</summary>
internal sealed class Automation(double initial)
{
    private enum Kind { Set, Linear, Exponential }
    private readonly record struct Event(Kind Kind, double Time, double Value);

    private readonly List<Event> _events = [];
    private int _next; // the first event after the time that was read last

    public Automation Set(double value, double time) => Add(new(Kind.Set, time, value));
    public Automation LinearTo(double value, double time) => Add(new(Kind.Linear, time, value));
    public Automation ExponentialTo(double value, double time) => Add(new(Kind.Exponential, time, value));

    private Automation Add(Event e)
    {
        int at = _events.Count;
        while (at > _next && _events[at - 1].Time > e.Time) at--;
        _events.Insert(at, e);
        return this;
    }

    /// <summary>Drops everything from the given time on and stays at the value reached there.</summary>
    public double HoldAt(double time)
    {
        double value = ValueAt(time);
        _events.RemoveAll(e => e.Time >= time);
        _next = Math.Min(_next, _events.Count);
        Set(value, time);
        return value;
    }

    public double ValueAt(double time)
    {
        int next = _events.FindIndex(e => e.Time > time);
        return ValueAt(time, next < 0 ? _events.Count : next);
    }

    private double ValueAt(double time, int next)
    {
        if (next == 0) return initial;
        var from = _events[next - 1];
        if (next == _events.Count) return from.Value;
        var to = _events[next];
        double x = (time - from.Time) / (to.Time - from.Time);
        return to.Kind switch
        {
            Kind.Linear => from.Value + (to.Value - from.Value) * x,
            Kind.Exponential when from.Value * to.Value > 0 => from.Value * Math.Pow(to.Value / from.Value, x),
            _ => from.Value,
        };
    }

    /// <summary>Writes the values from a start time on. The start must not go back between calls.</summary>
    public void Fill(Span<double> values, double start, double step)
    {
        for (int i = 0; i < values.Length;)
        {
            double time = start + i * step;
            while (_next < _events.Count && _events[_next].Time <= time) _next++;

            int end = values.Length;
            if (_next < _events.Count)
                end = (int)Math.Clamp(Math.Ceiling((_events[_next].Time - start) / step), i + 1, values.Length);

            double value = ValueAt(time, _next);
            if (_next == 0 || _next == _events.Count || _events[_next].Kind == Kind.Set)
                values[i..end].Fill(value);
            else if (_events[_next].Kind == Kind.Linear)
            {
                double slope = (_events[_next].Value - _events[_next - 1].Value) / (_events[_next].Time - _events[_next - 1].Time) * step;
                for (int j = i; j < end; j++, value += slope) values[j] = value;
            }
            else
            {
                double from = _events[_next - 1].Value, to = _events[_next].Value;
                double ratio = from * to > 0 ? Math.Pow(to / from, step / (_events[_next].Time - _events[_next - 1].Time)) : 1;
                for (int j = i; j < end; j++, value *= ratio) values[j] = value;
            }
            i = end;
        }
    }

    /// <summary>Schedules an attack, decay, sustain and release, exactly like Strudel's getParamADSR.</summary>
    public Automation Adsr(Adsr env, double min, double max, double begin, double end, bool exponential = false)
    {
        if (exponential)
        {
            if (min == 0) min = 0.001;
            if (max == 0) max = 0.001;
        }
        double sustain = min + env.Sustain * (max - min), duration = end - begin;

        static double Slope(double y1, double y2, double width) => width == 0 ? 0 : (y2 - y1) / width;
        double At(double time)
        {
            double value = env.Attack > time
                ? time * Slope(min, max, env.Attack) + min
                : (time - env.Attack) * Slope(max, sustain, env.Decay) + max;
            return exponential && value == 0 ? 0.001 : value;
        }
        void Ramp(double value, double time)
        {
            if (exponential) ExponentialTo(value, time);
            else LinearTo(value, time);
        }

        Set(min, begin);
        if (env.Attack > duration)
            Ramp(At(duration), end);
        else if (env.Attack + env.Decay > duration)
        {
            Ramp(At(env.Attack), begin + env.Attack);
            Ramp(At(duration), end);
        }
        else
        {
            Ramp(At(env.Attack), begin + env.Attack);
            Ramp(At(env.Attack + env.Decay), begin + env.Attack + env.Decay);
            Set(sustain, end);
        }
        Ramp(min, end + env.Release);
        return this;
    }
}

/// <summary>Times in seconds and a sustain level from 0 to 1.</summary>
internal readonly record struct Adsr(double Attack, double Decay, double Sustain, double Release)
{
    /// <summary>Fills in what was not set. The sustain level depends on which of the other values are there.</summary>
    public static Adsr From(double? attack, double? decay, double? sustain, double? release, Adsr? defaults = null)
    {
        const double min = 0.001;
        if (attack is null && decay is null && sustain is null && release is null) return defaults ?? new(min, min, 1, 0.01);
        double level = sustain ?? (decay is null ? 1 : min);
        return new(Math.Max(attack ?? 0, min), Math.Max(decay ?? 0, min), Math.Min(level, 1), Math.Max(release ?? 0, 0.01));
    }
}
