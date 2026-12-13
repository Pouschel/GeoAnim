using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using GeoAnim.Figures;
using GeoAnim.Viewer;

namespace GeoAnim.Cli;

internal static partial class Program
{
    /// <summary>
    /// geoanim typst &lt;dir&gt; [-o folder] [-pdf]: the pages of a book as a Typst project for the printed book: book.typ
    /// (title page, contents, the chapters with their pages), pages/*.typ, the figures and formulas as SVG (figures in
    /// their size in print, from "print:" in index.yaml) and style.typ with the look – the book's own if its folder has one
    /// (beside index.yaml), else the standard. With -pdf Typst makes the PDF right away (it must be installed): in the
    /// project's folder, named after it, or as given ("-pdf buch.pdf", relative to the project's folder).
    /// </summary>
    internal static int Typst(List<string> arguments)
    {
        string folder = arguments[0];
        string? output = null;
        bool pdf = false;
        string? pdfName = null;
        for (int i = 1; i < arguments.Count; i++)
        {
            if (arguments[i] is "-o" or "--output" && i + 1 < arguments.Count)
            {
                output = Path.GetFullPath(arguments[++i]);
            }
            else if (arguments[i] is "-pdf" or "--pdf")
            {
                pdf = true;
                if (i + 1 < arguments.Count && arguments[i + 1].EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    pdfName = arguments[++i];
                }
            }
            else
            {
                throw new ArgumentException("Unknown option " + arguments[i]);
            }
        }
        if (!Directory.Exists(folder))
        {
            Console.Error.WriteLine("Directory not found: " + folder);
            return 1;
        }
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!File.Exists(Path.Combine(root, BookFile.Name)))
        {
            Console.Error.WriteLine($"{root} is no book: it needs an {BookFile.Name}.");
            return 1;
        }
        output ??= Path.Combine(Path.GetDirectoryName(root)!, Path.GetFileName(root) + "-typst");
        int result = new TypstWriter(root).Write(output);
        // the PDF in the project's folder, named after it (or as given)
        string pdfFile = Path.GetFullPath(Path.Combine(output, pdfName ?? Path.GetFileName(output.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) + ".pdf"));
        return pdf && result == 0 ? CompilePdf(output, pdfFile) : result;
    }

    /// <summary>The Typst that GeoAnim's look of the book is tested with; an older one may set it differently.</summary>
    internal static readonly Version TestedTypst = new(0, 15, 0);

    /// <summary>
    /// The version in what "typst --version" says ("typst 0.13.1 (8ace67d9)"), and a warning if it is older than
    /// <see cref="TestedTypst"/> (null if not, or if there is no version in it).
    /// </summary>
    internal static (Version? Version, string? Warning) CheckTypst(string versionOutput)
    {
        Match match = Regex.Match(versionOutput, @"(\d+)\.(\d+)(?:\.(\d+))?");
        if (!match.Success)
        {
            return (null, null);
        }
        var version = new Version(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
            match.Groups[3].Success ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0);
        return (version, version < TestedTypst
            ? $"Typst {version} is older than {TestedTypst}, the version GeoAnim is tested with: the PDF may look different (formulas, chains). "
                + "Update it, e.g. \"winget upgrade Typst.Typst\" (where it is: \"where typst\")."
            : null);
    }

    // "typst compile book.typ book.pdf" in the project's folder; first which Typst it is (a warning if it is older than
    // the one GeoAnim is tested with)
    private static int CompilePdf(string project, string pdf, string main = "book.typ")
    {
        try
        {
            var ask = new ProcessStartInfo("typst") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            ask.ArgumentList.Add("--version");
            using (Process versionProcess = Process.Start(ask)!)
            {
                string said = versionProcess.StandardOutput.ReadToEnd();
                versionProcess.WaitForExit();
                (Version? version, string? warning) = CheckTypst(said);
                Console.WriteLine(version != null ? $"Typst {version}" : "Typst: " + said.Trim());
                if (warning != null)
                {
                    Console.Error.WriteLine("Warning: " + warning);
                }
            }
            var start = new ProcessStartInfo("typst") { WorkingDirectory = project, UseShellExecute = false, RedirectStandardError = true };
            start.ArgumentList.Add("compile");
            // the fonts of the project (STIX Two Text in all four styles), whatever is installed
            start.ArgumentList.Add("--font-path");
            start.ArgumentList.Add("fonts");
            start.ArgumentList.Add(main);
            start.ArgumentList.Add(pdf);
            using Process process = Process.Start(start)!;
            string errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (errors.Length > 0)
            {
                Console.Error.Write(errors);
            }
            if (process.ExitCode == 0)
            {
                Console.WriteLine("Wrote " + pdf);
            }
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine("Typst is not installed (or not on the PATH): https://typst.app – e.g. \"winget install Typst.Typst\". "
                + $"The project is ready in {project}: typst compile --font-path fonts {main}");
            return 1;
        }
    }

    /// <summary>Makes the Typst project of a book (see <see cref="Typst"/>).</summary>
    private sealed partial class TypstWriter(string root)
    {
        private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        private readonly Dictionary<string, FigureAnimation> animations = new(StringComparer.Ordinal);
        private BookSettings settings = BookSettings.None;
        private FigureStyle style = FigureStyle.Default;
        private double textSize = 11;
        private int errors;

        // a page: its source (relative to the book), file in the project, its place in the book (for labels)
        // Source: its place in the book's structure (a page beside its folder: in it, see BookPlaces); Relative: where it is
        private sealed record TypstPage(string Source, string FullPath, string File, int Index)
        {
            public string Relative { get; init; } = Source;
        }

        // a link to the web in the text: its number (the same address keeps its number), address, text (Typst markup and
        // plain) and the page where it stands first
        private sealed record WebLink(int Number, string Url, string Markup, string Text, TypstPage Page);

        private readonly List<WebLink> webLinks = new();

        // the keywords of the pages (for the keyword index) and the links to them in the text, each with its number
        // (label <kwm-N>), the page and place it leads to and the word form linked
        private readonly List<(TypstPage Page, PageKeywordDefinition Definition)> keywords = new();
        private readonly List<(int Number, TypstPage Target, string? Anchor, string Form)> keywordLinks = new();

        // the titles of the pages (a chapter's introduction gives the chapter's)
        private readonly Dictionary<string, string> titles = new(StringComparer.Ordinal);

        public int Write(string output)
        {
            var structure = new List<(string Page, string Message)>();
            List<(string Page, string Place)> sources = InBookOrder(Directory.EnumerateFiles(root, "*.geo.md", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .Where(relative => !relative.Split('/').Any(part => part.StartsWith('_'))), structure);
            var progress = new Progress(sources.Count);
            settings = BookFile.Read(root, progress.Warning, out string? bookError);
            if (bookError != null)
            {
                progress.Error(bookError);
            }
            foreach ((string page, string message) in structure)
            {
                progress.Error($"{page}: {message}");
                errors++;
            }
            if (sources.Count == 0)
            {
                progress.Error($"{root} has no pages (*.geo.md).");
                progress.Finish("No book");
                return 1;
            }
            style = new FigureStyle(settings.FigureUnit ?? FigureStyle.Default.PointsPerUnit, settings.FigureSize ?? FigureStyle.Default.SizeFactor);
            textSize = settings.TextSize ?? 11;
            var book = sources.Select((source, i) => new TypstPage(source.Place, Path.GetFullPath(Path.Combine(root, source.Page)),
                $"p{(i + 1).ToString("00", CultureInfo.InvariantCulture)}-{Path.GetFileNameWithoutExtension(PageName(source.Page[..^".md".Length]))}.typ", i + 1)
                { Relative = source.Page }).ToList();
            var pages = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (TypstPage entry in book)
            {
                progress.Step(entry.Relative);
                string text = File.ReadAllText(entry.FullPath);
                Daemon.BookOfPage of = Daemon.ReadBook(entry.FullPath, text);
                var bookMarks = new Dictionary<string, BookMark>(StringComparer.Ordinal);
                foreach (BookMark mark in of.Marks)
                {
                    bookMarks.TryAdd(mark.Mark.Name, mark);
                }
                MarkdownPage page = MarkdownPage.Parse(text, entry.FullPath, Daemon.LoadScript, bookMarks, of.Numbering, of.KeywordLinks);
                foreach (MarkdownProblem problem in page.Errors)
                {
                    progress.Error($"{entry.Relative}:{problem.Line}:{problem.Column}: {problem.Message}");
                    errors++;
                }
                foreach (MarkdownProblem problem in page.Warnings.Concat(of.Warnings))
                {
                    progress.Warning($"{entry.Relative}:{problem.Line}:{problem.Column}: {problem.Message}");
                }
                string title = HtmlExporter.PlainText(page.Title ?? DisplayName(Path.GetFileName(entry.Relative)[..^".geo.md".Length]));
                titles[entry.Source] = title;
                keywords.AddRange(page.KeywordDefinitions.Select(d => (entry, d)));
                pages[entry.File] = "#import \"../style.typ\": *\n\n" + Convert(page, entry, book, title, progress);
            }
            WriteProject(output, book, pages);
            progress.Finish($"Wrote {output}: {book.Count} page{(book.Count == 1 ? "" : "s")}, {files.Count} picture{(files.Count == 1 ? "" : "s")}");
            return errors > 0 ? 1 : 0;
        }

        // ------------------------------------------------------------------ a page

        // the level of a page's heading: below its chapters (a page in the book's folder: 1)
        private static int PageLevel(TypstPage page) => page.Source.Count(c => c == '/') + 1;

        private static string LabelOf(TypstPage page, string? id = null) =>
            "p" + page.Index.ToString(CultureInfo.InvariantCulture) + (id != null ? "-" + Regex.Replace(id, @"[^\p{L}\p{N}_\-.:]", "-") : "");

        private string Convert(MarkdownPage page, TypstPage entry, List<TypstPage> book, string title, Progress progress)
        {
            var parser = new HtmlParser();
            IHtmlDocument document = parser.ParseDocument("<!DOCTYPE html><html><body>" + page.Html + "</body></html>");
            IHtmlElement body = document.Body!;
            // footnotes: their text where they are referred to
            var footnotes = new Dictionary<string, IElement>(StringComparer.Ordinal);
            foreach (IElement note in body.QuerySelectorAll("div.footnotes li[id]").ToList())
            {
                foreach (IElement back in note.QuerySelectorAll("a.footnote-back-ref").ToList())
                {
                    back.Remove();
                }
                footnotes["#" + note.Id] = note;
            }
            foreach (IElement notes in body.QuerySelectorAll("div.footnotes").ToList())
            {
                notes.Remove();
            }
            var context = new PageContext(entry, book, page, footnotes, progress);
            var markup = new StringBuilder();
            // the introduction of a chapter: its heading is the chapter's (on a new page: the page's label after it)
            bool introduction = IsIntroduction(entry.Source);
            if (!introduction)
            {
                markup.Append("#metadata(none) <").Append(LabelOf(entry)).Append(">\n\n");
            }
            if (body.QuerySelector("h1") == null && introduction)
            {
                markup.Append(Chapter(entry, page.SectionNumber, Escape(title), "")).Append("\n\n");
            }
            else if (body.QuerySelector("h1") == null && page.Document == null)
            {
                markup.Append("#heading(level: ").Append(PageLevel(entry)).Append(")[")
                    .Append(page.SectionNumber != null ? "#section-number[" + Escape(page.SectionNumber) + "]" : "").Append(Escape(title)).Append("]\n\n");
            }
            markup.Append(Blocks(body.ChildNodes, context));
            // a line break before or after a formula on a line of its own: that line is enough
            string result = Regex.Replace(markup.ToString(), @"#linebreak\(\)\s*(#display-formula|#display-chain)", "$1");
            result = Regex.Replace(result, @"(#display-formula\[(?:[^\[\]]|\[[^\[\]]*\])*\])\s*#linebreak\(\)", "$1");
            return Regex.Replace(result, @"\n{3,}", "\n\n").TrimEnd() + "\n";
        }

        // the heading of a chapter from its introduction, with the labels of the page and of the heading's mark after it (the
        // chapter starts on a new page)
        private static string Chapter(TypstPage page, string? number, string title, string label)
        {
            int level = page.Source.Count(c => c == '/');
            return "#chapter(" + (number is { Length: > 0 } ? String(number) : "none") + ", [" + title + "]"
                + (level > 1 ? ", level: " + level.ToString(CultureInfo.InvariantCulture) : "") + ")\n"
                + "#metadata(none) <" + LabelOf(page) + ">" + (label.Length > 0 ? "\n#metadata(none)" + label : "");
        }

        private sealed record PageContext(TypstPage Page, List<TypstPage> Book, MarkdownPage Markdown, Dictionary<string, IElement> Footnotes, Progress Progress)
        {
            public bool PageHeadingDone { get; set; }
        }

        // block-level nodes, each followed by an empty line; loose text and inline elements together as a paragraph
        private string Blocks(IEnumerable<INode> nodes, PageContext context)
        {
            var result = new StringBuilder();
            var inline = new StringBuilder();
            void Flush()
            {
                string paragraph = inline.ToString().Trim();
                if (paragraph.Length > 0)
                {
                    result.Append(Paragraph(paragraph)).Append("\n\n");
                }
                inline.Clear();
            }
            foreach (INode node in nodes)
            {
                if (node is IElement element && IsBlock(element))
                {
                    Flush();
                    result.Append(Block(element, context)).Append("\n\n");
                }
                else
                {
                    inline.Append(Inline(node, context));
                }
            }
            Flush();
            return result.ToString();
        }

        private static bool IsBlock(IElement element) => element.LocalName switch
        {
            "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "ul" or "ol" or "blockquote" or "pre" or "table" or "hr" or "figure" or "div" or "header" or "nav" => true,
            _ => false,
        };

        // a paragraph's markup: "1." at its start would be a numbered list
        private static string Paragraph(string markup) => Regex.Replace(markup, @"^(\d+)\.", @"$1\.");

        private string Block(IElement element, PageContext context)
        {
            string label = element.Id is { Length: > 0 } id && element.LocalName != "figure" ? " <" + LabelOf(context.Page, id) + ">" : "";
            switch (element.LocalName)
            {
                case "p" when element.ClassList.Contains("grade-line"):
                    return "#block(above: 2em, text(size: 1.15em, weight: \"bold\")[" + Inlines(element.ChildNodes, context).Trim() + "])";
                case "p":
                    return Paragraph(Inlines(element.ChildNodes, context).Trim()) + label;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    {
                        int level = element.LocalName[1] - '0';
                        // the page's heading below its chapters, the others below it; only the page's in the contents
                        bool pageHeading = level == 1 && !context.PageHeadingDone;
                        context.PageHeadingDone |= pageHeading;
                        if (pageHeading && IsIntroduction(context.Page.Source))
                        {
                            IElement? number = element.QuerySelector(".section-number");
                            number?.Remove();
                            return Chapter(context.Page, number?.TextContent.Trim(), Inlines(element.ChildNodes, context).Trim(), label);
                        }
                        int typstLevel = PageLevel(context.Page) + level - 1;
                        // "1. Bits" (a task of a test): no list
                        return $"#heading(level: {typstLevel}{(pageHeading ? "" : ", outlined: false")})[{Paragraph(Inlines(element.ChildNodes, context).Trim())}]{label}";
                    }
                case "ul":
                case "ol":
                    {
                        var items = element.Children.Where(c => c.LocalName == "li").Select(li => "[" + Blocks(li.ChildNodes, context).Trim() + "]");
                        string start = element.LocalName == "ol" && element.GetAttribute("start") is { } first ? $"start: {first}, " : "";
                        return (element.LocalName == "ul" ? "#list(" : "#enum(" + start) + string.Join(", ", items) + ")" + label;
                    }
                case "blockquote":
                    return "#quote(block: true)[" + Blocks(element.ChildNodes, context).Trim() + "]" + label;
                case "pre":
                    {
                        IElement? code = element.QuerySelector("code");
                        string? language = code?.ClassList.FirstOrDefault(c => c.StartsWith("language-", StringComparison.Ordinal))?["language-".Length..];
                        return "#raw(" + String((code ?? element).TextContent.TrimEnd('\n')) + ", block: true" + (language != null ? ", lang: " + String(language) : "") + ")";
                    }
                case "hr":
                    return "#line(length: 100%, stroke: 0.4pt)";
                case "table":
                    return Table(element, context) + label;
                case "figure" when element.ClassList.Contains("geo-figure"):
                    return Figure(element, context);
                // a structure diagram: its SVG, as wide in em as in the page
                case "figure" when element.ClassList.Contains("nassi") && element.QuerySelector("svg") is { } diagram:
                    return "#block(above: 1.2em, below: 1.2em, width: 100%, align(center, image(\"../" + Picture("figures", Encoding.UTF8.GetBytes(diagram.OuterHtml)) + "\", width: "
                        + (element.GetAttribute("data-width") ?? "10") + "em)))";
                case "div" when element.ClassList.Contains("statement"):
                    {
                        string kind = element.ClassList.FirstOrDefault(c => c.StartsWith("statement-", StringComparison.Ordinal))?["statement-".Length..] ?? "box";
                        return $"#statement({String(kind)})[{Blocks(element.ChildNodes, context).Trim()}]{label}";
                    }
                case "div" when element.ClassList.Contains("formula-block"):
                    return DisplayFormula(element, context) + label;
                // a test or worksheet
                case "header" when element.ClassList.Contains("sheet-head"):
                    return "#sheet-head(" + String(element.GetAttribute("data-title") ?? "") + ", info: " + String(element.GetAttribute("data-info") ?? "")
                        + ", solution: " + (element.QuerySelector(".sheet-solution") != null ? "true" : "false")
                        + ", fields: (" + string.Concat((element.GetAttribute("data-fields") ?? "").Split('|').Select(f => String(f) + ",")) + "))";
                // "\toc": the list of the page's headings, linked; "\clear": nothing in print (no floats)
                case "nav" when element.ClassList.Contains("toc"):
                    return "#block(above: 1em, below: 1.4em, inset: (left: 0.8em), stroke: (left: 1pt + luma(200)))[\n" + Blocks(element.ChildNodes, context).Trim() + "\n]";
                case "div" when element.ClassList.Contains("clear"):
                    return "";
                case "div" when element.ClassList.Contains("page-break"):
                    return "#pagebreak(weak: true)";
                case "div" when element.ClassList.Contains("space"):
                    return "#v(" + CssLength(element, "height") + ")";
                default:
                    return Blocks(element.ChildNodes, context).Trim();
            }
        }

        private string Table(IElement table, PageContext context)
        {
            var rows = table.QuerySelectorAll("tr").ToList();
            int columns = rows.Count == 0 ? 1 : rows.Max(r => r.Children.Count(c => c.LocalName is "td" or "th"));
            string Cell(IElement c) => "[" + Inlines(c.ChildNodes, context).Trim() + "]";
            // the grades of a test: columns of the same width
            if (table.ClassList.Contains("points-table"))
            {
                var cells = rows.Select(row => string.Join(", ", row.Children.Where(c => c.LocalName is "td" or "th").Select(Cell))).Where(c => c.Length > 0);
                return $"#table(columns: (auto,{string.Concat(Enumerable.Repeat(" 2.6em,", columns - 1))}), align: (left,{string.Concat(Enumerable.Repeat(" center,", columns - 1))}), stroke: 0.6pt, inset: 0.5em, {string.Join(", ", cells)})";
            }
            // a table of the text: its head, its rows and the alignment of its columns (from the Markdown: "text-align")
            var head = rows.Where(r => r.ParentElement?.LocalName == "thead").SelectMany(r => r.Children.Where(c => c.LocalName is "td" or "th")).ToList();
            var body = rows.Where(r => r.ParentElement?.LocalName != "thead").SelectMany(r =>
            {
                var line = r.Children.Where(c => c.LocalName is "td" or "th").ToList();
                return line.Select(Cell).Concat(Enumerable.Repeat("[]", columns - line.Count));
            }).ToList();
            IElement? first = rows.FirstOrDefault();
            var aligns = Enumerable.Range(0, columns).Select(i =>
            {
                string style = first?.Children.Where(c => c.LocalName is "td" or "th").ElementAtOrDefault(i)?.GetAttribute("style") ?? "";
                Match align = Regex.Match(style, @"text-align:\s*(left|center|right)");
                return align.Success ? align.Groups[1].Value : "left";
            }).ToList();
            return "#book-table(columns: " + columns.ToString(CultureInfo.InvariantCulture) + ", align: (" + string.Join(", ", aligns) + ",)"
                + (head.Count > 0 ? ", header: (" + string.Concat(head.Select(h => Cell(h) + ", ")) + ")" : "")
                + (table.ClassList.Contains("rowheads") ? ", side-heads: true" : "")
                + (table.ClassList.Contains("keep") ? ", breakable: false" : "")
                + string.Concat(body.Select(c => ", " + c)) + ")";
        }

        // the inline parts one after another; after code ("#linebreak()", "#sub[1]") a "(" or "[" would continue it (as
        // its arguments) and ".x" would be a field: a ";" ends the code
        private string Inlines(IEnumerable<INode> nodes, PageContext context)
        {
            var markup = new StringBuilder();
            foreach (INode node in nodes)
            {
                string part = Inline(node, context);
                if (part.Length > 0 && EndsInCode(markup) && (part[0] is '(' or '[' || (part.Length > 1 && part[0] == '.' && char.IsLetter(part[1]))))
                {
                    markup.Append(';');
                }
                markup.Append(part);
            }
            return markup.ToString();
        }

        // markup that ends with code ("… #sub[1]"): the last "#" before the end starts a call that is not closed by text
        private static bool EndsInCode(StringBuilder markup) =>
            markup.Length > 0 && markup[^1] is ')' or ']' && Regex.IsMatch(markup.ToString(), @"(?<!\\)#[A-Za-z][\w.-]*(\((?:[^()]|\([^()]*\))*\)|\[(?:[^\[\]]|\[[^\[\]]*\])*\])+$");

        private string Inline(INode node, PageContext context)
        {
            if (node is IText text)
            {
                // (white space of the source as one space; em spaces "&emsp;" and no-break spaces stay)
                return Escape(Regex.Replace(text.Data, @"[ \t\r\n]+", " "));
            }
            if (node is not IElement element)
            {
                return "";
            }
            string label = element.Id is { Length: > 0 } id ? " <" + LabelOf(context.Page, id) + ">" : "";
            string Content() => Inlines(element.ChildNodes, context);
            switch (element.LocalName)
            {
                case "strong" or "b":
                    return "#strong[" + Content() + "]" + label;
                case "em" or "i":
                    return "#emph[" + Content() + "]" + label;
                case "code":
                    return "#raw(" + String(element.TextContent) + ")";
                case "br":
                    return "#linebreak()";
                case "a":
                    return Link(element, Content(), context);
                case "svg" when element.ClassList.Contains("formula"):
                    return Formula(element.GetAttribute("aria-label") ?? "", context);
                case "span" when element.ClassList.Contains("blank-solution"):
                    return "#blank-solution(" + CssLength(element, "min-width") + ")[" + Content() + "]";
                case "span" when element.ClassList.Contains("blank"):
                    return "#blank(" + CssLength(element, "width") + ")";
                case "span" when element.ClassList.Contains("grade-blank"):
                    return "#blank(4em)";
                case "span" when element.ClassList.Contains("grade-gap"):
                    return "#h(3em)";
                case "span" when element.ClassList.Contains("solution"):
                    return "#solution[" + Content() + "]";
                // a choice in a blank: the right ones with the solutions; in a single choice its mark
                case "span" when element.ClassList.Contains("choice-right"):
                    return element.ChildNodes.Length == 0 ? "#solution[✔] " : "#solution[" + Content() + "]";
                case "span" when element.ClassList.Contains("choice-wrong"):
                    return "#text(fill: luma(140))[✗] ";
                case "span" when element.ClassList.Contains("choice-box"):
                    return "☐ ";
                case "span" when element.ClassList.Contains("choice-bar"):
                    return " | ";
                case "span" when element.ClassList.Contains("formula-gap"):
                    return "#h(0.2778em, weak: true)";
                case "wbr":
                    return "\u200B";
                case "span" when element.ClassList.Contains("formula-display"):
                    return DisplayFormula(element, context) + label;
                case "span" when element.ClassList.Contains("statement-label"):
                    return "#statement-label[" + Content() + "]";
                case "span" when element.ClassList.Contains("qed"):
                    return "#qed()";
                case "span" when element.ClassList.Contains("section-number"):
                    return "#section-number[" + Escape(element.TextContent) + "]";
                case "span" when element.ClassList.Contains("ref-missing"):
                    return "??";
                case "span" when element.ClassList.Contains("figure-label"):
                    return "#figure-label[" + Content() + "]";
                case "img":
                    return Escape(element.GetAttribute("alt") ?? "");
                case "sup":
                    return "#super[" + Content() + "]";
                case "sub":
                    return "#sub[" + Content() + "]";
                case "mark":
                    return "#highlight(fill: rgb(\"#ffffdd\"))[" + Content() + "]";
                default:
                    return Content() + label;
            }
        }

        // a formula on a line of its own, with its number ("(2.3)") if it has a mark
        private string DisplayFormula(IElement element, PageContext context)
        {
            IElement? number = element.QuerySelector(".formula-number");
            number?.Remove();
            string numberMarkup = number != null ? "number: [" + Escape(number.TextContent) + "]" : "";
            // a chain: its rows, each left side and rest, aligned at the relation
            if (element.QuerySelector(".formula-rows") is { } rows)
            {
                var cells = rows.Children.Where(r => r.ClassList.Contains("formula-row")).Select(row =>
                    "([" + Inlines(row.Children[0].ChildNodes, context).Trim() + "], [" + Inlines(row.Children[1].ChildNodes, context).Trim() + "])");
                return "#display-chain(" + numberMarkup + (numberMarkup.Length > 0 ? ", " : "") + string.Join(", ", cells) + ")";
            }
            return "#display-formula(" + numberMarkup + ")["
                + Inlines(element.ChildNodes, context).Trim() + "]";
        }

        // a link: a footnote, a reference into the book (a label), a page of the web, or its text
        private string Link(IElement link, string content, PageContext context)
        {
            string href = link.GetAttribute("href") ?? "";
            if (link.ClassList.Contains("footnote-ref") && context.Footnotes.TryGetValue(href, out IElement? note))
            {
                return "#footnote[" + Blocks(note.ChildNodes, context).Trim() + "]";
            }
            if (Uri.TryCreate(href, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https")
            {
                // in print with its number: the list of links at the end has it (the first place of an address gets the label)
                WebLink? known = webLinks.FirstOrDefault(w => w.Url == href);
                if (known == null)
                {
                    known = new WebLink(webLinks.Count + 1, href, content, link.TextContent.Trim(), context.Page);
                    webLinks.Add(known);
                    return "#link(" + String(href) + ")[" + content + "]#link-mark(" + known.Number.ToString(CultureInfo.InvariantCulture)
                        + ")#metadata(none)<link-" + known.Number.ToString(CultureInfo.InvariantCulture) + ">";
                }
                return "#link(" + String(href) + ")[" + content + "]#link-mark(" + known.Number.ToString(CultureInfo.InvariantCulture) + ")";
            }
            if (uri?.Scheme == "mailto")
            {
                return "#link(" + String(href) + ")[" + content + "]";
            }
            int hash = href.IndexOf('#');
            string path = WebUtility.UrlDecode(hash < 0 ? href : href[..hash]);
            string? anchor = hash < 0 || hash == href.Length - 1 ? null : href[(hash + 1)..];
            TypstPage? target = path.Length == 0 ? context.Page
                : context.Book.FirstOrDefault(p => string.Equals(p.FullPath, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(context.Page.FullPath)!, path)), StringComparison.OrdinalIgnoreCase));
            if (target != null && link.ClassList.Contains("keyword"))
            {
                // a link to a keyword: the keyword index gives its page
                int number = keywordLinks.Count + 1;
                string form = (link.GetAttribute("title") ?? "").Split(" – ")[0];
                keywordLinks.Add((number, target, anchor, form));
                return "#link(<" + LabelOf(target, anchor) + ">)[" + content + "]#metadata(none)<kwm-" + number.ToString(CultureInfo.InvariantCulture) + ">";
            }
            if (target != null)
            {
                return "#link(<" + LabelOf(target, anchor) + ">)[" + content + "]";
            }
            string relative = Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(context.Page.FullPath)!, path))).Replace('\\', '/');
            if (relative.EndsWith(".geo", StringComparison.OrdinalIgnoreCase) && settings.AddressOf(PageName(relative)) is { } address)
            {
                return "#link(" + String(address + (anchor != null ? "#" + anchor : "")) + ")[" + content + "]";
            }
            return content;
        }

        // a formula in the line: its picture as high as it is (in em), lowered by its depth
        private string Formula(string source, PageContext context)
        {
            FormulaImage formula;
            try
            {
                formula = FormulaImage.Render(source, textSize);
            }
            catch (FormatException e)
            {
                context.Progress.Error($"{context.Page.Relative}: {e.Message}");
                errors++;
                return "#raw(" + String("$" + source + "$") + ")";
            }
            string file = Picture("formulas", Encoding.UTF8.GetBytes(formula.Svg));
            // the line is as high as the formula, not as its picture: that has a margin of 0.04 em above and below
            double margin = 0.04 * textSize;
            return $"#box(baseline: {Em(formula.Depth - margin)}, height: {Em(formula.Height - 2 * margin)}, "
                + $"move(dy: -{Em(margin)}, image(\"../{file}\", height: {Em(formula.Height)}, alt: {String(source)})))";
        }

        private string Em(double points) => (Math.Round(points / textSize, 3) + 0.0).ToString("0.###", CultureInfo.InvariantCulture) + "em";

        // a figure: its pictures in their size in print (in a row of stills each with its step's description), the caption below
        private string Figure(IElement figure, PageContext context)
        {
            var pictures = new List<string>();
            Dictionary<string, PageFigure> known = context.Markdown.PageFigures.DistinctBy(f => f.Key).ToDictionary(f => f.Key);
            if (figure.ClassList.Contains("geo-pictures"))
            {
                return Row(figure, context, known);
            }
            foreach (IElement item in figure.QuerySelectorAll(".geo-item, .geo-placeholder"))
            {
                if (item.GetAttribute("data-figure") is { } key && known.TryGetValue(key, out PageFigure? shown))
                {
                    (List<FigureImage> images, List<string?> captions) = Pictures(shown);
                    for (int i = 0; i < images.Count; i++)
                    {
                        string image = $"image(\"../{Picture("figures", Encoding.UTF8.GetBytes(images[i].Svg))}\")";
                        pictures.Add(captions[i] is { } description
                            ? "geo-still(" + image + ", caption: [" + Inlines(Fragment(MarkdownPage.InlineHtml(description)), context).Trim() + "])"
                            : image);
                    }
                }
                else
                {
                    pictures.Add("missing-figure(" + String(item.TextContent.Trim()) + ")");
                }
            }
            IElement? caption = figure.QuerySelector("figcaption");
            string captionMarkup = caption != null ? ", caption: [" + Inlines(caption.ChildNodes, context).Trim() + "]" : "";
            string label = figure.Id is { Length: > 0 } id ? " <" + LabelOf(context.Page, id) + ">" : "";
            return "#geo-figure(" + string.Join(", ", pictures) + captionMarkup + ")" + label;
        }

        // a row of pictures of one height (pictures from files, or "{height=…}"): each picture with its width by its height
        // (the picture made here: Typst finds files from where image() stands);
        // the height as given, from a picture's width, or so that the row fills the width (at most 8 cm)
        private string Row(IElement figure, PageContext context, Dictionary<string, PageFigure> known)
        {
            var items = new List<string>();
            var ratios = new List<double>();
            var widths = new List<string?>();
            foreach (IElement item in figure.QuerySelectorAll(".geo-row > .geo-item, .geo-row > .geo-placeholder"))
            {
                widths.Add(item.GetAttribute("data-width"));
                if (item.ClassList.Contains("geo-image") && item.QuerySelector("img")?.GetAttribute("src") is { } source && source.StartsWith("data:", StringComparison.Ordinal))
                {
                    string mediaType = source[5..source.IndexOf(';')];
                    string path = Picture("pictures", System.Convert.FromBase64String(source[(source.IndexOf(',') + 1)..]), PictureRow.ExtensionOf(mediaType));
                    double ratio = HtmlBookWriterRatio(item);
                    ratios.Add(ratio);
                    items.Add($"(ratio: {Number(ratio)}, picture: h => image(\"../{path}\", height: h))");
                }
                else if (item.GetAttribute("data-figure") is { } key && known.TryGetValue(key, out PageFigure? shown) && Pictures(shown).Images is [var image])
                {
                    string path = Picture("figures", Encoding.UTF8.GetBytes(image.Svg));
                    ratios.Add(image.Width / image.Height);
                    items.Add($"(ratio: {Number(image.Width / image.Height)}, picture: h => image(\"../{path}\", height: h))");
                }
                else
                {
                    ratios.Add(2);
                    items.Add("(ratio: 2, missing: " + String(item.TextContent.Trim()) + ")");
                }
            }
            double? height = PictureRow.Height(ratios, figure.GetAttribute("data-height"), widths);
            IElement? caption = figure.QuerySelector("figcaption");
            string captionMarkup = caption != null ? ", caption: [" + Inlines(caption.ChildNodes, context).Trim() + "]" : "";
            string label = figure.Id is { Length: > 0 } id ? " <" + LabelOf(context.Page, id) + ">" : "";
            return "#geo-row(" + string.Join(", ", items) + (height is double h ? ", height: " + Number(h) + "pt" : "") + captionMarkup + ")" + label;

            static string Number(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static double HtmlBookWriterRatio(IElement item) =>
            Regex.Match(item.GetAttribute("style") ?? "", @"--ratio:\s*([\d.]+)") is { Success: true } match
                ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 1.6;

        // the nodes of a piece of HTML
        private static INodeList Fragment(string html) =>
            new HtmlParser().ParseDocument("<!DOCTYPE html><html><body>" + html + "</body></html>").Body!.ChildNodes;

        // the pictures of a figure as in the book: a still, a row of stills (cut alike), or the last picture; what stands under
        // each (in a row of stills its step's description)
        private (List<FigureImage> Images, List<string?> Captions) Pictures(PageFigure figure)
        {
            if (!animations.TryGetValue(figure.Key, out FigureAnimation? animation))
            {
                animation = animations[figure.Key] = FigureAnimation.Parse(figure.AnimationJson);
            }
            List<FigureImage> images = BookPictures.Of(figure, animation, style);
            return (images, BookPictures.Captions(figure, animation, images.Count));
        }

        // a picture in the project, once for the same content: its path ("figures/1f2e….svg")
        private string Picture(string folder, byte[] content, string extension = ".svg")
        {
            string name = folder + "/" + System.Convert.ToHexString(SHA256.HashData(content))[..12].ToLowerInvariant() + extension;
            files.TryAdd(name, content);
            return name;
        }

        // text for Typst's markup: its special characters escaped
        // a length in an element's style ("width: 6em"): as Typst writes it; 4em if there is none
        private static string CssLength(IElement element, string property) =>
            Regex.Match(element.GetAttribute("style") ?? "", "(?:^|;)\\s*" + property + @":\s*(\d+(?:\.\d+)?(?:em|cm|mm|pt))") is { Success: true } found ? found.Groups[1].Value : "4em";

        private static string Escape(string text) => MarkupCharacter().Replace(text, @"\$0");

        [GeneratedRegex(@"[\\#$*_\[\]<>@`~=\-+/]")]
        private static partial Regex MarkupCharacter();

        // a string for Typst's code: "…"
        private static string String(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

        // ------------------------------------------------------------------ the project

        private void WriteProject(string output, List<TypstPage> book, Dictionary<string, string> pages)
        {
            WriteFiles(output, pages, root);
            var utf8 = new UTF8Encoding(false);
            // the book's icon, for the title page
            foreach (string old in Directory.EnumerateFiles(output, "icon.*"))
            {
                File.Delete(old);
            }
            if (IconFile is { } icon)
            {
                File.Copy(settings.IconFile!, Path.Combine(output, icon), overwrite: true);
            }
            File.WriteAllText(Path.Combine(output, "book.typ"), Main(book), utf8);
            // the page on the web with all links ("links:" in index.yaml says where it goes)
            File.WriteAllText(Path.Combine(output, "links.html"), LinksPage(book), utf8);
        }

        // the pages, pictures and formulas, the fonts, GeoAnim's standard look and the style.typ in styleFolder (else one
        // that imports the standard)
        private void WriteFiles(string output, Dictionary<string, string> pages, string styleFolder)
        {
            // what an earlier export left (pages, pictures): made anew
            foreach (string folder in new[] { "pages", "figures", "formulas", "pictures" })
            {
                string path = Path.Combine(output, folder);
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                Directory.CreateDirectory(path);
            }
            var utf8 = new UTF8Encoding(false);
            foreach ((string file, string markup) in pages)
            {
                File.WriteAllText(Path.Combine(output, "pages", file), markup, utf8);
            }
            foreach ((string name, byte[] content) in files)
            {
                File.WriteAllBytes(Path.Combine(output, name), content);
            }
            // the look: GeoAnim's standard, always anew; the book's own style.typ (which imports it), else one that only does
            // the text's font in all four styles (regular, italic, bold, bold italic), static: Typst takes the bold of a
            // variable font (as Google Fonts gives STIX Two Text) for the regular one
            string fonts = Path.Combine(output, "fonts");
            Directory.CreateDirectory(fonts);
            foreach (string name in Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith("typst/fonts/", StringComparison.Ordinal)))
            {
                using Stream font = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
                using FileStream file = File.Create(Path.Combine(fonts, name["typst/fonts/".Length..]));
                font.CopyTo(file);
            }
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("typst/standard.typ")!)
            using (var reader = new StreamReader(stream))
            {
                File.WriteAllText(Path.Combine(output, "standard.typ"), reader.ReadToEnd(), utf8);
            }
            string own = Path.Combine(styleFolder, "style.typ");
            if (File.Exists(own))
            {
                File.Copy(own, Path.Combine(output, "style.typ"), overwrite: true);
            }
            else
            {
                File.WriteAllText(Path.Combine(output, "style.typ"), """
                    // The look of the book: GeoAnim's standard (standard.typ). To change it, put a style.typ beside index.yaml
                    // that imports the standard and changes what it wants (see the start of standard.typ).
                    #import "standard.typ": *

                    """, utf8);
            }
        }

        // the name of the book's icon in the project ("icon.svg"), if it has one Typst can show
        private string? IconFile => settings.IconFile is { } file && Path.GetExtension(file).ToLowerInvariant() is ".svg" or ".png" or ".jpg" or ".jpeg"
            ? "icon" + Path.GetExtension(file).ToLowerInvariant()
            : null;

        // the links by the chapters of their pages: the chapter's title ("2 Geraden und ihre Ordnung"; pages outside the
        // chapters: their own title) and its links in their order
        private List<(string Title, List<WebLink> Links)> LinksByChapter(List<TypstPage> book)
        {
            Dictionary<string, string> numbers = settings.Numbering.Headings ? Daemon.BookNumbers(book.Select(p => p.Source)) : [];
            var chapters = new List<(string Title, List<WebLink> Links)>();
            foreach (WebLink link in webLinks)
            {
                string[] parts = link.Page.Source.Split('/');
                string title;
                if (parts.Length == 1)
                {
                    title = titles.GetValueOrDefault(link.Page.Source, DisplayName(parts[0]));
                }
                else
                {
                    TypstPage? introduction = book.FirstOrDefault(p => p.Source.StartsWith(parts[0] + "/", StringComparison.Ordinal)
                        && p.Source.Count(c => c == '/') == 1 && IsIntroduction(p.Source));
                    title = (numbers.TryGetValue(parts[0], out string? number) ? number + " " : "")
                        + (introduction != null ? titles.GetValueOrDefault(introduction.Source, DisplayName(parts[0])) : DisplayName(parts[0]));
                }
                if (chapters.Count == 0 || chapters[^1].Title != title)
                {
                    chapters.Add((title, []));
                }
                chapters[^1].Links.Add(link);
            }
            return chapters;
        }

        // an address that may break after "/" and the like (zero width spaces)
        private static string Breakable(string url) => Regex.Replace(url, "([/?&=_.-])", "$1\u200B");

        // the list of links at the end of the book: per chapter, with number, page, text and address
        private string LinkList(List<TypstPage> book)
        {
            var list = new StringBuilder();
            list.Append("#link-list(base: ").Append(settings.Links != null ? String(settings.Links) : "none").Append(", chapters: (\n");
            foreach ((string title, List<WebLink> links) in LinksByChapter(book))
            {
                list.Append("  (title: [").Append(Escape(title)).Append("], links: (\n");
                foreach (WebLink link in links)
                {
                    list.Append("    (number: ").Append(link.Number.ToString(CultureInfo.InvariantCulture))
                        .Append(", label: <link-").Append(link.Number.ToString(CultureInfo.InvariantCulture)).Append(">")
                        .Append(", text: [").Append(link.Markup).Append("], url: ").Append(String(link.Url))
                        .Append(", shown: ").Append(String(Breakable(link.Url))).Append("),\n");
                }
                list.Append("  )),\n");
            }
            return list.Append("))\n").ToString();
        }

        // an entry of the keyword index: the places that explain it (labels) and the links to it
        private sealed class IndexEntry
        {
            public List<string> Main { get; } = new();
            public List<string> Others { get; } = new();
            public SortedDictionary<string, (string Sub, IndexEntry Entry)> Subs { get; } = new(StringComparer.Ordinal);
        }

        // the order of the index: small letters, umlauts as their vowels, ß as ss; the text itself after that
        private static string SortKey(string text) => text.ToLowerInvariant().Replace("ä", "a").Replace("ö", "o").Replace("ü", "u")
            .Replace("ß", "ss") + "\u0001" + text;

        // the keyword index at the end of the book: the terms under their first letters, each with its place (the keyword)
        // and the links to it in the text; "Winkel, rechter" under "Winkel"
        private string KeywordIndex()
        {
            var heads = new SortedDictionary<string, (string Head, IndexEntry Entry)>(StringComparer.Ordinal);
            // a term on two pages: the first in the book (the one links lead to)
            var first = new Dictionary<string, IndexEntry>(StringComparer.Ordinal);
            var byPlace = new List<(TypstPage Page, PageKeywordDefinition Definition, IndexEntry Entry)>();
            foreach ((TypstPage page, PageKeywordDefinition definition) in keywords)
            {
                if (first.ContainsKey(definition.Term))
                {
                    continue;
                }
                (string head, string? sub) = MarkdownPage.KeywordIndexEntry(definition.Term, definition.Index, definition.Forms);
                string headKey = SortKey(head);
                if (!heads.TryGetValue(headKey, out var headEntry))
                {
                    headEntry = (head, new IndexEntry());
                    heads[headKey] = headEntry;
                }
                IndexEntry entry = headEntry.Entry;
                if (sub != null)
                {
                    string subKey = SortKey(sub);
                    if (!entry.Subs.TryGetValue(subKey, out var subEntry))
                    {
                        subEntry = (sub, new IndexEntry());
                        entry.Subs[subKey] = subEntry;
                    }
                    entry = subEntry.Entry;
                }
                entry.Main.Add(LabelOf(page, definition.Anchor));
                first[definition.Term] = entry;
                byPlace.Add((page, definition, entry));
            }
            foreach ((int number, TypstPage target, string? anchor, string form) in keywordLinks)
            {
                var place = byPlace.FirstOrDefault(p => p.Page == target && p.Definition.Anchor == anchor
                    && (anchor != null || p.Definition.Forms.Contains(form)));
                place.Entry?.Others.Add("kwm-" + number.ToString(CultureInfo.InvariantCulture));
            }
            string Labels(List<string> labels) => "(" + string.Concat(labels.Select(l => "<" + l + ">, ")) + ")";
            string Entry(string term, IndexEntry entry) =>
                "(term: [" + Escape(term) + "], main: " + Labels(entry.Main) + ", others: " + Labels(entry.Others);
            var index = new StringBuilder("#keyword-index(letters: (\n");
            foreach (var letter in heads.GroupBy(h => h.Key[0] is char c && char.IsLetter(c) ? char.ToUpperInvariant(c).ToString() : "#"))
            {
                index.Append("  (letter: ").Append(String(letter.Key)).Append(", entries: (\n");
                foreach ((string head, IndexEntry entry) in letter.Select(h => h.Value))
                {
                    index.Append("    ").Append(Entry(head, entry)).Append(", subs: (");
                    foreach ((string sub, IndexEntry subEntry) in entry.Subs.Values)
                    {
                        index.Append("\n      ").Append(Entry(sub, subEntry)).Append("),");
                    }
                    index.Append(")),\n");
                }
                index.Append("  )),\n");
            }
            return index.Append("))\n").ToString();
        }

        // the page on the web with all links by their numbers (#12): what the printed book points to
        private string LinksPage(List<TypstPage> book)
        {
            string X(string text) => WebUtility.HtmlEncode(text);
            string title = settings.Title ?? DisplayName(Path.GetFileName(root));
            var html = new StringBuilder();
            html.Append("<!doctype html>\n<html lang=\"").Append(X(settings.Language ?? "de")).Append("\">\n<head>\n<meta charset=\"utf-8\">\n")
                .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>Links – ").Append(X(title)).Append("</title>\n")
                .Append("<style>body{max-width:44em;margin:2em auto;padding:0 1em;font:17px/1.5 Georgia,serif;color:#222}h1{font-size:1.6em}")
                .Append("h2{font-size:1.15em;margin-top:1.8em}ol{list-style:none;padding:0}li{margin:.5em 0}li:target{background:#fff3c4}")
                .Append(".n{display:inline-block;min-width:2.2em;color:#1f4e8c;font-weight:bold}.u{display:block;margin-left:2.2em;font-size:.8em;color:#666;word-break:break-all}</style>\n")
                .Append("</head>\n<body>\n<h1>Links</h1>\n<p>Die Links aus <i>").Append(X(title)).Append("</i>").Append(settings.Author != null ? " von " + X(settings.Author) : "")
                .Append(", nach ihren Nummern im Buch.</p>\n");
            foreach ((string chapter, List<WebLink> links) in LinksByChapter(book))
            {
                html.Append("<h2>").Append(X(chapter)).Append("</h2>\n<ol>\n");
                foreach (WebLink link in links)
                {
                    string number = link.Number.ToString(CultureInfo.InvariantCulture);
                    html.Append("<li id=\"").Append(number).Append("\"><span class=\"n\">").Append(number).Append("</span><a href=\"").Append(X(link.Url)).Append("\">")
                        .Append(X(link.Text.Length > 0 ? link.Text : link.Url)).Append("</a><span class=\"u\">").Append(X(link.Url)).Append("</span></li>\n");
                }
                html.Append("</ol>\n");
            }
            return html.Append("</body>\n</html>\n").ToString();
        }

        // book.typ: the template, title page, contents, and the pages under their chapters
        private string Main(List<TypstPage> book)
        {
            string title = settings.Title ?? DisplayName(Path.GetFileName(root));
            string Optional(string? text) => text == null ? "none" : "[" + Escape(text) + "]";
            var main = new StringBuilder();
            main.Append("// made by geoanim typst – it is made anew with every export (the look: style.typ)\n")
                .Append("#import \"style.typ\": *\n\n")
                .Append("#show: book.with(title: ").Append(String(title))
                .Append(settings.Author != null ? ", author: " + String(settings.Author) : "")
                // the font size only if index.yaml says it ("print: text"); else the one of style.typ
                .Append(settings.TextSize is double size ? ", text-size: " + size.ToString("0.##", CultureInfo.InvariantCulture) + "pt" : "")
                .Append(", language: ").Append(String(settings.Language ?? "de")).Append(")\n\n")
                .Append("#title-page(title: [").Append(Escape(title)).Append("], author: ").Append(Optional(settings.Author))
                .Append(", description: ").Append(Optional(settings.Description))
                .Append(IconFile is { } icon ? ", icon: image(" + String(icon) + ")" : "").Append(")\n\n")
                .Append("#contents()\n\n");
            Dictionary<string, string> numbers = settings.Numbering.Headings ? Daemon.BookNumbers(book.Select(p => p.Source)) : [];
            string[] open = [];
            foreach (TypstPage page in book)
            {
                string[] folders = page.Source.Split('/')[..^1];
                // the chapters (folders) that start here
                int same = 0;
                while (same < Math.Min(open.Length, folders.Length) && open[same] == folders[same])
                {
                    same++;
                }
                // a chapter with an introduction: the introduction makes its heading
                int last = IsIntroduction(page.Source) ? folders.Length - 1 : folders.Length;
                for (int i = same; i < last; i++)
                {
                    string path = string.Join("/", folders[..(i + 1)]);
                    string number = numbers.TryGetValue(path, out string? n) ? String(n) : "none";
                    main.Append("#chapter(").Append(number).Append(", [").Append(Escape(DisplayName(folders[i]))).Append("]")
                        .Append(i > 0 ? ", level: " + (i + 1).ToString(CultureInfo.InvariantCulture) : "").Append(")\n\n");
                }
                open = folders;
                main.Append("#include \"pages/").Append(page.File).Append("\"\n\n");
            }
            if (webLinks.Count > 0)
            {
                main.Append(LinkList(book));
            }
            if (keywords.Count > 0)
            {
                main.Append(KeywordIndex());
            }
            return main.ToString();
        }
    }
}
