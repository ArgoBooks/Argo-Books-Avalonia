using System.Text;
using ArgoBooks.Core.Services;
using SkiaSharp;

namespace ArgoBooks.Mobile.UI.Features.Capture.Reading;

/// <summary>The copy of a receipt sent for reading: one JPEG, one PDF of several pages, or the PDF as it came. The saved files are never changed.</summary>
public static class ReadingCopy
{
    /// <summary>About 200 dpi for a letter or A4 page, which reads well and keeps uploads near a megabyte.</summary>
    public const int MaxShortSide = 1700;

    public const int MaxPixels = 4_000_000;

    public const int JpegQuality = 85;

    /// <summary>Scans whose short side is under this many pixels read poorly, which some phones produce for long receipts.</summary>
    public const int SmallShortSide = 1000;

    public static Task<(byte[] Bytes, string FileName, bool IsPdf)?> MakeAsync(IReadOnlyList<string> files, CancellationToken ct = default) =>
        Task.Run<(byte[] Bytes, string FileName, bool IsPdf)?>(() =>
        {
            if (files.Count == 0)
                return null;
            if (files.Count == 1 && IsPdf(files[0]))
                return (File.ReadAllBytes(files[0]), "receipt.pdf", true);

            var pages = new List<SKBitmap>();
            try
            {
                foreach (var file in files.Where(f => !IsPdf(f)))
                {
                    ct.ThrowIfCancellationRequested();
                    if (Decode(File.ReadAllBytes(file)) is { } page)
                        pages.Add(page);
                }
                if (pages.Count == 0)
                    return null;
                if (pages.Count == 1)
                {
                    using var image = SKImage.FromBitmap(pages[0]);
                    using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
                    return (data.ToArray(), "receipt.jpg", false);
                }
                return (CombineAsPdf(pages), "receipt.pdf", true);
            }
            finally
            {
                foreach (var page in pages)
                    page.Dispose();
            }
        }, ct);

    public static bool IsPdf(string path) => path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>The shorter side of a photo in pixels, or null when it isn't a picture this phone can open.</summary>
    public static int? ShortSide(string path)
    {
        try
        {
            using var codec = SKCodec.Create(path);
            return codec is null ? null : Math.Min(codec.Info.Width, codec.Info.Height);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>True when a PDF is locked with a password, which the reader can't open.</summary>
    public static bool IsLockedPdf(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            return IsPdf(path) && Encoding.Latin1.GetString(bytes).Contains("/Encrypt", StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Decodes a photo right side up and no larger than the reading size; HEIC photos go through the HEIF decoder.</summary>
    public static SKBitmap? Decode(byte[] bytes)
    {
        var upright = ReceiptImageHelper.ToDisplayable(bytes);
        if (upright is null)
            return null;
        using var codec = SKCodec.Create(new MemoryStream(upright));
        if (codec is null)
            return null;
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        var scale = Math.Min(1.0, Math.Min((double)MaxShortSide / Math.Min(width, height), Math.Sqrt((double)MaxPixels / ((double)width * height))));
        using var full = SKBitmap.Decode(codec);
        if (full is null)
            return null;
        if (scale >= 1.0)
            return full.Copy();
        var size = new SKImageInfo(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        return full.Resize(size, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    private static byte[] CombineAsPdf(IReadOnlyList<SKBitmap> pages)
    {
        // Pages are laid out at 150 dpi, so a 1700 pixel page comes out about letter width.
        const float pointsPerPixel = 72f / 150f;
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        {
            foreach (var page in pages)
            {
                var canvas = document.BeginPage(page.Width * pointsPerPixel, page.Height * pointsPerPixel);
                canvas.Scale(pointsPerPixel);
                canvas.DrawBitmap(page, 0, 0);
                document.EndPage();
            }
            document.Close();
        }
        return stream.ToArray();
    }
}
