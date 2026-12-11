using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PlainText;

internal enum Badge
{
    /// <summary>A green circle with a check mark: the clipboard was converted.</summary>
    Converted,

    /// <summary>A red circle with a cross: the clipboard had no text to convert.</summary>
    NothingToConvert
}

internal static class TrayIcon
{
    /// <summary>
    /// Loads the embedded PlainText.ico at the notification area icon size for the current DPI.
    /// </summary>
    public static Icon Load()
    {
        using Stream stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("PlainText.ico")
            ?? throw new InvalidOperationException("The embedded resource PlainText.ico is missing.");
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    /// <summary>
    /// Returns a copy of the icon with a badge drawn over the lower right corner.
    /// </summary>
    public static Icon WithBadge(Icon icon, Badge badge)
    {
        using Bitmap bitmap = icon.ToBitmap();
        int size = bitmap.Width;
        int diameter = (int)Math.Round(size * 0.56);
        var circle = new Rectangle(size - diameter, size - diameter, diameter, diameter);

        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;

            // A transparent ring 1 px wide separates the badge from the drawing under it.
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.FillEllipse(Brushes.Transparent, Rectangle.Inflate(circle, 1, 1));
            graphics.CompositingMode = CompositingMode.SourceOver;

            Color color = badge == Badge.Converted ? Color.FromArgb(0x23, 0xA5, 0x4B) : Color.FromArgb(0xD6, 0x3B, 0x2F);
            using (var brush = new SolidBrush(color))
            {
                graphics.FillEllipse(brush, circle);
            }

            using var pen = new Pen(Color.White, Math.Max(1.5f, size / 10f))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            PointF At(float x, float y) => new(circle.Left + x * diameter, circle.Top + y * diameter);

            if (badge == Badge.Converted)
            {
                graphics.DrawLines(pen, [At(0.27f, 0.52f), At(0.44f, 0.69f), At(0.74f, 0.33f)]);
            }
            else
            {
                graphics.DrawLine(pen, At(0.33f, 0.33f), At(0.67f, 0.67f));
                graphics.DrawLine(pen, At(0.67f, 0.33f), At(0.33f, 0.67f));
            }
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            // Clone makes a copy that owns its own handle, so the handle from GetHicon can be destroyed here.
            using Icon temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
