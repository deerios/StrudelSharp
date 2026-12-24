namespace StrudelSharp.Audio;

/// <summary>
/// The 128 samples the engine works on at a time, the same amount as in Web Audio. While <see cref="Stereo"/> is false only the
/// left channel holds data and stands for both.
/// </summary>
internal sealed class Block
{
    public const int Size = 128;

    public readonly float[] Left = new float[Size];
    public readonly float[] Right = new float[Size];
    public bool Stereo;
    /// <summary>True once the source of the sound has ended and only effects may still sound.</summary>
    public bool SourceEnded;

    public void Clear()
    {
        Array.Clear(Left);
        Array.Clear(Right);
        Stereo = false;
    }

    public void MakeStereo()
    {
        if (Stereo) return;
        Left.CopyTo(Right, 0);
        Stereo = true;
    }

    public void AddTo(Block target, float gain)
    {
        var right = Stereo ? Right : Left;
        for (int i = 0; i < Size; i++)
        {
            target.Left[i] += Left[i] * gain;
            target.Right[i] += right[i] * gain;
        }
    }

    public void AddTo(Block target, Param gain, double time)
    {
        if (!gain.Moves)
        {
            if (gain.Value != 0) AddTo(target, (float)gain.Value);
            return;
        }
        var right = Stereo ? Right : Left;
        var gains = gain.Read(time);
        for (int i = 0; i < Size; i++)
        {
            target.Left[i] += Left[i] * (float)gains[i];
            target.Right[i] += right[i] * (float)gains[i];
        }
    }
}
