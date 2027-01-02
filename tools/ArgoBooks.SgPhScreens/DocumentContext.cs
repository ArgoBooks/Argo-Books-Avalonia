using System.Diagnostics;
using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Services;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ArgoBooks.SgPhScreens;

/// <summary>What a document gets: a way to print a page the app's invoice renderer made, saved as a PDF with a PNG of each page.</summary>
internal sealed class DocumentContext(string outFolder, string name)
{
    // Twice the page's own size, so the PNG stays sharp when someone zooms in to check a figure.
    private const double PngScale = 2;

    /// <summary>The files this document wrote, PDF first.</summary>
    public List<string> Written { get; } = [];

    /// <summary>Prints the page the way the app prints it, with the same scripts run on it first, and saves the PDF.</summary>
    public async Task SavePrintedPageAsync(string html)
    {
        var page = html.Insert(html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase),
            "<script>" + PrintScripts.Wrap + PrintScripts.PrintStyle + "</script>");
        var work = Edge.WorkName();
        var pdfPath = Path.Combine(Edge.WorkFolder, work + ".pdf");
        File.Delete(pdfPath);
        await Edge.RunAsync(Edge.WritePage(work, page), "--no-pdf-header-footer", $"--print-to-pdf={pdfPath}");
        await SavePdfAsync(await File.ReadAllBytesAsync(pdfPath));
    }

    public async Task SavePdfAsync(byte[] pdf)
    {
        Directory.CreateDirectory(outFolder);
        var pdfPath = Path.Combine(outFolder, name + ".pdf");
        await File.WriteAllBytesAsync(pdfPath, pdf);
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
}

/// <summary>The scripts the app runs on an invoice page before it prints it, read from the app so the printout matches.</summary>
internal static class PrintScripts
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    public static string Wrap { get; } = (string)typeof(InvoicePdfService).GetField("WrapScript", Any)!.GetRawConstantValue()!;

    public static string PrintStyle { get; } = (string)typeof(InvoicePreviewControl).GetField("PrintStyleScript", Any)!.GetRawConstantValue()!;
}

/// <summary>Edge without a window and with a profile of its own, which draws pages with the same engine as the app's web view.</summary>
internal static class Edge
{
    private static readonly string[] Places =
    [
        @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
    ];

    public static string WorkFolder { get; } = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "sandbox-pages")).FullName;

    private static string Profile => Path.Combine(AppContext.BaseDirectory, "sandbox-edge");

    private static int _pages;

    /// <summary>A short name for a work file, since Edge cannot open a page whose full path runs past 260 characters.</summary>
    public static string WorkName() => "p" + Interlocked.Increment(ref _pages);

    public static string WritePage(string name, string html)
    {
        var path = Path.Combine(WorkFolder, name + ".html");
        File.WriteAllText(path, html);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>Draws a page as a picture the given size in CSS pixels, at the given scale, and returns the PNG's path.</summary>
    public static async Task<string> PictureAsync(string html, int width, int height, double scale)
    {
        var work = WorkName();
        var png = Path.Combine(WorkFolder, work + ".png");
        File.Delete(png);
        await RunAsync(WritePage(work, html), $"--window-size={width},{height}",
            $"--force-device-scale-factor={scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "--hide-scrollbars", $"--screenshot={png}");
        return png;
    }

    public static async Task RunAsync(string url, params string[] options)
    {
        var exe = Places.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("Microsoft Edge was not found, and pages are printed with it.");
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var option in new[]
                 {
                     "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--disable-sync",
                     $"--user-data-dir={Profile}", "--virtual-time-budget=3000"
                 }.Concat(options))
            start.ArgumentList.Add(option);
        start.ArgumentList.Add(url);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Edge did not start.");
        var errors = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Edge did not finish {url} within 90 seconds. {await errors}");
        }
    }
}
