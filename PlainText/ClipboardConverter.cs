using System.Runtime.InteropServices;

namespace PlainText;

internal enum ConversionResult
{
    /// <summary>The clipboard had no text and no files; it was not changed.</summary>
    Nothing,

    /// <summary>The clipboard now holds plain text.</summary>
    PlainText,

    /// <summary>The clipboard now holds Markdown made from the HTML that was copied.</summary>
    Markdown
}

/// <summary>
/// Replaces the clipboard contents with plain text, or with Markdown made from the copied HTML.
/// </summary>
internal sealed class ClipboardConverter
{
    // State of the last conversion. It is used by the next click when the clipboard was not changed in between.
    private string? plainText;
    private string? html;
    private string? markdown;
    private bool markdownConverted;
    private bool clipboardHoldsMarkdown;
    private uint sequenceNumber;

    /// <summary>
    /// The action of a click on the icon. The first click replaces the clipboard contents with their plain text:
    /// RTF, HTML and every other format are removed. A list of copied files is replaced with the file paths.
    /// The next click, when the clipboard still holds that result, replaces it with Markdown made
    /// from the HTML that was copied, and the click after that with the plain text again.
    /// </summary>
    public ConversionResult Convert()
    {
        if (!HoldsOwnResult)
        {
            return ConvertCopiedContent(preferMarkdown: false);
        }

        return clipboardHoldsMarkdown ? Write(plainText!, isMarkdown: false) : SwitchToMarkdown();
    }

    /// <summary>
    /// Replaces the clipboard contents with their plain text.
    /// </summary>
    public ConversionResult ConvertToPlainText()
    {
        return HoldsOwnResult ? Write(plainText!, isMarkdown: false) : ConvertCopiedContent(preferMarkdown: false);
    }

    /// <summary>
    /// Replaces the clipboard contents with Markdown. When no HTML was copied, the result is plain text.
    /// </summary>
    public ConversionResult ConvertToMarkdown()
    {
        return HoldsOwnResult ? SwitchToMarkdown() : ConvertCopiedContent(preferMarkdown: true);
    }

    // True when the clipboard has not been changed since this class wrote to it.
    private bool HoldsOwnResult => plainText is not null && GetClipboardSequenceNumber() == sequenceNumber;

    private ConversionResult ConvertCopiedContent(bool preferMarkdown)
    {
        html = ReadHtml();
        markdown = null;
        markdownConverted = false;

        // Programs that write HTML to the clipboard write text too; the Markdown is used when one did not.
        plainText = ReadText() ?? GetMarkdown();
        if (string.IsNullOrEmpty(plainText))
        {
            plainText = null;
            return ConversionResult.Nothing;
        }

        return preferMarkdown ? SwitchToMarkdown() : Write(plainText!, isMarkdown: false);
    }

    private ConversionResult SwitchToMarkdown()
    {
        string? text = GetMarkdown();
        if (text is null || text.Trim() == plainText!.Trim())
        {
            // No HTML was copied, or its Markdown is the same as the plain text.
            return Write(plainText!, isMarkdown: false);
        }

        return Write(text, isMarkdown: true);
    }

    // The HTML is converted when Markdown is asked for the first time, so that the first click is not delayed by it.
    private string? GetMarkdown()
    {
        if (!markdownConverted)
        {
            markdownConverted = true;
            if (html is not null)
            {
                try
                {
                    string converted = HtmlToMarkdown.FromClipboardHtml(html);
                    markdown = converted.Length > 0 ? converted : null;
                }
                catch (Exception)
                {
                    // HTML that the converter cannot read is treated as no HTML; the plain text is still available.
                    markdown = null;
                }
            }
        }

        return markdown;
    }

    private ConversionResult Write(string text, bool isMarkdown)
    {
        // SetText clears the clipboard and writes a single format, CF_UNICODETEXT.
        Clipboard.SetText(text, TextDataFormat.UnicodeText);
        sequenceNumber = GetClipboardSequenceNumber();
        clipboardHoldsMarkdown = isMarkdown;
        return isMarkdown ? ConversionResult.Markdown : ConversionResult.PlainText;
    }

    private static string? ReadText()
    {
        if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
        {
            return Clipboard.GetText(TextDataFormat.UnicodeText);
        }

        if (Clipboard.ContainsFileDropList())
        {
            return string.Join(Environment.NewLine, Clipboard.GetFileDropList().Cast<string>());
        }

        return null;
    }

    private static string? ReadHtml()
    {
        if (!Clipboard.ContainsText(TextDataFormat.Html))
        {
            return null;
        }

        string data = Clipboard.GetText(TextDataFormat.Html);
        return data.Length > 0 ? data : null;
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}
