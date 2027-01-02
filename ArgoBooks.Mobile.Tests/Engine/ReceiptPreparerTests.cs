using System.Text;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Mobile.V2.Storage;
using SkiaSharp;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Engine;

public class ReceiptPreparerTests
{
    private static OpAttachment Write(TempFolder temp, string name, byte[] bytes)
    {
        File.WriteAllBytes(Path.Combine(temp.Path, name), bytes);
        return new OpAttachment { File = name, MimeType = OpStore.MimeTypeOf(name) };
    }

    [Theory]
    [InlineData(800, 600, 800, 600)]
    [InlineData(1700, 1000, 1700, 1000)]
    [InlineData(3000, 4000, 1700, 2266)]
    [InlineData(5000, 5000, 1700, 1700)]
    [InlineData(10000, 1000, 6324, 632)]
    public void Photos_are_kept_within_the_short_side_and_pixel_limits_and_never_enlarged(int width, int height, int expectedWidth, int expectedHeight)
    {
        Assert.Equal((expectedWidth, expectedHeight), ReceiptPreparer.TargetSize(width, height));
    }

    [Fact]
    public void A_large_photo_is_shrunk_to_a_jpeg_and_the_original_kept()
    {
        using var temp = new TempFolder();
        var original = Write(temp, "att-1.jpg", Images.Jpeg(2400, 3200));

        var prepared = ReceiptPreparer.Prepare(temp.Path, [original], "0123456789abcdef");

        Assert.Equal("image/jpeg", prepared.MimeType);
        Assert.Equal("receipt-01234567.jpg", prepared.FileName);
        using (var codec = SKCodec.Create(prepared.Path))
        {
            Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
            Assert.Equal(1700, codec.Info.Width);
            Assert.Equal(2266, codec.Info.Height);
        }

        Assert.True(File.Exists(Path.Combine(temp.Path, "att-1.jpg")));
    }

    [Fact]
    public void A_small_upright_jpeg_goes_as_it_is()
    {
        using var temp = new TempFolder();
        var bytes = Images.Jpeg(640, 480);
        var original = Write(temp, "att-1.jpg", bytes);

        var prepared = ReceiptPreparer.Prepare(temp.Path, [original], "op-1");

        Assert.Equal(bytes, File.ReadAllBytes(prepared.Path));
    }

    [Fact]
    public void A_png_becomes_a_jpeg()
    {
        using var temp = new TempFolder();
        using var surface = SKSurface.Create(new SKImageInfo(300, 200));
        surface.Canvas.Clear(SKColors.White);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var original = Write(temp, "att-1.png", png.ToArray());

        var prepared = ReceiptPreparer.Prepare(temp.Path, [original], "op-1");

        Assert.Equal("image/jpeg", prepared.MimeType);
        using var codec = SKCodec.Create(prepared.Path);
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.Equal(300, codec.Info.Width);
    }

    [Fact]
    public void Several_photos_become_one_pdf_and_a_pdf_goes_as_it_is()
    {
        using var temp = new TempFolder();
        var first = Write(temp, "att-1.jpg", Images.Jpeg(400, 600));
        var second = Write(temp, "att-2.jpg", Images.Jpeg(400, 600));
        var document = Write(temp, "att-3.pdf", "%PDF-1.4 receipt"u8.ToArray());

        var combined = ReceiptPreparer.Prepare(temp.Path, [first, second], "op-1");
        var asIs = ReceiptPreparer.Prepare(temp.Path, [document], "op-2");

        Assert.Equal("application/pdf", combined.MimeType);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(combined.Path), 0, 4));
        Assert.Equal(Path.Combine(temp.Path, "att-3.pdf"), asIs.Path);
        Assert.Equal("application/pdf", asIs.MimeType);
    }

    [Fact]
    public void A_file_that_is_not_an_image_this_phone_reads_goes_as_it_was_taken()
    {
        using var temp = new TempFolder();
        var original = Write(temp, "att-1.jpg", "not really a photo"u8.ToArray());

        var prepared = ReceiptPreparer.Prepare(temp.Path, [original], "op-1");

        Assert.Equal(Path.Combine(temp.Path, "att-1.jpg"), prepared.Path);
    }

    [Fact]
    public void A_photo_taken_sideways_is_turned_upright()
    {
        using var temp = new TempFolder();
        using var surface = SKSurface.Create(new SKImageInfo(400, 200));
        surface.Canvas.Clear(SKColors.White);
        using (var paint = new SKPaint { Color = SKColors.Red })
            surface.Canvas.DrawRect(0, 0, 100, 50, paint);
        using var image = surface.Snapshot();
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var original = Write(temp, "att-1.jpg", Images.WithOrientation(jpeg.ToArray(), 6));

        var prepared = ReceiptPreparer.Prepare(temp.Path, [original], "op-1");

        using var upright = SKBitmap.Decode(prepared.Path);
        Assert.Equal(200, upright.Width);
        Assert.Equal(400, upright.Height);
        var corner = upright.GetPixel(175, 25);
        Assert.True(corner.Red > 200 && corner.Green < 80, $"Expected red at the top right, found {corner}.");
        var other = upright.GetPixel(25, 25);
        Assert.True(other.Green > 200, $"Expected white at the top left, found {other}.");
    }

    [Theory]
    [InlineData(SKEncodedOrigin.TopLeft, 0, 0)]
    [InlineData(SKEncodedOrigin.TopRight, 40, 0)]
    [InlineData(SKEncodedOrigin.BottomRight, 40, 30)]
    [InlineData(SKEncodedOrigin.BottomLeft, 0, 30)]
    [InlineData(SKEncodedOrigin.LeftTop, 0, 0)]
    [InlineData(SKEncodedOrigin.RightTop, 30, 0)]
    [InlineData(SKEncodedOrigin.RightBottom, 30, 40)]
    [InlineData(SKEncodedOrigin.LeftBottom, 0, 40)]
    public void Each_camera_orientation_lands_the_stored_corner_where_exif_says(SKEncodedOrigin origin, float x, float y)
    {
        var matrix = ReceiptPreparer.OrientationMatrix(origin, 40, 30, 1, 1);

        var corner = matrix.MapPoint(0, 0);
        Assert.Equal(x, corner.X, 3);
        Assert.Equal(y, corner.Y, 3);

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        Assert.Equal(SKRect.Create(swap ? 30 : 40, swap ? 40 : 30), matrix.MapRect(SKRect.Create(40, 30)));
    }
}
