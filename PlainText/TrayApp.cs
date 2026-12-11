using System.Runtime.InteropServices;

namespace PlainText;

/// <summary>
/// The notification area icon and its menu.
/// A left click on the icon converts the clipboard to plain text.
/// </summary>
internal sealed class TrayApp : IDisposable
{
    private const string Tooltip = "PlainText: click to convert the clipboard to plain text";

    private readonly Icon idleIcon;
    private readonly Icon convertedIcon;
    private readonly Icon nothingToConvertIcon;

    private readonly System.Windows.Forms.Timer iconResetTimer = new() { Interval = 900 };
    private readonly NativeMenu menu = new();
    private readonly NotifyIcon notifyIcon;

    public TrayApp()
    {
        idleIcon = TrayIcon.Load();
        convertedIcon = TrayIcon.WithBadge(idleIcon, Badge.Converted);
        nothingToConvertIcon = TrayIcon.WithBadge(idleIcon, Badge.NothingToConvert);

        menu.Add("Convert clipboard to plain text", ConvertClipboard, isDefault: true);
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
                ConvertClipboard();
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

    private void ConvertClipboard()
    {
        bool converted;
        try
        {
            converted = ClipboardConverter.ConvertToPlainText();
        }
        catch (ExternalException)
        {
            // The clipboard was held open by another program for longer than the retry period.
            converted = false;
        }

        // For a moment the icon is displayed with a badge: a green check mark after a conversion,
        // a red cross when there was no text to convert.
        notifyIcon.Icon = converted ? convertedIcon : nothingToConvertIcon;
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
        convertedIcon.Dispose();
        nothingToConvertIcon.Dispose();
    }
}
