using System.Globalization;

namespace GeoAnim.Cas;

/// <summary>How a term is written.</summary>
public sealed record PrintOptions
{
    /// <summary>Every multiplication with its sign (2 * x, a * b) – for names of more than one letter that would run together.</summary>
    public bool ExplicitMultiplication { get; init; }

    /// <summary>A decimal comma (2,5) – else a point.</summary>
    public bool DecimalComma { get; init; } = true;

    public static readonly PrintOptions Default = new();
}

/// <summary>
/// A term as AsciiMath, as it is written at school: the highest power first (x^2 - 3x + 2), −x not −1x, 2x without a
/// sign, fractions 1/2 x^2 and (x + 1)/(x - 1), roots sqrt(2) and root(3)(2), |x|, a decimal comma.
/// </summary>
public static class Printer
{
    public static string Print(Expr e, PrintOptions? options = null) => new Writer(options ?? PrintOptions.Default).Term(e);

    /// <summary>A number as written: 3, -7/2 (a fraction), 2,5 (a decimal).</summary>
    public static string Number(Number n, PrintOptions? options = null) => new Writer(options ?? PrintOptions.Default).Number(n);

    /// <summary>A double with up to <paramref name="digits"/> decimal places, without zeros at the end: 3,14.</summary>
    public static string Decimal(double x, int digits = 10, PrintOptions? options = null)
    {
        options ??= PrintOptions.Default;
        double rounded = Math.Round(x, Math.Clamp(digits, 0, 15), MidpointRounding.AwayFromZero);
        if (rounded == 0)
        {
            rounded = 0;
        }
        string text = rounded.ToString("0." + new string('#', Math.Clamp(digits, 0, 15)), CultureInfo.InvariantCulture);
        return options.DecimalComma ? text.Replace('.', ',') : text;
    }

    private sealed class Writer(PrintOptions options)
    {
        public string Term(Expr e) => e switch
        {
            Num n => Number(n.Value),
            Sym s => s.Name,
            Sum s => SumOf(s),
            Product p => ProductOf(p),
            Power p => PowerOf(p),
            Call c => CallOf(c),
            _ => e.Key,
        };

        public string Number(Number n)
        {
            if (!n.IsExact)
            {
                return Decimal(n.Value, 10, options);
            }
            if (n.IsInteger)
            {
                return n.Numerator.ToString(CultureInfo.InvariantCulture);
            }
            if (n.IsDecimal && IsDecimalFraction(n.Denominator))
            {
                return Decimal(n.Value, 15, options);
            }
            return $"{n.Numerator}/{n.Denominator}";
        }

        // 2^a · 5^b: a finite decimal
        private static bool IsDecimalFraction(System.Numerics.BigInteger d)
        {
            while ((d % 2).IsZero)
            {
                d /= 2;
            }
            while ((d % 5).IsZero)
            {
                d /= 5;
            }
            return d.IsOne;
        }

        private string SumOf(Sum s)
        {
            List<Expr> terms = [.. s.Terms.OrderBy(t => Order(t))];
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < terms.Count; i++)
            {
                Expr t = terms[i];
                bool negative = IsNegative(t);
                if (i == 0)
                {
                    text.Append(Term(t));
                }
                else
                {
                    text.Append(negative ? " - " : " + ").Append(Term(negative ? Negate(t) : t));
                }
            }
            return text.ToString();
        }

        // the order in a sum: terms with variables by falling degree (x^3, x^2, x, …; 3(x - 2)^2 before -2(x - 2)), then
        // those without (numbers, roots)
        private static (int, double, int, int, string) Order(Expr term)
        {
            (_, Expr rest) = Expr.Split(term);
            var names = new List<string>();
            foreach (Expr f in rest is Product p ? p.Factors : [rest])
            {
                switch (f)
                {
                    case Sym { IsNamedConstant: false } s:
                        names.Add(s.Name);
                        break;
                    case Power { Base: Sym { IsNamedConstant: false } s, Exponent: Num n }:
                        names.Add(s.Name + "^" + (100 - n.Value.Value).ToString("000.000", CultureInfo.InvariantCulture));
                        break;
                }
            }
            bool variable = !rest.IsConstant;
            // (at the same degree the plain ones first: 3x - 2(x + 1))
            bool compound = (rest is Product q ? q.Factors : [rest]).Any(f => f is Sum or Power { Base: Sum });
            return (variable ? 0 : 1, -Degree(rest), IsPolynomial(rest) ? 0 : 1, compound ? 1 : 0, string.Join(" ", names));
        }

        // the degree in all variables together (a sum: its highest term)
        private static double Degree(Expr e) => e switch
        {
            Sym { IsNamedConstant: false } => 1,
            Power { Exponent: Num n } p => n.Value.Value * Degree(p.Base),
            Product p => p.Factors.Sum(Degree),
            Sum s => s.Terms.Max(Degree),
            _ => 0,
        };

        private static bool IsPolynomial(Expr e) => e switch
        {
            Power { Exponent: Num n } p => IsPolynomial(p.Base),
            Power p => p.IsConstant,
            Product p => p.Factors.All(IsPolynomial),
            Sum s => s.Terms.All(IsPolynomial),
            Call c => c.IsConstant,
            _ => true,
        };

        private static bool IsNegative(Expr t) => t switch
        {
            Num n => n.Value.IsNegative,
            Product { Factors: [Num n, ..] } => n.Value.IsNegative,
            _ => false,
        };

        private static Expr Negate(Expr t) => Expr.Mul([Expr.MinusOne, t]);

        private string ProductOf(Product p)
        {
            Number c = p.Factors[0] is Num n ? n.Value : GeoAnim.Cas.Number.One;
            var numerator = new List<Expr>();
            var denominator = new List<Expr>();
            foreach (Expr f in p.Factors.Where(f => f is not Num))
            {
                if (f is Power { Exponent: Num { Value.IsNegative: true } e } power)
                {
                    denominator.Add(Expr.Pow(power.Base, Expr.Of(-e.Value)));
                }
                else
                {
                    numerator.Add(f);
                }
            }
            string sign = c.IsNegative ? "-" : "";
            c = c.Abs();
            bool fraction = c.IsExact && !c.IsInteger && !(c.IsDecimal && IsDecimalFraction(c.Denominator));
            if (denominator.Count > 0)
            {
                Number topNumber = fraction ? GeoAnim.Cas.Number.Of(c.Numerator) : c;
                Number bottomNumber = fraction ? GeoAnim.Cas.Number.Of(c.Denominator) : GeoAnim.Cas.Number.One;
                return sign + Group(Factors(topNumber, numerator, implicitOne: true), Pieces(topNumber, numerator))
                    + "/" + Group(Factors(bottomNumber, denominator, implicitOne: true), Pieces(bottomNumber, denominator));
            }
            if (fraction)
            {
                // 1/2 x^2
                return sign + $"{c.Numerator}/{c.Denominator} " + Factors(GeoAnim.Cas.Number.One, numerator, implicitOne: true);
            }
            return sign + Factors(c, numerator, implicitOne: true);
        }

        // a fraction's numerator or denominator in parentheses when it is more than one piece (2x, (x + 1)(x - 1)):
        // AsciiMath takes only the piece next to the "/"
        private static string Group(string text, int pieces) => pieces > 1 ? "(" + text + ")" : text;

        private static int Pieces(Number c, List<Expr> factors) => factors.Count + (c.IsOne && c.IsExact && factors.Count > 0 ? 0 : 1);

        // a number (left out when 1) and the factors, in the order of school: roots of numbers, π, variables, the rest
        private string Factors(Number c, List<Expr> factors, bool implicitOne)
        {
            var parts = new List<string>();
            if (!(c.IsOne && c.IsExact && implicitOne && factors.Count > 0))
            {
                parts.Add(Number(c));
            }
            foreach (Expr f in factors.OrderBy(Rank).ThenBy(f => f is Power { Base: Sym s } ? s.Name : f is Sym sym ? sym.Name : "", StringComparer.Ordinal))
            {
                parts.Add(f is Sum ? "(" + Term(f) + ")" : Term(f));
            }
            var text = new System.Text.StringBuilder(parts[0]);
            for (int i = 1; i < parts.Count; i++)
            {
                text.Append(Separator(parts[i - 1], parts[i])).Append(parts[i]);
            }
            return text.ToString();
        }

        private static int Rank(Expr f) => f switch
        {
            Power { Base: Num } => 0,
            Sym { IsNamedConstant: true } => 1,
            Sym or Power { Base: Sym { IsNamedConstant: false }, Exponent: Num } => 2,
            Sum => 4,
            _ => 3,
        };

        // between two factors: a space (2 x, x y: AsciiMath writes them together), a dot where they would run together
        // (two numbers, a name of more than one letter) or when asked for
        private string Separator(string left, string right)
        {
            if (options.ExplicitMultiplication || char.IsDigit(right[0]) || right[0] == '-' || LongName(left, atEnd: true) || LongName(right, atEnd: false))
            {
                return " * ";
            }
            // 2(x + 1), x(x - 1), (x - 1)(x + 1)
            return right[0] == '(' ? "" : " ";
        }

        // a variable of more than one letter at that end ("ae", "x1" is fine), not a word of AsciiMath (pi, sqrt, alpha)
        private static bool LongName(string text, bool atEnd)
        {
            string word = atEnd
                ? new string(text.Reverse().TakeWhile(char.IsLetter).Reverse().ToArray())
                : new string(text.TakeWhile(char.IsLetter).ToArray());
            if (word.Length < 2 || (!atEnd && text.Length > word.Length && text[word.Length] == '('))
            {
                return false;
            }
            return !AsciiMathWords.Contains(word);
        }

        private static readonly HashSet<string> AsciiMathWords = new(StringComparer.Ordinal)
        {
            "pi", "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta", "theta", "iota", "kappa", "lambda", "mu", "nu",
            "xi", "rho", "sigma", "tau", "upsilon", "phi", "chi", "psi", "omega", "Gamma", "Delta", "Theta", "Lambda", "Xi",
            "Pi", "Sigma", "Phi", "Psi", "Omega", "sqrt", "root", "sin", "cos", "tan", "ln", "log", "abs",
        };

        private string PowerOf(Power p)
        {
            if (p.Exponent is Num { Value.IsExact: true } e && e.Value.Numerator == 1 && e.Value.Denominator > 1)
            {
                return e.Value.Denominator == 2 ? $"sqrt({Term(p.Base)})" : $"root({e.Value.Denominator})({Term(p.Base)})";
            }
            if (p.Exponent is Num { Value.IsNegative: true } negative)
            {
                // x^-1 alone: 1/x
                Expr positive = Expr.Pow(p.Base, Expr.Of(-negative.Value));
                return "1/" + (positive is Sum or Product ? "(" + Term(positive) + ")" : Term(positive));
            }
            string b = Term(p.Base);
            if (p.Base is Sum or Product or Power or Call { Name: not "abs" } || (p.Base is Num n && (n.Value.IsNegative || (n.Value.IsExact && !n.Value.IsInteger))))
            {
                b = "(" + b + ")";
            }
            string exponent = Term(p.Exponent);
            bool simple = p.Exponent is Sym || (p.Exponent is Num { Value.IsInteger: true } k && !k.Value.IsNegative);
            return b + "^" + (simple ? exponent : "(" + exponent + ")");
        }

        private string CallOf(Call c) => c.Name == "abs"
            ? "|" + Term(c.Arguments[0]) + "|"
            : c.Name + "(" + string.Join(", ", c.Arguments.Select(Term)) + ")";
    }
}
