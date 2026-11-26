using System.Globalization;

namespace GeoAnim.Cas;

/// <summary>
/// A number: exact as a fraction of two whole numbers (cancelled, the denominator positive), or – where that is not
/// possible (sin 1, a fraction too large for long) – a double.
/// </summary>
public readonly struct Number : IEquatable<Number>, IComparable<Number>
{
    private readonly long numerator;
    private readonly long denominator;
    private readonly double value;

    /// <summary>Whether it is a fraction (else a double).</summary>
    public bool IsExact { get; }

    /// <summary>
    /// Exact, but written as a decimal where it is one (typed "0.5", a value 34.5 from a ::: let): what comes of it
    /// with others stays so (0.5 · 3 = 1,5; ½ · 3 = 3/2).
    /// </summary>
    public bool IsDecimal { get; private init; }

    /// <summary>The same number, written as a decimal (where it is one) or not.</summary>
    public Number AsDecimal(bool decimalForm = true) => IsExact ? this with { IsDecimal = decimalForm } : this;

    public long Numerator => numerator;

    public long Denominator => IsExact ? denominator : 1;

    private Number(long numerator, long denominator)
    {
        this.numerator = numerator;
        this.denominator = denominator;
        value = (double)numerator / denominator;
        IsExact = true;
    }

    private Number(double value)
    {
        numerator = 0;
        denominator = 1;
        this.value = value;
        IsExact = false;
    }

    public static readonly Number Zero = new(0, 1);

    public static readonly Number One = new(1, 1);

    public static readonly Number MinusOne = new(-1, 1);

    public static Number Of(long whole) => new(whole, 1);

    /// <summary>n/d, cancelled (too large: as a double).</summary>
    public static Number Of(long n, long d)
    {
        if (d == 0)
        {
            throw new DivideByZeroException();
        }
        if (n == long.MinValue || d == long.MinValue)
        {
            return Float((double)n / d);
        }
        if (d < 0)
        {
            n = -n;
            d = -d;
        }
        long g = Gcd(Math.Abs(n), d);
        return g > 1 ? new Number(n / g, d / g) : new Number(n, d);
    }

    /// <summary>A double as a fraction where it is one with a small denominator (0.5, 1.25, 0.1), else as it is.</summary>
    public static Number FromDouble(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x))
        {
            return Float(x);
        }
        if (Math.Abs(x - Math.Round(x)) < 1e-12 && Math.Abs(x) < 9e15)
        {
            return Of((long)Math.Round(x));
        }
        // a short decimal (as typed: 1.5, 0.125): its fraction
        for (long d = 10; d <= 1_000_000; d *= 10)
        {
            double n = x * d;
            if (Math.Abs(n - Math.Round(n)) < 1e-9 * d && Math.Abs(n) < 9e15)
            {
                return Of((long)Math.Round(n), d).AsDecimal();
            }
        }
        return Float(x);
    }

    public static Number Float(double x) => new(x);

    public bool IsZero => IsExact ? numerator == 0 : value == 0;

    public bool IsOne => IsExact && numerator == 1 && denominator == 1;

    public bool IsInteger => IsExact && denominator == 1;

    public bool IsNegative => IsExact ? numerator < 0 : value < 0;

    public int Sign => IsExact ? Math.Sign(numerator) : Math.Sign(value);

    public double Value => value;

    public static Number operator -(Number a) => a.IsExact ? new Number(-a.numerator, a.denominator) { IsDecimal = a.IsDecimal } : Float(-a.value);

    public static Number operator +(Number a, Number b)
    {
        if (a.IsExact && b.IsExact)
        {
            try
            {
                checked
                {
                    long g = Gcd(a.denominator, b.denominator);
                    return Of(a.numerator * (b.denominator / g) + b.numerator * (a.denominator / g), a.denominator / g * b.denominator).AsDecimal(a.IsDecimal || b.IsDecimal);
                }
            }
            catch (OverflowException)
            {
            }
        }
        return Float(a.value + b.value);
    }

    public static Number operator -(Number a, Number b) => a + -b;

    public static Number operator *(Number a, Number b)
    {
        if (a.IsExact && b.IsExact)
        {
            try
            {
                checked
                {
                    long g1 = Gcd(Math.Abs(a.numerator), b.denominator), g2 = Gcd(Math.Abs(b.numerator), a.denominator);
                    return Of(a.numerator / g1 * (b.numerator / g2), a.denominator / g2 * (b.denominator / g1)).AsDecimal(a.IsDecimal || b.IsDecimal);
                }
            }
            catch (OverflowException)
            {
            }
        }
        return Float(a.value * b.value);
    }

    public static Number operator /(Number a, Number b)
    {
        if (b.IsZero)
        {
            throw new DivideByZeroException();
        }
        return a * b.Reciprocal();
    }

    public Number Reciprocal() => IsExact ? Of(denominator, numerator).AsDecimal(IsDecimal) : Float(1 / value);

    public Number Abs() => IsNegative ? -this : this;

    /// <summary>The number to a whole power, exact where it stays small enough.</summary>
    public Number Power(long exponent)
    {
        if (!IsExact)
        {
            return Float(Math.Pow(value, exponent));
        }
        if (exponent < 0)
        {
            return IsZero ? throw new DivideByZeroException() : Reciprocal().Power(-exponent);
        }
        Number result = One.AsDecimal(IsDecimal), power = this;
        while (exponent > 0)
        {
            if ((exponent & 1) == 1)
            {
                result *= power;
            }
            exponent >>= 1;
            if (exponent > 0)
            {
                power *= power;
            }
        }
        return result;
    }

    public static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }
        return Math.Abs(a);
    }

    public bool Equals(Number other) => IsExact && other.IsExact ? numerator == other.numerator && denominator == other.denominator : value == other.value;

    public override bool Equals(object? obj) => obj is Number other && Equals(other);

    public override int GetHashCode() => IsExact ? HashCode.Combine(numerator, denominator) : value.GetHashCode();

    public int CompareTo(Number other) => IsExact && other.IsExact ? (this - other).Sign : value.CompareTo(other.value);

    public static bool operator ==(Number a, Number b) => a.Equals(b);

    public static bool operator !=(Number a, Number b) => !a.Equals(b);

    /// <summary>For keys and tests: "7/2", "-3", a double with a point.</summary>
    public override string ToString() => IsExact
        ? (denominator == 1 ? numerator.ToString(CultureInfo.InvariantCulture) : $"{numerator}/{denominator}")
        : value.ToString("R", CultureInfo.InvariantCulture);
}
