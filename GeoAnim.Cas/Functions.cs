using System.Numerics;

namespace GeoAnim.Cas;

/// <summary>Powers of numbers (exact roots) and the functions: their known exact values, else their numbers.</summary>
internal static class Functions
{
    /// <summary>The names of the functions (sqrt, root(n, x), exp, abs, sin, cos, tan, ln, log).</summary>
    public static readonly string[] Names = ["sqrt", "root", "exp", "abs", "sin", "cos", "tan", "ln", "log"];

    /// <summary>
    /// a^n for numbers: whole n exact, roots exact as far as they go (√8 = 2√2, √(1/2) = √2/2, ∛(−8) = −2), else a
    /// double.
    /// </summary>
    public static Expr NumberPower(Number a, Number n)
    {
        if (!a.IsExact || !n.IsExact)
        {
            return Expr.Of(Number.Float(RealPower(a.Value, n.Value)));
        }
        if (n.IsInteger)
        {
            return Expr.Of(a.Power(n.Numerator));
        }
        BigInteger p = n.Numerator, q = n.Denominator;
        if (q > 12)
        {
            return Expr.Of(Number.Float(RealPower(a.Value, n.Value)));
        }
        // a^(p/q) = (a^p)^(1/q)
        Number ap = a.Power(p);
        if (ap.IsNegative)
        {
            if (q.IsEven)
            {
                throw new FormatException(q == 2 && p.IsOne ? $"sqrt({a}) is no real number." : $"({a})^({n}) is no real number.");
            }
            return Negated(NumberPower(-ap, Number.Of(BigInteger.One, q)));
        }
        // (N/D)^(1/q) = (N·D^(q−1))^(1/q) / D
        int k = (int)q;
        (BigInteger outside, BigInteger inside) = Extract(ap.Numerator * BigInteger.Pow(ap.Denominator, k - 1), k);
        // (made directly: Mul would work the root out again)
        Number front = Number.Of(outside, ap.Denominator);
        if (inside.IsOne)
        {
            return Expr.Of(front);
        }
        var root = new Power(Expr.Of(Number.Of(inside)), Expr.Of(Number.Of(BigInteger.One, q)));
        return front.IsOne ? root : new Product([Expr.Of(front), root]);
    }

    // −(c·root) made directly
    private static Expr Negated(Expr e) => e switch
    {
        Num n => Expr.Of(-n.Value),
        Product { Factors: [Num n, ..] } p => new Product([Expr.Of(-n.Value), .. p.Factors.Skip(1)]),
        _ => new Product([Expr.MinusOne, e]),
    };

    // m = outside^q · inside, with inside as small as it goes (a whole q-th power at once, else the factors up to 100000)
    private static (BigInteger Outside, BigInteger Inside) Extract(BigInteger m, int q)
    {
        BigInteger root = IntegerRoot(m, q);
        if (BigInteger.Pow(root, q) == m)
        {
            return (root, BigInteger.One);
        }
        BigInteger outside = BigInteger.One;
        for (int f = 2; f <= 100_000; f++)
        {
            BigInteger fq = BigInteger.Pow(f, q);
            if (fq > m)
            {
                break;
            }
            while ((m % fq).IsZero)
            {
                m /= fq;
                outside *= f;
            }
        }
        return (outside, m);
    }

    // the whole q-th root (rounded down), by Newton's method
    private static BigInteger IntegerRoot(BigInteger m, int q)
    {
        if (m < 2)
        {
            return m;
        }
        // a start above the root: 2^(bits/q + 1)
        BigInteger x = BigInteger.One << (int)(m.GetBitLength() / q + 1);
        while (true)
        {
            BigInteger next = ((q - 1) * x + m / BigInteger.Pow(x, q - 1)) / q;
            if (next >= x)
            {
                return x;
            }
            x = next;
        }
    }

    /// <summary>A real power (also odd roots of negative numbers: (−8)^(1/3) = −2).</summary>
    public static double RealPower(double a, double n)
    {
        if (a < 0 && Math.Abs(n - Math.Round(n)) > 1e-12)
        {
            // n = p/q with odd q
            Number fraction = Number.FromDouble(n);
            if (fraction.IsExact && fraction.Denominator % 2 == 1)
            {
                double r = Math.Pow(-a, n);
                return fraction.Numerator % 2 == 0 ? r : -r;
            }
        }
        return Math.Pow(a, n);
    }

    public static double RealPower(double a, Expr n) => RealPower(a, n.ToDouble());

    public static double Numeric(string name, IReadOnlyList<double> a) => name switch
    {
        "abs" => Math.Abs(a[0]),
        "sin" => Math.Sin(a[0]),
        "cos" => Math.Cos(a[0]),
        "tan" => Math.Tan(a[0]),
        "ln" => a[0] > 0 ? Math.Log(a[0]) : throw new FormatException($"ln({a[0]}) is not defined."),
        "log" => a[0] > 0 ? Math.Log10(a[0]) : throw new FormatException($"log({a[0]}) is not defined."),
        _ => throw new FormatException($"There is no function \"{name}\"."),
    };

    public static Expr Call(string name, IReadOnlyList<Expr> a)
    {
        Expr Single() => a.Count == 1 ? a[0] : throw new FormatException($"{name} takes one argument: {name}(x).");
        switch (name)
        {
            case "sqrt":
                return Expr.Pow(Single(), Expr.Half);
            case "root":
                // root(3, x): the third root
                return a.Count == 2 && a[0] is Num { Value.IsInteger: true } n && n.Value.Numerator > 0
                    ? Expr.Pow(a[1], Expr.Of(Number.Of(1, n.Value.Numerator)))
                    : throw new FormatException("root(n, x): the n-th root of x (n a whole number).");
            case "exp":
                return Expr.Pow(Expr.E, Single());
        }
        Expr x = Single();
        if (x is Num { Value.IsExact: false } f)
        {
            return Expr.Of(Number.Float(Numeric(name, [f.Value.Value])));
        }
        switch (name)
        {
            case "abs":
                if (x is Num exact)
                {
                    return Expr.Of(exact.Value.Abs());
                }
                if (x.IsConstant)
                {
                    double v = x.ToDouble();
                    return v >= 0 ? x : Expr.Mul([Expr.MinusOne, x]);
                }
                break;
            case "ln":
                if (x is Num { Value.IsOne: true })
                {
                    return Expr.Zero;
                }
                if (x is Sym { Name: "e" })
                {
                    return Expr.One;
                }
                if (x is Power { Base: Sym { Name: "e" } } p)
                {
                    return p.Exponent;
                }
                if (x is Num { Value.Sign: <= 0 })
                {
                    throw new FormatException($"ln({x}) is not defined.");
                }
                break;
            case "log":
                if (x is Num { Value.IsInteger: true, Value.Sign: > 0 } ten)
                {
                    BigInteger m = ten.Value.Numerator;
                    int zeros = 0;
                    while (m % 10 == 0)
                    {
                        m /= 10;
                        zeros++;
                    }
                    if (m == 1)
                    {
                        return Expr.Of(zeros);
                    }
                }
                break;
            case "sin":
            case "cos":
            case "tan":
                if (MultipleOfPi(x) is { } k && Trigonometry(name, k) is { } known)
                {
                    return known;
                }
                break;
            default:
                throw new FormatException($"There is no function \"{name}\" ({string.Join(", ", Names)}).");
        }
        return new Call(name, [x]);
    }

    // x = k·π (k a fraction), else null
    private static Number? MultipleOfPi(Expr x) => x switch
    {
        Num { Value.IsZero: true } => Number.Zero,
        Sym { Name: "pi" } => Number.One,
        Product { Factors: [Num { Value.IsExact: true } k, Sym { Name: "pi" }] } => k.Value,
        _ => null,
    };

    // sin, cos, tan of k·π where k is a multiple of 1/6 or 1/4
    private static Expr? Trigonometry(string name, Number k)
    {
        Expr? Sine(Number t)
        {
            // t in [0, 2)
            Number two = Number.Of(2);
            var whole = new BigInteger(Math.Floor(t.Value / 2));
            t -= Number.Of(whole) * two;
            if (t.CompareTo(Number.One) >= 0)
            {
                return Sine(t - Number.One) is { } s ? Expr.Mul([Expr.MinusOne, s]) : null;
            }
            if (t.CompareTo(Number.Of(1, 2)) > 0)
            {
                t = Number.One - t;
            }
            return t.ToString() switch
            {
                "0" => Expr.Zero,
                "1/6" => Expr.Half,
                "1/4" => Expr.Mul([Expr.Half, Expr.Pow(Expr.Of(2), Expr.Half)]),
                "1/3" => Expr.Mul([Expr.Half, Expr.Pow(Expr.Of(3), Expr.Half)]),
                "1/2" => Expr.One,
                _ => null,
            };
        }
        Expr? sin = Sine(k), cos = Sine(k + Number.Of(1, 2));
        return name switch
        {
            "sin" => sin,
            "cos" => cos,
            _ => sin == null || cos == null ? null
                : cos is Num { Value.IsZero: true } ? throw new FormatException($"tan({Printer.Print(Expr.Mul([Expr.Of(k), Expr.Pi]))}) is not defined.")
                : Expr.Mul([sin, Expr.Pow(cos, Expr.MinusOne)]),
        };
    }
}
