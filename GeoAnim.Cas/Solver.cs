using System.Numerics;
using System.Text;

namespace GeoAnim.Cas;

/// <summary>
/// The solutions of an equation or a system: rows of values, one per variable (an equation in x: one row per solution).
/// Also: every number is one (0 = 0), there are infinitely many (a system), approximate (found by numbers).
/// </summary>
public sealed class Solutions(IReadOnlyList<string> variables, IReadOnlyList<IReadOnlyList<Expr>> rows)
{
    public IReadOnlyList<string> Variables { get; } = variables;

    public IReadOnlyList<IReadOnlyList<Expr>> Rows { get; } = rows;

    /// <summary>Every number is a solution (0 = 0).</summary>
    public bool All { get; init; }

    /// <summary>Infinitely many (a system whose equations say the same).</summary>
    public bool Infinite { get; init; }

    public int Count => Rows.Count;

    /// <summary>The k-th solution (from 1): an equation in one variable its value, a system its row.</summary>
    public object Item(int k)
    {
        if (k < 1 || k > Rows.Count)
        {
            throw new FormatException(Rows.Count == 0 ? "There is no solution." : $"[{k}]: there {(Rows.Count == 1 ? "is 1 solution" : $"are {Rows.Count} solutions")}.");
        }
        return Variables.Count == 1 ? Rows[k - 1][0] : new Solutions(Variables, [Rows[k - 1]]);
    }

    /// <summary>The value of a variable (a system with one solution).</summary>
    public Expr Of(string variable)
    {
        int index = Variables.ToList().IndexOf(variable);
        if (index < 0)
        {
            throw new FormatException($".{variable}: the variables are {string.Join(", ", Variables)}.");
        }
        return Rows.Count == 1 ? Rows[0][index]
            : throw new FormatException(Rows.Count == 0 ? "There is no solution." : $".{variable}: there are {Rows.Count} solutions – L[1].{variable}.");
    }

    /// <summary>
    /// As AsciiMath: x = 2; x_1 = -3; x_2 = 2; x = 1, y = 2 (a system); L = {} (none); L = RR (all numbers).
    /// </summary>
    public string Print(PrintOptions? options = null)
    {
        if (All)
        {
            return "L = RR";
        }
        if (Infinite)
        {
            return "text(unendlich viele Lösungen)";
        }
        if (Rows.Count == 0)
        {
            return "L = {}";
        }
        var text = new StringBuilder();
        for (int r = 0; r < Rows.Count; r++)
        {
            for (int v = 0; v < Variables.Count; v++)
            {
                if (text.Length > 0)
                {
                    // (AsciiMath writes ";" without room after it: "\ " is a space)
                    text.Append(Variables.Count > 1 && v > 0 ? ", " : "; \\ \\ ");
                }
                text.Append(Variables[v]).Append(Rows.Count > 1 ? "_" + (r + 1) : "").Append(" = ").Append(Printer.Print(Rows[r][v], options));
            }
        }
        return text.ToString();
    }

    /// <summary>The set: L = {-3; 2} (a system: L = {(1; 2)}).</summary>
    public string Set(PrintOptions? options = null) => All ? "L = RR" : Infinite ? Print(options)
        : "L = {" + string.Join("; ", Rows.Select(r => r.Count == 1 ? Printer.Print(r[0], options) : "(" + string.Join("; ", r.Select(v => Printer.Print(v, options))) + ")")) + "}";

    public override string ToString() => Print();
}

/// <summary>
/// Solving: an equation in one variable exactly where it goes (linear, quadratic, polynomials with rational zeros, with
/// fractions; one occurrence of the variable undone step by step: 2^x = 8, sqrt(x) = 3, ln(x) = 2), else by numbers;
/// linear systems exactly (Gauss); two equations of which one is linear by putting it into the other.
/// </summary>
public static class Solver
{
    /// <summary>
    /// The solutions of the equations (each as left − right = 0) in the variables (none given: the variables of the
    /// equations).
    /// </summary>
    public static Solutions Solve(IReadOnlyList<Expr> equations, IReadOnlyList<string>? variables = null)
    {
        variables ??= equations.SelectMany(e => e.FreeSymbols()).Distinct().Order(StringComparer.Ordinal).ToList();
        if (variables.Count == 0)
        {
            throw new FormatException("solve: the equation has no variable.");
        }
        if (equations.Count == 1 && variables.Count == 1)
        {
            return One(equations[0], variables[0]);
        }
        if (equations.Count != variables.Count)
        {
            throw new FormatException($"solve: {equations.Count} equation{(equations.Count == 1 ? "" : "s")} for {variables.Count} variables ({string.Join(", ", variables)}): as many equations as variables.");
        }
        return Linear(equations, variables) ?? Substituted(equations, variables)
            ?? throw new FormatException("solve: only linear systems, or two equations of which one is linear in a variable.");
    }

    // ------------------------------------------------------------------ one equation

    private static Solutions One(Expr e, string x)
    {
        if (!e.FreeSymbols().Contains(x))
        {
            bool zero = Algebra.Expand(e) is Num { Value.IsZero: true };
            return new Solutions([x], []) { All = zero };
        }
        List<Expr>? found = Exact(e, x);
        bool approximate = false;
        if (found == null)
        {
            found = Numeric(e, x);
            approximate = true;
        }
        // (each once, from the smallest; what does not fulfil the equation – from squaring, a zero of a denominator – left out)
        var distinct = new List<Expr>();
        foreach (Expr s in found.OrderBy(s => s.IsConstant ? s.ToDouble() : 0).ThenBy(s => Printer.Print(s).StartsWith('-') ? 0 : 1))
        {
            if (!distinct.Any(d => d.Equals(s) || d.IsConstant && s.IsConstant && Math.Abs(d.ToDouble() - s.ToDouble()) < 1e-9)
                && (approximate || Fulfils(e, x, s)))
            {
                distinct.Add(s);
            }
        }
        return new Solutions([x], distinct.Select(s => (IReadOnlyList<Expr>)[s]).ToList());
    }

    // whether s makes e zero (by numbers; with parameters: taken as true)
    private static bool Fulfils(Expr e, string x, Expr s)
    {
        if (!s.IsConstant || e.FreeSymbols().Any(n => n != x))
        {
            return true;
        }
        try
        {
            double value = Evaluate(e, x, s.ToDouble());
            return Math.Abs(value) < 1e-8 * Math.Max(1, Math.Abs(s.ToDouble()));
        }
        catch (Exception ex) when (ex is FormatException or ArithmeticException)
        {
            return false;
        }
    }

    // the exact solutions, or null (then by numbers)
    private static List<Expr>? Exact(Expr e, string x)
    {
        // x once: undone step by step (x^3 = 2: the third root of 2, x^2 = a: ±sqrt(a))
        if (Occurrences(e, x) == 1 && Isolate(e, Expr.Zero, x) is { } isolated)
        {
            return isolated;
        }
        (Expr numerator, _) = Algebra.Fraction(e, x);
        if (Algebra.Coefficients(numerator, x) is { } coefficients)
        {
            return Roots(coefficients);
        }
        return Isolate(e, Expr.Zero, x);
    }

    /// <summary>The zeros of a polynomial (coefficients from x^0): exact where it goes, else by numbers.</summary>
    public static List<Expr> Roots(List<Expr> c)
    {
        c = c.ToList();
        while (c.Count > 1 && c[^1] is Num { Value.IsZero: true })
        {
            c.RemoveAt(c.Count - 1);
        }
        int degree = c.Count - 1;
        if (degree == 0)
        {
            return [];
        }
        if (degree == 1)
        {
            return [Algebra.Expand(Expr.Mul([Expr.MinusOne, c[0], Expr.Pow(c[1], Expr.MinusOne)]))];
        }
        if (c.All(k => k is Num { Value.IsExact: true }))
        {
            // the rational zeros, then what is left
            (List<Number> rational, List<BigInteger> rest) = Algebra.RationalRoots(c.Select(k => ((Num)k).Value).ToList());
            List<Expr> roots = [.. rational.Select(r => Expr.Of(r))];
            if (rest.Count == 3)
            {
                roots.AddRange(Quadratic(rest.Select(r => Expr.Of(Number.Of(r))).ToList()));
            }
            else if (rest.Count > 3)
            {
                roots.AddRange(RealRoots(rest.Select(r => (double)r).ToArray()).Select(r => Expr.Of(Number.Float(r))));
            }
            return roots;
        }
        if (degree == 2)
        {
            return Quadratic(c);
        }
        if (c.All(k => k.IsConstant))
        {
            return [.. RealRoots(c.Select(k => k.ToDouble()).ToArray()).Select(r => Expr.Of(Number.Float(r)))];
        }
        throw new FormatException("solve: with parameters only equations of degree 1 or 2.");
    }

    // a x² + b x + c = 0: (−b ± √D)/(2a), D = b² − 4ac (D < 0: none; D = 0: one)
    private static List<Expr> Quadratic(List<Expr> c)
    {
        Expr a = c[2], b = c[1];
        Expr d = Algebra.Expand(Expr.Add([Expr.Pow(b, Expr.Of(2)), Expr.Mul([Expr.Of(-4), a, c[0]])]));
        if (d.IsConstant)
        {
            double sign = d.ToDouble();
            if (sign < -1e-12)
            {
                return [];
            }
            if (Math.Abs(sign) <= 1e-12 && (d is Num || Math.Abs(sign) == 0))
            {
                return [Algebra.Expand(Expr.Mul([Expr.MinusOne, b, Expr.Pow(Expr.Mul([Expr.Of(2), a]), Expr.MinusOne)]))];
            }
        }
        Expr root = Expr.Pow(d, Expr.Half);
        Expr twoA = Expr.Pow(Expr.Mul([Expr.Of(2), a]), Expr.MinusOne);
        return [
            Algebra.Expand(Expr.Mul([Expr.Add([Expr.Mul([Expr.MinusOne, b]), Expr.Mul([Expr.MinusOne, root])]), twoA])),
            Algebra.Expand(Expr.Mul([Expr.Add([Expr.Mul([Expr.MinusOne, b]), root]), twoA])),
        ];
    }

    /// <summary>The real zeros of a polynomial with double coefficients (from x^0): between the zeros of its derivative.</summary>
    public static List<double> RealRoots(double[] c)
    {
        int n = c.Length - 1;
        while (n > 0 && c[n] == 0)
        {
            n--;
        }
        if (n <= 0)
        {
            return [];
        }
        if (n == 1)
        {
            return [-c[0] / c[1]];
        }
        double P(double t)
        {
            double v = 0;
            for (int i = n; i >= 0; i--)
            {
                v = v * t + c[i];
            }
            return v;
        }
        double[] derivative = Enumerable.Range(1, n).Select(i => i * c[i]).ToArray();
        double bound = 1 + Enumerable.Range(0, n).Max(i => Math.Abs(c[i] / c[n]));
        var points = new List<double> { -bound };
        points.AddRange(RealRoots(derivative).Where(r => r > -bound && r < bound).Order());
        points.Add(bound);
        var roots = new List<double>();
        for (int i = 0; i < points.Count; i++)
        {
            double a = points[i];
            // a double zero (touching at a turning point)
            if (Math.Abs(P(a)) < 1e-10 * Math.Max(1, Math.Abs(c[n])))
            {
                roots.Add(a);
                continue;
            }
            if (i + 1 < points.Count && Math.Sign(P(a)) != Math.Sign(P(points[i + 1])) && Math.Abs(P(points[i + 1])) >= 1e-10)
            {
                roots.Add(Bisect(P, a, points[i + 1]));
            }
        }
        return roots.Select(r => Math.Round(r, 10)).Distinct().ToList();
    }

    private static double Bisect(Func<double, double> f, double a, double b)
    {
        double fa = f(a);
        for (int i = 0; i < 200 && b - a > 1e-15 * Math.Max(1, Math.Abs(a)); i++)
        {
            double m = (a + b) / 2, fm = f(m);
            if (fm == 0)
            {
                return m;
            }
            if (Math.Sign(fm) == Math.Sign(fa))
            {
                (a, fa) = (m, fm);
            }
            else
            {
                b = m;
            }
        }
        return (a + b) / 2;
    }

    // the variable occurs once: undone step by step (left = right); null where that does not go
    private static List<Expr>? Isolate(Expr left, Expr right, string x)
    {
        if (Occurrences(left, x) != 1)
        {
            return null;
        }
        switch (left)
        {
            case Sym:
                return [right];
            case Sum s:
                {
                    Expr with = s.Terms.Single(t => t.FreeSymbols().Contains(x));
                    Expr others = Expr.Add(s.Terms.Where(t => !ReferenceEquals(t, with)));
                    return Isolate(with, Expr.Add([right, Expr.Mul([Expr.MinusOne, others])]), x);
                }
            case Product p:
                {
                    Expr with = p.Factors.Single(f => f.FreeSymbols().Contains(x));
                    Expr others = Expr.Mul(p.Factors.Where(f => !ReferenceEquals(f, with)));
                    return Isolate(with, Expr.Mul([right, Expr.Pow(others, Expr.MinusOne)]), x);
                }
            case Power { Exponent: Num { Value.IsExact: true } n } p:
                {
                    // u^(p/q) = r: u = r^(q/p) (p even: ±)
                    BigInteger top = n.Value.Numerator;
                    Expr inverse = Expr.Of(n.Value.Reciprocal());
                    if (top.IsEven)
                    {
                        if (right.IsConstant && right.ToDouble() < 0)
                        {
                            return [];
                        }
                        Expr r = Expr.Pow(right, inverse);
                        return [.. (Isolate(p.Base, r, x) ?? []), .. (Isolate(p.Base, Expr.Mul([Expr.MinusOne, r]), x) ?? [])];
                    }
                    if (right.IsConstant && right.ToDouble() < 0 && n.Value.Denominator.IsEven)
                    {
                        return [];
                    }
                    return Isolate(p.Base, Expr.Pow(right, inverse), x);
                }
            case Power p when !p.Base.FreeSymbols().Contains(x):
                {
                    // a^v = r: v = log_a(r)
                    if (right.IsConstant && right.ToDouble() <= 0)
                    {
                        return [];
                    }
                    return Isolate(p.Exponent, Logarithm(p.Base, right), x);
                }
            case Call { Name: "ln" } c:
                return Isolate(c.Arguments[0], Expr.Pow(Expr.E, right), x);
            case Call { Name: "log" } c:
                return Isolate(c.Arguments[0], Expr.Pow(Expr.Of(10), right), x);
            default:
                return null;
        }
    }

    // log_a(r): exact where a^k = r (2^x = 8: 3; 4^x = 2: 1/2), else ln(r)/ln(a)
    private static Expr Logarithm(Expr a, Expr r)
    {
        if (a is Num { Value.IsExact: true } an && r is Num { Value.IsExact: true } rn)
        {
            for (int q = 1; q <= 6; q++)
            {
                for (int p = -60; p <= 60; p++)
                {
                    if (p != 0 && BigInteger.GreatestCommonDivisor(p, q).IsOne && an.Value.Power(p) == rn.Value.Power(q))
                    {
                        return Expr.Of(Number.Of(p, q));
                    }
                }
            }
            if (rn.Value.IsOne)
            {
                return Expr.Zero;
            }
        }
        return a is Sym { Name: "e" } ? Expr.Call("ln", [r]) : Expr.Mul([Expr.Call("ln", [r]), Expr.Pow(Expr.Call("ln", [a]), Expr.MinusOne)]);
    }

    private static int Occurrences(Expr e, string x) => e switch
    {
        Sym s => s.Name == x ? 1 : 0,
        Sum s => s.Terms.Sum(t => Occurrences(t, x)),
        Product p => p.Factors.Sum(f => Occurrences(f, x)),
        Power p => Occurrences(p.Base, x) + Occurrences(p.Exponent, x),
        Call c => c.Arguments.Sum(a => Occurrences(a, x)),
        _ => 0,
    };

    // by numbers: sign changes between −100 and 100 (steps of 0.01), each made exact to 10 places
    private static List<Expr> Numeric(Expr e, string x)
    {
        if (e.FreeSymbols().Any(n => n != x))
        {
            throw new FormatException($"solve: \"{Printer.Print(e)} = 0\" cannot be solved exactly, and by numbers only without other variables.");
        }
        double F(double t)
        {
            try
            {
                return Evaluate(e, x, t);
            }
            catch (Exception ex) when (ex is FormatException or ArithmeticException)
            {
                return double.NaN;
            }
        }
        var roots = new List<double>();
        double previous = F(-100);
        for (int i = 1; i <= 20000; i++)
        {
            double t = -100 + i * 0.01, value = F(t);
            if (value == 0)
            {
                roots.Add(t);
            }
            else if (!double.IsNaN(previous) && !double.IsNaN(value) && previous != 0 && Math.Sign(previous) != Math.Sign(value))
            {
                double root = Bisect(F, t - 0.01, t);
                // (not a jump: a pole of tan, 1/x)
                if (Math.Abs(F(root)) < 1e-6)
                {
                    roots.Add(root);
                }
            }
            previous = value;
        }
        return [.. roots.Select(r => Math.Round(r, 10)).Distinct().Select(r => Expr.Of(Number.Float(r)))];
    }

    private static double Evaluate(Expr e, string x, double t) => e.ToDouble(n => n == x ? t : null);

    // ------------------------------------------------------------------ systems

    // all equations linear in the variables, with numbers as coefficients: Gauss–Jordan, exact; else null
    private static Solutions? Linear(IReadOnlyList<Expr> equations, IReadOnlyList<string> variables)
    {
        int n = variables.Count;
        var rows = new List<Number[]>();
        foreach (Expr equation in equations)
        {
            Expr rest = Algebra.Expand(equation);
            var row = new Number[n + 1];
            for (int v = 0; v < n; v++)
            {
                if (Algebra.Coefficients(rest, variables[v]) is not { } c || c.Count > 2)
                {
                    return null;
                }
                Expr coefficient = c.Count == 2 ? c[1] : Expr.Zero;
                if (coefficient is not Num { Value.IsExact: true } k)
                {
                    return null;
                }
                row[v] = k.Value;
                rest = Algebra.Expand(c[0]);
            }
            if (rest is not Num { Value.IsExact: true } constant)
            {
                return null;
            }
            // a x + b y + c = 0: a x + b y = −c
            row[n] = -constant.Value;
            rows.Add(row);
        }
        int rank = 0;
        var pivots = new List<int>();
        for (int column = 0; column < n && rank < rows.Count; column++)
        {
            int pivot = rows.FindIndex(rank, r => !r[column].IsZero);
            if (pivot < 0)
            {
                continue;
            }
            (rows[rank], rows[pivot]) = (rows[pivot], rows[rank]);
            Number lead = rows[rank][column];
            for (int k = 0; k <= n; k++)
            {
                rows[rank][k] /= lead;
            }
            for (int r = 0; r < rows.Count; r++)
            {
                if (r != rank && !rows[r][column].IsZero)
                {
                    Number factor = rows[r][column];
                    for (int k = 0; k <= n; k++)
                    {
                        rows[r][k] -= factor * rows[rank][k];
                    }
                }
            }
            pivots.Add(column);
            rank++;
        }
        if (rows.Skip(rank).Any(r => !r[n].IsZero))
        {
            return new Solutions(variables, []);
        }
        if (rank < n)
        {
            return new Solutions(variables, []) { Infinite = true };
        }
        var values = new Expr[n];
        for (int i = 0; i < n; i++)
        {
            values[pivots[i]] = Expr.Of(rows[i][n]);
        }
        return new Solutions(variables, [values]);
    }

    // two equations, one linear in a variable: that one solved for it and put into the other
    private static Solutions? Substituted(IReadOnlyList<Expr> equations, IReadOnlyList<string> variables)
    {
        if (equations.Count != 2)
        {
            return null;
        }
        for (int e = 0; e < 2; e++)
        {
            foreach (string v in variables)
            {
                if (Algebra.Coefficients(equations[e], v) is not { Count: 2 } c || c[1].FreeSymbols().Any())
                {
                    continue;
                }
                // v = −c0/c1
                Expr value = Algebra.Expand(Expr.Mul([Expr.MinusOne, c[0], Expr.Pow(c[1], Expr.MinusOne)]));
                string other = variables.Single(n => n != v);
                Solutions inner = One(equations[1 - e].Substitute(v, value), other);
                if (inner.All)
                {
                    return new Solutions(variables, []) { Infinite = true };
                }
                var rows = new List<IReadOnlyList<Expr>>();
                foreach (IReadOnlyList<Expr> row in inner.Rows)
                {
                    Expr found = Algebra.Expand(value.Substitute(other, row[0]));
                    rows.Add(variables.Select(n => n == v ? found : row[0]).ToList());
                }
                return new Solutions(variables, rows);
            }
        }
        return null;
    }
}
