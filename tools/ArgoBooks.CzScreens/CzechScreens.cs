using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace ArgoBooks.CzScreens;

/// <summary>The Czech pack's screens, drawn by the app's own pages and windows as of Monday 15 November 2027.</summary>
internal static class CzechScreens
{
    private static readonly Dictionary<(string, bool), string> Papers = [];

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static DateTime Today() => SampleCzech.Today;

    public static void Register(ScreenList list)
    {
        list.Add("01-edit-company-not-vat-payer", "Edit Company: the Czech details of a business that is not a VAT payer", context => EditCompanyAsync(context, payer: false));
        list.Add("02-edit-company-vat-payer", "Edit Company: the Czech details, with the VAT registration that gives the DIČ", context => EditCompanyAsync(context, payer: true));
        list.Add("03-template-qr-platba", "Invoice template: the QR Platba switch under Display options", TemplateAsync);
        list.AddDocument("04-invoice-not-vat-payer", "Invoice 2027041 from a business that is not a VAT payer", document => InvoiceAsync(document, payer: false));
        list.AddDocument("05-invoice-vat-payer", "Invoice 2027041 from a VAT payer", document => InvoiceAsync(document, payer: true));
        list.Add("06-invoice-editor-isdoc", "Invoice editor: the choice of PDF and ISDOC files", EditorAsync);
        list.Add("07-reports-list", "Reports: Flat Tax under Taxes, POHODA Export under For your accountant", ReportsAsync);
        list.Add("08-flat-tax", "Flat tax tracker: band, income against the limit, the bands", context => FlatTaxAsync(context, payer: false, toEnd: false));
        list.Add("08b-flat-tax-payments", "Flat tax tracker: scrolled to the monthly payments", context => FlatTaxAsync(context, payer: false, toEnd: true));
        list.Add("09-flat-tax-vat-payer", "Flat tax tracker for a VAT payer", context => FlatTaxAsync(context, payer: true, toEnd: false));
        list.Add("10-pohoda-not-vat-payer", "POHODA export for a business that is not a VAT payer", context => PohodaAsync(context, payer: false));
        list.Add("10b-pohoda-vat-payer", "POHODA export for a VAT payer", context => PohodaAsync(context, payer: true));
        list.Add("11-bank-import-camt", "Bank import: a Česká spořitelna camt.053 statement recognised", context =>
            ImportAsync(context, SampleCzech.SporitelnaNovember(), "vypis_CZ6508000000192000145399_202711.xml", "Česká spořitelna statement (camt.053 XML), account 19-2000145399/0800"));
        list.Add("11b-bank-import-fio-csv", "Bank import: a Fio banka CSV statement recognised", context =>
            ImportAsync(context, SampleCzech.FioNovember(), "Pohyby_2001234588_202711.csv", "Fio banka statement (CSV), account 2001234588/2010"));
    }

    private static async Task EditCompanyAsync(ScreenContext context, bool payer)
    {
        SampleCzech.SetVatPayer(Data, payer);
        App.OpenEditCompanyModal();
        context.Shell.EditCompanyModalViewModel.LogoSource = null;
        context.Shell.EditCompanyModalViewModel.HasLogo = false;
        await context.WaitAsync(900);
        ScrollToTop(context.All<CzechCompanyFields>().Last());
    }

    private static async Task TemplateAsync(ScreenContext context)
    {
        SampleCzech.SetVatPayer(Data, false);
        var paper = await PaperAsync(SampleCzech.PdfInvoiceId, payer: false);
        var designer = context.Shell.InvoiceTemplateDesignerViewModel;
        designer.OpenEditModal(InvoiceTemplateFactory.TemplateOf(Data.GetInvoice(SampleCzech.PdfInvoiceId)!, Data).Id);
        designer.PropertiesTabIndex = 3;
        await context.WaitAsync(900);
        ShowPaper(context, paper, toEnd: true);
        ScrollToTop(context.Text("Show QR Platba code"));
    }

    private static async Task InvoiceAsync(DocumentContext document, bool payer)
    {
        SampleCzech.SetVatPayer(Data, payer);
        await document.SavePdfAsync(await InvoicePaper.PdfAsync(Data, SampleCzech.PdfInvoiceId));
    }

    private static async Task EditorAsync(ScreenContext context)
    {
        SampleCzech.SetVatPayer(Data, false);
        var paper = await PaperAsync(SampleCzech.DraftInvoiceId, payer: false);
        context.Shell.InvoiceModalsViewModel.ContinueDraftInvoice(new InvoiceDisplayItem { Id = SampleCzech.DraftInvoiceId });
        await context.WaitAsync(900);
        ShowPaper(context, paper, toEnd: false);
    }

    private static async Task ReportsAsync(ScreenContext context)
    {
        SampleCzech.SetVatPayer(Data, false);
        context.ShowAppPage("Reports");
        await context.WaitAsync(900);
        ScrollToTop(context.Text("Taxes"));
    }

    private static async Task FlatTaxAsync(ScreenContext context, bool payer, bool toEnd)
    {
        SampleCzech.SetVatPayer(Data, payer);
        var window = new CzechFlatTaxModalViewModel(Today);
        var view = context.AddModals(new CzechFlatTaxModal { DataContext = window });
        await context.WaitAsync(100);
        window.Open();
        if (!toEnd)
            return;
        await context.WaitAsync(900);
        context.ScrollToEnd(view);
    }

    private static async Task PohodaAsync(ScreenContext context, bool payer)
    {
        SampleCzech.SetVatPayer(Data, payer);
        var window = new PohodaExportModalViewModel(Today);
        context.AddModals(new PohodaExportModal { DataContext = window });
        await context.WaitAsync(100);
        window.Open();
        window.SelectedYear = window.Years.First(y => y.YearEnding == 2027);
    }

    private static async Task ImportAsync(ScreenContext context, List<Core.Models.BankMatching.BankStatementLine> lines, string fileName, string format)
    {
        SampleCzech.SetVatPayer(Data, false);
        var import = context.Shell.BankStatementImportModalViewModel;
        await import.OpenSampleAsync(lines);
        import.FileName = fileName;
        import.RecognizedFormat = format;
    }

    private static async Task<string> PaperAsync(string invoiceId, bool payer)
    {
        if (!Papers.TryGetValue((invoiceId, payer), out var png))
            Papers[(invoiceId, payer)] = png = await InvoicePaper.PngAsync(Data, invoiceId);
        return png;
    }

    /// <summary>Covers each invoice preview with a picture of the printed page, since the headless app has no web view to draw it.</summary>
    private static void ShowPaper(ScreenContext context, string png, bool toEnd)
    {
        foreach (var preview in context.All<InvoicePreviewControl>())
        {
            var root = preview.GetVisualDescendants().OfType<Panel>().First(p => p.Name == "RootPanel");
            var width = Math.Max(200, Math.Min(root.Bounds.Width - 48, 760));
            var page = new Border
            {
                Width = width,
                Margin = new Thickness(24),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Background = Brushes.White,
                BoxShadow = BoxShadows.Parse("0 2 14 0 #30000000"),
                Child = new Image { Source = new Bitmap(png), Stretch = Stretch.Uniform, Width = width }
            };
            var scroller = new ScrollViewer { VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, Content = page };
            root.Children.Add(new Border
            {
                Background = preview.TryFindResource("SurfaceAltBrush", preview.ActualThemeVariant, out var brush) ? brush as IBrush : Brushes.LightGray,
                ClipToBounds = true,
                Child = scroller
            });
            if (toEnd)
                scroller.LayoutUpdated += (_, _) => scroller.Offset = new Vector(0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height));
        }
    }

    private static void ScrollToTop(Control control)
    {
        var scroller = control.FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException($"{control} is not in a scroll area.");
        var top = control.TranslatePoint(default, scroller.Content as Visual ?? scroller)?.Y ?? 0;
        scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, top - 16));
    }
}
