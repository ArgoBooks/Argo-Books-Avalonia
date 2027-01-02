using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Mobile.V2.Storage;
using SkiaSharp;

namespace ArgoBooks.Shared.Mobile.V2.Engine;

// The file sent with an op, made from the originals kept in its folder.
internal sealed record PreparedReceipt(string Path, string FileName, string MimeType, long Length);

// Shrinks receipt photos before they are sealed: upright, at most about 4 megapixels and 1700 px on the short side, JPEG quality 85.
internal static class ReceiptPreparer
{
    public const int MaxShortSide = 1700;
    public const long MaxPixels = 4_000_000;
    public const int JpegQuality = 85;
    public const string PreparedPrefix = "send.";

    // Pages of a combined PDF at 150 dpi, so a receipt prints near its real size.
    private const float PointsPerPixel = 72f / 150f;

    // One photo becomes a JPEG, several become one PDF with a page each, and a PDF goes as it is.
    public static PreparedReceipt Prepare(string folder, IReadOnlyList<OpAttachment> attachments, string opId)
    {
        if (attachments.Count == 0)
            throw new ArgumentException("There is nothing to prepare.", nameof(attachments));

        var paths = attachments.Select(a => Path.Combine(folder, a.File)).ToList();
        foreach (var path in paths)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("A photo for this item is missing.", path);
        }

        var stem = "receipt-" + (opId.Length > 8 ? opId[..8] : opId);
        if (attachments.Count == 1 && IsPdf(attachments[0]))
            return new PreparedReceipt(paths[0], stem + ".pdf", "application/pdf", new FileInfo(paths[0]).Length);

        if (attachments.Count == 1)
        {
            var original = File.ReadAllBytes(paths[0]);
            var jpeg = ToJpeg(original);
            if (jpeg == null)
            {
                // Not an image this phone can read, so the computer gets the file as it was taken.
                var extension = Path.GetExtension(attachments[0].File);
                return new PreparedReceipt(paths[0], stem + extension, attachments[0].MimeType, original.LongLength);
            }

            var target = Path.Combine(folder, PreparedPrefix + "jpg");
            AtomicFile.Write(target, jpeg);
            return new PreparedReceipt(target, stem + ".jpg", "image/jpeg", jpeg.LongLength);
        }

        var pages = new List<byte[]>(paths.Count);
        for (var i = 0; i < paths.Count; i++)
        {
            if (IsPdf(paths[i]))
                throw new InvalidDataException("A PDF can't be combined with other pages.");
            pages.Add(ToJpeg(File.ReadAllBytes(paths[i])) ?? throw new UnreadablePageException(i + 1));
        }

        var pdf = CombineAsPdf(pages);
        var pdfPath = Path.Combine(folder, PreparedPrefix + "pdf");
        AtomicFile.Write(pdfPath, pdf);
        return new PreparedReceipt(pdfPath, stem + ".pdf", "application/pdf", pdf.LongLength);
    }

    // Names the originals the prepared file was made from, so an edited item never sends a stale one.
    public static string Fingerprint(string folder, IReadOnlyList<OpAttachment> attachments) =>
        "v1|" + string.Join("|", attachments.Select(a =>
        {
            var info = new FileInfo(Path.Combine(folder, a.File));
            return info.Exists ? $"{a.File}:{info.Length}:{info.LastWriteTimeUtc.Ticks}" : a.File + ":missing";
        }));

    public static bool IsPdf(OpAttachment attachment) =>
        attachment.MimeType == "application/pdf" || IsPdf(attachment.File);

    public static bool IsPdf(string path) => Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    // The photo upright and within the limits as JPEG, or null when it isn't an image this phone can read.
    public static byte[]? ToJpeg(byte[] bytes) => ToJpeg(bytes, allowAsIs: true);

    public static (int Width, int Height) TargetSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return (Math.Max(width, 1), Math.Max(height, 1));

        var scale = 1.0;
        var shortSide = Math.Min(width, height);
        if (shortSide > MaxShortSide)
            scale = (double)MaxShortSide / shortSide;
        var pixels = (double)width * height;
        if (pixels * scale * scale > MaxPixels)
            scale = Math.Min(scale, Math.Sqrt(MaxPixels / pixels));
        if (scale >= 1)
            return (width, height);
        return (Math.Max(1, (int)Math.Floor(width * scale)), Math.Max(1, (int)Math.Floor(height * scale)));
    }

    private static byte[]? ToJpeg(byte[] bytes, bool allowAsIs)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null)
        {
            var converted = TryHeif(bytes);
            return converted == null ? null : ToJpeg(converted, allowAsIs: false);
        }

        var origin = codec.EncodedOrigin;
        var stored = codec.Info;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var orientedWidth = swap ? stored.Height : stored.Width;
        var orientedHeight = swap ? stored.Width : stored.Height;
        var (targetWidth, targetHeight) = TargetSize(orientedWidth, orientedHeight);

        // An upright JPEG already within the limits goes as it is, since encoding it again only loses detail.
        if (allowAsIs && targetWidth == orientedWidth && targetHeight == orientedHeight && origin == SKEncodedOrigin.TopLeft
            && codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
            return bytes;

        // Decoding at a smaller size where the codec allows saves the memory a full-size 48 MP photo would take.
        var decodeSize = new SKSizeI(stored.Width, stored.Height);
        var scaled = codec.GetScaledDimensions((float)targetWidth / orientedWidth);
        var neededWidth = swap ? targetHeight : targetWidth;
        var neededHeight = swap ? targetWidth : targetHeight;
        if (scaled.Width >= neededWidth && scaled.Height >= neededHeight && scaled.Width <= stored.Width)
            decodeSize = scaled;

        var decodeInfo = new SKImageInfo(decodeSize.Width, decodeSize.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul);
        using var bitmap = SKBitmap.Decode(codec, decodeInfo) ?? SKBitmap.Decode(bytes);
        if (bitmap == null)
            return null;

        using var surface = SKSurface.Create(new SKImageInfo(targetWidth, targetHeight, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        if (surface == null)
            return null;

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        var scaleX = (float)targetWidth / (swap ? bitmap.Height : bitmap.Width);
        var scaleY = (float)targetHeight / (swap ? bitmap.Width : bitmap.Height);
        canvas.SetMatrix(OrientationMatrix(origin, bitmap.Width, bitmap.Height, scaleX, scaleY));
        using (var image = SKImage.FromBitmap(bitmap))
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
        canvas.Flush();

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return encoded?.ToArray();
    }

    // Maps the stored pixels onto the upright, scaled output for each EXIF orientation.
    internal static SKMatrix OrientationMatrix(SKEncodedOrigin origin, int width, int height, float sx, float sy) => origin switch
    {
        SKEncodedOrigin.TopRight => Matrix(-sx, 0, sx * width, 0, sy, 0),
        SKEncodedOrigin.BottomRight => Matrix(-sx, 0, sx * width, 0, -sy, sy * height),
        SKEncodedOrigin.BottomLeft => Matrix(sx, 0, 0, 0, -sy, sy * height),
        SKEncodedOrigin.LeftTop => Matrix(0, sx, 0, sy, 0, 0),
        SKEncodedOrigin.RightTop => Matrix(0, -sx, sx * height, sy, 0, 0),
        SKEncodedOrigin.RightBottom => Matrix(0, -sx, sx * height, -sy, 0, sy * width),
        SKEncodedOrigin.LeftBottom => Matrix(0, sx, 0, -sy, 0, sy * width),
        _ => Matrix(sx, 0, 0, 0, sy, 0)
    };

    private static SKMatrix Matrix(float scaleX, float skewX, float transX, float skewY, float scaleY, float transY) =>
        new(scaleX, skewX, transX, skewY, scaleY, transY, 0, 0, 1);

    private static byte[] CombineAsPdf(IReadOnlyList<byte[]> jpegPages)
    {
        using var output = new MemoryStream();
        var metadata = SKDocumentPdfMetadata.Default;
        metadata.Producer = "Argo Books";
        metadata.EncodingQuality = JpegQuality;
        using (var document = SKDocument.CreatePdf(output, metadata))
        {
            foreach (var page in jpegPages)
            {
                using var image = SKImage.FromEncodedData(page) ?? throw new InvalidDataException("A page can't be read.");
                var width = image.Width * PointsPerPixel;
                var height = image.Height * PointsPerPixel;
                var canvas = document.BeginPage(width, height);
                canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), null);
                document.EndPage();
            }

            document.Close();
        }

        return output.ToArray();
    }

    private static byte[]? TryHeif(byte[] bytes)
    {
        try
        {
            return HeifImageDecoder.TryConvertToJpeg(bytes, JpegQuality);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException
                                       or BadImageFormatException or InvalidOperationException)
        {
            // The HEIF library isn't on every phone, and without it the photo goes as it was taken.
            return null;
        }
    }
}

// A page of a receipt that this phone can't open as an image, counted from 1.
internal sealed class UnreadablePageException(int page) : IOException($"Page {page} of this receipt can't be read.")
{
    public int Page { get; } = page;
}
