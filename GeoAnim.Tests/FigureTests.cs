using System.Globalization;
using System.Text.RegularExpressions;
using GeoAnim.Cli;
using GeoAnim.Figures;
using GeoAnim.Script;
using GeoAnim.Viewer;

namespace GeoAnim.Tests;

public sealed class FigureTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("geoanim-figure").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static FigureAnimation Animation(string script) => FigureAnimation.Parse(ScriptCompiler.Compile(script).ToJson());

    private static double Number(string svg, string attribute) =>
        double.Parse(Regex.Match(svg, attribute + "=\"([0-9.]+)pt\"").Groups[1].Value, CultureInfo.InvariantCulture);

    [Fact]
    public void LengthsAreReadInPoints()
    {
        Assert.Equal(72, FigureStyle.ParseLength("1in"));
        Assert.Equal(9, FigureStyle.ParseLength("9pt"));
        Assert.Equal(9, FigureStyle.ParseLength("9"));
        Assert.Equal(FigureStyle.Millimetres(5), FigureStyle.ParseLength("0.5cm")!.Value, 6);
        Assert.Null(FigureStyle.ParseLength("5 Meter"));
        Assert.Null(FigureStyle.ParseLength("-5mm"));
    }

    [Fact]
    public void TheWholeViewHasItsSizeInPoints()
    {
        FigureAnimation animation = Animation("view x -5 .. 5 y -2 .. 2\npoint A = 0 0\nstep Eins");
        FigureImage image = FigureRenderer.Render(animation, animation.EndOf(0), new FigureStyle(10, 0.25));
        Assert.Equal(100, image.Width, 6);
        Assert.Equal(40, image.Height, 6);
        Assert.Contains("width=\"100pt\" height=\"40pt\" viewBox=\"0 0 100 40\"", image.Svg);
        // everything is a path: no text, no font
        Assert.DoesNotContain("<text", image.Svg);
        Assert.Contains("<path", image.Svg);
    }

    [Fact]
    public void AFigureIsCutToWhatItShowsWithAMargin()
    {
        FigureAnimation animation = Animation("view x -10 .. 10 y -10 .. 10\npoint A = 0 0 nolabel\npoint B = 4 0 nolabel\nsegment s = A B\nstep Eins");
        var style = new FigureStyle(10, 0.25);
        double end = animation.EndOf(0);
        FigureImage image = FigureRenderer.Render(animation, end, style, [end]);
        // 4 units wide plus the points and a margin of at least 16 sizes (4 pt) on each side
        Assert.InRange(image.Width, 40 + 8, 40 + 20);
        Assert.InRange(image.Height, 8, 20);
        Assert.True(image.Width < FigureRenderer.Render(animation, end, style).Width);
    }

    [Fact]
    public void RaysAndLinesDoNotWidenTheFigure()
    {
        FigureAnimation animation = Animation("view x -10 .. 10 y -10 .. 10\npoint A = 0 0 nolabel\npoint B = 2 0 nolabel\nline g = A B\nstep Eins");
        double end = animation.EndOf(0);
        FigureImage image = FigureRenderer.Render(animation, end, new FigureStyle(10, 0.25), [end]);
        Assert.True(image.Width < 100, $"{image.Width} pt: the line widened the figure");
    }

    [Fact]
    public void NothingReachesOutOfTheView()
    {
        // a segment and a text that go beyond the view on the left: cut off there, as in the player
        FigureAnimation animation = Animation("view x -5 .. 5 y -5 .. 5\npoint A = -10 0 nolabel\npoint B = 0 0 nolabel\nsegment s = A B\n"
            + "text t = \"ein langer Text\" at -5 2\nstep Eins");
        var style = new FigureStyle(10, 0.25);
        double end = animation.EndOf(0);
        FigureImage cropped = FigureRenderer.Render(animation, end, style, [end]);
        Assert.InRange(cropped.Width, 50, 60);
        Assert.Contains("clip-path=\"url(#area-", cropped.Svg);
        Assert.Equal(100, FigureRenderer.Render(animation, end, style).Width, 6);
    }

    [Fact]
    public void TheStillsOfARowAreCutAlike()
    {
        FigureAnimation animation = Animation("view x -10 .. 10 y -10 .. 10\nstep Eins\npoint A = 0 0 nolabel\nstep Zwei\npoint B = 6 3 nolabel");
        var style = new FigureStyle(10, 0.25);
        double[] times = [animation.EndOf(0), animation.EndOf(1)];
        FigureImage first = FigureRenderer.Render(animation, times[0], style, times);
        FigureImage second = FigureRenderer.Render(animation, times[1], style, times);
        Assert.Equal(first.Width, second.Width);
        Assert.Equal(first.Height, second.Height);
        Assert.True(first.Width > 60);
        // alone, the first would be small
        Assert.True(FigureRenderer.Render(animation, times[0], style, [times[0]]).Width < 20);
    }

    [Fact]
    public void LabelsGrowWithTheSizeFactor()
    {
        FigureAnimation animation = Animation("view x -10 .. 10 y -10 .. 10\ntext t = \"Kreis um $M$\" at 0 0\nstep Eins");
        double end = animation.EndOf(0);
        double small = FigureRenderer.Render(animation, end, new FigureStyle(10, 0.2), [end]).Width;
        double large = FigureRenderer.Render(animation, end, new FigureStyle(10, 0.4), [end]).Width;
        Assert.InRange(large / small, 1.8, 2.2);
    }

    [Fact]
    public void TheFigureCommandTakesItsSizeFromTheBook()
    {
        File.WriteAllText(Path.Combine(folder, "index.yaml"), "title: Buch\nprint:\n  scale: 1cm\n  labels: 10pt\n  labelsize: 20\n");
        string chapter = Directory.CreateDirectory(Path.Combine(folder, "10_Kapitel")).FullName;
        FigureStyle style = Program.StyleOf(chapter);
        Assert.Equal(FigureStyle.Millimetres(10), style.PointsPerUnit, 6);
        Assert.Equal(0.5, style.SizeFactor, 6);
        Assert.Equal(FigureStyle.Default, Program.StyleOf(Directory.CreateTempSubdirectory("geoanim-nobook").FullName));
    }

    [Fact]
    public void TheFigureCommandWritesStillsAndRows()
    {
        string script = Path.Combine(folder, "a.geo");
        File.WriteAllText(script, "view x -5 .. 5 y -5 .. 5\npoint A = 0 0\nstep Eins #eins\npoint B = 2 2\nstep Zwei\npoint C = -2 2\nstep Drei");
        string output = Path.Combine(folder, "bild.svg");
        Assert.Equal(0, Program.Figure([script + "#eins", "-o", output]));
        Assert.True(File.Exists(output));
        Assert.Equal(0, Program.Figure([script + "#2..3", "-o", output]));
        string second = File.ReadAllText(Path.Combine(folder, "bild-2.svg"));
        string third = File.ReadAllText(Path.Combine(folder, "bild-3.svg"));
        Assert.Equal(Number(second, "width"), Number(third, "width"));
        Assert.Equal(0, Program.Figure([script]));
        Assert.True(File.Exists(Path.Combine(folder, "a.svg")));
        Assert.Equal(1, Program.Figure([script + "#vier"]));
    }

    // width, height and colour type of a PNG (2: RGB without alpha)
    private static (int Width, int Height, int ColorType) PngHeader(byte[] png)
    {
        Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], png[..8]);
        int Int(int at) => png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
        return (Int(16), Int(20), png[25]);
    }

    [Fact]
    public void AFigureAsPngHasItsSizeAtTheResolutionAndNoTransparency()
    {
        FigureAnimation animation = Animation("view x -5 .. 5 y -2 .. 2\npoint A = 0 0\nstep Eins");
        FigureImage image = FigureRenderer.Render(animation, animation.EndOf(0), new FigureStyle(7.2, 0.25));
        (int width, int height, int colorType) = PngHeader(FigurePng.Render(image, 300));
        Assert.Equal(300, width);
        Assert.Equal(120, height);
        Assert.Equal(2, colorType);
    }

    [Fact]
    public void AFormulaIsAPictureWithItsDepthAndItsSourceAsAlternativeText()
    {
        FormulaImage formula = FormulaImage.Render("x_1^2", 10);
        Assert.Equal("x_1^2", formula.AltText);
        Assert.Contains("aria-label=\"x_1^2\"", formula.Svg);
        Assert.DoesNotContain("currentColor", formula.Svg);
        // about a font size high, partly below the baseline (the index)
        Assert.InRange(formula.Height, 8, 20);
        Assert.InRange(formula.Depth, 1, formula.Height / 2);
        Assert.Equal(2, formula.Width / FormulaImage.Render("x_1^2", 5).Width, 3);
        (int width, int _, int colorType) = PngHeader(formula.Png(720));
        Assert.Equal((int)Math.Ceiling(formula.Width * 10), width);
        Assert.Equal(2, colorType);
    }

    [Fact]
    public void TheCommandsWritePngs()
    {
        string script = Path.Combine(folder, "a.geo");
        File.WriteAllText(script, "view x -5 .. 5 y -5 .. 5\npoint A = 0 0\nstep Eins");
        Assert.Equal(0, Program.Figure([script, "-png", "-dpi", "150"]));
        PngHeader(File.ReadAllBytes(Path.Combine(folder, "a.png")));
        string formula = Path.Combine(folder, "f.png");
        Assert.Equal(0, Program.Formula(["abs(A-B)", "-o", formula, "-size", "12pt"]));
        PngHeader(File.ReadAllBytes(formula));
        Assert.Throws<ArgumentException>(() => Program.Figure([script, "-dpi", "1"]));
    }
}

public sealed class EpubTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("geoanim-epub").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private void Write(string name, string content)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Read(System.IO.Compression.ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void TheBookBecomesAnEpubWithPicturesAndLinksBetweenItsPages()
    {
        Write("index.yaml", "title: Buch\nauthor: Thomas\nlanguage: de\n");
        Write("10_Kapitel/10_Erste.geo", "view x -5 .. 5 y -5 .. 5\nstep Eins #eins\npoint A = 0 0\nstep Zwei\npoint B = 2 2");
        Write("10_Kapitel/10_Erste.geo.md", "# Erste Seite\n\nDer **Punkt**{kw} $A$ und $$x^2$$.\n\n![Ein Punkt](#eins)\n\n![](#1..2)\n\n::: axiom {#ax} Eins\nText.\n:::\n");
        Write("10_Kapitel/20_Zweite.geo.md", "# Zweite Seite\n\nNach §ax gilt es für jeden Punkt.\n");
        string output = Path.Combine(folder, "buch.epub");
        Assert.Equal(0, Program.Epub([folder, "-o", output]));
        using System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(output);
        // the mimetype first and stored
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        Assert.Equal(zip.Entries[0].Length, zip.Entries[0].CompressedLength);
        string first = Read(zip, "OEBPS/text/p01-Erste.xhtml");
        string second = Read(zip, "OEBPS/text/p02-Zweite.xhtml");
        // well-formed XHTML
        System.Xml.Linq.XDocument.Parse(first);
        System.Xml.Linq.XDocument.Parse(second);
        Assert.DoesNotContain("<svg", first);
        Assert.DoesNotContain("data-line", first);
        Assert.Contains("alt=\"A\" class=\"formula\"", first);
        Assert.Matches("<img src=\"../images/a-[0-9a-f]+.png\" alt=\"Abb. 1.1 Ein Punkt\"", first);
        // the row of two steps: two pictures, the still one
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(first, "images/a-").Count);
        // as wide as the page; two side by side share it
        Assert.Contains("style=\"width: 100%; margin-left: 0; margin-right: 0\"", first);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(first, "style=\"width: 49%\"").Count);
        // references and keywords lead to the other file
        Assert.Contains("href=\"p01-Erste.xhtml#ax\"", second);
        Assert.Matches("<a href=\"p01-Erste.xhtml#[^\"]+\"[^>]*>Punkt</a>", second);
        string package = Read(zip, "OEBPS/content.opf");
        Assert.Contains("<dc:creator>Thomas</dc:creator>", package);
        Assert.Contains("properties=\"nav\"", package);
        Assert.Contains("Kapitel", Read(zip, "OEBPS/nav.xhtml"));
        Assert.NotNull(zip.GetEntry("OEBPS/toc.ncx"));
        Assert.NotNull(zip.GetEntry("OEBPS/fonts/stix-two-text-400-normal.ttf"));
    }

    [Fact]
    public void TheBookBecomesOneHtmlFileWithItsPagesAndLinksInside()
    {
        Write("index.yaml", "title: Buch\nauthor: Thomas\n");
        Write("10_Kapitel/10_Erste.geo", "view x -5 .. 5 y -5 .. 5\nstep Eins #eins\npoint A = 0 0\nstep Zwei\npoint B = 2 2");
        Write("10_Kapitel/10_Erste.geo.md", "# Erste Seite\n\nDer **Punkt**{kw} $A$.\n\n![Ein Punkt](#eins)\n\n![](#1..2)\n\n::: axiom {#ax} Eins\nText.\n:::\n");
        Write("10_Kapitel/20_Zweite.geo.md", "# Zweite Seite\n\nNach §ax gilt es für jeden Punkt.\n");
        string output = Path.Combine(folder, "buch.html");
        Assert.Equal(0, Program.HtmlBook([folder, "-o", output]));
        string html = File.ReadAllText(output);
        // the pages one after another, their ids unique in the file
        Assert.Contains("<section class=\"book-page\" id=\"p1\">", html);
        Assert.Contains("<section class=\"book-page\" id=\"p2\">", html);
        // a chapter without an introduction: its heading, as in print, once
        Assert.Contains("<section class=\"book-page\" id=\"p1\">\n<h1 class=\"book-chapter\"><span class=\"section-number\">1</span> Kapitel</h1>", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "book-chapter"));
        Assert.Contains("id=\"p1-ax\"", html);
        // references and keywords lead to their place in the file
        Assert.Contains("href=\"#p1-ax\"", html);
        Assert.Matches("<a href=\"#p1-[^\"]+\"[^>]*>Punkt</a>", html);
        // the still and the row of two stills with their steps' descriptions; formulas as SVG
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "data:image/svg\\+xml;base64").Count);
        Assert.Contains("<div class=\"geo-print-caption\">Eins</div>", html);
        Assert.Contains("<div class=\"geo-print-caption\">Zwei</div>", html);
        Assert.Contains("<svg", html);
        Assert.DoesNotContain("data-figure", html);
        // the contents with the chapter
        Assert.Contains("<li class=\"contents-chapter\"><details><summary><a href=\"#p1\">1 Kapitel</a></summary>", html);
        Assert.Contains("<p class=\"book-author\">Thomas</p>", html);
    }

    [Fact]
    public void AFolderWithoutIndexYamlIsNoBook()
    {
        Write("a.geo.md", "# A");
        Assert.Equal(1, Program.Epub([folder]));
    }
}

public sealed class TypstTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("geoanim-typst").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private void Write(string name, string content)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void APageBesideItsFolderIsTheChaptersIntroduction()
    {
        Write("index.yaml", "title: Buch\n");
        Write("10_Vorwort.geo.md", "# Vorwort\n\nText.\n");
        Write("20_Geraden.geo.md", "# Geraden im Raum\n\nWorum es geht.\n");
        string intro = Path.Combine(folder, "20_Geraden.geo.md");
        Write("20_Geraden/10_Schnitt.geo.md", "# Schnitt\n\nText.\n");
        string first = Path.Combine(folder, "20_Geraden/10_Schnitt.geo.md");
        Write("30_Kreise/10_Kreis.geo.md", "# Kreis\n\nText.\n");

        // its number is the chapter's, the chapter's pages after it
        Assert.Equal("1", Daemon.ReadBook(intro, File.ReadAllText(intro)).Numbering.Section);
        Assert.Equal("1.1", Daemon.ReadBook(first, File.ReadAllText(first)).Numbering.Section);
        Assert.Equal(["20_Geraden.geo.md", "20_Geraden/10_Schnitt.geo.md"],
            Program.InBookOrder(["20_Geraden/10_Schnitt.geo.md", "20_Geraden.geo.md"]).Select(p => p.Page));

        // print: its heading is the chapter's (no heading from the folder's name); a chapter without one has that
        string output = Path.Combine(folder, "out");
        Assert.Equal(0, Program.Typst([folder, "-o", output]));
        string main = File.ReadAllText(Path.Combine(output, "book.typ"));
        Assert.DoesNotContain("[Geraden]", main);
        Assert.Contains("#chapter(\"2\", [Kreise])", main);
        Assert.True(main.IndexOf("p02-Geraden.typ", StringComparison.Ordinal) < main.IndexOf("p03-Schnitt.typ", StringComparison.Ordinal));
        Assert.Contains("#chapter(\"1\", [Geraden im Raum]", File.ReadAllText(Path.Combine(output, "pages", "p02-Geraden.typ")));

        // the book as one HTML file: in the contents the chapter with its title
        Assert.Equal(0, Program.HtmlBook([folder, "-o", Path.Combine(folder, "buch.html")]));
        string html = File.ReadAllText(Path.Combine(folder, "buch.html"));
        Assert.Contains("<li class=\"contents-chapter\"><details><summary><a href=\"#p2\">1 Geraden im Raum</a></summary><ol>\n<li><a href=\"#p3\">1.1 Schnitt</a></li>", html);

        // and an introduction "00_" in the folder too: an error on both
        Write("20_Geraden/00_Einleitung.geo.md", "# Einleitung\n\nText.\n");
        string second = Path.Combine(folder, "20_Geraden/00_Einleitung.geo.md");
        Assert.Contains(Daemon.ReadBook(intro, File.ReadAllText(intro)).Errors, e => e.Message.Contains("has two introductions"));
        Assert.Contains(Daemon.ReadBook(second, File.ReadAllText(second)).Errors, e => e.Message.Contains("has two introductions"));
        Assert.Equal(1, Program.HtmlBook([folder, "-o", Path.Combine(folder, "buch.html")]));
    }

    [Fact]
    public void TheBookBecomesATypstProject()
    {
        Write("index.yaml", "title: Buch\nauthor: Thomas\n");
        Write("10_Kapitel/10_Erste.geo", "view x -5 .. 5 y -5 .. 5\nstep Eins #eins\npoint A = 0 0\nstep Zwei\npoint B = 2 2");
        Write("10_Kapitel/10_Erste.geo.md", "# Erste Seite\n\nDer **Punkt**{kw} $A$ hat *Stern* a_b_c # und [x].\n\n1. eins\n2. zwei\n\n![Ein Punkt](#eins){#abb-punkt}\n\n::: axiom {#ax} Eins\nText.\n:::\n\n::: proof\nKlar.\n:::\n");
        Write("10_Kapitel/20_Zweite.geo.md", "# Zweite Seite\n\nNach §ax und §abb-punkt gilt es für jeden Punkt.[^1]\n\n[^1]: Eine Fußnote.\n");
        string output = Path.Combine(folder, "out");
        Assert.Equal(0, Program.Typst([folder, "-o", output]));

        string main = File.ReadAllText(Path.Combine(output, "book.typ"));
        // the font size of style.typ: index.yaml has none
        Assert.Contains("#show: book.with(title: \"Buch\", author: \"Thomas\", language: \"de\")", main);
        Assert.Contains("#chapter(\"1\", [Kapitel])", main);
        Assert.Contains("#include \"pages/p01-Erste.typ\"", main);
        Assert.True(File.Exists(Path.Combine(output, "style.typ")));
        // the text's font in its four styles, for "typst compile --font-path fonts"
        Assert.Equal(["STIXTwoText-Bold.ttf", "STIXTwoText-BoldItalic.ttf", "STIXTwoText-Italic.ttf", "STIXTwoText-Regular.ttf"],
            Directory.GetFiles(Path.Combine(output, "fonts"), "*.ttf").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        string first = File.ReadAllText(Path.Combine(output, "pages", "p01-Erste.typ"));
        Assert.Contains("#heading(level: 2)[#section-number[1.1] Erste Seite]", first);
        // text escaped, formulas and figures as pictures
        Assert.Contains("#emph[Stern] a\\_b\\_c \\# und \\[x\\]", first);
        Assert.Matches(@"#box\(baseline: [-0-9.]+em, height: [0-9.]+em, move\(dy: -0.04em, image\(""../formulas/[0-9a-f]+.svg""", first);
        Assert.Matches(@"#geo-figure\(image\(""../figures/[0-9a-f]+.svg""\), caption: \[#figure-label\[Abb. 1.1\] Ein Punkt\]\) <p1-abb-punkt>", first);
        Assert.Contains("#statement(\"axiom\")[#statement-label[Axiom 1 (Eins).] Text.] <p1-ax>", first);
        Assert.Contains("#statement(\"proof\")[#statement-label[Beweis.] Klar. #qed()]", first);
        Assert.Contains("#enum([eins], [zwei])", first);
        Assert.Contains("#strong[Punkt] <p1-kw-punkt>", first);
        string second = File.ReadAllText(Path.Combine(output, "pages", "p02-Zweite.typ"));
        Assert.Contains("#link(<p1-ax>)[Axiom 1]", second);
        Assert.Contains("#link(<p1-abb-punkt>)[Abb. 1.1]", second);
        Assert.Matches(@"#link\(<p1-kw-punkt>\)\[Punkt\]#metadata\(none\)<kwm-1>\.#footnote\[Eine Fußnote\.\]", second);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(output, "figures"), "*.svg"));

        // the book's own look
        Write("style.typ", "// mein Stil\n");
        Assert.Equal(0, Program.Typst([folder, "-o", output]));
        Assert.Equal("// mein Stil\n", File.ReadAllText(Path.Combine(output, "style.typ")));
    }

    [Fact]
    public void LinksToTheWebAreNumberedAndListedAtTheEnd()
    {
        Write("index.yaml", "title: Buch\nlinks: https://example.org/links\n");
        Write("10_Kapitel/10_Erste.geo.md", "# Erste\n\nSiehe [Pasch](https://example.org/pasch) und [Hilbert](https://example.org/hilbert).\n");
        Write("10_Kapitel/20_Zweite.geo.md", "# Zweite\n\nNoch einmal [Pasch](https://example.org/pasch), [Post](mailto:a@b.de).\n");
        string output = Path.Combine(folder, "out");
        Assert.Equal(0, Program.Typst([folder, "-o", output]));

        string first = File.ReadAllText(Path.Combine(output, "pages", "p01-Erste.typ"));
        Assert.Contains("#link(\"https://example.org/pasch\")[Pasch]#link-mark(1)#metadata(none)<link-1>", first);
        Assert.Contains("#link-mark(2)#metadata(none)<link-2>", first);
        // the same address: its number again, without a second label; a mail address has none
        string second = File.ReadAllText(Path.Combine(output, "pages", "p02-Zweite.typ"));
        Assert.Contains("[Pasch]#link-mark(1),", second);
        Assert.DoesNotContain("<link-1>", second);
        Assert.Contains("#link(\"mailto:a@b.de\")[Post].", second);
        string main = File.ReadAllText(Path.Combine(output, "book.typ"));
        Assert.Contains("#link-list(base: \"https://example.org/links\", chapters: (", main);
        Assert.Contains("(title: [1 Kapitel], links: (", main);
        Assert.Contains("(number: 2, label: <link-2>, text: [Hilbert], url: \"https://example.org/hilbert\"", main);
        string page = File.ReadAllText(Path.Combine(output, "links.html"));
        Assert.Contains("<li id=\"2\"><span class=\"n\">2</span><a href=\"https://example.org/hilbert\">Hilbert</a>", page);
    }

    [Fact]
    public void TablesAreSetAsInBooksWithTheAlignmentOfTheirColumns()
    {
        Write("index.yaml", "title: Buch\n");
        Write("10_Erste.geo.md", "# Erste\n\n| Ecke | Seite | Länge |\n| --- | :---: | ---: |\n| A | *BC* | 3 |\n| B |\n\n"
            + "{rowheads keep}\n| Art | x |\n| --- | --- |\n| a | 1 |\n");
        string output = Path.Combine(folder, "out");
        Assert.Equal(0, Program.Typst([folder, "-o", output]));
        string page = File.ReadAllText(Path.Combine(output, "pages", "p01-Erste.typ"));
        Assert.Contains("#book-table(columns: 3, align: (left, center, right,), header: ([Ecke], [Seite], [Länge], ), [A], [#emph[BC]], [3], [B], [], [])", page);
        // the first column a head too
        Assert.Contains("#book-table(columns: 2, align: (left, left,), header: ([Art], [x], ), side-heads: true, breakable: false, [a], [1])", page);
        Assert.Contains("#let book-table(columns: 1, align: auto, header: (), side-heads: false, breakable: auto, keep-rows: 10, colored: false, ..rows)", File.ReadAllText(Path.Combine(output, "standard.typ")));
    }

    [Fact]
    public void TheKeywordsMakeAnIndexAtTheEnd()
    {
        Write("index.yaml", "title: Buch\n");
        Write("10_Erste.geo.md", "---\nkeywords: Ebene/n\n---\n\n# Erste\n\nEin **rechter Winkel**{kw=rechte/r/n Winkel/s} und ein **Winkel**{kw=/s/n}. "
            + "Der **Satz des Pythagoras**{kw idx=Pythagoras, Satz des}.\n");
        Write("20_Zweite.geo.md", "# Zweite\n\nZwei Winkel, ein rechter Winkel in der Ebene.\n\n## Mehr\n\nNoch ein Winkel und ein Satz des Pythagoras.\n");
        string output = Path.Combine(folder, "out");
        Assert.Equal(0, Program.Typst([folder, "-o", output]));

        // each link to a keyword with a label of its own: the index gives its page
        string second = File.ReadAllText(Path.Combine(output, "pages", "p02-Zweite.typ"));
        Assert.Contains("#link(<p1-kw-winkel>)[Winkel]#metadata(none)<kwm-1>", second);
        Assert.Contains("#link(<p1-kw-rechte-winkel>)[rechter Winkel]#metadata(none)<kwm-2>", second);
        Assert.Contains("#link(<p1>)[Ebene]#metadata(none)<kwm-3>", second);
        string main = File.ReadAllText(Path.Combine(output, "book.typ"));
        // by letters; "rechter Winkel" under "Winkel", "idx" as written; the page of the front matter's keyword
        Assert.Contains("(letter: \"E\", entries: (\n    (term: [Ebene], main: (<p1>, ), others: (<kwm-3>, ), subs: ()),", main);
        Assert.Contains("(letter: \"P\", entries: (\n    (term: [Pythagoras], main: (), others: (), subs: (\n      (term: [Satz des], main: (<p1-kw-satz-des-pythagoras>, ), others: (<kwm-5>, )),", main);
        Assert.Contains("(term: [Winkel], main: (<p1-kw-winkel>, ), others: (<kwm-1>, <kwm-4>, ), subs: (\n      (term: [rechter], main: (<p1-kw-rechte-winkel>, ), others: (<kwm-2>, )),", main);
        Assert.Contains("#let keyword-index(", File.ReadAllText(Path.Combine(output, "standard.typ")));
    }

    [Fact]
    public void TheIntroductionOfAChapterMakesItsHeading()
    {
        Write("index.yaml", "title: Buch\n");
        Write("10_Kapitel/00_Einleitung.geo.md", "# Geraden und Ebenen {#kap}\n\nWorum es geht.\n");
        Write("10_Kapitel/10_Erste.geo.md", "# Erste Seite\n\nSiehe §*kap.\n");
        string output = Path.Combine(folder, "out");
        Assert.Equal(0, Program.Typst([folder, "-o", output]));

        string main = File.ReadAllText(Path.Combine(output, "book.typ"));
        Assert.DoesNotContain("#chapter(", main);
        string introduction = File.ReadAllText(Path.Combine(output, "pages", "p01-Einleitung.typ"));
        Assert.Contains("#chapter(\"1\", [Geraden und Ebenen])\n#metadata(none) <p1>\n#metadata(none) <p1-kap>", introduction);
        string first = File.ReadAllText(Path.Combine(output, "pages", "p02-Erste.typ"));
        Assert.Contains("#heading(level: 2)[#section-number[1.1] Erste Seite]", first);
        Assert.Contains("#link(<p1-kap>)[Kapitel 1 (Geraden und Ebenen)]", first);

        // the contents of the e-book and of the HTML file: the chapter with its title, leading to the introduction
        Assert.Equal(0, Program.Epub([folder, "-o", Path.Combine(folder, "buch.epub")]));
        using (System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(folder, "buch.epub")))
        {
            using var reader = new StreamReader(zip.GetEntry("OEBPS/nav.xhtml")!.Open());
            string nav = reader.ReadToEnd();
            Assert.Contains("<a href=\"text/p01-Einleitung.xhtml\">1 Geraden und Ebenen</a>", nav);
            Assert.DoesNotContain(">Kapitel<", nav);
            Assert.Contains(">1.1 Erste Seite<", nav);
        }
        Assert.Equal(0, Program.HtmlBook([folder, "-o", Path.Combine(folder, "buch.html")]));
        string html = File.ReadAllText(Path.Combine(folder, "buch.html"));
        Assert.Contains("<li class=\"contents-chapter\"><details><summary><a href=\"#p1\">1 Geraden und Ebenen</a></summary><ol>\n<li><a href=\"#p2\">1.1 Erste Seite</a></li>", html);
    }
}

public sealed class FigureSizeTests
{
    private static PageFigure Figure(string script, string? scale = null, string? width = null, bool crop = true)
    {
        AnimationData animation = ScriptCompiler.Compile(script);
        var reference = new GeoReference("a.geo", null, null, "", 3, 1, crop) { Scale = scale, Width = width };
        return new PageFigure("k", reference, animation.ToJson(), null, null, false, 1);
    }

    private const string Script = "view x -5 .. 5 y -2 .. 2\npoint A = -4 0 nolabel\npoint B = 4 0 nolabel\nsegment s = A B\nstep Eins";

    [Fact]
    public void AScriptSaysItsSizeInPrint()
    {
        AnimationData scaled = ScriptCompiler.Compile("print scale 6mm\n" + Script);
        Assert.Equal(6 * 72 / 25.4, scaled.PrintScale!.Value, 6);
        Assert.Null(scaled.PrintWidth);
        AnimationData wide = ScriptCompiler.Compile("print width 12 cm\n" + Script);
        Assert.Equal(120 * 72 / 25.4, wide.PrintWidth!.Value, 6);
        Assert.Equal(72, ScriptCompiler.Compile("print scale 1in\n" + Script).PrintScale!.Value, 6);
        Assert.Contains("\"print\" needs", Assert.Throws<ScriptError>(() => ScriptCompiler.Compile("print size 3mm\n" + Script)).Message);
    }

    [Fact]
    public void TheFigureTheScriptOrTheBookGivesTheSize()
    {
        var book = new FigureStyle(FigureStyle.Millimetres(5), 0.25);
        double Width(PageFigure figure) =>
            BookPictures.Of(figure, FigureAnimation.Parse(figure.AnimationJson), book, out FigureStyle used).Sum(i => i.Width);
        double plain = Width(Figure(Script, crop: false));
        Assert.Equal(10 * FigureStyle.Millimetres(5), plain, 3);
        // the script's scale and width (of the view)
        Assert.Equal(10 * FigureStyle.Millimetres(8), Width(Figure("print scale 8mm\n" + Script, crop: false)), 3);
        Assert.Equal(FigureStyle.Millimetres(120), Width(Figure("print width 12cm\n" + Script, crop: false)), 1);
        // the figure's: before the script's; its width is the width after cutting
        Assert.Equal(10 * FigureStyle.Millimetres(3), Width(Figure("print scale 8mm\n" + Script, scale: "3mm", crop: false)), 3);
        Assert.Equal(FigureStyle.Millimetres(70), Width(Figure(Script, width: "7cm")), 1);
    }

    [Fact]
    public void AFigureTakesItsSizeFromItsAttributesAndStillAllowsNoWarn()
    {
        MarkdownPage page = MarkdownPage.Parse("![](a.geo#1){#abb-a scale=4mm nowarn}\n\n![](a.geo){width=8cm}\n");
        Assert.Empty(page.Errors);
        Assert.Empty(page.Warnings);
        Assert.Equal(("4mm", true), (page.Figures[0].Scale, page.Figures[0].NoWarn));
        Assert.Equal(("8cm", false), (page.Figures[1].Width, page.Figures[1].NoWarn));
    }
}

public sealed class RayTests
{
    [Fact]
    public void ARayKeepsItsArrowheadInACutPicture()
    {
        AnimationData data = ScriptCompiler.Compile("view x -10 .. 10 y -10 .. 10\npoint A = 0 0 nolabel\npoint B = 2 0 nolabel\nray r = A B arrow end\nstep Eins");
        var animation = FigureAnimation.Parse(data.ToJson());
        double end = animation.EndOf(0);
        FigureImage image = FigureRenderer.Render(animation, end, new FigureStyle(10, 0.25), [end]);
        // the picture ends after B; the arrowhead (a filled triangle) lies inside it
        Assert.True(image.Width < 60, image.Width.ToString(CultureInfo.InvariantCulture));
        Match head = Regex.Match(image.Svg, @"<path d=""M([0-9.]+) ([0-9.]+)L[^""]*Z"" fill=");
        Assert.True(head.Success, image.Svg);
        double tip = double.Parse(head.Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(tip, image.Width - 3, image.Width);
    }
}

public sealed class PrintViewTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("geoanim-print").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void TheDaemonGivesThePictureOfAStepAsInPrint()
    {
        File.WriteAllText(Path.Combine(folder, "index.yaml"), "title: Buch\nprint:\n  scale: 10mm\n");
        string file = Path.Combine(folder, "a.geo");
        string text = "view x -5 .. 5 y -5 .. 5\npoint A = 0 0\nstep Eins\npoint B = 2 0\nsegment s = A B\n";
        System.Text.Json.JsonElement Ask(int step) => System.Text.Json.JsonDocument.Parse(Daemon.Handle(System.Text.Json.JsonSerializer.Serialize(new
        {
            id = 1, type = "print", file, text, step,
        }))).RootElement;

        System.Text.Json.JsonElement answer = Ask(0);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, answer.GetProperty("error").ValueKind);
        Assert.StartsWith("<svg", answer.GetProperty("svg").GetString());
        // the book's scale: 10 mm a unit
        Assert.Equal(28.3465, answer.GetProperty("pointsPerUnit").GetDouble(), 3);
        // cut to its content: the segment of 2 units and a margin
        double width = answer.GetProperty("width").GetDouble();
        Assert.InRange(width, 2 * 28.35, 4 * 28.35);
        // the starting picture: only A
        Assert.True(Ask(-1).GetProperty("width").GetDouble() < width);

        text = "point A = 0 0\npoint A = 1 1\n";
        Assert.Contains("A", Ask(0).GetProperty("error").GetString());
    }
}

public sealed class TextDirectionTests
{
    [Fact]
    public void ATextWithADirectionStandsLikeAPointsLabel()
    {
        AnimationData animation = ScriptCompiler.Compile("point A = 0 0\ntext t = \"oben\" at 2 3 labeldir N labelgap 6\ntext u = \"rechts\" at A labeldir E\ntext v = \"frei\" at 1 1\n");
        System.Text.Json.JsonElement[] texts = System.Text.Json.JsonDocument.Parse(animation.ToJson()).RootElement.GetProperty("primitives").EnumerateArray()
            .Where(p => p.GetProperty("type").GetString() == "text").ToArray();
        string Json(int i) => texts[i].GetRawText();
        // the point's label first, then the three texts
        Assert.Equal(4, texts.Length);
        // in the direction (north: nx 0, ny 1), 6 points away from its place
        Assert.Contains("\"nx\"", Json(1));
        Assert.Contains("\"gap\":[[0,6,", Json(1).Replace(" ", ""));
        // beside a point: from the point's edge (its size 5 and the default gap 4)
        Assert.Contains("\"gap\":[[0,9,", Json(2).Replace(" ", ""));
        Assert.DoesNotContain("\"nx\"", Json(3));
    }
}

public sealed class InvisibleTests
{
    [Fact]
    public void AnOlderTypstGetsAWarning()
    {
        (Version? old, string? warning) = Program.CheckTypst("typst 0.13.1 (8ace67d9)");
        Assert.Equal(new Version(0, 13, 1), old);
        Assert.Contains("older than " + Program.TestedTypst, warning);
        Assert.Null(Program.CheckTypst($"typst {Program.TestedTypst} (abc)").Warning);
        Assert.Null(Program.CheckTypst("typst 1.0.0").Warning);
        Assert.Equal((null, null), Program.CheckTypst("something else"));
    }

    [Fact]
    public void AnInvisibleObjectCountsForTheCutButIsNotDrawn()
    {
        const string Script = "view x -10 .. 10 y -10 .. 10\npoint A = 0 0\npoint B = 2 0\nsegment s = A B\n";
        FigureImage Picture(string script)
        {
            var animation = FigureAnimation.Parse(ScriptCompiler.Compile(script).ToJson());
            return FigureRenderer.Render(animation, animation.Duration, FigureStyle.Default, [animation.Duration]);
        }
        FigureImage plain = Picture(Script);
        FigureImage invisible = Picture(Script + "point R = 6 4 invisible\n");
        FigureImage hidden = Picture(Script + "point R = 6 4 hidden\n");
        // the invisible point widens the picture, a hidden one does not
        Assert.True(invisible.Width > plain.Width + 50);
        Assert.Equal(plain.Width, hidden.Width, 3);
        // nothing of it is drawn: as many shapes as without it (the picture is only larger)
        int Shapes(FigureImage image) => Regex.Matches(image.Svg, "<(circle|path)").Count;
        Assert.Equal(Shapes(plain), Shapes(invisible));
        // in the player: marked as invisible
        Assert.Contains("\"invisible\":true", ScriptCompiler.Compile(Script + "point R = 6 4 invisible\n").ToJson());
    }
}

public class AxisNumberTests
{
    [Theory]
    [InlineData(2, null, "2")]
    [InlineData(-1.5, null, "−1,5")]
    [InlineData(1, "i", "i")]
    [InlineData(-1, "i", "−i")]
    [InlineData(2, "i", "2i")]
    [InlineData(0.5, "i", "0,5i")]
    [InlineData(1, "cm", "1 cm")]
    [InlineData(90, "°", "90°")]
    public void AxisNumbers(double n, string? unit, string expected) => Assert.Equal(expected, GeoAnim.Figures.FigureRenderer.AxisNumber(n, unit));
}
