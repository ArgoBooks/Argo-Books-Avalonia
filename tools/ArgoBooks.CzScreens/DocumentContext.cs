using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ArgoBooks.CzScreens;

/// <summary>What a document gets: a way to save what the app's renderer made as a PNG of each page, keeping the PDF in the work folder.</summary>
internal sealed class DocumentContext(string outFolder, string name, string pdfFolder)
{
    // Twice the page's own size, so the PNG stays sharp when someone zooms in to check a figure.
    private const double PngScale = 2;

    /// <summary>The pictures this document wrote.</summary>
    public List<string> Written { get; } = [];

    /// <summary>Saves a PDF one of the app's own renderers made, such as an invoice, as {name}.png.</summary>
    public async Task SavePdfAsync(byte[] pdf)
    {
        Directory.CreateDirectory(outFolder);
        Directory.CreateDirectory(pdfFolder);
        var pdfPath = Path.Combine(pdfFolder, name + ".pdf");
        await File.WriteAllBytesAsync(pdfPath, pdf);

        var file = await StorageFile.GetFileFromPathAsync(pdfPath);
        var document = await PdfDocument.LoadFromFileAsync(file);
        for (uint i = 0; i < document.PageCount; i++)
        {
            using var page = document.GetPage(i);
            using var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Round(page.Size.Width * PngScale),
                BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,
            });
            var pngPath = Path.Combine(outFolder, i == 0 ? name + ".png" : $"{name}-page{i + 1}.png");
            await using (var png = File.Create(pngPath))
                await stream.AsStreamForRead().CopyToAsync(png);
            Written.Add(pngPath);
        }
    }
}
