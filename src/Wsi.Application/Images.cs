namespace Wsi.Application;

/// <summary>Size of an image after EXIF orientation and whether it carries an alpha channel.</summary>
public readonly record struct ImageInfo(int Width, int Height, bool HasAlpha);

/// <summary>One generated thumbnail: the requested bounding size, the file produced in the work directory and its extension (<c>jpg</c> or <c>png</c>).</summary>
public sealed record ThumbnailFile(int Size, string Path, string Extension);

/// <summary>The input file cannot be turned into a thumbnail: not an image, unsupported format, undecodable or larger than the pixel limit (IMG-3).</summary>
public sealed class UnsupportedImageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The image tooling failed independently of the input: library missing, timeout, resource failure (IMG-3, IMG-6).</summary>
public sealed class ImageToolException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Image decoding port (IMG-2); infrastructure provides the implementation.</summary>
public interface IImageProcessor
{
    /// <summary>Reads only the header. Width and height are after EXIF orientation. Throws <see cref="UnsupportedImageException"/> before any pixel is decoded when the image exceeds the pixel limit.</summary>
    Task<ImageInfo> ProbeAsync(string path, CancellationToken ct);

    /// <summary>
    /// Generates one thumbnail per size (bounding square, never enlarged, aspect ratio kept; JPEG, or PNG when the source has alpha)
    /// into <paramref name="workDir"/> and returns the produced files. On failure nothing is left behind.
    /// </summary>
    Task<IReadOnlyList<ThumbnailFile>> MakeThumbnailsAsync(string path, string workDir, Guid id, IReadOnlyList<int> sizes, CancellationToken ct);
}
