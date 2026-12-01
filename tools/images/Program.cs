using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

string root = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "Wsi.Tests", "assets", "images"));
Directory.CreateDirectory(root);

using (Image<Rgba32> image = new(400, 300))
{
    image.ProcessPixelRows(accessor =>
    {
        for (int y = 0; y < accessor.Height; y++)
        {
            Span<Rgba32> row = accessor.GetRowSpan(y);
            for (int x = 0; x < row.Length; x++)
                row[x] = new Rgba32((byte)(x % 256), (byte)(y % 256), 120, 255);
        }
    });

    foreach (ushort orientation in new ushort[] { 1, 3, 6, 8 })
    {
        using Image<Rgba32> copy = image.Clone();
        SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifProfile exif = new();
        exif.SetValue(SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifTag.Orientation, orientation);
        copy.Metadata.ExifProfile = exif;
        copy.SaveAsJpeg(Path.Combine(root, $"exif-orient-{orientation}.jpg"));
    }

    using (Image<Rgba32> alpha = image.Clone())
    {
        alpha.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++) row[x].A = (byte)((x + y) % 256);
            }
        });
        alpha.SaveAsPng(Path.Combine(root, "alpha.png"));
    }

    image.SaveAsPng(Path.Combine(root, "opaque.png"));
    image.SaveAsWebp(Path.Combine(root, "plain.webp"));

    using (Image<Rgba32> bmp = new(80, 60))
    {
        bmp.SaveAsBmp(Path.Combine(root, "plain.bmp"));
    }

    using (Image<Rgba32> gif = new(80, 60))
    {
        using (Image<Rgba32> frame2 = new(80, 60, new Rgba32(200, 50, 50, 255)))
        using (Image<Rgba32> frame3 = new(80, 60, new Rgba32(50, 200, 50, 255)))
        {
            gif.Frames.AddFrame(frame2.Frames.RootFrame);
            gif.Frames.AddFrame(frame3.Frames.RootFrame);
        }
        gif.SaveAsGif(Path.Combine(root, "animated.gif"));
    }

    using (Image<Rgba32> tiny = new(1, 1))
    {
        tiny.SaveAsPng(Path.Combine(root, "tiny-1x1.png"));
    }
}

byte[] jpeg = await File.ReadAllBytesAsync(Path.Combine(root, "exif-orient-1.jpg"));
await File.WriteAllBytesAsync(Path.Combine(root, "corrupt.jpg"), jpeg[..Math.Min(jpeg.Length / 2, 3000)]);
await File.WriteAllTextAsync(Path.Combine(root, "not-an-image.jpg"), "Це текст, а не зображення.");

Console.WriteLine($"Generated image fixtures in {root}");
