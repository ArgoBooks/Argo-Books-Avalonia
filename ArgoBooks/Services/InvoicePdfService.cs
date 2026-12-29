using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Utilities;
using Avalonia;
using Avalonia.Controls;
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

    /// <summary>The folder a shared invoice's PDF is saved to, for the owner to drag into a chat.</summary>
    public static string DownloadsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>The invoice's PDF named as the Download button names it: its id with the characters a file name can't hold replaced.</summary>
    public static string FileName(Invoice invoice) =>
        string.Join("-", (string.IsNullOrWhiteSpace(invoice.Id) ? "Invoice" : invoice.Id).Split(Path.GetInvalidFileNameChars())) + ".pdf";

    /// <summary>Saves the invoice as a PDF in the Downloads folder and returns where, or null when it could not be printed or saved.</summary>
    public static async Task<string?> SaveToDownloadsAsync(Invoice invoice, CompanyData data)
    {
        try
        {
            var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
                .RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, data), data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
            await using var pdf = await Dispatcher.UIThread.InvokeAsync(() => PrintAsync(html));
            if (pdf == null)
                return null;

            Directory.CreateDirectory(DownloadsFolder);
            var path = UnusedPath.ForFile(Path.Combine(DownloadsFolder, FileName(invoice)));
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
            var pdf = await webView.PrintToPdfStreamAsync();
            if (pdf == null)
                return null;

            // The web view's stream is read after the window closes, so it is copied out first.
            var copy = new MemoryStream();
            await pdf.CopyToAsync(copy);
            await pdf.DisposeAsync();
            copy.Position = 0;
            return copy;
        }
        finally
        {
            webView.NavigationCompleted -= OnLoaded;
            WebViewEnvironment.Failed -= OnFailed;
            window.Close();
        }
    }
}
