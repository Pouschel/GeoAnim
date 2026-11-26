using GeoAnim.Cas;
using Xunit;

namespace GeoAnim.Tests;

public class CasTests
{
    private static string T(string term, Session? session = null) => (session ?? new Session(_ => null)).Evaluate(term).ToString();

    [Theory]
    // numbers exact
    [InlineData("1/3 + 1/6", "1/2")]
    [InlineData("2^10", "1024")]
    [InlineData("sqrt(8)", "2 sqrt(2)")]
    [InlineData("sqrt(1/2)", "1/2 sqrt(2)")]
    [InlineData("sqrt(2) * sqrt(3)", "sqrt(6)")]
    [InlineData("sqrt(2)^2", "2")]
    [InlineData("8^(2/3)", "4")]
    [InlineData("root(3, -8)", "-2")]
    [InlineData("0.5 * 3", "1,5")]
    [InlineData("1.5 + 1/4", "1,75")]
    [InlineData("sin(pi/6)", "1/2")]
    [InlineData("cos(pi/4)", "1/2 sqrt(2)")]
    [InlineData("tan(pi/3)", "sqrt(3)")]
    [InlineData("ln(e^2)", "2")]
    [InlineData("log(1000)", "3")]
    [InlineData("2pi", "2 pi")]
    [InlineData("N(pi, 2)", "3,14")]
    [InlineData("N(1/3)", "0,3333333333")]
    [InlineData("N(2/4, 2)", "0,5")]
    // beyond long: exact (BigInteger)
    [InlineData("2^100", "1267650600228229401496703205376")]
    [InlineData("(10^20 + 1) - 10^20", "1")]
    [InlineData("1/3^40 * 3^40", "1")]
    [InlineData("sqrt(2^101)", "1125899906842624 sqrt(2)")]
    [InlineData("12345678901234567890 * 98765432109876543210", "1219326311370217952237463801111263526900")]
    [InlineData("0.1 + 0.2", "0,3")]
    // terms as at school
    [InlineData("x + x^2 - 3x + 2", "x^2 - 2 x + 2")]
    [InlineData("-1x + 3", "-x + 3")]
    [InlineData("3x - 2(x + 1)", "3 x - 2(x + 1)")]
    [InlineData("expand(3x - 2(x + 1))", "x - 2")]
    [InlineData("expand((x + 1)^2)", "x^2 + 2 x + 1")]
    [InlineData("expand((a + b)(a - b))", "a^2 - b^2")]
    [InlineData("x * x^2", "x^3")]
    [InlineData("2x / 3", "2/3 x")]
    [InlineData("x^2 / 2", "1/2 x^2")]
    [InlineData("(x + 1)/(x - 1)", "(x + 1)/(x - 1)")]
    [InlineData("3/(2x)", "3/(2 x)")]
    [InlineData("1/x", "1/x")]
    [InlineData("x^(1/2)", "sqrt(x)")]
    [InlineData("e^(2x)", "e^(2 x)")]
    [InlineData("(2x)^2", "4 x^2")]
    [InlineData("|-3|", "3")]
    [InlineData("factor(x^2 - 1)", "(x - 1)(x + 1)")]
    [InlineData("factor(2x^2 - 8x + 6)", "2(x - 1)(x - 3)")]
    [InlineData("factor(x^3 - x)", "x(x - 1)(x + 1)")]
    [InlineData("factor(4x^2 - 1)", "(2 x - 1)(2 x + 1)")]
    [InlineData("factor(x^2 + 2x + 1)", "(x + 1)^2")]
    [InlineData("factor(x^2 + 1)", "x^2 + 1")]
    [InlineData("vertex(x^2 - 4x + 1)", "(x - 2)^2 - 3")]
    [InlineData("vertex(2x^2 + 4x)", "2(x + 1)^2 - 2")]
    [InlineData("vertex(1/2 x^2 + 3)", "1/2 x^2 + 3")]
    public void Terms(string term, string expected) => Assert.Equal(expected, T(term));

    [Fact]
    public void ValuesFunctionsAndNames()
    {
        var values = new Dictionary<string, Expr> { ["a"] = Expr.Of(3), ["ae"] = Expr.Of(Number.FromDouble(1.5)) };
        var session = new Session(n => values.GetValueOrDefault(n));
        session.Define("f", ["x"], "a x^2 - 2x + 1");
        Assert.Equal("3 x^2 - 2 x + 1", T("f", session));
        Assert.Equal("9", T("f(2)", session));
        Assert.Equal("2/3", T("f(1/3)", session));
        Assert.Equal("3 t^2 - 2 t + 1", T("f(t)", session));
        // f(t) with a term
        values["t"] = session.Parse("3x - 2(x + 1)");
        Assert.Equal("3(x - 2)^2 - 2(x - 2) + 1", T("f(expand(t))", session));
        Assert.Equal("3 x^2 - 14 x + 17", T("expand(f(t))", session));
        // a name of the values before the letters; two letters that are none: a product
        Assert.Equal("1,5 x", T("ae x", session));
        Assert.Equal("3 b", T("ab", session));
        Assert.Equal("1,5 b", T("ae b", session));
        Assert.Equal("3 * x^2 - 2 * x + 1", T("ascii(f(x), mul)", session));
        // the parameter is a variable, whatever value has its name
        values["x"] = Expr.Of(5);
        session.Define("g", ["x"], "x + a");
        Assert.Equal("x + 3", T("g", session));
        Assert.Equal("8", T("g(x)", session));
    }

    [Fact]
    public void Table()
    {
        var session = new Session(_ => null);
        session.Define("f", ["x"], "x^2 - 1");
        Assert.Equal("| $x$ | $-1$ | $0$ | $1$ | $2$ |\n|---|---|---|---|---|\n| $f(x)$ | $0$ | $-1$ | $0$ | $3$ |", T("table(f, -1..2)", session));
        Assert.Contains("| $1/2$ |", T("table(f, 0..1, 1/2)", session));
        Assert.Contains("| $-3/4$ |", T("table(f, 0..1, 1/2)", session));
    }

    [Theory]
    [InlineData("x +", "ends too early")]
    [InlineData("x = 2", "equation")]
    [InlineData("1/0", "Division by 0")]
    [InlineData("sqrt(-4)", "no real number")]
    [InlineData("vertex(x^3)", "no quadratic")]
    [InlineData("10^2000000", "million digits")]
    public void Errors(string term, string message) => Assert.Contains(message, Assert.ThrowsAny<Exception>(() => T(term)).Message);
}

public class CasSheetTests
{
    private static string Expand(string text, int group = 0)
    {
        var errors = new List<GeoAnim.Viewer.MarkdownProblem>();
        string result = GeoAnim.Viewer.SheetScript.Expand(text, 1, group, errors);
        Assert.Empty(errors.Select(e => e.Line + ": " + e.Message));
        return result;
    }

    [Fact]
    public void FunctionsAndTermsInLet()
    {
        string text = Expand("""
            ::: let
            a = 3
            f(x) = a x^2 - 2x + 1
            t = 3x - 2(x + 1)
            z = f(2)
            w = N(f(1/3), 2)
            :::
            $f(x) = {{f(x)}}$, $f(2) = {{z}}$, $f(1/3) = {{f(1/3)}} ≈ {{w}}$
            $t = {{t}} = {{expand(t)}}$, $f(t) = {{expand(f(t))}}$
            Faktorisiert: ${{factor(2x^2 - 2)}}$, Scheitelpunktform: ${{vertex(f(x))}}$
            Mit Malpunkten: ${{ascii(f(x), mul)}}$
            {{table(f, -1..1)}}
            """);
        Assert.Contains("$f(x) = 3 x^2 - 2 x + 1$, $f(2) = 9$, $f(1/3) = 2/3 ≈ 0,67$", text);
        Assert.Contains("$t = 3 x - 2(x + 1) = x - 2$, $f(t) = 3 x^2 - 14 x + 17$", text);
        Assert.Contains("Faktorisiert: $2(x - 1)(x + 1)$, Scheitelpunktform: $3(x - 1/3)^2 + 2/3$", text);
        Assert.Contains("Mit Malpunkten: $3 * x^2 - 2 * x + 1$", text);
        Assert.Contains("| $x$ | $-1$ | $0$ | $1$ |\n|---|---|---|---|\n| $f(x)$ | $6$ | $1$ | $2$ |", text);
    }

    [Fact]
    public void OldValuesStayAsTheyWere()
    {
        // numbers, texts, lists, alt and random as before (no CAS): 7/2 stays 3,5, sqrt(8) a decimal
        string text = Expand("""
            ::: let
            n = random 3..6
            q = 7/2
            km = n * 1.50
            farbe = rot
            liste = a, b, c
            jt = alt an einem Tag|in einem Jahr
            :::
            {{q}} {{sqrt(16)}} {{farbe}} {{liste}} {{jt}} {{km > 0}}
            """.Replace(" {{km > 0}}", ""));
        Assert.Contains("3,5 4 rot a, b, c an einem Tag", text);
    }

    [Fact]
    public void RandomCoefficientsAndExactValues()
    {
        // every group its own function, the zeros exact from the numbers chosen
        for (int group = 0; group < 3; group++)
        {
            string text = Expand("""
                ::: let
                a = random 2..5
                b = random 1..4
                f(x) = (x - a)(x + b)
                :::
                ${{expand(f(x))}}$ | {{f(a)}} | {{f(-b)}} | ${{factor(f(x))}}$
                """, group);
            string[] parts = text.Trim().Split(" | ");
            Assert.Matches(@"^\$x\^2 [-+] (\d+ )?x - \d+\$$|^\$x\^2 - \d+\$$", parts[0]);
            Assert.Equal("0", parts[1]);
            Assert.Equal("0", parts[2]);
            Assert.Matches(@"^\$\(x - \d\)\(x \+ \d\)\$$|^\$\(x \+ \d\)\(x - \d\)\$$", parts[3]);
        }
    }
}
