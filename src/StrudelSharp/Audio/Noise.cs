using System.Collections.Concurrent;

namespace StrudelSharp.Audio;

/// <summary>Two seconds of each kind of noise, to be looped.</summary>
internal static class Noise
{
    public static readonly string[] Types = ["pink", "white", "brown", "crackle"];
    private static readonly ConcurrentDictionary<(string, double, int), AudioBuffer> Cache = new();

    public static AudioBuffer Get(string type, int sampleRate, double density = 0.02) =>
        Cache.GetOrAdd((type, type == "crackle" ? density : 0, sampleRate), key => Create(key.Item1, key.Item2, key.Item3));

    private static AudioBuffer Create(string type, double density, int sampleRate)
    {
        var random = new Random(1);
        var samples = new float[2 * sampleRate];
        double last = 0, b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double white = random.NextDouble() * 2 - 1;
            switch (type)
            {
                case "white":
                    samples[i] = (float)white;
                    break;
                case "brown":
                    samples[i] = (float)(last = (last + 0.02 * white) / 1.02);
                    break;
                case "pink":
                    b0 = 0.99886 * b0 + white * 0.0555179;
                    b1 = 0.99332 * b1 + white * 0.0750759;
                    b2 = 0.969 * b2 + white * 0.153852;
                    b3 = 0.8665 * b3 + white * 0.3104856;
                    b4 = 0.55 * b4 + white * 0.5329522;
                    b5 = -0.7616 * b5 - white * 0.016898;
                    samples[i] = (float)((b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362) * 0.11);
                    b6 = white * 0.115926;
                    break;
                default:
                    samples[i] = random.NextDouble() < density * 0.01 ? (float)white : 0;
                    break;
            }
        }
        return new([samples], sampleRate);
    }
}
