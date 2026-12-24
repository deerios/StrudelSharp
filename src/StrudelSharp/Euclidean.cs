namespace StrudelSharp;

/// <summary>Bjorklund's algorithm, which spreads onsets evenly over a number of steps.</summary>
internal static class Euclidean
{
    /// <summary>Negative <paramref name="onsets"/> give the inverted rhythm.</summary>
    public static bool[] Rhythm(int onsets, int steps)
    {
        int count = Math.Min(Math.Abs(onsets), steps);
        var heads = Enumerable.Repeat(new[] { true }, count).ToList();
        var tails = Enumerable.Repeat(new[] { false }, steps - count).ToList();
        while (Math.Min(heads.Count, tails.Count) > 1)
        {
            int pairs = Math.Min(heads.Count, tails.Count);
            var rest = heads.Count > tails.Count ? heads[pairs..] : tails[pairs..];
            heads = [.. heads.Take(pairs).Zip(tails, (a, b) => (bool[])[.. a, .. b])];
            tails = rest;
        }
        bool[] rhythm = [.. heads.Concat(tails).SelectMany(x => x)];
        return onsets < 0 ? [.. rhythm.Select(x => !x)] : rhythm;
    }

    public static bool[] Rotate(bool[] rhythm, int n)
    {
        n = (n % rhythm.Length + rhythm.Length) % rhythm.Length;
        return [.. rhythm[n..], .. rhythm[..n]];
    }
}
