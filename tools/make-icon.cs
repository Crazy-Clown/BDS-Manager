#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:property PublishTrimmed=false
// Generates src/BdsManager/app.ico: an original pixel-art grass-topped dirt block, drawn as an isometric cube.
// Usage (from the repo root):  dotnet run tools/make-icon.cs
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

const int T = 16; // texture resolution
var rng = new Random(20261213); // fixed seed: same icon every run

Color[] grass = [C(0x5B9A3A), C(0x67AA42), C(0x4E8A31), C(0x74B94C), C(0x5FA03C)];
Color[] dirt = [C(0x8A6244), C(0x7B573B), C(0x996E4C), C(0x6B4A32), C(0x8F6747)];
Color Pick(Color[] palette) => palette[rng.Next(palette.Length)];

// Top face: all grass.
var top = new Bitmap(T, T);
for (var y = 0; y < T; y++)
    for (var x = 0; x < T; x++)
        top.SetPixel(x, y, Pick(grass));

// Side face: a grass band along the top edge that hangs down unevenly, dirt below.
var side = new Bitmap(T, T);
for (var x = 0; x < T; x++)
{
    var grassDepth = 2 + rng.Next(3); // 2–4 pixels
    for (var y = 0; y < T; y++)
        side.SetPixel(x, y, y < grassDepth ? Pick(grass) : Pick(dirt));
}

var sizes = new[] { 16, 24, 32, 48, 64, 128, 256 };
var big = RenderCube(256, top, Shade(side, 0.82f), Shade(side, 0.64f));
var pngs = sizes.Select(s => ToPng(s == 256 ? big : Scale(big, s))).ToList();

var output = Path.GetFullPath(Path.Combine("src", "BdsManager", "app.ico"));
using (var ico = new BinaryWriter(File.Create(output)))
{
    ico.Write((ushort)0); ico.Write((ushort)1); ico.Write((ushort)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        var s = sizes[i];
        ico.Write((byte)(s >= 256 ? 0 : s)); ico.Write((byte)(s >= 256 ? 0 : s));
        ico.Write((byte)0); ico.Write((byte)0);
        ico.Write((ushort)1); ico.Write((ushort)32);
        ico.Write(pngs[i].Length); ico.Write(offset);
        offset += pngs[i].Length;
    }
    foreach (var png in pngs) ico.Write(png);
}
big.Save(Path.GetFullPath(Path.Combine("tools", "app-icon-preview.png")), ImageFormat.Png);
Console.WriteLine($"Wrote {output}");

static Color C(int rgb) => Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

static Bitmap Shade(Bitmap source, float factor)
{
    var result = new Bitmap(source.Width, source.Height);
    for (var y = 0; y < source.Height; y++)
        for (var x = 0; x < source.Width; x++)
        {
            var c = source.GetPixel(x, y);
            result.SetPixel(x, y, Color.FromArgb(255, (int)(c.R * factor), (int)(c.G * factor), (int)(c.B * factor)));
        }
    return result;
}

// Isometric cube: top rhombus plus left and right faces, each texture mapped with nearest-neighbour sampling.
static Bitmap RenderCube(int size, Bitmap top, Bitmap left, Bitmap right)
{
    var w = size * 0.86f;                       // cube width
    var h = w / (2 * MathF.Sqrt(3));            // half-height of the top rhombus
    var v = w / MathF.Sqrt(3);                  // height of the vertical edges
    var x0 = (size - w) / 2;
    var y0 = (size - (2 * h + v)) / 2;
    var cx = size / 2f;

    PointF tTop = new(cx, y0), tRight = new(x0 + w, y0 + h), tFront = new(cx, y0 + 2 * h), tLeft = new(x0, y0 + h);
    PointF down = new(0, v);

    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    g.Clear(Color.Transparent);
    g.InterpolationMode = InterpolationMode.NearestNeighbor;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    g.SmoothingMode = SmoothingMode.None;

    void Face(Bitmap tex, PointF topLeft, PointF topRight, PointF bottomLeft)
    {
        g.Transform = new Matrix(new RectangleF(0, 0, T, T), [topLeft, topRight, bottomLeft]);
        g.DrawImage(tex, new RectangleF(0, 0, T, T), new RectangleF(0, 0, T, T), GraphicsUnit.Pixel);
    }

    Face(left, tLeft, tFront, Add(tLeft, down));
    Face(right, tFront, tRight, Add(tFront, down));
    Face(top, tLeft, tTop, tFront);
    g.ResetTransform();

    // Thin dark outline so the block reads well on light and dark taskbars.
    using var pen = new Pen(Color.FromArgb(200, 40, 28, 18), size / 96f) { LineJoin = LineJoin.Round };
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Default;
    g.DrawPolygon(pen, new[] { tTop, tRight, Add(tRight, down), Add(tFront, down), Add(tLeft, down), tLeft });
    return bmp;

    static PointF Add(PointF a, PointF b) => new(a.X + b.X, a.Y + b.Y);
}

static Bitmap Scale(Bitmap source, int size)
{
    var result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(result);
    g.InterpolationMode = size <= 32 ? InterpolationMode.HighQualityBilinear : InterpolationMode.HighQualityBicubic;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.DrawImage(source, new Rectangle(0, 0, size, size));
    return result;
}

static byte[] ToPng(Bitmap bmp)
{
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    return ms.ToArray();
}
