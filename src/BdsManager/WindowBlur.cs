using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>
/// The blur over the main window while a pop-up is in front of it: a picture of the window as it is, blurred, laid over
/// its contents. The pop-up, and any pop-up that follows it, is a window of its own and stays sharp.
/// </summary>
internal static class WindowBlur
{
    /// <summary>How strong the blur is: 0 is none, 1 the strongest that is of use. One number to change it everywhere.</summary>
    public const double Strength = 0.25;

    /// <summary>The spread of the strongest blur, in pixels at 96 dpi.</summary>
    private const double FullSpread = 24;

    /// <summary>The picture is blurred at half its size, which is four times less work and looks the same once blurred.</summary>
    private const int Shrink = 2;

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    /// <summary>
    /// What the inside of a window shows now, also where other windows are in front of it. Null if it can't be had.
    /// Windows is asked for the picture it has of the window; where that gives nothing, as it may in a remote session,
    /// the window draws itself into the picture instead. Neither needs effects that Remote Desktop leaves out.
    /// </summary>
    public static Bitmap? Capture(Form window)
    {
        if (!window.IsHandleCreated || !window.Visible || window.WindowState == FormWindowState.Minimized) return null;
        var (bounds, client) = (window.Bounds, window.ClientSize);
        if (client.Width < 2 || client.Height < 2) return null;
        try
        {
            using var whole = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
            var done = false;
            using (var g = Graphics.FromImage(whole))
            {
                var dc = g.GetHdc();
                try { done = PrintWindow(window.Handle, dc, 2); } // PW_RENDERFULLCONTENT
                finally { g.ReleaseHdc(dc); }
            }
            var corner = window.PointToScreen(Point.Empty);
            var inside = Rectangle.Intersect(new Rectangle(corner.X - bounds.X, corner.Y - bounds.Y, client.Width, client.Height), new Rectangle(Point.Empty, whole.Size));
            if (inside.Width < 2 || inside.Height < 2) return null;
            if (!done || Blank(whole, inside)) window.DrawToBitmap(whole, new Rectangle(Point.Empty, whole.Size));
            return whole.Clone(inside, PixelFormat.Format32bppPArgb);
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException) { return null; }
    }

    /// <summary>Nothing was drawn there: every place looked at has the same colour.</summary>
    private static bool Blank(Bitmap picture, Rectangle area)
    {
        var first = picture.GetPixel(area.X, area.Y);
        for (var y = 1; y < 8; y++)
            for (var x = 1; x < 8; x++)
                if (picture.GetPixel(area.X + area.Width * x / 8, area.Y + area.Height * y / 8) != first) return false;
        return true;
    }

    /// <summary>A blurred copy of a picture, at 1/<see cref="Shrink"/> of its size: it is drawn stretched.</summary>
    /// <param name="dpi">Of the window it is for, so the blur looks as strong on every screen.</param>
    public static Bitmap Blurred(Bitmap picture, int dpi)
    {
        var (width, height) = (Math.Max(1, picture.Width / Shrink), Math.Max(1, picture.Height / Shrink));
        var small = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(picture, new Rectangle(0, 0, width, height));
        }
        var radius = (int)Math.Round(Strength * FullSpread * dpi / 96 / Shrink);
        if (radius < 1) return small;

        var data = small.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new int[width * height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            Blur(pixels, width, height, radius);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally { small.UnlockBits(data); }
        return small;
    }

    /// <summary>
    /// A Gaussian blur of 0xRRGGBB pixels, in place: three passes of an even blur each way, which is the same to the eye
    /// and takes the same time whatever the spread.
    /// </summary>
    internal static void Blur(int[] pixels, int width, int height, int radius)
    {
        var other = new int[pixels.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            Even(pixels, other, width, height, radius, 1, width); // along each row
            Even(other, pixels, height, width, radius, width, 1); // along each column
        }
    }

    /// <summary>Each pixel becomes the average of those up to <paramref name="radius"/> before and after it on its line.</summary>
    /// <param name="length">How many pixels a line has.</param>
    /// <param name="lines">How many lines there are.</param>
    /// <param name="step">From a pixel to the next on its line.</param>
    /// <param name="lineStep">From a line to the next.</param>
    private static void Even(int[] from, int[] to, int length, int lines, int radius, int step, int lineStep)
    {
        var span = radius * 2 + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = line * lineStep;
            int At(int i) => from[start + Math.Clamp(i, 0, length - 1) * step]; // the edge goes on beyond itself
            int r = 0, g = 0, b = 0;
            for (var i = -radius; i <= radius; i++)
            {
                var p = At(i);
                r += (p >> 16) & 255;
                g += (p >> 8) & 255;
                b += p & 255;
            }
            for (var i = 0; i < length; i++)
            {
                to[start + i * step] = unchecked((int)0xFF000000) | (r / span << 16) | (g / span << 8) | (b / span);
                var (leaves, enters) = (At(i - radius), At(i + radius + 1));
                r += ((enters >> 16) & 255) - ((leaves >> 16) & 255);
                g += ((enters >> 8) & 255) - ((leaves >> 8) & 255);
                b += (enters & 255) - (leaves & 255);
            }
        }
    }

    /// <summary>
    /// Lies over everything in a window and shows the blurred picture of it. The picture is made once, at the size it is
    /// shown, so when a pop-up is dragged across it only what comes into view is copied from memory: nothing is blurred
    /// or stretched again while the mouse moves.
    /// </summary>
    internal sealed class Cover : Control
    {
        private readonly Bitmap _picture;
        private Bitmap? _shown;

        public Cover(Bitmap picture)
        {
            _picture = picture;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }

        /// <summary>The picture at the size of the cover.</summary>
        private Bitmap Shown()
        {
            if (_shown is { } ready && ready.Size == ClientSize) return ready;
            _shown?.Dispose();
            _shown = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height), PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(_shown);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY); // no pale rim where the picture ends
            g.DrawImage(_picture, new Rectangle(Point.Empty, _shown.Size), 0, 0, _picture.Width, _picture.Height, GraphicsUnit.Pixel, attributes);
            return _shown;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.CompositingMode = CompositingMode.SourceCopy;
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            e.Graphics.DrawImage(Shown(), e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _picture.Dispose();
                _shown?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
