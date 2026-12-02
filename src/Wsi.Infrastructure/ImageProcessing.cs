using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wsi.Application;
using VipsCache = NetVips.Cache;
using VipsEnums = NetVips.Enums;
using VipsException = NetVips.VipsException;
using VipsImage = NetVips.Image;
using VipsModule = NetVips.ModuleInitializer;
using VipsOperation = NetVips.Operation;
using VipsRuntime = NetVips.NetVips;

namespace Wsi.Infrastructure;

/// <summary>
/// Image metadata and thumbnails through NetVips (libvips binding), IMG-2. All calls are serialised (one image at a time).
/// The decoder runs inside the API process: a time limit and a pixel limit are enforced, but a native crash of libvips is not isolated.
/// </summary>
public sealed class NetVipsImageProcessor(ILogger<NetVipsImageProcessor> log) : IImageProcessor, IDisposable
{
    /// <summary>Largest accepted image (width x height). 50 MP phone photos pass; the 900 MP PNG bomb of the corpus is rejected from its header (measurements 6.3.3 and 6.3.6).</summary>
    public const long MaxPixels = 60_000_000;
    /// <summary>Time limit of one thumbnail call.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(60);
    /// <summary>JPEG quality of thumbnails.</summary>
    public const int JpegQuality = 82;
    private const int MinLibvipsMajor = 8;
    private const int MinLibvipsMinor = 15;

    // Loaders that stay enabled; every other "untrusted" libvips loader (PDF, SVG, OpenSlide, ...) is blocked.
    // ImageMagick is allowed on purpose: libvips has no native BMP loader (BMP goes through magickload).
    private static readonly string[] AllowedLoaders =
    [
        "VipsForeignLoadJpeg", "VipsForeignLoadPng", "VipsForeignLoadWebp", "VipsForeignLoadNsgif", "VipsForeignLoadGif",
        "VipsForeignLoadHeif", "VipsForeignLoadMagick", "VipsForeignLoadMagick7",
    ];

    private static readonly object InitLock = new();
    private static bool _initialized;
    private static Exception? _initFailure;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public void Dispose() => _gate.Dispose();

    /// <summary>Loads libvips and applies the runtime settings. Returns the failure instead of throwing; used for the start-up log.</summary>
    public Exception? CheckAvailability()
    {
        try { EnsureReady(); return null; }
        catch (ImageToolException ex) { return ex; }
    }

    public async Task<ImageInfo> ProbeAsync(string path, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { return await Task.Run(() => ProbeCore(path), ct); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<ThumbnailFile>> MakeThumbnailsAsync(string path, string workDir, Guid id, IReadOnlyList<int> sizes, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { return await Task.Run(() => MakeCore(path, workDir, id, sizes, ct), ct); }
        finally { _gate.Release(); }
    }

    private ImageInfo ProbeCore(string path)
    {
        EnsureReady();
        try
        {
            using VipsImage header = VipsImage.NewFromFile(path);
            return Describe(header);
        }
        catch (VipsException ex)
        {
            throw new UnsupportedImageException($"libvips cannot read the image: {FirstLine(ex.Message)}", ex);
        }
    }

    private List<ThumbnailFile> MakeCore(string path, string workDir, Guid id, IReadOnlyList<int> sizes, CancellationToken ct)
    {
        EnsureReady();
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CallTimeout);
        List<ThumbnailFile> made = [];
        bool done = false;
        try
        {
            // The pixel limit is checked from the header, before any pixel is decoded.
            using (VipsImage header = VipsImage.NewFromFile(path)) _ = Describe(header);

            foreach (int bound in sizes)
            {
                limit.Token.ThrowIfCancellationRequested();
                // Thumbnail applies EXIF orientation, shrinks on load where the format allows and never enlarges (Size.Down).
                using VipsImage thumb = VipsImage.Thumbnail(path, bound, height: bound, size: VipsEnums.Size.Down);
                // Evaluation is cancelled (image is "killed") as soon as the time limit or the caller's token fires.
                thumb.SetProgress(NoProgress.Instance, limit.Token);
                bool alpha = thumb.HasAlpha();
                byte[] bytes = alpha
                    ? thumb.PngsaveBuffer(compression: 6, keep: VipsEnums.ForeignKeep.None)
                    : thumb.JpegsaveBuffer(q: JpegQuality, keep: VipsEnums.ForeignKeep.None);
                string ext = alpha ? "png" : "jpg";
                string file = Path.Combine(workDir, $"{id:N}_{bound}.{Guid.NewGuid():N}.thumb");
                File.WriteAllBytes(file, bytes);
                made.Add(new ThumbnailFile(bound, file, ext));
            }
            done = true;
            return made;
        }
        catch (VipsException ex)
        {
            ct.ThrowIfCancellationRequested();
            if (limit.IsCancellationRequested) throw new ImageToolException($"Image processing exceeded the {CallTimeout.TotalSeconds:0} s limit", ex);
            throw new UnsupportedImageException($"libvips cannot process the image: {FirstLine(ex.Message)}", ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ImageToolException($"Image processing exceeded the {CallTimeout.TotalSeconds:0} s limit", ex);
        }
        finally
        {
            if (!done)
                foreach (ThumbnailFile t in made)
                    try { File.Delete(t.Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static ImageInfo Describe(VipsImage image)
    {
        if ((long)image.Width * image.Height > MaxPixels)
            throw new UnsupportedImageException($"Image is too large: {image.Width}x{image.Height} px exceeds the limit of {MaxPixels} px");
        // Autorot is lazy: it builds the rotation pipeline without decoding pixels.
        using VipsImage upright = image.Autorot();
        return new ImageInfo(upright.Width, upright.Height, image.HasAlpha());
    }

    private static string FirstLine(string message)
    {
        string trimmed = message.Trim();
        int nl = trimmed.IndexOf('\n');
        return nl < 0 ? trimmed : trimmed[..nl].TrimEnd();
    }

    private void EnsureReady()
    {
        lock (InitLock)
        {
            if (!_initialized)
            {
                _initialized = true;
                _initFailure = Initialize();
            }
            if (_initFailure is not null) throw new ImageToolException($"libvips is not available: {_initFailure.Message}", _initFailure);
        }
    }

    private Exception? Initialize()
    {
        try
        {
            // Touching NetVips loads its assembly, whose module initializer binds and initialises libvips.
            if (!VipsModule.VipsInitialized) return VipsModule.Exception ?? new InvalidOperationException("libvips initialisation failed");
            if (!VipsRuntime.AtLeastLibvips(MinLibvipsMajor, MinLibvipsMinor))
                return new NotSupportedException($"libvips {VipsRuntime.Version(0)}.{VipsRuntime.Version(1)}.{VipsRuntime.Version(2)} is too old; {MinLibvipsMajor}.{MinLibvipsMinor} or newer is required");

            // Nothing is worth caching: every blob is processed once.
            VipsCache.Max = 0;
            VipsCache.MaxMem = 0;
            VipsCache.MaxFiles = 0;
            // One worker thread per image keeps the memory peak small on the home server.
            VipsRuntime.Concurrency = 1;
            VipsRuntime.BlockUntrusted = true;
            foreach (string loader in AllowedLoaders) VipsOperation.Block(loader, false);

            log.LogInformation("libvips {Major}.{Minor}.{Patch} ready (pixel limit {MaxPixels}, time limit {TimeoutSeconds} s, concurrency {Concurrency}, HEIF loader: {Heif})",
                VipsRuntime.Version(0), VipsRuntime.Version(1), VipsRuntime.Version(2), MaxPixels, CallTimeout.TotalSeconds, VipsRuntime.Concurrency,
                VipsRuntime.TypeFind("VipsOperation", "heifload") != IntPtr.Zero ? "present" : "absent");
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException or VipsException)
        {
            return ex;
        }
    }

    private sealed class NoProgress : IProgress<int>
    {
        public static readonly NoProgress Instance = new();
        public void Report(int value) { }
    }
}

/// <summary>Logs at start-up whether libvips can be used; a missing library does not stop the server, image jobs fail explicitly instead (IMG-6).</summary>
public sealed class ImageToolchainCheck(NetVipsImageProcessor images, ILogger<ImageToolchainCheck> log) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        Exception? failure = images.CheckAvailability();
        if (failure is not null) log.LogError(failure, "Image processing is unavailable: attachment thumbnails will fail until libvips is installed");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
