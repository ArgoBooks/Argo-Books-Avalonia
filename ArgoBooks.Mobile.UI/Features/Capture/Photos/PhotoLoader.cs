using ArgoBooks.Core.Services;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace ArgoBooks.Mobile.UI.Features.Capture.Photos;

/// <summary>Opens receipt photos right side up at the size they are shown, off the UI thread, and keeps the last few ready.</summary>
public static class PhotoLoader
{
    private const int Keep = 40;
    private static readonly object Gate = new();
    private static long _bytes;

    /// <summary>How much decoded photo memory is kept, since one full-width receipt page takes 10 MB or more.</summary>
    internal static long Budget { get; set; } = 80L * 1024 * 1024;
    private static readonly Dictionary<(string Path, int Width), Bitmap> Cache = [];
    private static readonly Queue<(string Path, int Width)> Order = new();

    public static Bitmap? Cached(string path, int width)
    {
        lock (Gate)
            return Cache.GetValueOrDefault((path, width));
    }

    public static Task<Bitmap?> LoadAsync(string path, int width) =>
        Cached(path, width) is { } hit ? Task.FromResult<Bitmap?>(hit) : Task.Run(() => Load(path, width));

    /// <summary>Opens one photo now; call it off the UI thread, or before a screen is drawn as the renderer does.</summary>
    public static Bitmap? Load(string path, int width)
    {
        if (Cached(path, width) is { } hit)
            return hit;
        if (ReadingCopy.IsPdf(path) || !File.Exists(path))
            return null;
        try
        {
            var upright = ReceiptImageHelper.ToDisplayable(File.ReadAllBytes(path));
            if (upright is null)
                return null;
            int actual;
            using (var codec = SKCodec.Create(new MemoryStream(upright)))
                actual = codec?.Info.Width ?? width;
            using var stream = new MemoryStream(upright);
            var bitmap = Bitmap.DecodeToWidth(stream, Math.Min(width, actual), BitmapInterpolationMode.HighQuality);
            lock (Gate)
            {
                if (Cache.TryAdd((path, width), bitmap))
                {
                    Order.Enqueue((path, width));
                    _bytes += SizeOf(bitmap);
                    // Dropped photos aren't disposed, because a screen may still be showing them.
                    while ((Order.Count > Keep || _bytes > Budget) && Order.Count > 1 && Order.TryDequeue(out var old))
                    {
                        if (Cache.Remove(old, out var gone))
                            _bytes -= SizeOf(gone);
                    }
                }
            }
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    internal static long SizeOf(Bitmap bitmap) => (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
}
