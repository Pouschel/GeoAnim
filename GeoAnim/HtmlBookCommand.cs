using System.Globalization;
using System.Net;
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
    /// geoanim html &lt;dir&gt; [-o book.html]: the whole book in one HTML file, to read through and search in the browser
    /// (not for a web server): the pages one after another as in the preview's book view, the figures as stills in their
    /// size in print (in proportion to the text), formulas as SVG, the contents at the side; references and keywords lead
    /// to their place in the file.
    /// </summary>
    internal static int HtmlBook(List<string> arguments)
    {
        string folder = arguments[0];
        string? output = null;
        for (int i = 1; i < arguments.Count; i++)
        {
            if (arguments[i] is "-o" or "--output" && i + 1 < arguments.Count)
            {
                output = Path.GetFullPath(arguments[++i]);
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
        output ??= Path.Combine(Path.GetDirectoryName(root)!, Path.GetFileName(root) + ".html");
        return new HtmlBookWriter(root).Write(output);
    }

    /// <summary>Makes the HTML file of a book (see <see cref="HtmlBook"/>).</summary>
    private sealed class HtmlBookWriter(string root)
    {
        private readonly Dictionary<string, FigureAnimation> animations = new(StringComparer.Ordinal);
        private BookSettings settings = BookSettings.None;
        private FigureStyle style = FigureStyle.Default;
        private double textSize = 11;

        // the folder of the sheets (WriteSheets, WriteControl): a link to another file stays, as seen from there
        private string? sheetFolder;
        private int pictures;

        // a page of the book: its source (relative to the book), its id in the file ("p3"), title, number ("2.1"), body
        // Source: its place in the book's structure (a page beside its folder: in it, see BookPlaces); Relative: where it is
        private sealed record BookPage(string Source, string FullPath, string Id)
        {
            public string Relative { get; init; } = Source;

            public string Title { get; set; } = "";

            public string? Number { get; set; }

            public string Body { get; set; } = "";
        }

        public int Write(string output)
        {
            var structure = new List<(string Page, string Message)>();
            // the pages in book order; Source: the place in the structure (a page beside its folder: in it)
            List<(string Page, string Place)> sources = InBookOrder(Directory.EnumerateFiles(root, "*.geo.md", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .Where(relative => !relative.Split('/').Any(part => part.StartsWith('_'))), structure);
            var progress = new Progress(sources.Count);
            settings = BookFile.Read(root, progress.Warning, out string? bookError);
            if (bookError != null)
            {
                progress.Error(bookError);
            }
            int errors = 0;
            foreach ((string page, string message) in structure)
            {
                progress.Error($"{page}: {message}");
                errors++;
            }
            style = new FigureStyle(settings.FigureUnit ?? FigureStyle.Default.PointsPerUnit, settings.FigureSize ?? FigureStyle.Default.SizeFactor);
            textSize = settings.TextSize ?? 11;
            if (sources.Count == 0)
            {
                progress.Error($"{root} has no pages (*.geo.md).");
                progress.Finish("No book");
                return 1;
            }
            List<BookPage> book = sources.Select((source, i) => new BookPage(source.Place, Path.GetFullPath(Path.Combine(root, source.Page)),
                "p" + (i + 1).ToString(CultureInfo.InvariantCulture)) { Relative = source.Page }).ToList();
            foreach (BookPage entry in book)
            {
                progress.Step(entry.Relative);
                string text = File.ReadAllText(entry.FullPath);
                Daemon.BookOfPage of = Daemon.ReadBook(entry.FullPath, text);
                var bookMarks = new Dictionary<string, BookMark>(StringComparer.Ordinal);
                foreach (BookMark mark in of.Marks)
                {
                    bookMarks.TryAdd(mark.Mark.Name, mark);
                }
                MarkdownPage page = MarkdownPage.Parse(text, entry.FullPath, Daemon.LoadScript, bookMarks, of.Numbering, of.KeywordLinks, of.UsedIn);
                foreach (MarkdownProblem problem in page.Errors)
                {
                    progress.Error($"{entry.Relative}:{problem.Line}:{problem.Column}: {problem.Message}");
                    errors++;
                }
                foreach (MarkdownProblem problem in page.Warnings.Concat(of.Warnings))
                {
                    progress.Warning($"{entry.Relative}:{problem.Line}:{problem.Column}: {problem.Message}");
                }
                entry.Title = HtmlExporter.PlainText(page.Title ?? DisplayName(Path.GetFileName(entry.Relative)[..^".geo.md".Length]));
                entry.Number = page.SectionNumber;
                entry.Body = Convert(page, entry, book);
            }
            File.WriteAllText(output, Document(book), new UTF8Encoding(false));
            progress.Finish($"Wrote {output}: {book.Count} page{(book.Count == 1 ? "" : "s")}, {pictures} picture{(pictures == 1 ? "" : "s")}");
            return errors > 0 ? 1 : 0;
        }

        // ------------------------------------------------------------------ a test or worksheet

        /// <summary>
        /// The sheets of a test or worksheet (see <see cref="Sheet"/>) as HTML files, each standing alone: for every group
        /// the students' (no solutions in it, not even hidden) and one with the solutions of all groups, one after another.
        /// Returns the number of errors.
        /// </summary>
        public int WriteSheets(string file, string text, DocumentHead head, string folder, string stem, Progress progress)
        {
            int errors = 0;
            sheetFolder = Path.GetFullPath(folder);
            // the figures in proportion to the sheet's text (12pt, as in its PDF)
            textSize = 12;
            List<string?> groups = head.Groups.Count > 0 ? head.Groups.Cast<string?>().ToList() : [null];
            var solutions = new List<string>();
            foreach (string? group in groups)
            {
                foreach (bool solution in new[] { false, true })
                {
                    progress.Step((group != null ? "Gruppe " + group : "Blatt") + (solution ? ", Lösung" : ""));
                    MarkdownPage page = MarkdownPage.Parse(text, file, Daemon.LoadScript, variant: new SheetVariant(group, solution));
                    // the problems once (they are the same on every sheet)
                    if (group == groups[0] && !solution)
                    {
                        foreach (MarkdownProblem problem in page.Errors)
                        {
                            progress.Error($"{Path.GetFileName(file)}:{problem.Line}:{problem.Column}: {problem.Message}");
                            errors++;
                        }
                        foreach (MarkdownProblem problem in page.Warnings)
                        {
                            progress.Warning($"{Path.GetFileName(file)}:{problem.Line}:{problem.Column}: {problem.Message}");
                        }
                    }
                    var entry = new BookPage(Path.GetFileName(file), file, "s" + (solutions.Count + 1).ToString(CultureInfo.InvariantCulture));
                    string body = Convert(page, entry, [entry]);
                    if (solution)
                    {
                        solutions.Add(body);
                    }
                    else
                    {
                        File.WriteAllText(Path.Combine(folder, stem + (group != null ? "-" + group : "") + ".html"),
                            SheetDocument(head, [body]), new UTF8Encoding(false));
                    }
                }
            }
            File.WriteAllText(Path.Combine(folder, head.SolutionStem(stem) + ".html"), SheetDocument(head, solutions), new UTF8Encoding(false));
            return errors;
        }

        /// <summary>
        /// The questions of a group for ILIAS with their answers and points, to check them (an HTML file); at the end the
        /// points of all groups (<paramref name="overview"/>).
        /// </summary>
        public void WriteControl(string file, MarkdownPage page, DocumentHead head, string path, string overview = "")
        {
            textSize = 12;
            sheetFolder = Path.GetDirectoryName(Path.GetFullPath(path));
            var entry = new BookPage(Path.GetFileName(file), file, "s1");
            File.WriteAllText(path, SheetDocument(head, [Convert(page, entry, [entry]) + overview]), new UTF8Encoding(false));
        }

        // the sheets in one file: to read on a screen or a board (the text grows with the window) and to print, each
        // sheet on new pages
        private static string SheetDocument(DocumentHead head, List<string> sheets)
        {
            var html = new StringBuilder($"""
                <!doctype html>
                <html lang="de">
                <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>{X(HtmlExporter.PlainText(head.Title ?? "Arbeitsblatt"))}</title>
                <style>
                {HtmlExporter.PageStyles()}
                {SheetStyleSheet}
                </style>
                </head>
                <body{(head.IsDocument ? " class=\"document\"" : "")}>
                <main id="page">

                """);
            for (int i = 0; i < sheets.Count; i++)
            {
                if (i > 0)
                {
                    html.Append("<div class=\"page-break sheet-break\"></div>\n");
                }
                html.Append(head.IsDocument ? "<section class=\"sheet document\">\n" : "<section class=\"sheet\">\n").Append(sheets[i]).Append("\n</section>\n");
            }
            return html.Append("</main>\n<script>\n").Append(HtmlExporter.CopyScript).Append("</script>\n</body>\n</html>\n").ToString();
        }

        // a sheet on a screen: wider, its text growing with the window (on a board as on a laptop); in print A4
        private const string SheetStyleSheet = """
            body {
              font-size: clamp(16px, 1.45vw, 34px);
            }

            /* the whole width of the window (a board is wide): no breaks that are not needed */
            #page {
              max-width: none;
              min-height: 0;
              padding: 1.5em 3em 3em;
            }

            /* room to write between the lines (on paper) */
            .sheet p,
            .sheet li {
              line-height: 1.9;
            }

            .sheet-break {
              margin: 2.5em -2em;
              border-top: 3px double #b0b6bf;
            }

            @media print {
              @page {
                size: A4;
                margin: 18mm 18mm 20mm;
              }

              html,
              body {
                background: #fff;
                font-size: 12pt;
              }

              #page {
                max-width: none;
                padding: 0;
                box-shadow: none;
              }
            }
            """;

        // ------------------------------------------------------------------ a page

        // the HTML of a page in the file: figures as stills, its ids and links made unique in the file ("p3-ax")
        private string Convert(MarkdownPage page, BookPage entry, List<BookPage> book)
        {
            IHtmlDocument document = new HtmlParser().ParseDocument("<!DOCTYPE html><html><body>" + page.Html + "</body></html>");
            IHtmlElement body = document.Body!;
            Dictionary<string, PageFigure> figures = page.PageFigures.DistinctBy(f => f.Key).ToDictionary(f => f.Key);
            // pictures in the text ("… ![](pfeil.png) …"): in the file too, so that it needs nothing beside it
            foreach (IElement image in body.QuerySelectorAll("img").ToList())
            {
                string? source = image.GetAttribute("src");
                if (source == null || source.StartsWith("data:", StringComparison.Ordinal) || source.Contains("://", StringComparison.Ordinal))
                {
                    continue;
                }
                string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(entry.FullPath)!, Uri.UnescapeDataString(source.Split('#', '?')[0])));
                if (File.Exists(path) && PictureRow.IsPicture(source))
                {
                    byte[] data = File.ReadAllBytes(path);
                    image.SetAttribute("src", "data:" + PictureRow.MediaTypeOf(path, data) + ";base64," + System.Convert.ToBase64String(data));
                }
            }
            foreach (IElement item in body.QuerySelectorAll(".geo-item[data-figure]").ToList())
            {
                if (figures.TryGetValue(item.GetAttribute("data-figure")!, out PageFigure? figure))
                {
                    item.InnerHtml = Stills(figure, item.Closest(".geo-pictures") != null ? item : null);
                }
            }
            // rows of pictures of one height: as wide as their height asks
            foreach (IElement row in body.QuerySelectorAll(".geo-pictures").ToList())
            {
                List<IElement> items = row.QuerySelectorAll(".geo-row > .geo-item, .geo-row > .geo-placeholder").ToList();
                List<double> ratios = items.Select(RatioOf).ToList();
                string width = PictureRow.CssWidth(ratios, row.GetAttribute("data-height"), items.Select(i => i.GetAttribute("data-width")).ToList(), textSize);
                row.QuerySelector(".geo-row")?.SetAttribute("style", "width: " + width);
            }
            foreach (IElement element in body.QuerySelectorAll("[id]"))
            {
                element.Id = entry.Id + "-" + element.Id;
            }
            foreach (IElement link in body.QuerySelectorAll("a[href]").ToList())
            {
                Relink(link, entry, book);
            }
            // what only the preview needs
            foreach (IElement element in body.QuerySelectorAll("*"))
            {
                foreach (string name in element.Attributes.Select(a => a.Name).Where(n => n.StartsWith("data-", StringComparison.Ordinal)).ToList())
                {
                    element.RemoveAttribute(name);
                }
            }
            // a test or worksheet has its head instead
            if (body.QuerySelector("h1") == null && page.Document == null)
            {
                IElement heading = document.CreateElement("h1");
                heading.TextContent = (entry.Number != null ? entry.Number + " " : "") + entry.Title;
                body.Prepend(heading);
            }
            return body.InnerHtml;
        }

        // the pictures of a figure as in print, in proportion to the text (a point of the book's text is 1/textSize em), in a
        // row of stills each with its step's description – as the preview's book view shows them
        // (inRow: the item of a row of pictures of one height, which gets the picture's width by height)
        private string Stills(PageFigure figure, IElement? inRow = null)
        {
            if (!animations.TryGetValue(figure.Key, out FigureAnimation? animation))
            {
                animation = animations[figure.Key] = FigureAnimation.Parse(figure.AnimationJson);
            }
            List<FigureImage> images = BookPictures.Of(figure, animation, style);
            List<string?> captions = BookPictures.Captions(figure, animation, images.Count);
            if (inRow != null && images.Count == 1)
            {
                pictures++;
                inRow.SetAttribute("style", "--ratio: " + (images[0].Width / images[0].Height).ToString("0.####", CultureInfo.InvariantCulture));
                return "<img src=\"data:image/svg+xml;base64," + System.Convert.ToBase64String(Encoding.UTF8.GetBytes(images[0].Svg)) + "\" alt=\"Abbildung\">";
            }
            var html = new StringBuilder("<div class=\"geo-print\">");
            for (int i = 0; i < images.Count; i++)
            {
                pictures++;
                string width = (Math.Round(images[i].Width / textSize, 3) + 0.0).ToString("0.###", CultureInfo.InvariantCulture) + "em";
                html.Append("<div class=\"geo-print-picture\" style=\"width: ").Append(width).Append("\">")
                    .Append("<img src=\"data:image/svg+xml;base64,").Append(System.Convert.ToBase64String(Encoding.UTF8.GetBytes(images[i].Svg)))
                    .Append("\" alt=\"Abbildung\" width=\"").Append(Math.Round(images[i].Width).ToString(CultureInfo.InvariantCulture))
                    .Append("\" height=\"").Append(Math.Round(images[i].Height).ToString(CultureInfo.InvariantCulture)).Append("\">");
                if (captions[i] is { } caption)
                {
                    html.Append("<div class=\"geo-print-caption\">").Append(MarkdownPage.InlineHtml(caption)).Append("</div>");
                }
                html.Append("</div>");
            }
            return html.Append("</div>").ToString();
        }

        // the width by the height of an item of a row (its "--ratio")
        internal static double RatioOf(IElement item) =>
            Regex.Match(item.GetAttribute("style") ?? "", @"--ratio:\s*([\d.]+)") is { Success: true } match
                ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 1.6;

        // a link into the book: to its place in the file; to a script without a page: to the web (with "url") or none;
        // others stay as they are
        private void Relink(IElement link, BookPage entry, List<BookPage> book)
        {
            string href = link.GetAttribute("href")!;
            if (Uri.TryCreate(href, UriKind.Absolute, out _))
            {
                return;
            }
            if (href.StartsWith('#'))
            {
                link.SetAttribute("href", href.Length > 1 ? "#" + entry.Id + "-" + href[1..] : "#" + entry.Id);
                return;
            }
            int hash = href.IndexOf('#');
            string path = WebUtility.UrlDecode(hash < 0 ? href : href[..hash]);
            string? anchor = hash < 0 || hash == href.Length - 1 ? null : href[(hash + 1)..];
            string target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(entry.FullPath)!, path));
            if (book.FirstOrDefault(p => string.Equals(p.FullPath, target, StringComparison.OrdinalIgnoreCase)) is { } page)
            {
                link.SetAttribute("href", "#" + page.Id + (anchor != null ? "-" + anchor : ""));
                return;
            }
            string relative = Path.GetRelativePath(root, target).Replace('\\', '/');
            if (relative.EndsWith(".geo", StringComparison.OrdinalIgnoreCase) && settings.AddressOf(PageName(relative)) is { } address)
            {
                link.SetAttribute("href", address + (anchor != null ? "#" + anchor : ""));
                return;
            }
            // a sheet or document: a link to another file ("_Repeat.html", "Aufgaben.pdf") as seen from the sheet's folder; a
            // page in Markdown ("Repeat.geo.md") as its export (Repeat.html)
            if (sheetFolder != null && path.Length > 0)
            {
                string file = Regex.Replace(target, @"(\.geo)?\.md$", ".html", RegexOptions.IgnoreCase);
                string relativeHref = string.Join('/', Path.GetRelativePath(sheetFolder, file).Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
                link.SetAttribute("href", relativeHref + (anchor != null ? "#" + anchor : ""));
                return;
            }
            // no place for it: the text without the link
            foreach (INode node in link.ChildNodes.ToList())
            {
                link.Parent!.InsertBefore(node, link);
            }
            link.Remove();
        }

        // ------------------------------------------------------------------ the file

        private string Title => settings.Title ?? DisplayName(Path.GetFileName(root));

        private static string X(string text) => WebUtility.HtmlEncode(text);

        private string Document(List<BookPage> book)
        {
            var html = new StringBuilder();
            html.Append($"""
                <!doctype html>
                <html lang="{X(settings.Language ?? "de")}">
                <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>{X(Title)}</title>
                <style>
                {HtmlExporter.PageStyles()}
                {StyleSheet}
                </style>
                </head>
                <body>
                <nav id="contents">
                <a class="contents-title" href="#top">{X(Title)}</a>
                {Contents(book)}</nav>
                <main id="page">
                <header id="top" class="title-page">

                """);
            if (settings.Author != null)
            {
                html.Append("<p class=\"book-author\">").Append(X(settings.Author)).Append("</p>\n");
            }
            html.Append("<h1 class=\"book-title\">").Append(X(Title)).Append("</h1>\n");
            if (settings.IconFile is { } icon && Path.GetExtension(icon).ToLowerInvariant() is var extension && extension is ".svg" or ".png")
            {
                html.Append("<p class=\"book-icon\"><img src=\"data:image/").Append(extension == ".svg" ? "svg+xml" : "png").Append(";base64,")
                    .Append(System.Convert.ToBase64String(File.ReadAllBytes(icon))).Append("\" alt=\"\"></p>\n");
            }
            if (settings.Description != null)
            {
                html.Append("<p class=\"book-description\">").Append(X(settings.Description)).Append("</p>\n");
            }
            html.Append("</header>\n");
            Dictionary<string, string> numbers = settings.Numbering.Headings ? Daemon.BookNumbers(book.Select(p => p.Source)) : [];
            string[] open = [];
            foreach (BookPage page in book)
            {
                html.Append("<section class=\"book-page\" id=\"").Append(page.Id).Append("\">\n");
                // the chapters (folders) that start here, as in print: a chapter without an introduction gets a heading
                // of its own (with one, the introduction's heading is the chapter's)
                string[] folders = page.Source.Split('/')[..^1];
                int same = 0;
                while (same < Math.Min(open.Length, folders.Length) && open[same] == folders[same])
                {
                    same++;
                }
                int last = IsIntroduction(page.Source) ? folders.Length - 1 : folders.Length;
                for (int i = same; i < last; i++)
                {
                    string path = string.Join("/", folders[..(i + 1)]);
                    html.Append("<h1 class=\"book-chapter\">")
                        .Append(numbers.TryGetValue(path, out string? number) ? "<span class=\"section-number\">" + X(number) + "</span> " : "")
                        .Append(X(DisplayName(folders[i]))).Append("</h1>\n");
                }
                open = folders;
                html.Append(page.Body).Append("\n</section>\n");
            }
            html.Append("</main>\n<script>\n").Append(Script).Append(HtmlExporter.CopyScript).Append("</script>\n</body>\n</html>\n");
            return html.ToString();
        }

        // the contents: chapters (folders) with their pages, numbered as in the book
        private string Contents(List<BookPage> book)
        {
            Dictionary<string, string> numbers = settings.Numbering.Headings ? Daemon.BookNumbers(book.Select(p => p.Source)) : [];
            var html = new StringBuilder("<ol>\n");
            string[] open = [];
            foreach (BookPage page in book)
            {
                string[] folders = page.Source.Split('/')[..^1];
                int same = 0;
                while (same < open.Length && same < folders.Length && open[same] == folders[same])
                {
                    same++;
                }
                for (int i = open.Length; i > same; i--)
                {
                    html.Append("</ol></details></li>\n");
                }
                bool introduction = IsIntroduction(page.Source);
                for (int i = same; i < folders.Length; i++)
                {
                    // a chapter with an introduction: its title
                    string path = string.Join("/", folders[..(i + 1)]);
                    string label = (numbers.TryGetValue(path, out string? number) ? number + " " : "")
                        + (introduction && i == folders.Length - 1 ? page.Title : DisplayName(folders[i]));
                    // closed at first: a click on the triangle opens it, reading in it too
                    html.Append("<li class=\"contents-chapter\"><details><summary><a href=\"#").Append(page.Id).Append("\">").Append(X(label)).Append("</a></summary><ol>\n");
                }
                open = folders;
                if (!introduction)
                {
                    html.Append("<li><a href=\"#").Append(page.Id).Append("\">").Append(X((page.Number != null ? page.Number + " " : "") + page.Title)).Append("</a></li>\n");
                }
            }
            for (int i = open.Length; i > 0; i--)
            {
                html.Append("</ol></details></li>\n");
            }
            return html.Append("</ol>\n").ToString();
        }

        // the contents follow the reading: the chapters around the page in view open (the others stay as they are), its
        // entry is marked and scrolled into the contents' view
        private const string Script = """
            (() => {
              const links = [...document.querySelectorAll('#contents a[href^="#p"]')]
              const entries = links.map(a => [a, document.getElementById(a.getAttribute('href').slice(1))]).filter(e => e[1])
              let current = null
              function follow () {
                let found = null
                for (const [a, page] of entries) {
                  if (page.getBoundingClientRect().top <= 80) found = a
                }
                if (found === current) return
                if (current) current.classList.remove('current')
                current = found
                if (!current) return
                current.classList.add('current')
                for (let d = current.closest('details'); d; d = d.parentElement.closest('details')) d.open = true
                // a chapter's own entry in its summary: its chapter is the details it opens
                const details = current.parentElement.tagName === 'SUMMARY' ? current.parentElement.parentElement : null
                if (details) details.open = true
                current.scrollIntoView({ block: 'nearest' })
              }
              let waiting = false
              document.addEventListener('scroll', () => {
                if (!waiting) {
                  waiting = true
                  requestAnimationFrame(() => { waiting = false; follow() })
                }
              }, { passive: true })
              follow()
            })()
            """;

        // what the preview's look lacks: the contents at the side (above the text on narrow screens), the title page, a
        // line between the pages
        private const string StyleSheet = """
            html {
              scroll-padding-top: 1em;
            }

            #page {
              min-height: 0;
            }

            #contents {
              box-sizing: border-box;
              max-width: 40em;
              margin: 0 auto;
              padding: 1em 2em;
              background: #f7f8fa;
              font: 14px/1.4 'Segoe UI', system-ui, sans-serif;
            }

            #contents ol {
              margin: 0;
              padding-left: 1.1em;
              list-style: none;
            }

            #contents > ol {
              padding-left: 0;
            }

            #contents li {
              margin: 0.15em 0;
            }

            #contents a {
              color: #333;
              text-decoration: none;
            }

            #contents a:hover {
              color: #1565c0;
              text-decoration: underline;
            }

            .contents-title {
              display: block;
              margin-bottom: 0.6em;
              font-weight: 700;
            }

            .contents-chapter > details > summary {
              cursor: pointer;
              font-weight: 600;
            }

            .contents-chapter > details > summary::marker {
              color: #8a909a;
            }

            #contents a.current {
              color: #1565c0;
              font-weight: 600;
            }

            @media (min-width: 1100px) {
              #contents {
                position: fixed;
                top: 0;
                bottom: 0;
                left: 0;
                width: calc(50vw - 336px);
                max-width: 320px;
                overflow-y: auto;
                background: none;
              }
            }

            .title-page {
              padding: 3em 0 2em;
              text-align: center;
            }

            .book-title {
              font-size: 2em;
            }

            .book-author {
              font-size: 1.2em;
            }

            .book-icon img {
              width: 8em;
            }

            .book-description {
              font-style: italic;
            }

            .book-page {
              padding-top: 1em;
              border-top: 1px solid #e3e6eb;
            }
            """;
    }
}
