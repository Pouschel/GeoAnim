using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GeoAnim.Cas;

/// <summary>A function of a sheet: f(x) = x^2 + x.</summary>
public sealed record Function(string Name, IReadOnlyList<string> Parameters, Expr Body)
{
    public Expr Apply(IReadOnlyList<Expr> arguments)
    {
        if (arguments.Count != Parameters.Count)
        {
            throw new FormatException($"{Name} takes {Parameters.Count} argument{(Parameters.Count == 1 ? "" : "s")}: {Name}({string.Join(", ", Parameters)}).");
        }
        // all at once (f(x, y) with x → y, y → x)
        var map = Parameters.Zip(arguments).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
        return Body.Substitute(n => map.GetValueOrDefault(n));
    }

    /// <summary>"f(x)".</summary>
    public string Head => $"{Name}({string.Join(", ", Parameters)})";
}

/// <summary>What "{{…}}" shows: a term, or a text made of terms (a table, a term written in a special way).</summary>
public sealed record Result(Expr? Term, string? Text)
{
    public override string ToString() => Text ?? Printer.Print(Term!);
}

/// <summary>
/// The terms and functions of a sheet. Values come from outside (<see cref="Lookup"/>: the numbers and terms of a
/// "::: let"); functions are defined here. Terms are written as in AsciiMath: 2x, 3(x + 1), x^2, sqrt(2), pi, a*b;
/// names of one letter that are no value are variables.
/// </summary>
public sealed class Session(Func<string, Expr?> lookup)
{
    private readonly Dictionary<string, Function> functions = new(StringComparer.Ordinal);

    /// <summary>The values of the sheet: a name → its term (null: no value of that name).</summary>
    public Func<string, Expr?> Lookup { get; } = lookup;

    /// <summary>What the CAS does beyond terms: expand, factor, vertex, simplify, exact, N, ascii, table.</summary>
    public static readonly string[] Operations = ["expand", "factor", "vertex", "simplify", "exact", "N", "ascii", "table"];

    public bool IsFunction(string name) => functions.ContainsKey(name);

    /// <summary>Whether the name means something to the CAS (a function of the sheet, an operation, a function like sin).</summary>
    public bool Knows(string name) => functions.ContainsKey(name) || Operations.Contains(name) || Functions.Names.Contains(name);

    public Function? FunctionNamed(string name) => functions.GetValueOrDefault(name);

    /// <summary>f(x) = …: its parameters are variables in its body (whatever values have their names).</summary>
    public Function Define(string name, IReadOnlyList<string> parameters, string body)
    {
        var function = new Function(name, parameters, Parse(body, new HashSet<string>(parameters, StringComparer.Ordinal)));
        functions[name] = function;
        return function;
    }

    /// <summary>A term (simplified).</summary>
    public Expr Parse(string text, IReadOnlySet<string>? locals = null)
    {
        var parser = new Parser(this, text, locals ?? new HashSet<string>());
        Expr e = parser.Expression();
        parser.End();
        return e;
    }

    /// <summary>
    /// What "{{…}}" asks for: a term, or table(f, -2..2[, step]) (a Markdown table of values) or ascii(t, mul) (the term
    /// with every multiplication sign; point: a decimal point).
    /// </summary>
    public Result Evaluate(string text)
    {
        text = text.Trim();
        if (Regex.Match(text, @"^table\s*\((.*)\)$") is { Success: true } table)
        {
            return new Result(null, Table(table.Groups[1].Value));
        }
        if (Regex.Match(text, @"^ascii\s*\((.*),\s*([a-z]+(?:\s+[a-z]+)*)\s*\)$") is { Success: true } ascii)
        {
            var options = new PrintOptions();
            foreach (string option in ascii.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                options = option switch
                {
                    "mul" => options with { ExplicitMultiplication = true },
                    "point" => options with { DecimalComma = false },
                    _ => throw new FormatException($"ascii(…, {option}): mul (every multiplication sign) or point (a decimal point)."),
                };
            }
            return new Result(null, Printer.Print(Parse(ascii.Groups[1].Value), options));
        }
        return new Result(Parse(text), null);
    }

    // table(f, -2..2[, 0.5]): a row x and a row f(x), each value in $…$
    private string Table(string arguments)
    {
        List<string> parts = SplitTop(arguments);
        Match range = parts.Count is 2 or 3 ? Regex.Match(parts[1], @"^(.+?)\.\.(.+)$") : Match.Empty;
        if (!range.Success)
        {
            throw new FormatException("table(f, -2..2) or table(f, -2..2, 0.5): the values of f from … to (in steps).");
        }
        string what = parts[0].Trim();
        Expr term;
        string variable, label;
        if (functions.TryGetValue(what, out Function? function) && function.Parameters.Count == 1)
        {
            (term, variable, label) = (function.Body, function.Parameters[0], function.Head);
        }
        else
        {
            term = Parse(what);
            variable = Algebra.Variable(term, "table");
            label = what;
        }
        double from = Parse(range.Groups[1].Value).ToDouble(), to = Parse(range.Groups[2].Value).ToDouble();
        Expr step = parts.Count == 3 ? Parse(parts[2]) : Expr.One;
        if (step.ToDouble() <= 0 || to < from || (to - from) / step.ToDouble() > 100)
        {
            throw new FormatException("table: from ≤ to, a step > 0, at most 100 values.");
        }
        var xs = new List<Expr>();
        for (Expr x = Parse(range.Groups[1].Value); x.ToDouble() <= to + 1e-9; x = Expr.Add([x, step]))
        {
            xs.Add(x);
        }
        var text = new StringBuilder();
        text.Append("| $").Append(variable).Append("$ | ").Append(string.Join(" | ", xs.Select(x => "$" + Printer.Print(x) + "$"))).Append(" |\n");
        text.Append("|---|").Append(string.Concat(xs.Select(_ => "---|"))).Append('\n');
        text.Append("| $").Append(label).Append("$ | ").Append(string.Join(" | ", xs.Select(x => "$" + Printer.Print(term.Substitute(variable, x)) + "$"))).Append(" |");
        return text.ToString();
    }

    // the parts between commas that are not in brackets
    internal static List<string> SplitTop(string text)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            depth += text[i] is '(' or '[' ? 1 : text[i] is ')' or ']' ? -1 : 0;
            if (depth == 0 && text[i] == ',')
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>
    /// Terms: + − · / : ^, (…), implicit multiplication (2x, 3(x + 1), (x − 1)(x + 1), a b), numbers with a point,
    /// names (values, variables; a word that is none: its letters, ab = a·b), calls (sin(x), f(2), expand(…)).
    /// </summary>
    private sealed class Parser(Session session, string text, IReadOnlySet<string> locals)
    {
        private int position;

        private char Peek()
        {
            while (position < text.Length && char.IsWhiteSpace(text[position]))
            {
                position++;
            }
            return position < text.Length ? text[position] : '\0';
        }

        private bool Take(char c)
        {
            if (Peek() != c)
            {
                return false;
            }
            position++;
            return true;
        }

        private bool TakeAny(params char[] cs) => cs.Any(Take);

        public void End()
        {
            if (Peek() != '\0')
            {
                throw new FormatException(Peek() == '=' ? "An equation (=) is not a term." : $"Unexpected \"{text[position..]}\".");
            }
        }

        public Expr Expression()
        {
            var terms = new List<Expr> { Product() };
            while (true)
            {
                if (Take('+'))
                {
                    terms.Add(Product());
                }
                else if (TakeAny('-', '−'))
                {
                    terms.Add(Expr.Mul([Expr.MinusOne, Product()]));
                }
                else
                {
                    return Expr.Add(terms);
                }
            }
        }

        private Expr Product()
        {
            var factors = new List<Expr> { Unary() };
            while (true)
            {
                if (TakeAny('*', '·', '×'))
                {
                    factors.Add(Unary());
                }
                else if (TakeAny('/', ':'))
                {
                    Expr divisor = Unary();
                    if (divisor is Num { Value.IsZero: true })
                    {
                        throw new FormatException("Division by 0.");
                    }
                    factors.Add(Expr.Pow(divisor, Expr.MinusOne));
                }
                else if (char.IsLetter(Peek()) || Peek() == '(')
                {
                    // 2x, 3(x + 1), a b
                    factors.Add(Power());
                }
                else
                {
                    return Expr.Mul(factors);
                }
            }
        }

        private Expr Unary() => TakeAny('-', '−') ? Expr.Mul([Expr.MinusOne, Unary()]) : Take('+') ? Unary() : Power();

        private Expr Power()
        {
            Expr b = Primary();
            return Take('^') ? Expr.Pow(b, Unary()) : b;
        }

        private Expr Primary()
        {
            char c = Peek();
            if (Take('('))
            {
                Expr inner = Expression();
                Expect(')');
                return inner;
            }
            if (Take('|'))
            {
                Expr inner = Expression();
                Expect('|');
                return Expr.Call("abs", [inner]);
            }
            if (char.IsDigit(c) || c == '.')
            {
                return Expr.Of(NumberToken());
            }
            if (char.IsLetter(c))
            {
                int start = position;
                while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_'))
                {
                    position++;
                }
                return Name(text[start..position]);
            }
            throw new FormatException(c == '\0' ? "The term ends too early." : $"Unexpected \"{c}\".");
        }

        // 12, 1.5 (exact: 3/2, written as a decimal)
        private Number NumberToken()
        {
            int start = position;
            while (position < text.Length && char.IsDigit(text[position]))
            {
                position++;
            }
            string whole = text[start..position], fraction = "";
            if (position < text.Length - 1 && text[position] == '.' && char.IsDigit(text[position + 1]))
            {
                int dot = ++position;
                while (position < text.Length && char.IsDigit(text[position]))
                {
                    position++;
                }
                fraction = text[dot..position];
            }
            if (whole.Length + fraction.Length > 17)
            {
                return Number.Float(double.Parse(text[start..position], CultureInfo.InvariantCulture));
            }
            long n = long.Parse((whole.Length > 0 ? whole : "0") + fraction, CultureInfo.InvariantCulture);
            return fraction.Length == 0 ? Number.Of(n) : Number.Of(n, (long)Math.Pow(10, fraction.Length)).AsDecimal();
        }

        private Expr Name(string name)
        {
            if (locals.Contains(name))
            {
                return Expr.Symbol(name);
            }
            if (Peek() == '(' && (session.Knows(name)))
            {
                return Call(name, Arguments());
            }
            if (session.Lookup(name) is { } value)
            {
                return value;
            }
            if (session.functions.TryGetValue(name, out Function? function))
            {
                // f without arguments: its term (in its variable)
                return function.Body;
            }
            if (name is "pi" or "e" || IsVariable(name))
            {
                return Expr.Symbol(name);
            }
            if (Session.Operations.Contains(name) || Functions.Names.Contains(name))
            {
                throw new FormatException($"{name} needs its argument in parentheses: {name}(…).");
            }
            // ab: a·b (each a value or a variable)
            return Expr.Mul(name.Select(letter => Name(letter.ToString())));
        }

        // x, x1, x_1, alpha: one variable
        private static bool IsVariable(string name) => name.Length == 1 || Regex.IsMatch(name, @"^\p{L}(_?\d+)$") || GreekLetters.Contains(name);

        private static readonly HashSet<string> GreekLetters = new(StringComparer.Ordinal)
        {
            "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta", "theta", "kappa", "lambda", "mu", "nu", "xi", "rho",
            "sigma", "tau", "phi", "chi", "psi", "omega",
        };

        private List<Expr> Arguments()
        {
            Expect('(');
            var arguments = new List<Expr>();
            if (!Take(')'))
            {
                do
                {
                    arguments.Add(Expression());
                }
                while (Take(','));
                Expect(')');
            }
            return arguments;
        }

        private Expr Call(string name, List<Expr> a)
        {
            Expr One() => a.Count == 1 ? a[0] : throw new FormatException($"{name} takes one argument: {name}(…).");
            if (session.functions.TryGetValue(name, out Function? function))
            {
                return function.Apply(a);
            }
            switch (name)
            {
                case "expand":
                case "simplify":
                    return Algebra.Expand(One());
                case "factor":
                    return Algebra.Factor(One());
                case "vertex":
                    return Algebra.Vertex(One());
                case "exact":
                    return One();
                case "N":
                    {
                        if (a.Count is not (1 or 2))
                        {
                            throw new FormatException("N(z) or N(z, 2): the value as a decimal (rounded to 2 places).");
                        }
                        double value = a[0].ToDouble();
                        int digits = a.Count == 2 ? (int)a[1].ToDouble() : 10;
                        return Expr.Of(Number.Float(Math.Round(value, Math.Clamp(digits, 0, 15), MidpointRounding.AwayFromZero)));
                    }
                case "ascii":
                case "table":
                    throw new FormatException($"{name}(…) stands alone in {{{{…}}}}.");
                default:
                    return Expr.Call(name, a);
            }
        }

        private void Expect(char c)
        {
            if (!Take(c))
            {
                throw new FormatException($"Expected \"{c}\".");
            }
        }
    }
}
