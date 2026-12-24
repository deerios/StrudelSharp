using System.Globalization;
using System.Numerics;

namespace StrudelSharp;

/// <summary>Exact rational number used for all pattern time. Small values use longs, larger ones BigInteger.</summary>
public readonly struct Fraction : IComparable<Fraction>, IEquatable<Fraction>
{
    private sealed record Big(BigInteger N, BigInteger D);

    private readonly long _n;
    private readonly long _dMinus1; // so that default(Fraction) is 0/1
    private readonly Big? _big;

    public static readonly Fraction Zero = new(0);
    public static readonly Fraction One = new(1);

    public Fraction(long value) => (_n, _dMinus1, _big) = (value, 0, null);
    public Fraction(long numerator, long denominator) => this = Reduce(numerator, denominator);
    private Fraction(long n, long d, bool _) => (_n, _dMinus1, _big) = (n, d - 1, null);
    private Fraction(Big big) => (_n, _dMinus1, _big) = (0, 0, big);

    private long D => _dMinus1 + 1;
    public BigInteger Numerator => _big?.N ?? _n;
    public BigInteger Denominator => _big?.D ?? D;

    private static Fraction Reduce(Int128 n, Int128 d)
    {
        if (d == 0) throw new DivideByZeroException("Fraction with denominator 0");
        if (d < 0) (n, d) = (-n, -d);
        if (d == 1 && n >= -long.MaxValue && n <= long.MaxValue) return new((long)n);
        UInt128 a = (UInt128)(n < 0 ? -n : n), b = (UInt128)d;
        while (b != 0)
        {
            if (a <= ulong.MaxValue && b <= ulong.MaxValue)
            {
                ulong x = (ulong)a, y = (ulong)b;
                while (y != 0) (x, y) = (y, x % y);
                a = x;
                break;
            }
            (a, b) = (b, a % b);
        }
        n /= (Int128)a;
        d /= (Int128)a;
        return n >= -long.MaxValue && n <= long.MaxValue && d <= long.MaxValue
            ? new((long)n, (long)d, true)
            : new(new Big((BigInteger)n, (BigInteger)d));
    }

    private static Fraction Reduce(BigInteger n, BigInteger d)
    {
        if (d.IsZero) throw new DivideByZeroException("Fraction with denominator 0");
        if (d.Sign < 0) (n, d) = (-n, -d);
        var g = BigInteger.GreatestCommonDivisor(n, d);
        if (!g.IsOne) (n, d) = (n / g, d / g);
        return BigInteger.Abs(n) <= long.MaxValue && d <= long.MaxValue ? new((long)n, (long)d, true) : new(new Big(n, d));
    }

    /// <summary>Same approximation as fraction.js (Farey sequence, denominators up to 10^7), so results match Strudel.</summary>
    public static Fraction FromDouble(double value)
    {
        if (!double.IsFinite(value)) throw new ArgumentException($"{value} is not a finite number", nameof(value));
        if (value == Math.Floor(value))
            return Math.Abs(value) < long.MaxValue ? new((long)value) : Reduce(new BigInteger(value), BigInteger.One);
        const long limit = 10_000_000;
        bool negative = value < 0;
        double p = Math.Abs(value), z = 1;
        if (p >= 1)
        {
            z = Math.Pow(10, Math.Floor(1 + Math.Log10(p)));
            p /= z;
        }
        long a = 0, b = 1, c = 1, d = 1, n = 0, m = 1;
        while (b <= limit && d <= limit)
        {
            double mid = (double)(a + c) / (b + d);
            if (p == mid)
            {
                (n, m) = b + d <= limit ? (a + c, b + d) : d > b ? (c, d) : (a, b);
                break;
            }
            if (p > mid) (a, b) = (a + c, b + d);
            else (c, d) = (a + c, b + d);
            (n, m) = b > limit ? (c, d) : (a, b);
        }
        var result = Reduce(new BigInteger(n) * new BigInteger(z), new BigInteger(m));
        return negative ? -result : result;
    }

    public static implicit operator Fraction(int value) => new(value);
    public static implicit operator Fraction(long value) => new(value);
    public static implicit operator Fraction(double value) => FromDouble(value);

    public static explicit operator double(Fraction f)
    {
        if (f._big is not { } big) return (double)f._n / f.D;
        long shift = Math.Max(0, Math.Max(big.N.GetBitLength(), big.D.GetBitLength()) - 1000);
        return (double)(big.N >> (int)shift) / (double)(big.D >> (int)shift);
    }

    public double ToDouble() => (double)this;

    public static Fraction operator +(Fraction a, Fraction b)
    {
        if (a._big is not null || b._big is not null)
            return Reduce(a.Numerator * b.Denominator + b.Numerator * a.Denominator, a.Denominator * b.Denominator);
        return a.D == b.D
            ? Reduce((Int128)a._n + b._n, a.D)
            : Reduce((Int128)a._n * b.D + (Int128)b._n * a.D, (Int128)a.D * b.D);
    }

    public static Fraction operator -(Fraction a) =>
        a._big is { } big ? new(new Big(-big.N, big.D)) : new(-a._n, a.D, true);

    public static Fraction operator -(Fraction a, Fraction b) => a + -b;

    public static Fraction operator *(Fraction a, Fraction b) =>
        a._big is not null || b._big is not null
            ? Reduce(a.Numerator * b.Numerator, a.Denominator * b.Denominator)
            : Reduce((Int128)a._n * b._n, (Int128)a.D * b.D);

    public static Fraction operator /(Fraction a, Fraction b) =>
        a._big is not null || b._big is not null
            ? Reduce(a.Numerator * b.Denominator, a.Denominator * b.Numerator)
            : Reduce((Int128)a._n * b.D, (Int128)a.D * b._n);

    public Fraction Floor()
    {
        if (_big is { } big)
        {
            var q = BigInteger.DivRem(big.N, big.D, out var r);
            return Reduce(r.Sign < 0 ? q - 1 : q, BigInteger.One);
        }
        if (_dMinus1 == 0) return this;
        long whole = _n / D;
        return new(_n < 0 ? whole - 1 : whole);
    }

    /// <summary>Remainder that always has the sign of <paramref name="m"/>.</summary>
    public Fraction Mod(Fraction m) => this - m * (this / m).Floor();

    public Fraction Abs() => Sign < 0 ? -this : this;
    public int Sign => _big?.N.Sign ?? Math.Sign(_n);
    public bool IsZero => _big is null && _n == 0;

    /// <summary>Start of the cycle this time is in.</summary>
    public Fraction Sam() => Floor();
    public Fraction NextSam() => Floor() + One;
    public Fraction CyclePos() => this - Floor();
    public TimeArc WholeCycle() => new(Sam(), NextSam());

    public static Fraction Min(Fraction a, Fraction b) => a < b ? a : b;
    public static Fraction Max(Fraction a, Fraction b) => a > b ? a : b;

    /// <summary>Least common multiple of the given fractions, ignoring nulls. Null when there are none.</summary>
    public static Fraction? Lcm(IEnumerable<Fraction?> values)
    {
        Fraction? result = null;
        foreach (var value in values)
        {
            if (value is not { } v) continue;
            if (result is not { } r) { result = v; continue; }
            if (r.IsZero || v.IsZero) { result = Zero; continue; }
            var n = BigInteger.Abs(r.Numerator * v.Numerator) / BigInteger.GreatestCommonDivisor(r.Numerator, v.Numerator);
            result = Reduce(n, BigInteger.GreatestCommonDivisor(r.Denominator, v.Denominator));
        }
        return result;
    }

    public int CompareTo(Fraction other)
    {
        if (_big is not null || other._big is not null)
            return (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);
        return _dMinus1 == other._dMinus1 ? _n.CompareTo(other._n) : ((Int128)_n * other.D).CompareTo((Int128)other._n * D);
    }

    public bool Equals(Fraction other) => _n == other._n && _dMinus1 == other._dMinus1 && Equals(_big, other._big);
    public override bool Equals(object? obj) => obj is Fraction f && Equals(f);
    public override int GetHashCode() => HashCode.Combine(_n, _dMinus1, _big);

    public static bool operator ==(Fraction a, Fraction b) => a.Equals(b);
    public static bool operator !=(Fraction a, Fraction b) => !a.Equals(b);
    public static bool operator <(Fraction a, Fraction b) => a.CompareTo(b) < 0;
    public static bool operator >(Fraction a, Fraction b) => a.CompareTo(b) > 0;
    public static bool operator <=(Fraction a, Fraction b) => a.CompareTo(b) <= 0;
    public static bool operator >=(Fraction a, Fraction b) => a.CompareTo(b) >= 0;

    public override string ToString() => Denominator.IsOne
        ? Numerator.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Numerator}/{Denominator}");
}
