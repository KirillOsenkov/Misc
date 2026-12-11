// Draws the PlainText icon (a clipboard with a sparkle) and writes it as a multi-size .ico file.
//
//   dotnet run --file tools\MakeIcon.cs -- PlainText.ico [preview.png]
//
// --file is required when the command is run in the project folder; without it, dotnet run starts PlainText.csproj.
//
// The optional second argument is a PNG with every size enlarged, on a dark and a light background.

#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false

using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];

string icoPath = args.Length > 0 ? args[0] : "PlainText.ico";
Bitmap[] images = sizes.Select(IconArt.Draw).ToArray();

IcoFile.Write(icoPath, images);
Console.WriteLine($"Wrote {Path.GetFullPath(icoPath)}");

if (args.Length > 1)
{
    Preview.Write(args[1], images);
    Console.WriteLine($"Wrote {Path.GetFullPath(args[1])}");
}

internal static class IconArt
{
    // All coordinates are given on a 32 x 32 grid and scaled to the requested size.
    public static Bitmap Draw(int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // With Half, integer coordinates are pixel edges, so rectangles on whole pixels have sharp sides.
        g.PixelOffsetMode = PixelOffsetMode.Half;

        float scale = size / 32f;
        int Px(float gridUnits) => (int)MathF.Round(gridUnits * scale, MidpointRounding.AwayFromZero);

        // Left edges are rounded to whole pixels and right edges are mirrored, so the clipboard is symmetric at every size.
        // Below 24 px the board is one grid unit wider and details are left out.
        bool small = size < 24;
        int boardLeft = Px(small ? 4 : 5);
        int paperLeft = boardLeft + Math.Max(1, Px(3));
        int linesLeft = paperLeft + Math.Max(1, Px(2.5f));
        int clipLeft = Px(small ? 10 : 11);

        // Board
        Rectangle board = Rectangle.FromLTRB(boardLeft, Px(3), size - boardLeft, Px(31));
        using (var brush = new LinearGradientBrush(board, Color.FromArgb(0x4F, 0x9B, 0xF0), Color.FromArgb(0x1F, 0x5F, 0xCB), LinearGradientMode.Vertical))
        using (GraphicsPath path = RoundedRectangle(board, Math.Max(1.5f, 3 * scale)))
        {
            g.FillPath(brush, path);
        }

        // Paper
        Rectangle paper = Rectangle.FromLTRB(paperLeft, Px(8), size - paperLeft, Px(28));
        using (var brush = new LinearGradientBrush(paper, Color.White, Color.FromArgb(0xE8, 0xEE, 0xF6), LinearGradientMode.Vertical))
        using (GraphicsPath path = RoundedRectangle(paper, Math.Max(0.5f, 1 * scale)))
        {
            g.FillPath(brush, path);
        }

        // Lines of text on the paper. The last one is shorter; the sparkle is drawn to the right of it.
        int lineThickness = Math.Max(1, Px(2));
        using (var brush = new SolidBrush(Color.FromArgb(0x8A, 0x9B, 0xB2)))
        {
            g.FillRectangle(brush, Rectangle.FromLTRB(linesLeft, Px(12), size - linesLeft, Px(12) + lineThickness));
            g.FillRectangle(brush, Rectangle.FromLTRB(linesLeft, Px(16), size - linesLeft, Px(16) + lineThickness));
            g.FillRectangle(brush, Rectangle.FromLTRB(linesLeft, Px(20), Px(16), Px(20) + lineThickness));
        }

        // Clip
        Rectangle clip = Rectangle.FromLTRB(clipLeft, Px(1), size - clipLeft, Px(7));
        using (var brush = new LinearGradientBrush(clip, Color.FromArgb(0xF4, 0xF7, 0xFA), Color.FromArgb(0xAE, 0xBA, 0xC9), LinearGradientMode.Vertical))
        using (GraphicsPath path = RoundedRectangle(clip, Math.Max(1f, 2 * scale)))
        {
            g.FillPath(brush, path);
        }

        if (size >= 40)
        {
            using var brush = new SolidBrush(Color.FromArgb(0x2B, 0x6C, 0xD4));
            float radius = 1.3f * scale;
            g.FillEllipse(brush, 16 * scale - radius, 3.6f * scale - radius, radius * 2, radius * 2);
        }

        // Sparkle. The center is on a pixel center so that the four points are symmetric.
        float center = MathF.Floor(23 * scale) + 0.5f;
        float sparkleRadius = Math.Max(8.5f * scale, 4.5f);
        using (GraphicsPath sparkle = Sparkle(center, center, sparkleRadius, pinch: small ? 0.24f : 0.2f))
        {
            if (small)
            {
                // An outline 1 px wide would cover most of a sparkle 9 px wide, so the small sizes have a plain fill.
                using var brush = new SolidBrush(Color.FromArgb(0xFF, 0xC4, 0x1F));
                g.FillPath(brush, sparkle);
            }
            else
            {
                using (var outline = new Pen(Color.FromArgb(0xE0, 0x7A, 0x00), Math.Max(1f, 1.2f * scale)) { LineJoin = LineJoin.Round })
                {
                    g.DrawPath(outline, sparkle);
                }

                using var brush = new LinearGradientBrush(sparkle.GetBounds(), Color.FromArgb(0xFF, 0xE2, 0x6A), Color.FromArgb(0xFF, 0xA8, 0x12), LinearGradientMode.ForwardDiagonal);
                g.FillPath(brush, sparkle);
            }
        }

        if (size >= 32)
        {
            using GraphicsPath second = Sparkle(28 * scale, 13 * scale, 3.3f * scale, pinch: 0.22f);
            using var brush = new SolidBrush(Color.FromArgb(0xFF, 0xC8, 0x3A));
            g.FillPath(brush, second);
        }

        return bitmap;
    }

    private static GraphicsPath RoundedRectangle(Rectangle r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // A four-pointed star with concave sides. pinch is the distance of the sides from the center, as a fraction of the radius.
    private static GraphicsPath Sparkle(float cx, float cy, float radius, float pinch)
    {
        float c = radius * pinch;
        PointF top = new(cx, cy - radius), right = new(cx + radius, cy), bottom = new(cx, cy + radius), left = new(cx - radius, cy);

        var path = new GraphicsPath();
        path.AddBezier(top, new PointF(cx + c, cy - c), new PointF(cx + c, cy - c), right);
        path.AddBezier(right, new PointF(cx + c, cy + c), new PointF(cx + c, cy + c), bottom);
        path.AddBezier(bottom, new PointF(cx - c, cy + c), new PointF(cx - c, cy + c), left);
        path.AddBezier(left, new PointF(cx - c, cy - c), new PointF(cx - c, cy - c), top);
        path.CloseFigure();
        return path;
    }
}

internal static class IcoFile
{
    public static void Write(string path, Bitmap[] images)
    {
        // By convention the 256 px image is stored as PNG and the smaller ones as 32-bit bitmaps.
        byte[][] entries = images.Select(image => image.Width >= 256 ? Png(image) : Dib(image)).ToArray();

        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)images.Length);

        int offset = 6 + 16 * images.Length;
        for (int i = 0; i < images.Length; i++)
        {
            writer.Write((byte)(images[i].Width >= 256 ? 0 : images[i].Width));
            writer.Write((byte)(images[i].Height >= 256 ? 0 : images[i].Height));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(entries[i].Length);
            writer.Write(offset);
            offset += entries[i].Length;
        }

        foreach (byte[] entry in entries)
        {
            writer.Write(entry);
        }
    }

    private static byte[] Png(Bitmap image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static byte[] Dib(Bitmap image)
    {
        int width = image.Width, height = image.Height;
        int maskStride = (width + 31) / 32 * 4;

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        // BITMAPINFOHEADER. The height is doubled: the color rows are followed by the rows of the 1-bit mask.
        writer.Write(40);
        writer.Write(width);
        writer.Write(height * 2);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(0);
        writer.Write(width * height * 4 + maskStride * height);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);

        BitmapData data = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[width * 4];
            for (int y = height - 1; y >= 0; y--)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                writer.Write(row);
            }
        }
        finally
        {
            image.UnlockBits(data);
        }

        // The mask is all zeros; transparency is taken from the alpha channel.
        writer.Write(new byte[maskStride * height]);
        writer.Flush();
        return stream.ToArray();
    }
}

internal static class Preview
{
    public static void Write(string path, Bitmap[] images)
    {
        const int cell = 176, enlarged = 160;
        Color[] backgrounds = [Color.FromArgb(0x1F, 0x1F, 0x1F), Color.FromArgb(0xF3, 0xF3, 0xF3)];

        using var sheet = new Bitmap(cell * images.Length, cell * backgrounds.Length + 2 * 48);
        using (Graphics g = Graphics.FromImage(sheet))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            for (int row = 0; row < backgrounds.Length; row++)
            {
                using var brush = new SolidBrush(backgrounds[row]);
                g.FillRectangle(brush, 0, row * cell, sheet.Width, cell);
                g.FillRectangle(brush, 0, backgrounds.Length * cell + row * 48, sheet.Width, 48);

                for (int i = 0; i < images.Length; i++)
                {
                    Bitmap image = images[i];
                    int drawn = image.Width >= enlarged ? enlarged : enlarged / image.Width * image.Width;
                    g.DrawImage(image, i * cell + (cell - drawn) / 2, row * cell + (cell - drawn) / 2, drawn, drawn);

                    // Actual size, for the sizes that fit in the strip.
                    if (image.Width <= 40)
                    {
                        g.DrawImage(image, i * cell + (cell - image.Width) / 2, backgrounds.Length * cell + row * 48 + (48 - image.Height) / 2, image.Width, image.Height);
                    }
                }
            }
        }

        sheet.Save(path, ImageFormat.Png);
    }
}
