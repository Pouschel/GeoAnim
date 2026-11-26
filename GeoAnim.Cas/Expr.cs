namespace GeoAnim.Cas;

/// <summary>
/// A term, always in its simplified form (made only through <see cref="Expr.Add"/>, <see cref="Expr.Mul"/>,
/// <see cref="Expr.Pow"/>, <see cref="Expr.Call"/>): numbers together, like terms collected (3x + x = 4x), equal
/// factors as powers (x · x = x²), roots of numbers as small as they go (√8 = 2√2), known values of functions
/// (sin(π/6) = 1/2). Sums in a product stay (2(x + 1)): multiplying out is <see cref="Algebra.Expand"/>.
/// Two terms are equal when their <see cref="Key"/> is.
/// </summary>
public abstract class Expr : IEquatable<Expr>
{
    private string? key;

    /// <summary>The term written so that equal terms have the same key (for collecting and comparing).</summary>
    public string Key => key ??= MakeKey();

    protected abstract string MakeKey();

    public bool Equals(Expr? other) => other is not null && Key == other.Key;

    public override bool Equals(object? obj) => obj is Expr other && Equals(other);

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Printer.Print(this);

    public static readonly Expr Zero = new Num(Number.Zero);

    public static readonly Expr One = new Num(Number.One);

    public static readonly Expr MinusOne = new Num(Number.MinusOne);

    public static readonly Expr Half = new Num(Number.Of(1, 2));

    public static readonly Expr Pi = new Sym("pi");

    public static readonly Expr E = new Sym("e");

    public static Expr Of(Number n) => new Num(n);

    public static Expr Of(long n) => new Num(Number.Of(n));

    public static Expr Symbol(string name) => name switch { "pi" => Pi, "e" => E, _ => new Sym(name) };

    public bool IsNumber(out Number n)
    {
        n = this is Num num ? num.Value : default;
        return this is Num;
    }

    /// <summary>Whether it has no variables (numbers, π, e, functions of them).</summary>
    public bool IsConstant => !FreeSymbols().Any();

    /// <summary>The variables in it (not π and e).</summary>
    public IEnumerable<string> FreeSymbols()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        Collect(this, found);
        return found;

        static void Collect(Expr e, SortedSet<string> found)
        {
            switch (e)
            {
                case Sym { IsNamedConstant: false } s:
                    found.Add(s.Name);
                    break;
                case Sum s:
                    s.Terms.ToList().ForEach(t => Collect(t, found));
                    break;
                case Product p:
                    p.Factors.ToList().ForEach(f => Collect(f, found));
                    break;
                case Power p:
                    Collect(p.Base, found);
                    Collect(p.Exponent, found);
                    break;
                case Call c:
                    c.Arguments.ToList().ForEach(a => Collect(a, found));
                    break;
            }
        }
    }

    /// <summary>The value as a double (only without variables).</summary>
    public double ToDouble() => ToDouble(_ => null);

    /// <summary>The value as a double, with numbers for the variables (fast: for solving and tables by numbers).</summary>
    public double ToDouble(Func<string, double?> values) => this switch
    {
        Num n => n.Value.Value,
        Sym { Name: "pi" } => Math.PI,
        Sym { Name: "e" } => Math.E,
        Sym s => values(s.Name) ?? throw new FormatException($"\"{s.Name}\" has no value (a variable)."),
        Sum s => s.Terms.Sum(t => t.ToDouble(values)),
        Product p => p.Factors.Aggregate(1.0, (a, f) => a * f.ToDouble(values)),
        Power p => Functions.RealPower(p.Base.ToDouble(values), p.Exponent.ToDouble(values)),
        Call c => Functions.Numeric(c.Name, c.Arguments.Select(a => a.ToDouble(values)).ToList()),
        _ => throw new InvalidOperationException(),
    };

    /// <summary>The term with variables replaced (and simplified again).</summary>
    public Expr Substitute(Func<string, Expr?> replace) => this switch
    {
        Sym s when !s.IsNamedConstant && replace(s.Name) is { } by => by,
        Sum s => Add(s.Terms.Select(t => t.Substitute(replace))),
        Product p => Mul(p.Factors.Select(f => f.Substitute(replace))),
        Power p => Pow(p.Base.Substitute(replace), p.Exponent.Substitute(replace)),
        Call c => Call(c.Name, c.Arguments.Select(a => a.Substitute(replace)).ToList()),
        _ => this,
    };

    public Expr Substitute(string name, Expr by) => Substitute(n => n == name ? by : null);

    public static Expr operator +(Expr a, Expr b) => Add([a, b]);

    public static Expr operator -(Expr a, Expr b) => Add([a, Mul([MinusOne, b])]);

    public static Expr operator -(Expr a) => Mul([MinusOne, a]);

    public static Expr operator *(Expr a, Expr b) => Mul([a, b]);

    public static Expr operator /(Expr a, Expr b) => Mul([a, Pow(b, MinusOne)]);

    // ------------------------------------------------------------------ the simplifying constructors

    /// <summary>A sum: the numbers added, like terms collected (2x + 3x = 5x).</summary>
    public static Expr Add(IEnumerable<Expr> items)
    {
        Number constant = Number.Zero;
        var order = new List<string>();
        var terms = new Dictionary<string, (Expr Remainder, Number Coefficient)>(StringComparer.Ordinal);
        foreach (Expr item in Flatten(items))
        {
            if (item is Num n)
            {
                constant += n.Value;
                continue;
            }
            (Number coefficient, Expr rest) = Split(item);
            if (terms.TryGetValue(rest.Key, out var known))
            {
                terms[rest.Key] = (rest, known.Coefficient + coefficient);
            }
            else
            {
                order.Add(rest.Key);
                terms[rest.Key] = (rest, coefficient);
            }
        }
        var result = new List<Expr>();
        foreach (string k in order)
        {
            (Expr rest, Number coefficient) = terms[k];
            if (!coefficient.IsZero)
            {
                result.Add(Times(coefficient, rest));
            }
        }
        if (!constant.IsZero || result.Count == 0)
        {
            result.Add(new Num(constant));
        }
        if (result.Count == 1)
        {
            return result[0];
        }
        result.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        return new Sum(result);

        static IEnumerable<Expr> Flatten(IEnumerable<Expr> items)
        {
            foreach (Expr item in items)
            {
                if (item is Sum s)
                {
                    foreach (Expr t in s.Terms)
                    {
                        yield return t;
                    }
                }
                else
                {
                    yield return item;
                }
            }
        }
    }

    /// <summary>A term as its number and the rest: 3x² → (3, x²), x → (1, x).</summary>
    public static (Number Coefficient, Expr Remainder) Split(Expr term)
    {
        if (term is Product p && p.Factors[0] is Num n)
        {
            return (n.Value, p.Factors.Count == 2 ? p.Factors[1] : new Product(p.Factors.Skip(1).ToList()));
        }
        return term is Num num ? (num.Value, One) : (Number.One, term);
    }

    // c · rest, where rest is already simplified and has no number in front
    private static Expr Times(Number c, Expr rest)
    {
        if (c.IsZero)
        {
            return Zero;
        }
        if (rest is Num n)
        {
            return new Num(c * n.Value);
        }
        if (c.IsOne && c.IsExact)
        {
            return rest;
        }
        var factors = new List<Expr> { new Num(c) };
        factors.AddRange(rest is Product p ? p.Factors : [rest]);
        return new Product(factors);
    }

    /// <summary>A product: the numbers multiplied, equal factors as powers (x · x² = x³), roots of numbers together (√2 · √3 = √6).</summary>
    public static Expr Mul(IEnumerable<Expr> items)
    {
        List<Expr> pending = items.ToList();
        // (a factor can become a product again, √8 = 2√2: then once more)
        for (int round = 0; ; round++)
        {
            Number coefficient = Number.One;
            var order = new List<string>();
            var bases = new Dictionary<string, (Expr Base, List<Expr> Exponents)>(StringComparer.Ordinal);
            var queue = new Queue<Expr>(pending);
            while (queue.Count > 0)
            {
                Expr item = queue.Dequeue();
                switch (item)
                {
                    case Num n:
                        coefficient *= n.Value;
                        continue;
                    case Product p:
                        p.Factors.ToList().ForEach(queue.Enqueue);
                        continue;
                }
                (Expr b, Expr e) = item is Power pw ? (pw.Base, pw.Exponent) : (item, One);
                if (bases.TryGetValue(b.Key, out var known))
                {
                    known.Exponents.Add(e);
                }
                else
                {
                    order.Add(b.Key);
                    bases[b.Key] = (b, [e]);
                }
            }
            if (coefficient.IsZero)
            {
                return Zero;
            }
            var factors = new List<Expr>();
            bool again = false;
            foreach (string k in order)
            {
                (Expr b, List<Expr> exponents) = bases[k];
                Expr power = Pow(b, exponents.Count == 1 ? exponents[0] : Add(exponents));
                switch (power)
                {
                    case Num n:
                        coefficient *= n.Value;
                        break;
                    case Product p:
                        factors.AddRange(p.Factors);
                        again = true;
                        break;
                    default:
                        factors.Add(power);
                        break;
                }
            }
            // roots of numbers with the same exponent together: √2 · √3 = √6
            var roots = factors.OfType<Power>().Where(p => p.Base is Num && p.Exponent is Num).GroupBy(p => p.Exponent.Key).Where(g => g.Count() > 1).ToList();
            foreach (var group in roots)
            {
                Number product = group.Aggregate(Number.One, (a, p) => a * ((Num)p.Base).Value);
                factors.RemoveAll(f => group.Contains(f));
                factors.Add(Pow(new Num(product), group.First().Exponent));
                again = true;
            }
            if (again && round < 8)
            {
                pending = [new Num(coefficient), .. factors];
                continue;
            }
            if (factors.Count == 0)
            {
                return new Num(coefficient);
            }
            factors.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            if (coefficient.IsOne && coefficient.IsExact && factors.Count == 1)
            {
                return factors[0];
            }
            return new Product(coefficient.IsOne && coefficient.IsExact ? factors : [new Num(coefficient), .. factors]);
        }
    }

    /// <summary>A power: numbers worked out (exact roots: √8 = 2√2, 8^(2/3) = 4), (x²)³ = x⁶, (2x)² = 4x², e^(ln x) = x.</summary>
    public static Expr Pow(Expr b, Expr e)
    {
        if (e is Num en)
        {
            if (en.Value.IsZero)
            {
                return One;
            }
            if (en.Value.IsOne)
            {
                return b;
            }
        }
        if (b is Num bn)
        {
            if (bn.Value.IsOne && bn.Value.IsExact)
            {
                return One;
            }
            if (bn.Value.IsZero && e is Num { Value.Sign: > 0 })
            {
                return Zero;
            }
            if (e is Num exponent)
            {
                return Functions.NumberPower(bn.Value, exponent.Value);
            }
            return new Power(b, e);
        }
        if (e is Num { Value.IsInteger: true } whole)
        {
            switch (b)
            {
                case Power p when p.Exponent is Num || whole.Value.IsInteger:
                    return Pow(p.Base, Mul([p.Exponent, e]));
                case Product p:
                    return Mul(p.Factors.Select(f => Pow(f, e)));
            }
        }
        // (4a)^(1/2) = 2 a^(1/2): a positive number goes out of a root
        if (e is Num && b is Product { Factors: [Num { Value.Sign: > 0 } c, ..] } product)
        {
            return Mul([Pow(c, e), Pow(product.Factors.Count == 2 ? product.Factors[1] : new Product(product.Factors.Skip(1).ToList()), e)]);
        }
        if (b is Sym { Name: "e" } && e is Call { Name: "ln" } ln)
        {
            return ln.Arguments[0];
        }
        return new Power(b, e);
    }

    /// <summary>A function (sqrt, root, exp, abs, sin, cos, tan, ln, log): worked out where its value is known.</summary>
    public static Expr Call(string name, IReadOnlyList<Expr> arguments) => Functions.Call(name, arguments);
}

/// <summary>A number (exact or a double).</summary>
public sealed class Num(Number value) : Expr
{
    public Number Value { get; } = value;

    protected override string MakeKey() => "#" + Value;
}

/// <summary>A variable, or π ("pi") and e.</summary>
public sealed class Sym(string name) : Expr
{
    public string Name { get; } = name;

    public bool IsNamedConstant => Name is "pi" or "e";

    protected override string MakeKey() => "$" + Name;
}

public sealed class Sum(IReadOnlyList<Expr> terms) : Expr
{
    public IReadOnlyList<Expr> Terms { get; } = terms;

    protected override string MakeKey() => "+(" + string.Join(",", Terms.Select(t => t.Key)) + ")";
}

/// <summary>A product; a number is its first factor.</summary>
public sealed class Product(IReadOnlyList<Expr> factors) : Expr
{
    public IReadOnlyList<Expr> Factors { get; } = factors;

    protected override string MakeKey() => "*(" + string.Join(",", Factors.Select(f => f.Key)) + ")";
}

public sealed class Power(Expr b, Expr exponent) : Expr
{
    public Expr Base { get; } = b;

    public Expr Exponent { get; } = exponent;

    protected override string MakeKey() => "^(" + Base.Key + "," + Exponent.Key + ")";
}

public sealed class Call(string name, IReadOnlyList<Expr> arguments) : Expr
{
    public string Name { get; } = name;

    public IReadOnlyList<Expr> Arguments { get; } = arguments;

    protected override string MakeKey() => "@" + Name + "(" + string.Join(",", Arguments.Select(a => a.Key)) + ")";
}
