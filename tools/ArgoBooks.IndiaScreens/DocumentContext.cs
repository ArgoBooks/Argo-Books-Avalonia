using System.Diagnostics;
using ArgoBooks.ViewModels;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ArgoBooks.IndiaScreens;

/// <summary>What a document gets: the sample figures, and a way to save what the app's renderer made as a PDF with a PNG of each page.</summary>
internal sealed class DocumentContext(string outFolder, string name)
{
    // Twice the page's own size, so the PNG stays sharp when someone zooms in to check a figure.
    private const double PngScale = 2;

    public IndiaSampleViewModel Sample { get; } = new();

    /// <summary>The files this document wrote, PDF first.</summary>
    public List<string> Written { get; } = [];

    /// <summary>
    /// Prints invoice HTML, such as <c>InvoiceHtmlRenderer.RenderInvoice</c> makes, to {name}.pdf the way the app's invoice
    /// preview prints it: in Chromium, which is what the app's web view runs on Windows, with the same print styles.
    /// </summary>
    public async Task SaveHtmlAsync(string html)
    {
        Directory.CreateDirectory(outFolder);
        var htmlPath = Path.Combine(outFolder, name + ".html");
        var pdfPath = Path.Combine(outFolder, name + ".pdf");
        await File.WriteAllTextAsync(htmlPath, WithPrintStyles(html));
        await Chromium.PrintAsync(htmlPath, pdfPath);
        File.Delete(htmlPath);
        await SavePagesAsync(pdfPath);
    }

    /// <summary>Saves a PDF one of the app's own renderers made, such as a payslip, as {name}.pdf.</summary>
    public async Task SavePdfAsync(byte[] pdf)
    {
        Directory.CreateDirectory(outFolder);
        var pdfPath = Path.Combine(outFolder, name + ".pdf");
        await File.WriteAllBytesAsync(pdfPath, pdf);
        await SavePagesAsync(pdfPath);
    }

    private async Task SavePagesAsync(string pdfPath)
    {
        Written.Add(pdfPath);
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

    // The same print stylesheet the invoice preview adds before it prints, so the PDF matches what Download PDF saves.
    private static string WithPrintStyles(string html)
    {
        var script = "<script>" + ArgoBooks.Controls.InvoicePreviewControl.PrintStyleScript + "</script>";
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html + script : html.Insert(end, script);
    }

    /// <summary>Microsoft Edge without a window, which prints a page to PDF with the same engine as the app's web view.</summary>
    private static class Chromium
    {
        private static readonly string[] Places =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
        ];

        public static async Task PrintAsync(string htmlPath, string pdfPath)
        {
            var edge = Places.FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("Microsoft Edge is needed to print HTML documents to PDF.");
            // Its own profile folder, so it never touches the person's Edge profile or waits on an Edge window they have open.
            var profile = Path.Combine(Path.GetTempPath(), "argo-india-screens-edge");
            File.Delete(pdfPath);
            var start = new ProcessStartInfo(edge)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var argument in new[]
                     {
                         "--headless", "--disable-gpu", "--no-first-run", "--no-pdf-header-footer", "--run-all-compositor-stages-before-draw",
                         "--virtual-time-budget=5000", $"--user-data-dir={profile}", $"--print-to-pdf={pdfPath}", new Uri(htmlPath).AbsoluteUri,
                     })
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await process.WaitForExitAsync(timeout.Token);
            if (!File.Exists(pdfPath))
                throw new InvalidOperationException($"Edge did not print {htmlPath}: {await process.StandardError.ReadToEndAsync()}");
        }
    }
}
