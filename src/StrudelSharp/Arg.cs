namespace StrudelSharp;

/// <summary>
/// An argument that can change over time. Strings are read as mini-notation; numbers, booleans and arrays are constants.
/// </summary>
public readonly struct Arg
{
    private readonly Pattern? _pattern;

    private Arg(Pattern pattern) => _pattern = pattern;

    public Pattern Pattern => _pattern ?? Strudel.Silence;

    /// <summary>Wraps any value. Strings stay plain text here, unlike with the implicit conversion.</summary>
    public static Arg Literal(object? value) => new(value as Pattern ?? Strudel.Pure(value));

    public static implicit operator Arg(string mini) => new(Strudel.M(mini));
    public static implicit operator Arg(double value) => Literal(value);
    public static implicit operator Arg(int value) => Literal(value);
    public static implicit operator Arg(bool value) => Literal(value);
    public static implicit operator Arg(Fraction value) => Literal(value);
    public static implicit operator Arg(double[] values) => Literal(values);
    public static implicit operator Arg(ControlMap value) => Literal(value);
    public static implicit operator Arg(Pattern pattern) => new(pattern);
}
