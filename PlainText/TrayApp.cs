using System.Runtime.InteropServices;

namespace PlainText;

/// <summary>
/// The notification area icon and its menu.
/// A left click on the icon converts the clipboard to plain text; the next click converts it to Markdown.
/// </summary>
internal sealed class TrayApp : IDisposable
{
    // NotifyIcon.Text is limited to 63 characters.
    private const string Tooltip = "PlainText: click for plain text, click again for Markdown";

    private readonly ClipboardConverter converter = new();

    private readonly Icon idleIcon;
    private readonly Icon plainTextIcon;
    private readonly Icon markdownIcon;
    private readonly Icon nothingToConvertIcon;

    private readonly System.Windows.Forms.Timer iconResetTimer = new() { Interval = 900 };
    private readonly NativeMenu menu = new();
    private readonly NotifyIcon notifyIcon;

    public TrayApp()
    {
        idleIcon = TrayIcon.Load();
        plainTextIcon = TrayIcon.WithBadge(idleIcon, Badge.PlainText);
        markdownIcon = TrayIcon.WithBadge(idleIcon, Badge.Markdown);
        nothingToConvertIcon = TrayIcon.WithBadge(idleIcon, Badge.NothingToConvert);

        menu.Add("Convert clipboard to plain text", () => Run(converter.ConvertToPlainText), isDefault: true);
        menu.Add("Convert clipboard to Markdown", () => Run(converter.ConvertToMarkdown));
        menu.AddSeparator();
        menu.Add("Run at startup", () => Startup.SetEnabled(!Startup.IsEnabled), isChecked: () => Startup.IsEnabled);
        menu.AddSeparator();
        menu.Add("Exit", Application.Exit);

        notifyIcon = new NotifyIcon
        {
            Icon = idleIcon,
            Text = Tooltip,
            Visible = true
        };

        notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                Run(converter.Convert);
            }
            else if (e.Button == MouseButtons.Right)
            {
                menu.Show(Cursor.Position);
            }
        };

        iconResetTimer.Tick += (_, _) =>
        {
            iconResetTimer.Stop();
            notifyIcon.Icon = idleIcon;
        };
    }

    private void Run(Func<ConversionResult> conversion)
    {
        ConversionResult result;
        try
        {
            result = conversion();
        }
        catch (ExternalException)
        {
            // The clipboard was held open by another program for longer than the retry period.
            result = ConversionResult.Nothing;
        }

        // For a moment the icon is displayed with a badge: a green check mark for plain text,
        // a purple M for Markdown, a red cross when there was no text to convert.
        notifyIcon.Icon = result switch
        {
            ConversionResult.PlainText => plainTextIcon,
            ConversionResult.Markdown => markdownIcon,
            _ => nothingToConvertIcon
        };
        iconResetTimer.Stop();
        iconResetTimer.Start();
    }

    public void Dispose()
    {
        // Without this the icon is displayed in the notification area until the mouse is moved over it.
        notifyIcon.Visible = false;

        notifyIcon.Dispose();
        menu.Dispose();
        iconResetTimer.Dispose();
        idleIcon.Dispose();
        plainTextIcon.Dispose();
        markdownIcon.Dispose();
        nothingToConvertIcon.Dispose();
    }
}
