using System.Text.RegularExpressions;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace GeoAnim.Viewer;

public sealed partial class MarkdownPage
{
    /// <summary>
    /// "{keep}" before a table: never broken across pages (class "keep"). Tables whose first column is a head too ("{rowheads}" in the line before the table, or an empty cell top left):
    /// the first cell of each row a head cell ("th scope=row"), the table of class "rowheads". Markdig's renderer writes
    /// the table; its first cells are changed after that.
    /// </summary>
    private sealed partial class TableRenderer(HtmlTableRenderer tables) : HtmlObjectRenderer<Table>
    {
        protected override void Write(HtmlRenderer renderer, Table table)
        {
            HtmlAttributes attributes = table.GetAttributes();
            if (attributes.Properties?.RemoveAll(p => p.Key == "keep") > 0)
            {
                attributes.AddClass("keep");
            }
            bool marked = attributes.Properties?.RemoveAll(p => p.Key == "rowheads") > 0;
            bool emptyCorner = table.Count > 0 && table[0] is TableRow { IsHeader: true } head && head.Count > 1
                && head[0] is TableCell corner && !corner.Descendants<Markdig.Syntax.Inlines.LiteralInline>().Any(l => !l.Content.IsEmptyOrWhitespace());
            if (!marked && !emptyCorner)
            {
                ((IMarkdownObjectRenderer)tables).Write(renderer, table);
                return;
            }
            attributes.AddClass("rowheads");
            TextWriter writer = renderer.Writer;
            var html = new StringWriter();
            renderer.Writer = html;
            ((IMarkdownObjectRenderer)tables).Write(renderer, table);
            renderer.Writer = writer;
            // the first cell of each row of the body (between <tbody> and </tbody>)
            string written = html.ToString();
            written = TableBody().Replace(written, body => FirstCell().Replace(body.Value,
                cell => cell.Groups[1].Value + "<th scope=\"row\"" + cell.Groups[2].Value + ">" + cell.Groups[3].Value + "</th>"));
            renderer.Write(written);
        }

        [GeneratedRegex(@"<tbody>.*?</tbody>", RegexOptions.Singleline)]
        private static partial Regex TableBody();

        [GeneratedRegex(@"(<tr[^>]*>\s*)<td([^>]*)>(.*?)</td>", RegexOptions.Singleline)]
        private static partial Regex FirstCell();
    }
}
