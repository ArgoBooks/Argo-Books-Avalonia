using System.Diagnostics;
using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Services;

namespace ArgoBooks.CzScreens;

/// <summary>Prints an invoice the way the app does, with headless Edge standing in for the web view the headless app cannot start.</summary>
internal static class InvoicePaper
{
    private const string Edge = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
    private const BindingFlags Constant = BindingFlags.NonPublic | BindingFlags.Static;

    private static string WorkFolder => Path.Combine(AppContext.BaseDirectory, "sandbox-temp", "paper");

    /// <summary>The invoice's PDF, from the app's own renderer and print style.</summary>
    public static async Task<byte[]> PdfAsync(CompanyData data, string invoiceId)
    {
        var invoice = data.GetInvoice(invoiceId) ?? throw new InvalidOperationException($"No invoice {invoiceId}.");
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
            .RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, data), data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
        var wrap = (string)typeof(InvoicePdfService).GetField("WrapScript", Constant)!.GetRawConstantValue()!;
        var print = (string)typeof(InvoicePreviewControl).GetField("PrintStyleScript", Constant)!.GetRawConstantValue()!;
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        html = html.Insert(end, $"<script>{wrap}{print}</script>");

        Directory.CreateDirectory(WorkFolder);
        var page = Path.Combine(WorkFolder, invoiceId + ".html");
        var pdf = Path.Combine(WorkFolder, invoiceId + ".pdf");
        await File.WriteAllTextAsync(page, html);
        if (File.Exists(pdf))
            File.Delete(pdf);

        // Its own profile keeps the run apart from any Edge the person has open.
        var start = new ProcessStartInfo(Edge)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var argument in new[]
                 {
                     "--headless", "--disable-gpu", "--no-pdf-header-footer", "--virtual-time-budget=3000",
                     $"--user-data-dir={Path.Combine(WorkFolder, "edge-profile")}", $"--print-to-pdf={pdf}", new Uri(page).AbsoluteUri
                 })
            start.ArgumentList.Add(argument);
        using var edge = Process.Start(start)!;
        var errors = edge.StandardError.ReadToEndAsync();
        _ = edge.StandardOutput.ReadToEndAsync();
        await edge.WaitForExitAsync();
        if (!File.Exists(pdf))
            throw new InvalidOperationException($"Edge printed nothing: {await errors}");
        return await File.ReadAllBytesAsync(pdf);
    }

    /// <summary>A picture of the invoice's first page, for the windows whose paper is a web view.</summary>
    public static async Task<string> PngAsync(CompanyData data, string invoiceId)
    {
        var document = new DocumentContext(WorkFolder, invoiceId + "-paper", WorkFolder);
        await document.SavePdfAsync(await PdfAsync(data, invoiceId));
        return document.Written[0];
    }
}
