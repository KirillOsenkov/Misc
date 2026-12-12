using System.Net;

namespace PlainText;

/// <summary>
/// An element or a text node of a parsed HTML fragment.
/// </summary>
internal sealed class HtmlNode
{
    public const string TextTag = "#text";
    public const string RootTag = "#root";

    private static readonly HashSet<string> BlockTags = new()
    {
        "address", "article", "aside", "blockquote", "body", "caption", "center", "dd", "details", "dialog", "dir",
        "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6",
        "header", "hgroup", "hr", "html", "li", "main", "menu", "nav", "ol", "p", "pre", "section", "summary",
        "table", "tbody", "td", "tfoot", "th", "thead", "tr", "ul"
    };

    private Dictionary<string, string>? styles;
    private bool? containsBlock;

    public HtmlNode(string tag, string text = "")
    {
        Tag = tag;
        Text = text;
    }

    /// <summary>The element name in lower case, or <see cref="TextTag"/>, or <see cref="RootTag"/>.</summary>
    public string Tag { get; }

    /// <summary>The decoded text of a text node.</summary>
    public string Text { get; set; }

    public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<HtmlNode> Children { get; } = new();

    /// <summary>Set by the converter on nodes that are left out of the output.</summary>
    public bool Hidden { get; set; }

    public bool IsText => Tag == TextTag;

    public static bool IsBlockTag(string tag) => BlockTags.Contains(tag);

    /// <summary>
    /// True for block elements, and for inline elements that have a block element inside
    /// (Google Docs, for example, puts all paragraphs of a copied range inside one b element).
    /// </summary>
    public bool IsBlockLevel
    {
        get
        {
            if (IsText)
            {
                return false;
            }

            containsBlock ??= IsBlockTag(Tag) || Children.Any(child => child.IsBlockLevel);
            return containsBlock.Value;
        }
    }

    public string Attribute(string name)
    {
        return Attributes.TryGetValue(name, out string? value) ? value : "";
    }

    /// <summary>
    /// Returns the value of a property in the style attribute, in lower case, or "" when it is not set.
    /// </summary>
    public string Style(string property)
    {
        if (styles is null)
        {
            styles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string declaration in Attribute("style").Split(';'))
            {
                int colon = declaration.IndexOf(':');
                if (colon > 0)
                {
                    styles[declaration.Substring(0, colon).Trim()] = declaration.Substring(colon + 1).Trim().ToLowerInvariant();
                }
            }
        }

        return styles.TryGetValue(property, out string? value) ? value : "";
    }

    /// <summary>
    /// The text of the node and of everything inside it, with whitespace as it is in the source.
    /// A br element and the end of a block element inside are returned as line breaks.
    /// </summary>
    public string TextContent()
    {
        var builder = new System.Text.StringBuilder();
        AppendTextContent(builder);
        return builder.ToString();
    }

    private void AppendTextContent(System.Text.StringBuilder builder)
    {
        if (IsText)
        {
            builder.Append(Text);
            return;
        }

        if (Tag == "br")
        {
            builder.Append('\n');
            return;
        }

        foreach (HtmlNode child in Children)
        {
            child.AppendTextContent(builder);
            if (!child.IsText && IsBlockTag(child.Tag) && builder.Length > 0 && builder[builder.Length - 1] != '\n')
            {
                builder.Append('\n');
            }
        }
    }
}

/// <summary>
/// A small HTML parser for clipboard fragments. It accepts the HTML that browsers and Office write
/// to the clipboard: unquoted attribute values, missing end tags of p, li, td and tr, comments,
/// and conditional sections of Word. The contents of script and style elements are left out.
/// </summary>
internal static class HtmlParser
{
    private static readonly HashSet<string> VoidTags = new()
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"
    };

    private static readonly HashSet<string> RawTextTags = new() { "script", "style", "textarea", "title" };

    private static readonly string[] ListItem = { "li" };
    private static readonly string[] Lists = { "ul", "ol" };
    private static readonly string[] DefinitionItems = { "dt", "dd" };
    private static readonly string[] DefinitionList = { "dl" };
    private static readonly string[] Cells = { "td", "th" };
    private static readonly string[] RowOrTable = { "tr", "table" };
    private static readonly string[] Row = { "tr" };
    private static readonly string[] RowGroups = { "tbody", "thead", "tfoot" };
    private static readonly string[] RowGroupsOrTable = { "tbody", "thead", "tfoot", "table" };
    private static readonly string[] Table = { "table" };

    public static HtmlNode Parse(string html)
    {
        var root = new HtmlNode(HtmlNode.RootTag);

        // The elements that are open at the current position; the last one receives new children.
        var open = new List<HtmlNode> { root };

        int position = 0;
        while (position < html.Length)
        {
            int tagStart = html.IndexOf('<', position);
            if (tagStart < 0)
            {
                AddText(open, html.Substring(position));
                break;
            }

            if (tagStart > position)
            {
                AddText(open, html.Substring(position, tagStart - position));
            }

            position = tagStart;
            char next = position + 1 < html.Length ? html[position + 1] : '\0';

            if (string.CompareOrdinal(html, position, "<!--", 0, 4) == 0)
            {
                int end = html.IndexOf("-->", position + 4, StringComparison.Ordinal);
                position = end < 0 ? html.Length : end + 3;
            }
            else if (next == '!' || next == '?')
            {
                // A doctype, a processing instruction, or a conditional section of Word such as <![if !supportLists]>.
                int end = html.IndexOf('>', position);
                position = end < 0 ? html.Length : end + 1;
            }
            else if (next == '/' && position + 2 < html.Length && IsNameStart(html[position + 2]))
            {
                int nameEnd = position + 2;
                while (nameEnd < html.Length && IsNameCharacter(html[nameEnd]))
                {
                    nameEnd++;
                }

                string name = html.Substring(position + 2, nameEnd - position - 2).ToLowerInvariant();
                int end = html.IndexOf('>', nameEnd);
                position = end < 0 ? html.Length : end + 1;
                CloseElement(open, name);
            }
            else if (IsNameStart(next))
            {
                position = ParseStartTag(html, position, open);
            }
            else
            {
                AddText(open, "<");
                position++;
            }
        }

        return root;
    }

    // Returns the position after the tag.
    private static int ParseStartTag(string html, int position, List<HtmlNode> open)
    {
        int i = position + 1;
        while (i < html.Length && IsNameCharacter(html[i]))
        {
            i++;
        }

        var node = new HtmlNode(html.Substring(position + 1, i - position - 1).ToLowerInvariant());
        bool selfClosing = false;

        while (i < html.Length)
        {
            while (i < html.Length && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            if (i >= html.Length)
            {
                break;
            }

            if (html[i] == '>')
            {
                i++;
                break;
            }

            if (html[i] == '/')
            {
                selfClosing = i + 1 < html.Length && html[i + 1] == '>';
                i++;
                continue;
            }

            int nameStart = i;
            while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] != '=' && html[i] != '>' && html[i] != '/')
            {
                i++;
            }

            if (i == nameStart)
            {
                // A stray '=' with no attribute name before it.
                i++;
                continue;
            }

            string name = html.Substring(nameStart, i - nameStart);
            string value = "";

            while (i < html.Length && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            if (i < html.Length && html[i] == '=')
            {
                i++;
                while (i < html.Length && char.IsWhiteSpace(html[i]))
                {
                    i++;
                }

                if (i < html.Length && (html[i] == '"' || html[i] == '\''))
                {
                    int close = html.IndexOf(html[i], i + 1);
                    if (close < 0)
                    {
                        close = html.Length;
                    }

                    value = html.Substring(i + 1, close - i - 1);
                    i = Math.Min(close + 1, html.Length);
                }
                else
                {
                    int valueStart = i;
                    while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] != '>')
                    {
                        i++;
                    }

                    value = html.Substring(valueStart, i - valueStart);
                }
            }

            if (!node.Attributes.ContainsKey(name))
            {
                node.Attributes[name] = WebUtility.HtmlDecode(value);
            }
        }

        if (RawTextTags.Contains(node.Tag))
        {
            // The element and its text are left out. Parsing continues at the end tag, which is then ignored.
            int close = html.IndexOf("</" + node.Tag, i, StringComparison.OrdinalIgnoreCase);
            return close < 0 ? html.Length : close;
        }

        CloseImpliedElements(open, node.Tag);
        open[open.Count - 1].Children.Add(node);
        if (!selfClosing && !VoidTags.Contains(node.Tag))
        {
            open.Add(node);
        }

        return i;
    }

    private static void AddText(List<HtmlNode> open, string rawText)
    {
        string text = WebUtility.HtmlDecode(rawText);
        List<HtmlNode> siblings = open[open.Count - 1].Children;
        if (siblings.Count > 0 && siblings[siblings.Count - 1].IsText)
        {
            siblings[siblings.Count - 1].Text += text;
        }
        else
        {
            siblings.Add(new HtmlNode(HtmlNode.TextTag, text));
        }
    }

    // An end tag closes the nearest open element with that name; an end tag with no open element is ignored.
    private static void CloseElement(List<HtmlNode> open, string tag)
    {
        for (int i = open.Count - 1; i > 0; i--)
        {
            if (open[i].Tag == tag)
            {
                open.RemoveRange(i, open.Count - i);
                return;
            }
        }
    }

    // Start tags that end an open element whose end tag was omitted: a new li ends the previous li, and so on.
    private static void CloseImpliedElements(List<HtmlNode> open, string tag)
    {
        switch (tag)
        {
            case "li":
                CloseNearest(open, ListItem, stopAt: Lists);
                break;
            case "dt":
            case "dd":
                CloseNearest(open, DefinitionItems, stopAt: DefinitionList);
                break;
            case "td":
            case "th":
                CloseNearest(open, Cells, stopAt: RowOrTable);
                break;
            case "tr":
                CloseNearest(open, Row, stopAt: RowGroupsOrTable);
                break;
            case "tbody":
            case "thead":
            case "tfoot":
                CloseNearest(open, RowGroups, stopAt: Table);
                break;
        }

        if (HtmlNode.IsBlockTag(tag))
        {
            // A block element ends an open paragraph, unless another block element was opened inside the paragraph.
            for (int i = open.Count - 1; i > 0; i--)
            {
                if (open[i].Tag == "p")
                {
                    open.RemoveRange(i, open.Count - i);
                    break;
                }

                if (HtmlNode.IsBlockTag(open[i].Tag))
                {
                    break;
                }
            }
        }
    }

    private static void CloseNearest(List<HtmlNode> open, string[] tags, string[] stopAt)
    {
        for (int i = open.Count - 1; i > 0; i--)
        {
            if (Array.IndexOf(tags, open[i].Tag) >= 0)
            {
                open.RemoveRange(i, open.Count - i);
                return;
            }

            if (Array.IndexOf(stopAt, open[i].Tag) >= 0)
            {
                return;
            }
        }
    }

    private static bool IsNameStart(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    private static bool IsNameCharacter(char c) => IsNameStart(c) || (c >= '0' && c <= '9') || c == ':' || c == '-' || c == '_';
}
