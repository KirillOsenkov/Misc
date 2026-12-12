using System.Text;
using System.Text.RegularExpressions;

namespace PlainText;

/// <summary>
/// Converts the HTML that programs write to the clipboard into Markdown: headings, lists, links, emphasis,
/// code, quotes and tables. The result is meant to be read as plain text, so the text itself is not escaped:
/// a literal * or # in the source is written as it is.
/// </summary>
internal static class HtmlToMarkdown
{
    /// <summary>
    /// Converts the contents of the clipboard format "HTML Format" (a header, then the HTML).
    /// </summary>
    public static string FromClipboardHtml(string clipboardData)
    {
        int firstTag = clipboardData.IndexOf('<');
        string header = firstTag > 0 ? clipboardData.Substring(0, firstTag) : "";
        Match source = Regex.Match(header, @"^SourceURL:(.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);

        // The header has byte offsets of the fragment, but the data arrives here as a decoded string,
        // so the fragment is found by its comment markers.
        const string StartMarker = "<!--StartFragment-->";
        const string EndMarker = "<!--EndFragment-->";
        int start = clipboardData.IndexOf(StartMarker, StringComparison.Ordinal);
        int end = clipboardData.LastIndexOf(EndMarker, StringComparison.Ordinal);

        string html;
        if (start >= 0 && end > start)
        {
            html = clipboardData.Substring(start + StartMarker.Length, end - start - StartMarker.Length);
        }
        else
        {
            html = firstTag >= 0 ? clipboardData.Substring(firstTag) : clipboardData;
        }

        // Excel writes the fragment markers inside the table element, so the fragment starts with col or tr.
        Match tablePart = Regex.Match(html, @"^\s*<(col|colgroup|tbody|thead|tfoot|tr|td|th)\b", RegexOptions.IgnoreCase);
        if (tablePart.Success)
        {
            string tag = tablePart.Groups[1].Value.ToLowerInvariant();
            bool isCell = tag == "td" || tag == "th";
            html = isCell ? "<table><tr>" + html + "</tr></table>" : "<table>" + html + "</table>";
        }

        return Convert(html, source.Success ? source.Groups[1].Value.Trim() : null);
    }

    /// <param name="baseUrl">The address of the page the HTML was copied from; relative links are resolved against it.</param>
    public static string Convert(string html, string? baseUrl = null)
    {
        Uri? baseUri = null;
        if (baseUrl is not null)
        {
            Uri.TryCreate(baseUrl, UriKind.Absolute, out baseUri);
        }

        Block result = new Converter(baseUri).RenderChildren(HtmlParser.Parse(html), default);
        string text = result.Text ?? "";

        // Zero-width spaces are removed and non-breaking spaces become ordinary spaces.
        text = text.Replace("​", "").Replace("﻿", "").Replace(' ', ' ');
        text = Regex.Replace(text, @"[ \t]+(?=\n|$)", "").Trim('\n');
        return text.Replace("\n", "\r\n");
    }

    private struct Format
    {
        public bool Bold;
        public bool Italic;
        public bool Strike;
        public bool Code;
        public string? Href;

        public bool SameAs(Format other)
        {
            return Bold == other.Bold && Italic == other.Italic && Strike == other.Strike && Code == other.Code && Href == other.Href;
        }
    }

    // A piece of inline text with one format.
    private sealed class Run
    {
        public Run(string text, Format format)
        {
            Text = text;
            Format = format;
        }

        public string Text;
        public Format Format;

        /// <summary>A br element.</summary>
        public bool IsBreak;

        /// <summary>Text that is written as it is, without whitespace collapsing: an image, a check box.</summary>
        public bool Verbatim;
    }

    private struct Context
    {
        public bool InHeading;
        public bool InListItem;
        public bool NoBold;

        /// <summary>The format set by the elements around the current one.</summary>
        public Format Format;
    }

    // A piece of block-level output. Before and After are the numbers of line breaks required
    // between this block and its neighbours: 1 for a new line, 2 for an empty line.
    private readonly struct Block
    {
        public Block(string text, int before, int after)
        {
            Text = text;
            Before = before;
            After = after;
            IsBlankLine = false;
        }

        private Block(bool isBlankLine)
        {
            Text = null;
            Before = 0;
            After = 0;
            IsBlankLine = isBlankLine;
        }

        /// <summary>null when the block has no output.</summary>
        public readonly string? Text;
        public readonly int Before;
        public readonly int After;

        /// <summary>A br element with no text around it: an empty line between the neighbours.</summary>
        public readonly bool IsBlankLine;

        public static Block None => new(isBlankLine: false);
        public static Block BlankLine => new(isBlankLine: true);
    }

    private sealed class Converter
    {
        private static readonly HashSet<string> SkippedTags = new()
        {
            "area", "audio", "canvas", "col", "colgroup", "embed", "head", "iframe", "link", "map", "math", "meta",
            "noscript", "object", "option", "select", "svg", "template", "video"
        };

        private readonly Uri? baseUri;

        public Converter(Uri? baseUri)
        {
            this.baseUri = baseUri;
        }

        /// <summary>
        /// Renders the children of an element. Inline children between two block children form one paragraph.
        /// </summary>
        public Block RenderChildren(HtmlNode parent, Context context)
        {
            var blocks = new List<Block>();
            var runs = new List<Run>();

            foreach (HtmlNode child in parent.Children)
            {
                if (IsSkipped(child))
                {
                    continue;
                }

                if (child.IsBlockLevel)
                {
                    FlushInline(runs, blocks);
                    blocks.Add(RenderBlock(child, context));
                }
                else
                {
                    FlattenInline(child, context.Format, runs, context);
                }
            }

            FlushInline(runs, blocks);
            return Join(blocks);
        }

        private static Block Join(List<Block> blocks)
        {
            var builder = new StringBuilder();
            bool any = false;
            bool blankLine = false;
            int firstBefore = 0;
            int after = 0;

            foreach (Block block in blocks)
            {
                if (block.IsBlankLine)
                {
                    blankLine = true;
                    continue;
                }

                if (block.Text is null)
                {
                    continue;
                }

                if (any)
                {
                    builder.Append('\n', blankLine ? 2 : Math.Max(1, Math.Max(after, block.Before)));
                }
                else
                {
                    firstBefore = block.Before;
                }

                builder.Append(block.Text);
                after = block.After;
                blankLine = false;
                any = true;
            }

            if (!any)
            {
                return blankLine ? Block.BlankLine : Block.None;
            }

            return new Block(builder.ToString(), firstBefore, after);
        }

        private static Block WithMargins(Block inner, int margin)
        {
            return inner.Text is null ? inner : new Block(inner.Text, Math.Max(margin, inner.Before), Math.Max(margin, inner.After));
        }

        private Block RenderBlock(HtmlNode node, Context context)
        {
            context.Format = ApplyFormat(node, context.Format, context);

            switch (node.Tag)
            {
                case "h1":
                case "h2":
                case "h3":
                case "h4":
                case "h5":
                case "h6":
                {
                    context.InHeading = true;
                    context.Format.Bold = false;
                    string heading = SingleLine(RenderChildren(node, context).Text);
                    return heading.Length == 0 ? Block.None : new Block(new string('#', node.Tag[1] - '0') + " " + heading, 2, 2);
                }

                case "p":
                    return IsWordListParagraph(node)
                        ? RenderWordListParagraph(node, context)
                        : WithMargins(RenderChildren(node, context), 2);

                case "blockquote":
                {
                    Block inner = RenderChildren(node, context);
                    return inner.Text is null ? inner : new Block("> " + inner.Text.Replace("\n", "\n> "), 2, 2);
                }

                case "ul":
                case "ol":
                case "menu":
                case "dir":
                    return RenderList(node, context);

                case "li":
                {
                    // A list item with no list around it: the list element was outside the copied fragment.
                    Block inner = RenderChildren(node, context);
                    return new Block("- " + Indent(inner.Text ?? "", 2), 1, 1);
                }

                case "pre":
                    return RenderCodeBlock(node);

                case "hr":
                    return new Block("---", 2, 2);

                case "table":
                    return RenderTable(node, context);

                default:
                    return IsPreformattedCode(node)
                        ? RenderCodeBlock(node)
                        : WithMargins(RenderChildren(node, context), 1);
            }
        }

        private Block RenderList(HtmlNode node, Context context)
        {
            bool ordered = node.Tag == "ol";
            int number = ordered && int.TryParse(node.Attribute("start"), out int start) ? start : 1;
            int markerLength = 2;

            Context itemContext = context;
            itemContext.InListItem = true;

            var items = new List<string>();
            foreach (HtmlNode child in node.Children)
            {
                if (child.IsText || IsSkipped(child))
                {
                    continue;
                }

                if (child.Tag == "li")
                {
                    string marker = ordered ? number++ + ". " : "- ";
                    markerLength = marker.Length;

                    Context childContext = itemContext;
                    childContext.Format = ApplyFormat(child, childContext.Format, childContext);
                    Block inner = RenderChildren(child, childContext);
                    items.Add(marker + Indent(inner.Text ?? "", marker.Length));
                }
                else if (child.IsBlockLevel)
                {
                    // A list directly inside a list, with no li element around it.
                    Block nested = RenderBlock(child, itemContext);
                    if (nested.Text is not null)
                    {
                        items.Add(new string(' ', markerLength) + Indent(nested.Text, markerLength));
                    }
                }
            }

            if (items.Count == 0)
            {
                return Block.None;
            }

            // A list inside a list item follows the item text with no empty line between them.
            int margin = context.InListItem ? 1 : 2;
            return new Block(string.Join("\n", items), margin, margin);
        }

        // Word writes each list item as a paragraph. The bullet or the number is text in a span marked mso-list:Ignore.
        private static bool IsWordListParagraph(HtmlNode node)
        {
            return node.Attribute("class").StartsWith("MsoListParagraph", StringComparison.OrdinalIgnoreCase)
                || node.Attribute("style").IndexOf("mso-list:", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private Block RenderWordListParagraph(HtmlNode node, Context context)
        {
            HtmlNode? markerNode = FindDescendant(node, n => n.Attribute("style").IndexOf("mso-list:Ignore", StringComparison.OrdinalIgnoreCase) >= 0);
            string markerText = "";
            if (markerNode is not null)
            {
                markerText = markerNode.TextContent().Replace(' ', ' ').Trim();
                markerNode.Hidden = true;
            }

            // "1." "a)" "(iv)" are kept as they are; every bullet character becomes "-".
            string marker = Regex.IsMatch(markerText, @"^\(?[0-9A-Za-z]{1,4}[.)]$") ? markerText + " " : "- ";

            Match level = Regex.Match(node.Attribute("style"), @"\blevel(\d+)");
            int depth = level.Success && int.TryParse(level.Groups[1].Value, out int parsed) ? Math.Min(Math.Max(parsed, 1), 9) : 1;
            string indent = new string(' ', (depth - 1) * 4);

            Block inner = RenderChildren(node, context);
            return inner.Text is null
                ? Block.None
                : new Block(indent + marker + Indent(inner.Text, indent.Length + marker.Length), 1, 1);
        }

        // An editor such as VS Code copies code as a div with white-space: pre and a monospace font.
        private static bool IsPreformattedCode(HtmlNode node)
        {
            return node.Tag == "div"
                && node.Style("white-space").StartsWith("pre", StringComparison.Ordinal)
                && Regex.IsMatch(node.Style("font-family"), "mono|consolas|courier|menlo");
        }

        private static Block RenderCodeBlock(HtmlNode node)
        {
            string code = node.TextContent().Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\n').TrimEnd();
            if (code.Trim().Length == 0)
            {
                return Block.None;
            }

            string language = "";
            HtmlNode? codeNode = FindDescendant(node, n => n.Tag == "code");
            foreach (HtmlNode? candidate in new[] { codeNode, node })
            {
                Match match = Regex.Match(candidate?.Attribute("class") ?? "", @"\b(?:language|lang)-([\w+#]+)");
                if (match.Success)
                {
                    language = match.Groups[1].Value;
                    break;
                }
            }

            string fence = "```";
            while (code.IndexOf(fence, StringComparison.Ordinal) >= 0)
            {
                fence += "`";
            }

            return new Block(fence + language + "\n" + code + "\n" + fence, 2, 2);
        }

        private Block RenderTable(HtmlNode node, Context context)
        {
            var rows = new List<HtmlNode>();
            CollectRows(node, rows);

            var grid = new List<List<string>>();
            foreach (HtmlNode row in rows)
            {
                var line = new List<string>();
                foreach (HtmlNode cell in row.Children)
                {
                    if ((cell.Tag != "td" && cell.Tag != "th") || IsSkipped(cell))
                    {
                        continue;
                    }

                    Context cellContext = context;
                    cellContext.InListItem = false;
                    cellContext.NoBold = cell.Tag == "th";
                    cellContext.Format = ApplyFormat(cell, cellContext.Format, cellContext);
                    line.Add(SingleLine(RenderChildren(cell, cellContext).Text).Replace("|", "\\|"));

                    if (int.TryParse(cell.Attribute("colspan"), out int span))
                    {
                        for (int i = 1; i < Math.Min(span, 50); i++)
                        {
                            line.Add("");
                        }
                    }
                }

                if (line.Count > 0)
                {
                    grid.Add(line);
                }
            }

            int columns = grid.Count == 0 ? 0 : grid.Max(line => line.Count);
            bool hasNestedTable = FindDescendant(node, n => n.Tag == "table") is not null;
            if (columns < 2 || hasNestedTable)
            {
                // A table used for page layout: the cells are written one after another as ordinary blocks.
                return WithMargins(RenderChildren(node, context), 2);
            }

            foreach (List<string> line in grid)
            {
                while (line.Count < columns)
                {
                    line.Add("");
                }
            }

            // The columns are padded to equal width when the table then fits in 160 characters.
            int[] widths = Enumerable.Range(0, columns).Select(c => Math.Max(3, grid.Max(line => line[c].Length))).ToArray();
            bool padded = widths.Sum() + columns * 3 + 1 <= 160;

            string Row(IEnumerable<string> cells) => "| " + string.Join(" | ", cells) + " |";
            string Cell(string text, int column) => padded ? text.PadRight(widths[column]) : text;

            var lines = new List<string>();
            HtmlNode? caption = node.Children.FirstOrDefault(child => child.Tag == "caption");
            string captionText = caption is null ? "" : SingleLine(RenderChildren(caption, context).Text);
            if (captionText.Length > 0)
            {
                lines.Add(captionText);
                lines.Add("");
            }

            lines.Add(Row(grid[0].Select(Cell)));
            lines.Add(Row(widths.Select(width => new string('-', padded ? width : 3))));
            lines.AddRange(grid.Skip(1).Select(line => Row(line.Select(Cell))));
            return new Block(string.Join("\n", lines), 2, 2);
        }

        // The rows of this table, without the rows of tables inside it.
        private static void CollectRows(HtmlNode node, List<HtmlNode> rows)
        {
            foreach (HtmlNode child in node.Children)
            {
                if (child.Tag == "tr")
                {
                    rows.Add(child);
                }
                else if (child.Tag == "tbody" || child.Tag == "thead" || child.Tag == "tfoot")
                {
                    CollectRows(child, rows);
                }
            }
        }

        private Format ApplyFormat(HtmlNode node, Format format, Context context)
        {
            switch (node.Tag)
            {
                case "a":
                    string? href = ResolveUrl(node.Attribute("href"));
                    if (href is not null)
                    {
                        format.Href = href;
                    }

                    break;
                case "b":
                case "strong":
                    format.Bold = true;
                    break;
                case "i":
                case "em":
                    format.Italic = true;
                    break;
                case "s":
                case "strike":
                case "del":
                    format.Strike = true;
                    break;
                case "code":
                case "kbd":
                case "samp":
                case "tt":
                    format.Code = true;
                    break;
            }

            // Google Docs and Excel set the format in the style attribute; Google Docs also writes
            // <b style="font-weight:normal"> around the whole fragment.
            string weight = node.Style("font-weight");
            if (weight == "bold" || weight == "bolder")
            {
                format.Bold = true;
            }
            else if (weight == "normal" || weight == "lighter")
            {
                format.Bold = false;
            }
            else if (int.TryParse(weight, out int number))
            {
                format.Bold = number >= 600;
            }

            string fontStyle = node.Style("font-style");
            if (fontStyle.StartsWith("italic", StringComparison.Ordinal) || fontStyle.StartsWith("oblique", StringComparison.Ordinal))
            {
                format.Italic = true;
            }
            else if (fontStyle == "normal")
            {
                format.Italic = false;
            }

            if (node.Style("text-decoration").IndexOf("line-through", StringComparison.Ordinal) >= 0
                || node.Style("text-decoration-line").IndexOf("line-through", StringComparison.Ordinal) >= 0)
            {
                format.Strike = true;
            }

            // Headings and table header cells are bold already.
            if (context.InHeading || context.NoBold)
            {
                format.Bold = false;
            }

            return format;
        }

        private void FlattenInline(HtmlNode node, Format format, List<Run> runs, Context context)
        {
            if (node.IsText)
            {
                if (node.Text.Length > 0)
                {
                    runs.Add(new Run(node.Text, format));
                }

                return;
            }

            if (IsSkipped(node))
            {
                return;
            }

            switch (node.Tag)
            {
                case "br":
                    runs.Add(new Run("\n", default) { IsBreak = true });
                    return;

                case "img":
                    string image = Image(node);
                    if (image.Length > 0)
                    {
                        runs.Add(new Run(image, format) { Verbatim = true });
                    }

                    return;

                case "input":
                    // The check box of a task list item.
                    if (node.Attribute("type").Equals("checkbox", StringComparison.OrdinalIgnoreCase))
                    {
                        runs.Add(new Run(node.Attributes.ContainsKey("checked") ? "[x] " : "[ ] ", default) { Verbatim = true });
                    }

                    return;
            }

            format = ApplyFormat(node, format, context);
            foreach (HtmlNode child in node.Children)
            {
                FlattenInline(child, format, runs, context);
            }
        }

        private static void FlushInline(List<Run> runs, List<Block> blocks)
        {
            if (runs.Count == 0)
            {
                return;
            }

            string text = EmitRuns(runs);
            bool hadBreak = runs.Any(run => run.IsBreak);
            runs.Clear();

            if (text.Length > 0)
            {
                blocks.Add(new Block(text, 1, 1));
            }
            else if (hadBreak)
            {
                blocks.Add(Block.BlankLine);
            }
        }

        private static string EmitRuns(List<Run> runs)
        {
            // 1. Whitespace is collapsed as a browser does it: a sequence of spaces and line breaks in the source
            //    is one space, also across element boundaries, and there is none at the start of a line.
            var parts = new List<Run>();
            bool lastWasSpace = true;
            foreach (Run run in runs)
            {
                if (run.IsBreak)
                {
                    parts.Add(new Run("\n", default));
                    lastWasSpace = true;
                    continue;
                }

                if (run.Verbatim)
                {
                    parts.Add(new Run(run.Text, run.Format));
                    lastWasSpace = run.Text.EndsWith(" ", StringComparison.Ordinal);
                    continue;
                }

                var collapsed = new StringBuilder();
                foreach (char c in run.Text)
                {
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\f')
                    {
                        if (!lastWasSpace)
                        {
                            collapsed.Append(' ');
                        }

                        lastWasSpace = true;
                    }
                    else
                    {
                        // A non-breaking space is kept, as an ordinary space.
                        collapsed.Append(c == ' ' ? ' ' : c);
                        lastWasSpace = false;
                    }
                }

                if (collapsed.Length > 0)
                {
                    parts.Add(new Run(collapsed.ToString(), run.Format));
                }
            }

            // 2. Whitespace between two runs of the same format gets that format, so that
            //    <b>one</b> <b>two</b> is written as **one two**. Other whitespace has no format.
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Text.Trim().Length > 0)
                {
                    continue;
                }

                Format previous = i > 0 ? parts[i - 1].Format : default;
                Format next = i < parts.Count - 1 ? parts[i + 1].Format : default;
                if (previous.SameAs(next))
                {
                    parts[i].Format = previous;
                }
                else
                {
                    parts[i].Format = new Format { Href = previous.Href == next.Href ? previous.Href : null };
                }
            }

            // 3. Neighbouring runs of the same format are merged.
            var merged = new List<Run>();
            foreach (Run part in parts)
            {
                if (merged.Count > 0 && merged[merged.Count - 1].Format.SameAs(part.Format))
                {
                    merged[merged.Count - 1].Text += part.Text;
                }
                else
                {
                    merged.Add(part);
                }
            }

            // 4. Runs with the same link target are written as one link.
            var builder = new StringBuilder();
            int index = 0;
            while (index < merged.Count)
            {
                string? href = merged[index].Format.Href;
                if (href is null)
                {
                    builder.Append(Emphasize(merged[index]));
                    index++;
                    continue;
                }

                var linkText = new StringBuilder();
                while (index < merged.Count && merged[index].Format.Href == href)
                {
                    linkText.Append(Emphasize(merged[index]));
                    index++;
                }

                builder.Append(Link(linkText.ToString(), href));
            }

            return Regex.Replace(builder.ToString(), @" *\n *", "\n").Trim();
        }

        private static string Emphasize(Run run)
        {
            Format format = run.Format;
            string open;
            string close;

            if (format.Code)
            {
                // Code that has a backtick in it is delimited by two backticks and spaces.
                open = run.Text.IndexOf('`') >= 0 ? "`` " : "`";
                close = run.Text.IndexOf('`') >= 0 ? " ``" : "`";
            }
            else if (format.Bold || format.Italic || format.Strike)
            {
                open = (format.Bold ? "**" : "") + (format.Italic ? "*" : "") + (format.Strike ? "~~" : "");
                close = (format.Strike ? "~~" : "") + (format.Italic ? "*" : "") + (format.Bold ? "**" : "");
            }
            else
            {
                return run.Text;
            }

            // The markers are put directly around the text, with the spaces outside them, on each line separately.
            string[] lines = run.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string core = lines[i].Trim();
                if (core.Length > 0)
                {
                    lines[i] = LeadingSpace(lines[i]) + open + core + close + TrailingSpace(lines[i]);
                }
            }

            return string.Join("\n", lines);
        }

        private static string Link(string text, string href)
        {
            string core = text.Trim().Replace("\n", " ");
            if (core.Length == 0)
            {
                // A link with no text, for example around an icon that was left out.
                return text;
            }

            string result;
            if (core == href || core + "/" == href || "mailto:" + core == href)
            {
                // The link text is the address itself.
                result = core;
            }
            else
            {
                bool needsBrackets = href.IndexOfAny(new[] { ' ', '(', ')' }) >= 0;
                result = "[" + core + "](" + (needsBrackets ? "<" + href + ">" : href) + ")";
            }

            return LeadingSpace(text) + result + TrailingSpace(text);
        }

        private string Image(HtmlNode node)
        {
            string alt = Regex.Replace(node.Attribute("alt"), @"\s+", " ").Trim();
            if (alt.Length == 0)
            {
                // An image with no description is decoration: an icon, an avatar, a spacer.
                return "";
            }

            // An emoji image (alt is the emoji character, or a name such as :smile:) is written as its alt text.
            bool isEmoji = !alt.Any(char.IsLetterOrDigit) || (alt.Length > 2 && alt[0] == ':' && alt[alt.Length - 1] == ':');
            string? source = ResolveUrl(node.Attribute("src"));
            bool isWebAddress = source is not null
                && (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

            return isEmoji || !isWebAddress ? alt : "![" + alt + "](" + source + ")";
        }

        // Returns null when there is no usable address.
        private string? ResolveUrl(string url)
        {
            url = url.Trim();
            if (url.Length == 0 || url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (Uri.TryCreate(url, UriKind.Absolute, out _) || baseUri is null)
            {
                return url;
            }

            return Uri.TryCreate(baseUri, url, out Uri? absolute) ? absolute.AbsoluteUri : url;
        }

        private static bool IsSkipped(HtmlNode node)
        {
            if (node.IsText)
            {
                return false;
            }

            return node.Hidden
                || SkippedTags.Contains(node.Tag)
                || node.Attributes.ContainsKey("hidden")
                || node.Style("display") == "none"
                || node.Style("visibility") == "hidden";
        }

        private static HtmlNode? FindDescendant(HtmlNode node, Func<HtmlNode, bool> predicate)
        {
            foreach (HtmlNode child in node.Children)
            {
                if (child.IsText)
                {
                    continue;
                }

                if (predicate(child))
                {
                    return child;
                }

                HtmlNode? found = FindDescendant(child, predicate);
                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }

        private static string SingleLine(string? text)
        {
            return text is null ? "" : Regex.Replace(text, @"\s*\n\s*", " ").Trim();
        }

        // Indents every line after the first one.
        private static string Indent(string text, int width)
        {
            return text.Replace("\n", "\n" + new string(' ', width));
        }

        private static string LeadingSpace(string text) => text.Substring(0, text.Length - text.TrimStart().Length);

        private static string TrailingSpace(string text) => text.Substring(text.TrimEnd().Length);
    }
}
