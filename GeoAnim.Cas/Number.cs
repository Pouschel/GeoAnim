using System.Globalization;
using System.Numerics;

namespace GeoAnim.Cas;

/// <summary>
/// A number: exact as a fraction of two whole numbers of any size (BigInteger; cancelled, the denominator positive),
/// or – where nothing exact is possible (sin 1, N(…)) – a double.
/// </summary>
public readonly struct Number : IEquatable<Number>, IComparable<Number>
{
    private readonly BigInteger numerator;
    private readonly BigInteger denominator;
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

    public BigInteger Numerator => numerator;

    public BigInteger Denominator => IsExact ? denominator : BigInteger.One;

    private Number(BigInteger numerator, BigInteger denominator)
    {
        this.numerator = numerator;
        this.denominator = denominator;
        value = ToDouble(numerator, denominator);
        IsExact = true;
    }

    private Number(double value)
    {
        numerator = BigInteger.Zero;
        denominator = BigInteger.One;
        this.value = value;
        IsExact = false;
    }

    // n/d as a double, also when n or d are larger than a double
    private static double ToDouble(BigInteger n, BigInteger d)
    {
        double a = (double)n, b = (double)d;
        if (!double.IsInfinity(a) && !double.IsInfinity(b))
        {
            return a / b;
        }
        return n.IsZero ? 0 : n.Sign * Math.Exp(BigInteger.Log(BigInteger.Abs(n)) - BigInteger.Log(d));
    }

    public static readonly Number Zero = new(BigInteger.Zero, BigInteger.One);

    public static readonly Number One = new(BigInteger.One, BigInteger.One);

    public static readonly Number MinusOne = new(BigInteger.MinusOne, BigInteger.One);

    public static Number Of(BigInteger whole) => new(whole, BigInteger.One);

    /// <summary>n/d, cancelled.</summary>
    public static Number Of(BigInteger n, BigInteger d)
    {
        if (d.IsZero)
        {
            throw new DivideByZeroException();
        }
        if (d.Sign < 0)
        {
            n = -n;
            d = -d;
        }
        BigInteger g = BigInteger.GreatestCommonDivisor(n, d);
        return g > BigInteger.One ? new Number(n / g, d / g) : new Number(n, d);
    }

    /// <summary>A double as a fraction where it is one with a small denominator (0.5, 1.25, 0.1), else as it is.</summary>
    public static Number FromDouble(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x))
        {
            return Float(x);
        }
        if (Math.Abs(x - Math.Round(x)) < 1e-12)
        {
            return Of(new BigInteger(Math.Round(x)));
        }
        // a short decimal (as typed: 1.5, 0.125): its fraction
        for (long d = 10; d <= 1_000_000; d *= 10)
        {
            double n = x * d;
            if (Math.Abs(n - Math.Round(n)) < 1e-9 * d)
            {
                return Of(new BigInteger(Math.Round(n)), d).AsDecimal();
            }
        }
        return Float(x);
    }

    public static Number Float(double x) => new(x);

    public bool IsZero => IsExact ? numerator.IsZero : value == 0;

    public bool IsOne => IsExact && numerator.IsOne && denominator.IsOne;

    public bool IsInteger => IsExact && denominator.IsOne;

    public bool IsNegative => IsExact ? numerator.Sign < 0 : value < 0;

    public int Sign => IsExact ? numerator.Sign : Math.Sign(value);

    public double Value => value;

    public static Number operator -(Number a) => a.IsExact ? new Number(-a.numerator, a.denominator) { IsDecimal = a.IsDecimal } : Float(-a.value);

    public static Number operator +(Number a, Number b) => a.IsExact && b.IsExact
        ? Of(a.numerator * b.denominator + b.numerator * a.denominator, a.denominator * b.denominator).AsDecimal(a.IsDecimal || b.IsDecimal)
        : Float(a.value + b.value);

    public static Number operator -(Number a, Number b) => a + -b;

    public static Number operator *(Number a, Number b) => a.IsExact && b.IsExact
        ? Of(a.numerator * b.numerator, a.denominator * b.denominator).AsDecimal(a.IsDecimal || b.IsDecimal)
        : Float(a.value * b.value);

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

    /// <summary>The number to a whole power, exact (a power that would have more than a million digits: an error).</summary>
    public Number Power(BigInteger exponent)
    {
        if (!IsExact)
        {
            return Float(Math.Pow(value, (double)exponent));
        }
        if (exponent.Sign < 0)
        {
            return IsZero ? throw new DivideByZeroException() : Reciprocal().Power(-exponent);
        }
        if (!numerator.IsZero && BigInteger.Abs(numerator) > BigInteger.One || denominator > BigInteger.One)
        {
            double digits = (double)exponent * Math.Max(BigInteger.Log10(BigInteger.Abs(numerator) + 1), BigInteger.Log10(denominator));
            if (digits > 1_000_000)
            {
                throw new FormatException("The number would have more than a million digits.");
            }
        }
        int e = (int)exponent;
        return Of(BigInteger.Pow(numerator, e), BigInteger.Pow(denominator, e)).AsDecimal(IsDecimal);
    }

    public bool Equals(Number other) => IsExact && other.IsExact ? numerator == other.numerator && denominator == other.denominator : value == other.value;

    public override bool Equals(object? obj) => obj is Number other && Equals(other);

    public override int GetHashCode() => IsExact ? HashCode.Combine(numerator, denominator) : value.GetHashCode();

    public int CompareTo(Number other) => IsExact && other.IsExact ? (this - other).Sign : value.CompareTo(other.value);

    public static bool operator ==(Number a, Number b) => a.Equals(b);

    public static bool operator !=(Number a, Number b) => !a.Equals(b);

    /// <summary>For keys and tests: "7/2", "-3", a double with a point.</summary>
    public override string ToString() => IsExact
        ? (denominator.IsOne ? numerator.ToString(CultureInfo.InvariantCulture) : $"{numerator}/{denominator}")
        : value.ToString("R", CultureInfo.InvariantCulture);
}
