namespace GeoAnim.Cas;

/// <summary>Derivatives by the rules: sums, products, powers and chains, e^x, a^x, ln, log, sin, cos, tan.</summary>
public static class Calculus
{
    /// <summary>The derivative of <paramref name="e"/> by <paramref name="x"/>.</summary>
    public static Expr Derive(Expr e, string x)
    {
        if (!e.FreeSymbols().Contains(x))
        {
            return Expr.Zero;
        }
        switch (e)
        {
            case Sym:
                return Expr.One;
            case Sum s:
                return Expr.Add(s.Terms.Select(t => Derive(t, x)));
            case Product p:
                {
                    // the product rule: each factor derived once, the others as they are
                    var terms = new List<Expr>();
                    for (int i = 0; i < p.Factors.Count; i++)
                    {
                        Expr derived = Derive(p.Factors[i], x);
                        if (derived is not Num { Value.IsZero: true })
                        {
                            terms.Add(Expr.Mul(p.Factors.Select((f, k) => k == i ? derived : f)));
                        }
                    }
                    return Expr.Add(terms);
                }
            case Power p when !p.Exponent.FreeSymbols().Contains(x):
                // (u^n)' = n·u^(n−1)·u'
                return Expr.Mul([p.Exponent, Expr.Pow(p.Base, Expr.Add([p.Exponent, Expr.MinusOne])), Derive(p.Base, x)]);
            case Power p when !p.Base.FreeSymbols().Contains(x):
                // (a^v)' = ln(a)·a^v·v' (e^v: e^v·v')
                return Expr.Mul([Expr.Call("ln", [p.Base]), p, Derive(p.Exponent, x)]);
            case Power p:
                // u^v = e^(v ln u): u^v·(v'·ln u + v·u'/u)
                return Expr.Mul([p, Expr.Add([
                    Expr.Mul([Derive(p.Exponent, x), Expr.Call("ln", [p.Base])]),
                    Expr.Mul([p.Exponent, Derive(p.Base, x), Expr.Pow(p.Base, Expr.MinusOne)])])]);
            case Call c:
                {
                    Expr u = c.Arguments[0], inner = Derive(u, x);
                    Expr outer = c.Name switch
                    {
                        "sin" => Expr.Call("cos", [u]),
                        "cos" => Expr.Mul([Expr.MinusOne, Expr.Call("sin", [u])]),
                        "tan" => Expr.Pow(Expr.Call("cos", [u]), Expr.Of(-2)),
                        "ln" => Expr.Pow(u, Expr.MinusOne),
                        "log" => Expr.Pow(Expr.Mul([u, Expr.Call("ln", [Expr.Of(10)])]), Expr.MinusOne),
                        _ => throw new FormatException($"derive: {c.Name}(…) cannot be derived."),
                    };
                    return Expr.Mul([outer, inner]);
                }
            default:
                throw new FormatException($"derive: \"{Printer.Print(e)}\" cannot be derived.");
        }
    }
}
