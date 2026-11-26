using System.Numerics;

namespace GeoAnim.Cas;

/// <summary>Multiplying out, factoring, the vertex form; polynomials in one variable.</summary>
public static class Algebra
{
    /// <summary>Everything multiplied out: 3x − 2(x + 1) = x − 2, (x + 1)² = x² + 2x + 1.</summary>
    public static Expr Expand(Expr e)
    {
        switch (e)
        {
            case Sum s:
                return Expr.Add(s.Terms.Select(Expand));
            case Product p:
                return p.Factors.Select(Expand).Aggregate(Expr.One, Distribute);
            case Power { Exponent: Num { Value.IsInteger: true } n } p when n.Value.Numerator > 1 && n.Value.Numerator <= 30:
                {
                    Expr b = Expand(p.Base);
                    if (b is not Sum)
                    {
                        return Expr.Pow(b, p.Exponent);
                    }
                    Expr result = Expr.One;
                    for (int k = 0; k < (int)n.Value.Numerator; k++)
                    {
                        result = Distribute(result, b);
                    }
                    return result;
                }
            case Power p:
                return Expr.Pow(Expand(p.Base), Expand(p.Exponent));
            case Call c:
                return Expr.Call(c.Name, c.Arguments.Select(Expand).ToList());
            default:
                return e;
        }
    }

    // a · b with every term of the one times every term of the other
    private static Expr Distribute(Expr a, Expr b)
    {
        IReadOnlyList<Expr> left = a is Sum sa ? sa.Terms : [a], right = b is Sum sb ? sb.Terms : [b];
        return Expr.Add(left.SelectMany(l => right.Select(r => Expr.Mul([l, r]))));
    }

    /// <summary>
    /// The coefficients of a polynomial in <paramref name="x"/> (index: the power) – null when it is none (x in a root, a
    /// function, a denominator, a power that is not whole and positive). The coefficients may hold other variables.
    /// </summary>
    public static List<Expr>? Coefficients(Expr e, string x)
    {
        var coefficients = new List<Expr>();
        foreach (Expr term in Expand(e) is Sum s ? s.Terms : [Expand(e)])
        {
            int degree = 0;
            var rest = new List<Expr>();
            foreach (Expr f in term is Product p ? p.Factors : [term])
            {
                if (f is Sym s1 && s1.Name == x)
                {
                    degree += 1;
                }
                else if (f is Power { Base: Sym s2, Exponent: Num { Value.IsInteger: true } n } && s2.Name == x && n.Value.Numerator > 0)
                {
                    degree += (int)n.Value.Numerator;
                }
                else if (f.FreeSymbols().Contains(x))
                {
                    return null;
                }
                else
                {
                    rest.Add(f);
                }
            }
            while (coefficients.Count <= degree)
            {
                coefficients.Add(Expr.Zero);
            }
            coefficients[degree] = Expr.Add([coefficients[degree], Expr.Mul(rest)]);
        }
        return coefficients;
    }

    /// <summary>The one variable of a term (for f(x), table, factor); none or several: an error.</summary>
    public static string Variable(Expr e, string what)
    {
        List<string> names = e.FreeSymbols().ToList();
        return names.Count == 1 ? names[0]
            : names.Count == 0 ? throw new FormatException($"{what}: \"{Printer.Print(e)}\" has no variable.")
            : throw new FormatException($"{what}: \"{Printer.Print(e)}\" has more than one variable ({string.Join(", ", names)}).");
    }

    /// <summary>
    /// As a product: the number in front, x^k, (qx − p) for every rational zero p/q (each as often as it is one), the rest
    /// as it is: 2x² − 2 = 2(x − 1)(x + 1). Only polynomials in one variable with exact numbers; else multiplied out.
    /// </summary>
    public static Expr Factor(Expr e)
    {
        Expr expanded = Expand(e);
        List<string> names = expanded.FreeSymbols().ToList();
        if (names.Count != 1 || Coefficients(expanded, names[0]) is not { } coefficients
            || !coefficients.All(c => c is Num { Value.IsExact: true }))
        {
            return expanded;
        }
        Expr x = Expr.Symbol(names[0]);
        List<Number> poly = coefficients.Select(c => ((Num)c).Value.AsDecimal(false)).ToList();
        // the number in front: whole coefficients without a common factor, the highest positive
        BigInteger lcm = poly.Aggregate(BigInteger.One, (a, c) => a / BigInteger.GreatestCommonDivisor(a, c.Denominator) * c.Denominator);
        List<BigInteger> whole = poly.Select(c => (c * Number.Of(lcm)).Numerator).ToList();
        BigInteger gcd = whole.Aggregate(BigInteger.Zero, BigInteger.GreatestCommonDivisor);
        if (whole[^1].Sign < 0)
        {
            gcd = -gcd;
        }
        Number front = Number.Of(gcd, lcm);
        whole = whole.Select(w => w / gcd).ToList();
        var factors = new List<Expr> { Expr.Of(front) };
        // x^k
        int k = 0;
        while (whole.Count > 1 && whole[0].IsZero)
        {
            whole.RemoveAt(0);
            k++;
        }
        if (k > 0)
        {
            factors.Add(Expr.Pow(x, Expr.Of(k)));
        }
        // the rational zeros p/q: p divides the last, q the first
        bool found = true;
        while (found && whole.Count > 2)
        {
            found = false;
            foreach ((BigInteger p, BigInteger q) in Candidates(whole[0], whole[^1]))
            {
                if (Divide(whole, p, q) is { } quotient)
                {
                    factors.Add(Expr.Add([Expr.Mul([Expr.Of(Number.Of(q)), x]), Expr.Of(Number.Of(-p))]));
                    whole = quotient;
                    found = true;
                    break;
                }
            }
        }
        if (whole.Count == 2)
        {
            // a·x + b: with whole numbers, a > 0
            factors.Add(Expr.Add([Expr.Mul([Expr.Of(Number.Of(whole[1])), x]), Expr.Of(Number.Of(whole[0]))]));
        }
        else if (whole.Count > 2)
        {
            factors.Add(Expr.Add(whole.Select((c, i) => Expr.Mul([Expr.Of(Number.Of(c)), Expr.Pow(x, Expr.Of(i))]))));
        }
        return Expr.Mul(factors);
    }

    // p/q with p | last (the constant), q | first (the highest coefficient), both signs, small ones first
    private static IEnumerable<(BigInteger P, BigInteger Q)> Candidates(BigInteger constant, BigInteger leading)
    {
        List<BigInteger> ps = Divisors(constant), qs = Divisors(leading);
        var seen = new HashSet<(BigInteger, BigInteger)>();
        foreach ((BigInteger p, BigInteger q) in ps.SelectMany(p => qs.Select(q => (p, q))).OrderBy(c => (double)c.p / (double)c.q))
        {
            BigInteger g = BigInteger.GreatestCommonDivisor(p, q);
            foreach (int sign in new[] { 1, -1 })
            {
                if (seen.Add((sign * p / g, q / g)))
                {
                    yield return (sign * p / g, q / g);
                }
            }
        }
    }

    // the divisors (those up to a million and their partners: enough for the numbers of a worksheet)
    private static List<BigInteger> Divisors(BigInteger n)
    {
        n = BigInteger.Abs(n);
        var result = new List<BigInteger>();
        for (BigInteger d = 1; d * d <= n && d < 1_000_000; d++)
        {
            if ((n % d).IsZero)
            {
                result.Add(d);
                if (d != n / d)
                {
                    result.Add(n / d);
                }
            }
        }
        return result;
    }

    // the polynomial (whole coefficients, from x^0) divided by (qx − p), when it goes without remainder
    private static List<BigInteger>? Divide(List<BigInteger> poly, BigInteger p, BigInteger q)
    {
        // from the highest: b(n−1) = a(n)/q, b(i−1) = (a(i) + p·b(i))/q
        int n = poly.Count - 1;
        var quotient = new BigInteger[n];
        BigInteger carry = 0;
        for (int i = n; i >= 1; i--)
        {
            BigInteger value = poly[i] + carry;
            if (!(value % q).IsZero)
            {
                return null;
            }
            quotient[i - 1] = value / q;
            carry = p * quotient[i - 1];
        }
        return (poly[0] + carry).IsZero ? [.. quotient] : null;
    }

    /// <summary>The vertex form of a quadratic term: a(x − d)² + e.</summary>
    public static Expr Vertex(Expr e)
    {
        string name = Variable(e, "vertex");
        if (Coefficients(e, name) is not { Count: 3 } c || c[2] is Num { Value.IsZero: true })
        {
            throw new FormatException($"vertex: \"{Printer.Print(e)}\" is no quadratic term (a x^2 + b x + c).");
        }
        Expr a = c[2], b = c[1], x = Expr.Symbol(name);
        // d = −b/(2a), e = c − b²/(4a)
        Expr d = Expr.Mul([Expr.MinusOne, b, Expr.Pow(Expr.Mul([Expr.Of(2), a]), Expr.MinusOne)]);
        Expr height = Expand(Expr.Add([c[0], Expr.Mul([Expr.MinusOne, Expr.Pow(b, Expr.Of(2)), Expr.Pow(Expr.Mul([Expr.Of(4), a]), Expr.MinusOne)])]));
        Expr square = d is Num { Value.IsZero: true } ? Expr.Pow(x, Expr.Of(2)) : Expr.Pow(Expr.Add([x, Expr.Mul([Expr.MinusOne, d])]), Expr.Of(2));
        return Expr.Add([Expr.Mul([a, square]), height]);
    }
}
