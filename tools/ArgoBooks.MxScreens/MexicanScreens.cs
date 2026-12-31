using System.Diagnostics;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using static ArgoBooks.MxScreens.SampleMexico;

namespace ArgoBooks.MxScreens;

/// <summary>The Mexican CFDI design's screens, drawn by the app's own pages and windows for Nopal Digital on Thursday 31 December 2026.</summary>
internal static class MexicanScreens
{
    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    public static void Register(ScreenList list)
    {
        list.Add("01-connect-not-connected", "Settings, E-invoicing tab: Facturapi not connected yet", context => OpenSettingsAsync(context, UseNotConnected));
        list.Add("01b-connect-not-connected-key", "Settings, E-invoicing tab: the key box and the steps, scrolled down", context =>
            OpenSettingsAsync(context, UseNotConnected, scrollTo: "Organization API key"));
        list.Add("02-connect-wrong-key", "Settings, E-invoicing tab: a key Facturapi refused", context => OpenSettingsAsync(context, UseNotConnected, window =>
        {
            window.FacturapiKey = "sk_test_pasted_from_another_place";
            window.ConnectionOk = false;
            window.ConnectionMessage = FacturapiMessages.KeyRefused.Translate();
        }));
        list.Add("03-connect-test-mode", "Settings, E-invoicing tab: connected in test mode, two Facturapi steps left", context =>
            OpenSettingsAsync(context, UseTestMode, window =>
            {
                window.ConnectionOk = true;
                window.ConnectionMessage = FacturapiMessages.ConnectedTest.Translate();
            }));
        list.Add("03b-connect-test-mode-steps", "Settings, E-invoicing tab: test mode, scrolled to the key and the steps left", context =>
            OpenSettingsAsync(context, UseTestMode, window =>
            {
                window.ConnectionOk = true;
                window.ConnectionMessage = FacturapiMessages.ConnectedTest.Translate();
            }, scrollTo: "Organization API key"));
        list.Add("03c-connect-live", "Settings, E-invoicing tab: connected live", context => OpenSettingsAsync(context, UseLive));

        list.Add("04-customer-fiscal-details", "Customer window: Tequilera Los Altos's RFC, régimen, postal code and usual uso CFDI", OpenCustomerAsync);
        list.Add("05-product-sat-keys", "Product window: the SAT product and unit keys", OpenProductAsync);
        list.Add("06-invoice-cfdi-options", "Invoice editor: uso CFDI, método and forma de pago for a PPD invoice", OpenDraftAsync);
        list.Add("07-invoices-list", "Invoices page: stamped CFDIs", context => ShowPageAsync(context, PageNames.Invoices));
        list.Add("08-stamped-invoice", "E-invoice window: a stamped CFDI with its folio fiscal", context => OpenDetailsAsync(context, PaidInOne));
        list.Add("08b-stamped-ppd-invoice", "E-invoice window: a PPD invoice, part paid, with its first payment complement", context => OpenDetailsAsync(context, PaidLater));
        list.Add("09-cancel-with-motive", "Correction window: cancelling a CFDI with the SAT, motive 02", context =>
            OpenCorrectionAsync(context, ToCancel, CorrectionKind.CancelInFull));
        list.Add("09b-replace-with-motive-01", "Correction window: replacing a CFDI, motive 01", context =>
            OpenCorrectionAsync(context, ToCancel, CorrectionKind.FixDetails));
        list.Add("09c-credit-note-egreso", "Correction window: a credit note (CFDI de egreso)", context =>
            OpenCorrectionAsync(context, PaidInOne, CorrectionKind.CreditPart));
        list.Add("10-payment-complement", "Payment window: the second payment of a PPD invoice", context => OpenPaymentAsync(context, toComplement: false));
        list.Add("10b-payment-complement-details", "Payment window: scrolled to its complemento de pago", context => OpenPaymentAsync(context, toComplement: true));
        list.Add("11-received-cfdi", "Incoming e-invoices: a supplier's CFDI, ready to become a draft expense", context => OpenIncomingAsync(context));
        list.Add("11b-received-cfdi-expense", "Incoming e-invoices: scrolled to the draft expense's category and tax", context => OpenIncomingAsync(context, toExpense: true));
    }

    private static async Task ShowPageAsync(ScreenContext context, string page)
    {
        context.ShowAppPage(page);
        await context.WaitAsync(1200);
    }

    /// <summary>Opens Settings on its E-invoicing tab with the company's Facturapi set up as <paramref name="setUp"/> says, as a file that has a password.</summary>
    private static async Task OpenSettingsAsync(ScreenContext context, Action<CompanyData> setUp, Action<EInvoicingSettingsViewModel>? change = null,
        string? scrollTo = null)
    {
        setUp(Data);
        context.OnDone(() => UseLive(Data));
        await ShowPageAsync(context, PageNames.Dashboard);
        var settings = context.Shell.SettingsModalViewModel;
        settings.IsSampleCompany = false;
        settings.OpenWithTab(EInvoicingTab);
        await context.WaitAsync(300);
        settings.EInvoicing.Load(Data, fileHasPassword: true, hasPremium: true);
        change?.Invoke(settings.EInvoicing);
        await context.WaitAsync(1200);
        context.ScrollTo(scrollTo?.Translate() ?? EInvoiceCountries.SystemName(EInvoiceCountry.Mexico));
        await context.WaitAsync(400);
    }

    private static int EInvoicingTab =>
        (int)Enum.Parse(typeof(SettingsModalViewModel).Assembly.GetType("ArgoBooks.ViewModels.SettingsTab")!, "EInvoicing");

    private static async Task OpenCustomerAsync(ScreenContext context)
    {
        await ShowPageAsync(context, PageNames.Customers);
        var window = context.Shell.CustomerModalsViewModel;
        window.OpenEditModal(new CustomerDisplayItem { Id = TequileraId });
        window.EInvoicingFields.IsOpen = true;
        await context.WaitAsync(1000);
        context.ScrollTo("Tax number (VAT, GST or similar)".Translate());
        await context.WaitAsync(400);
    }

    private static async Task OpenProductAsync(ScreenContext context)
    {
        await ShowPageAsync(context, PageNames.RevenueProducts);
        context.Shell.ProductModalsViewModel.OpenEditModal(new ProductDisplayItem { Id = SoftwareId }, isExpensesTab: false);
        await context.WaitAsync(1000);
        context.ScrollTo("SAT unit key (clave de unidad)".Translate());
        await context.WaitAsync(400);
    }

    /// <summary>Continues the draft for Muebles Finos, with the invoice paper drawn by Edge in place of the app's web view, which needs a real window.</summary>
    private static async Task OpenDraftAsync(ScreenContext context)
    {
        await ShowPageAsync(context, PageNames.Invoices);
        var window = context.Shell.InvoiceModalsViewModel;
        window.ContinueDraftInvoice(new InvoiceDisplayItem { Id = Draft });
        await context.WaitAsync(1500);
        var preview = context.All<InvoicePreviewControl>().LastOrDefault();
        if (preview == null || string.IsNullOrEmpty(window.PreviewHtml))
            return;
        var root = preview.FindControl<Panel>("RootPanel")!;
        var scale = context.Window.RenderScaling;
        var picture = await PaperAsync(window.PreviewHtml, (int)root.Bounds.Width, (int)root.Bounds.Height, scale);
        var paper = new Image
        {
            Source = new Bitmap(picture),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top
        };
        root.Children.Add(paper);
        context.OnDone(() => root.Children.Remove(paper));
        await context.WaitAsync(600);
    }

    /// <summary>Draws the invoice's HTML with Edge headless at the paper's size and returns the PNG's path.</summary>
    private static async Task<string> PaperAsync(string html, int width, int height, double scale)
    {
        var folder = Path.Combine(Path.GetTempPath(), "mx-screens-paper");
        Directory.CreateDirectory(folder);
        var page = Path.Combine(folder, "invoice.html");
        var picture = Path.Combine(folder, "invoice.png");
        await File.WriteAllTextAsync(page, html);
        File.Delete(picture);
        var edge = new[]
        {
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
        }.First(File.Exists);
        var start = new ProcessStartInfo(edge)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList =
            {
                "--headless=new", "--disable-gpu", "--hide-scrollbars", "--no-first-run",
                $"--user-data-dir={Path.Combine(folder, "profile")}",
                $"--force-device-scale-factor={scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                $"--window-size={width},{height}",
                $"--screenshot={picture}",
                new Uri(page).AbsoluteUri
            }
        };
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        return File.Exists(picture) ? picture : throw new InvalidOperationException("Edge did not draw the invoice paper.");
    }

    private static async Task OpenDetailsAsync(ScreenContext context, string number)
    {
        await ShowPageAsync(context, PageNames.Invoices);
        context.Shell.EInvoiceDetailsModalViewModel.Open(Data, Data.Invoices.Single(i => i.Id == number));
        await context.WaitAsync(1200);
    }

    private static async Task OpenCorrectionAsync(ScreenContext context, string number, CorrectionKind kind)
    {
        await ShowPageAsync(context, PageNames.Invoices);
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        window.Open(Data, Data.Invoices.Single(i => i.Id == number), kind);
        if (kind == CorrectionKind.CreditPart)
        {
            window.Rows[1].PriceText = "9000.00";
            window.ReasonText = "Descuento acordado sobre la licencia anual";
        }
        await context.WaitAsync(1200);
    }

    /// <summary>Records the second payment on A-0042, the balance paid by transfer on 31 December.</summary>
    private static async Task OpenPaymentAsync(ScreenContext context, bool toComplement)
    {
        await ShowPageAsync(context, PageNames.Invoices);
        var window = context.Shell.PaymentModalsViewModel;
        window.OpenAddModalForInvoice(PaidLater);
        window.ModalPaymentMethod = PaymentMethod.BankTransfer.GetDisplayName();
        window.ModalReferenceNumber = "SPEI 7802115";
        window.ModalAmount = "57,300.00";
        await context.WaitAsync(1200);
        if (!toComplement)
            return;
        context.ScrollTo("Payment complement (complemento de pago)".Translate());
        await context.WaitAsync(400);
    }

    private static async Task OpenIncomingAsync(ScreenContext context, bool toExpense = false)
    {
        StandInCfdiReader.Install();
        await ShowPageAsync(context, PageNames.Expenses);
        var window = context.Shell.IncomingEInvoicesModalViewModel;
        window.Open();
        window.SelectedRow = window.Rows.FirstOrDefault();
        window.SelectedCategory = new[] { "Utilities", "Internet", "Telephone", "Software Subscriptions" }
            .Select(name => window.CategoryOptions.FirstOrDefault(c => c.Label == name)).FirstOrDefault(c => c != null) ?? window.SelectedCategory;
        await context.WaitAsync(1200);
        if (!toExpense)
            return;
        context.ScrollTo("Add it as this expense".Translate());
        await context.WaitAsync(400);
    }
}
