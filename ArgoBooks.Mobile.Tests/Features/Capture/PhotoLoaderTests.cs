using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI.Features.Capture.Photos;
using SkiaSharp;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

[Collection(PhoneUi.Name)]
public class PhotoLoaderTests
{
    private static string Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 80);
        var folder = Path.Combine(Path.GetTempPath(), "argo-capture-tests", "photos", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "page.jpg");
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void ThePhotosKeptStayWithinTheMemoryBudget()
    {
        var before = PhotoLoader.Budget;
        try
        {
            var photos = Enumerable.Range(0, 3).Select(_ => Jpeg(300, 400)).ToList();
            var first = PhotoLoader.Load(photos[0], 300);
            Assert.NotNull(first);
            PhotoLoader.Budget = 2 * PhotoLoader.SizeOf(first);

            PhotoLoader.Load(photos[1], 300);
            PhotoLoader.Load(photos[2], 300);

            Assert.Null(PhotoLoader.Cached(photos[0], 300));
            Assert.NotNull(PhotoLoader.Cached(photos[2], 300));
        }
        finally
        {
            PhotoLoader.Budget = before;
        }
    }
}
