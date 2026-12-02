using NetVips;

// Generates the small test fixtures with NetVips (the same library the server uses). Not part of the product (R-0).
// Requires libvips: on Windows the NetVips.Native.win-x64 package is restored automatically; on Linux use libvips 8.18 (the Docker image builds it, see Dockerfile).
if (!ModuleInitializer.VipsInitialized)
{
    Console.Error.WriteLine($"libvips is not available: {ModuleInitializer.Exception?.Message}");
    return 1;
}

string root = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "Wsi.Tests", "assets", "images"));
Directory.CreateDirectory(root);

const int W = 400, H = 300;
byte[] rgb = new byte[W * H * 3];
byte[] rgbaAlpha = new byte[W * H * 4];
for (int y = 0; y < H; y++)
{
    for (int x = 0; x < W; x++)
    {
        int i = y * W + x;
        rgb[i * 3] = (byte)(x % 256); rgb[i * 3 + 1] = (byte)(y % 256); rgb[i * 3 + 2] = 120;
        rgbaAlpha[i * 4] = (byte)(x % 256); rgbaAlpha[i * 4 + 1] = (byte)(y % 256); rgbaAlpha[i * 4 + 2] = 120; rgbaAlpha[i * 4 + 3] = (byte)((x + y) % 256);
    }
}

using (Image gradient = Image.NewFromMemory(rgb, W, H, 3, Enums.BandFormat.Uchar))
{
    foreach (int orientation in new[] { 1, 3, 6, 8 })
    {
        using Image tagged = gradient.Mutate(m => m.Set(GValue.GIntType, "orientation", orientation));
        tagged.Jpegsave(Path.Combine(root, $"exif-orient-{orientation}.jpg"), q: 90, keep: Enums.ForeignKeep.Exif);
    }
    gradient.Webpsave(Path.Combine(root, "plain.webp"));
}

using (Image opaque = Image.NewFromMemory(rgb, W, H, 3, Enums.BandFormat.Uchar)) opaque.Pngsave(Path.Combine(root, "opaque.png"));
using (Image alpha = Image.NewFromMemory(rgbaAlpha, W, H, 4, Enums.BandFormat.Uchar)) alpha.Pngsave(Path.Combine(root, "alpha.png"));

// BMP: libvips cannot write BMP, so a plain 24-bit 80x60 black bitmap is written by hand.
using (FileStream bmp = File.Create(Path.Combine(root, "plain.bmp")))
using (BinaryWriter w = new(bmp))
{
    const int bw = 80, bh = 60, pixelBytes = bw * 3 * bh;
    w.Write((byte)'B'); w.Write((byte)'M'); w.Write(54 + pixelBytes); w.Write(0); w.Write(54);
    w.Write(40); w.Write(bw); w.Write(bh); w.Write((short)1); w.Write((short)24); w.Write(0); w.Write(pixelBytes); w.Write(2835); w.Write(2835); w.Write(0); w.Write(0);
    w.Write(new byte[pixelBytes]);
}

// Animated GIF: three 80x60 frames stacked vertically with page-height = 60.
byte[] Solid(byte r, byte g, byte b, byte a)
{
    byte[] px = new byte[80 * 60 * 4];
    for (int i = 0; i < 80 * 60; i++) { px[i * 4] = r; px[i * 4 + 1] = g; px[i * 4 + 2] = b; px[i * 4 + 3] = a; }
    return px;
}
byte[] f1 = Solid(0, 0, 0, 0), f2 = Solid(200, 50, 50, 255), f3 = Solid(50, 200, 50, 255);
using (Image a = Image.NewFromMemory(f1, 80, 60, 4, Enums.BandFormat.Uchar))
using (Image b = Image.NewFromMemory(f2, 80, 60, 4, Enums.BandFormat.Uchar))
using (Image c = Image.NewFromMemory(f3, 80, 60, 4, Enums.BandFormat.Uchar))
using (Image strip = Image.Arrayjoin([a, b, c], across: 1))
using (Image paged = strip.Mutate(m => m.Set(GValue.GIntType, "page-height", 60)))
    paged.Gifsave(Path.Combine(root, "animated.gif"));

byte[] pixel = [0, 0, 0, 0];
using (Image tiny = Image.NewFromMemory(pixel, 1, 1, 4, Enums.BandFormat.Uchar)) tiny.Pngsave(Path.Combine(root, "tiny-1x1.png"));

byte[] jpeg = await File.ReadAllBytesAsync(Path.Combine(root, "exif-orient-1.jpg"));
await File.WriteAllBytesAsync(Path.Combine(root, "corrupt.jpg"), jpeg[..Math.Min(jpeg.Length / 2, 3000)]);
await File.WriteAllTextAsync(Path.Combine(root, "not-an-image.jpg"), "Це текст, а не зображення.");

Console.WriteLine($"Generated image fixtures in {root}");
return 0;
