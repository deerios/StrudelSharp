namespace StrudelSharp.Audio;

/// <summary>
/// Up to eight oscillators that move the frequency of a note or of each other. <c>fmi3</c> is how much oscillator 3 moves
/// oscillator 2, and <c>fmi31</c> how much it moves oscillator 1; 0 is the note itself.
/// </summary>
internal sealed class FrequencyModulation
{
    private sealed class Operator
    {
        public required Param Frequency;
        public PitchModulation? NoisePitch;
        public WaveReader Reader;
        public BufferSource? Noise;
        public Automation? Envelope;
        public readonly List<(int Target, Param Amount)> Outputs = [];
        public readonly double[] Input = new double[Block.Size];
        /// <summary>What oscillators that come later in the order add. It arrives one block late, as in Chromium.</summary>
        public readonly double[] Feedback = new double[Block.Size];
        public bool Done;
    }

    private readonly Operator?[] _operators = new Operator?[9];
    private readonly List<int> _order = [];
    private readonly int _sampleRate;

    private FrequencyModulation(int sampleRate) => _sampleRate = sampleRate;

    public static FrequencyModulation? Create(ControlReader controls, double frequency, double begin, double end, double stop, int sampleRate)
    {
        FrequencyModulation? fm = null;
        for (int i = 1; i <= 8; i++)
            for (int j = 0; j <= 8; j++)
            {
                double? amount = i == j + 1 ? controls.Number(i == 1 ? "fmi" : $"fmi{i}") ?? controls.Number($"fmi{i}{j}") : controls.Number($"fmi{i}{j}");
                if (amount is null or 0) continue;
                fm ??= new(sampleRate);
                fm.Get(i, controls, frequency, begin, end, stop).Outputs.Add((j, new(amount.Value, sampleRate)));
                if (j > 0) fm.Get(j, controls, frequency, begin, end, stop);
            }
        fm?.Sort();
        return fm;
    }

    private Operator Get(int index, ControlReader controls, double carrier, double begin, double end, double stop)
    {
        if (_operators[index] is { } existing) return existing;
        string suffix = index == 1 ? "" : index.ToString();
        double frequency = carrier * (controls.Number("fmh" + suffix) ?? 1);
        string wave = controls.Text("fmwave" + suffix) ?? "sine";
        var result = new Operator { Frequency = new(frequency, _sampleRate) { IsFrequency = true } };
        if (Noise.Types.Contains(wave))
        {
            result.NoisePitch = new(begin, _sampleRate);
            result.Noise = new(Noise.Get(wave, _sampleRate, 2), 1, 0, (0, 2), result.NoisePitch, begin, stop, _sampleRate);
        }
        else
            result.Reader = new(PeriodicWave.Basic(SynthNames.Resolve(wave), _sampleRate), 0, _sampleRate);

        double? a = controls.Number("fmattack" + suffix), d = controls.Number("fmdecay" + suffix);
        double? s = controls.Number("fmsustain" + suffix), r = controls.Number("fmrelease" + suffix);
        if ((a ?? d ?? s ?? r) is not null)
            result.Envelope = new Automation(1).Adsr(Adsr.From(a, d, s, r), 0, 1, begin, end, (controls.Text("fmenv" + suffix) ?? "exp") == "exp");
        return _operators[index] = result;
    }

    /// <summary>How fast an oscillator is and how much it does, for modulators; null when the note does not use it.</summary>
    public (Param Frequency, Param Amount)? Settings(int index) =>
        _operators[index] is { } op ? (op.NoisePitch?.Cents ?? op.Frequency, op.Outputs.FirstOrDefault().Amount ?? new(0, _sampleRate)) : null;

    /// <summary>Orders the oscillators so that each comes after the ones that move it, except where they form a loop.</summary>
    private void Sort()
    {
        var visited = new bool[9];
        void Visit(int index)
        {
            if (visited[index]) return;
            visited[index] = true;
            for (int i = 1; i <= 8; i++)
                if (_operators[i]?.Outputs.Any(o => o.Target == index) == true) Visit(i);
            if (index > 0) _order.Add(index);
        }
        for (int i = 0; i <= 8; i++)
            if (i == 0 || _operators[i] is not null) Visit(i);
    }

    /// <summary>Adds the modulation to the frequencies of the note.</summary>
    public void AddTo(double[] frequencies, double time, int first, int end)
    {
        foreach (int index in _order)
        {
            var op = _operators[index]!;
            var frequency = op.Frequency.Read(time);
            for (int i = 0; i < Block.Size; i++) op.Input[i] = frequency[i] + op.Feedback[i];
            Array.Clear(op.Feedback);
            op.Done = false;
        }
        Span<float> wave = stackalloc float[Block.Size];
        Span<double> gains = stackalloc double[Block.Size];
        foreach (int index in _order)
        {
            var op = _operators[index]!;
            if (op.Noise is { } noise)
            {
                var block = new Block();
                noise.Render(block, time);
                block.Left.CopyTo(wave);
            }
            else
                op.Reader.Render(wave[first..end], op.Input.AsSpan(first, end - first));
            if (op.Envelope is { } envelope)
            {
                envelope.Fill(gains, time, 1.0 / _sampleRate);
                for (int i = first; i < end; i++) wave[i] *= (float)gains[i];
            }
            op.Done = true;
            foreach (var (target, amount) in op.Outputs)
            {
                var input = target == 0 ? frequencies : _operators[target] is { Done: true } earlier ? earlier.Feedback : _operators[target]!.Input;
                var amounts = amount.Read(time);
                for (int i = first; i < end; i++) input[i] += wave[i] * amounts[i] * op.Frequency.Value;
            }
        }
    }
}
