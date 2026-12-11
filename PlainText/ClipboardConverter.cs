namespace PlainText;

internal static class ClipboardConverter
{
    /// <summary>
    /// Replaces the clipboard contents with their plain text.
    /// RTF, HTML and every other format are removed; only Unicode text is written back.
    /// A list of copied files is replaced with the file paths, one per line.
    /// </summary>
    /// <returns>false if the clipboard has no text and no files.</returns>
    public static bool ConvertToPlainText()
    {
        string? text = ReadText();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        // SetText clears the clipboard and writes a single format, CF_UNICODETEXT.
        Clipboard.SetText(text, TextDataFormat.UnicodeText);
        return true;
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
}
