using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Utilities;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace ArgoBooks.Services;

/// <summary>Prints an invoice to a PDF without showing it, by laying the page out in a web view kept off the screen.</summary>
public static class InvoicePdfService
{
    // The preview's print style is written for the paper inside its zoom wrapper, so the page is put in one before printing.
    private const string WrapScript = """
(function(){
    if (document.getElementById('__zoomWrapper')) return;
    var w = document.createElement('div');
    w.id = '__zoomWrapper';
    while (document.body.firstChild) w.appendChild(document.body.firstChild);
    document.body.appendChild(w);
})();
""";

    /// <summary>The folder a shared invoice's PDF is saved to, for the owner to drag into a chat: the Downloads folder the system knows, or the usual one when it already exists, or null.</summary>
    public static string? DownloadsFolder(string? known, string usual) =>
        !string.IsNullOrEmpty(known) && Directory.Exists(known) ? known
        : Directory.Exists(usual) ? usual
        : null;

    /// <summary>The invoice's PDF named by its company, its id and its customer, since every company's first invoice can have the same number.</summary>
    public static string FileName(Invoice invoice, CompanyData data)
    {
        var parts = new[] { data.Settings.Company.Name, string.IsNullOrWhiteSpace(invoice.Id) ? "Invoice" : invoice.Id, data.GetCustomer(invoice.CustomerId)?.Name }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => SafeFileName.Create(p!.Trim(), "Invoice"));
        return string.Join(" - ", parts).TrimEnd('.') + ".pdf";
    }

    private static async Task<string?> KnownDownloadsAsync()
    {
        try
        {
            var storage = App.DesktopMainWindow?.StorageProvider;
            var folder = storage == null ? null : await storage.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads);
            return folder?.TryGetLocalPath();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "Invoice.SharePdfFolder");
            return null;
        }
    }

    /// <summary>Saves the invoice as a PDF in the Downloads folder and returns where, or null when it could not be printed or saved.</summary>
    public static async Task<string?> SaveToDownloadsAsync(Invoice invoice, CompanyData data)
    {
        try
        {
            var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
                .RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, data), data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency),
                    freePlanLine: !App.HasPremiumFeatures);
            // An issued Peruvian or Chilean invoice goes as its Spanish legal copy, with SUNAT's QR code or the SII's timbre.
            await using var pdf = PeruChilePrint.ForInvoice(data, invoice) is { } legal
                ? new MemoryStream(legal)
                : await Dispatcher.UIThread.InvokeAsync(() => PrintAsync(html));
            if (pdf == null)
                return null;

            var known = await Dispatcher.UIThread.InvokeAsync(KnownDownloadsAsync);
            var folder = DownloadsFolder(known, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            if (folder == null)
                return null;
            var path = UnusedPath.ForFile(Path.Combine(folder, FileName(invoice, data)));
            await using var file = FileAccessHelper.Create(path, useAsync: true);
            await pdf.CopyToAsync(file);
            return path;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "Invoice.SharePdf");
            return null;
        }
    }

    /// <summary>Prints a rendered page to PDF bytes, or null where it could not be printed.</summary>
    public static async Task<byte[]?> PdfAsync(string html)
    {
        try
        {
            await using var pdf = await Dispatcher.UIThread.InvokeAsync(() => PrintAsync(html));
            if (pdf == null)
                return null;
            using var bytes = new MemoryStream();
            await pdf.CopyToAsync(bytes);
            return bytes.ToArray();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "Invoice.Pdf");
            return null;
        }
    }

    private static async Task<Stream?> PrintAsync(string html)
    {
        // Linux has no web view that prints to PDF, and one that failed to start fails again the same way.
        if (!(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) || WebViewEnvironment.HasFailed)
            return null;

        // macOS suspends the web view of a window that is fully off the screen, so there it is shrunk to a dot instead.
        var hideBySize = OperatingSystem.IsMacOS();
        var offscreen = hideBySize ? new PixelPoint(0, 0) : new PixelPoint(-30000, -30000);
        var window = new Window
        {
            Width = hideBySize ? 1 : 900,
            Height = hideBySize ? 1 : 1200,
            ShowInTaskbar = false,
            WindowDecorations = WindowDecorations.None,
            ShowActivated = false,
            CanResize = false,
            Position = offscreen
        };
        var webView = new NativeWebView();
        WebViewEnvironment.Configure(webView);
        window.Content = webView;
        window.Opened += (_, _) => window.Position = offscreen;

        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLoaded(object? sender, WebViewNavigationCompletedEventArgs e) => loaded.TrySetResult(e.IsSuccess);
        void OnFailed(object? sender, EventArgs e) => loaded.TrySetResult(false);
        try
        {
            window.Show();
            if (WebViewEnvironment.HasFailed)
                return null;
            webView.NavigationCompleted += OnLoaded;
            WebViewEnvironment.Failed += OnFailed;
            webView.NavigateToString(html, new Uri("https://localhost/"));
            if (await Task.WhenAny(loaded.Task, Task.Delay(15000)) != loaded.Task || !loaded.Task.Result)
                return null;

            await webView.InvokeScript(WrapScript);
            await webView.InvokeScript(InvoicePreviewControl.PrintStyleScript);
            if (MadeWithLineRelease.Ready)
                await webView.InvokeScript(InvoicePreviewControl.SheetPrintStyleScript);
            return html.Contains(MadeWithArgoBooks.ElementId, StringComparison.Ordinal)
                ? await PrintWithLineAsync(webView)
                : await CopyAsync(await webView.PrintToPdfStreamAsync());
        }
        finally
        {
            webView.NavigationCompleted -= OnLoaded;
            WebViewEnvironment.Failed -= OnFailed;
            window.Close();
        }
    }

    /// <summary>Prints a page that carries the "Made with Argo Books" line, moving the line into the bottom margin when under the content it would start a page of its own.</summary>
    internal static async Task<Stream?> PrintWithLineAsync(NativeWebView webView)
    {
        var underContent = await CopyAsync(await webView.PrintToPdfStreamAsync());
        if (underContent == null)
            return null;

        await webView.InvokeScript(MadeWithArgoBooks.MoveToMarginScript);
        var inMargin = await CopyAsync(await webView.PrintToPdfStreamAsync());
        if (inMargin == null || MadeWithArgoBooks.KeepsLineUnderContent(underContent.ToArray(), inMargin.ToArray()))
        {
            inMargin?.Dispose();
            return underContent;
        }

        await underContent.DisposeAsync();
        return inMargin;
    }

    // The web view's stream is read after its window closes, so it is copied out first.
    private static async Task<MemoryStream?> CopyAsync(Stream? pdf)
    {
        if (pdf == null)
            return null;
        var copy = new MemoryStream();
        await using (pdf)
            await pdf.CopyToAsync(copy);
        copy.Position = 0;
        return copy;
    }
}
