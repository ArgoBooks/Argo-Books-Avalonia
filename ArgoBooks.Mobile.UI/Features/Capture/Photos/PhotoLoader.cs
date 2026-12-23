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
                    while (Order.Count > Keep && Order.TryDequeue(out var old))
                        Cache.Remove(old);
                }
            }
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
