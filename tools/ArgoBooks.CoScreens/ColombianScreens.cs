using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Views;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using static ArgoBooks.CoScreens.SampleColombia;

namespace ArgoBooks.CoScreens;

/// <summary>The Colombia design's screens, drawn by the app's own pages and windows: DIAN invoicing in late January 2027 and January's payroll.</summary>
internal static class ColombianScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    public static void Register(ScreenList list)
    {
        list.Add("01-dian-settings", "Settings, E-invoicing: the bakery as DIAN knows it and its Dataico account", context => OpenSettingsAsync(context, scrollTo: null));
        list.Add("01b-dian-settings-resolutions", "Settings, E-invoicing: the numbering resolutions", context => OpenSettingsAsync(context, scrollTo: "Numbering resolutions"));
        list.Add("02-numbering-resolution", "The numbering resolution window for the FEHL invoices", OpenResolutionAsync);
        list.Add("03-customer-dian-fields", "Customer window: Hotel Los Almendros with its NIT and DIAN details", OpenCustomerAsync);
        list.Add("04-invoice-editor", "Invoice editor: a draft for Café Aromas del Sur with bread, pandebono and cakes", OpenEditorAsync);
        list.Add("05-invoices-list", "Invoices page with each invoice's DIAN status", context =>
        {
            context.Use();
            context.ShowAppPage("Invoices");
            // The page reads the plan when it is first made, before the sample company is switched to Premium.
            Page<InvoicesPageViewModel>("_invoicesPageViewModel").HasPremium = true;
        });
        list.Add("06-invoice-validated", "DIAN details of FEHL1287, validated, with its CUFE and QR code", context => OpenDetailsAsync(context, PrintedInvoice));
        list.Add("06b-invoice-rejected", "DIAN details of FEHL1286, rejected because the customer has no email", context => OpenDetailsAsync(context, RejectedInvoice));
        list.Add("07-nota-credito-window", "Making a nota crédito for one cake returned from FEHL1284", context => OpenCorrectionAsync(context, CorrectionKind.CreditPart));
        list.Add("07b-nota-debito-window", "Making a nota débito for the delivery FEHL1284 left out", context => OpenCorrectionAsync(context, CorrectionKind.ChargeMore));

        list.AddDocument("08-factura-electronica", "Printed factura electrónica FEHL1287 with its CUFE and QR code", PrintInvoiceAsync);
        list.AddDocument("09-nota-credito", "Printed nota crédito NC38", document => PrintNoteAsync(document, CreditNote));
        list.AddDocument("10-nota-debito", "Printed nota débito ND5", document => PrintNoteAsync(document, DebitNote));

        list.Add("11-documento-soporte-validated", "Expense window: berries from a farmer, documento soporte DSHL46 validated", context => OpenExpenseAsync(context, SupportExpense, tick: false));
        list.Add("11b-documento-soporte-to-issue", "Expense window: eggs from a farmer, documento soporte ready to issue", context => OpenExpenseAsync(context, NewPurchase, tick: true));
        list.AddDocument("12-documento-soporte", "Printed documento soporte DSHL46", PrintSupportDocumentAsync);

        list.Add("13-pay-runs-page", "Pay Runs page on 4 February with January's run", context => ShowPayRunsAsync(context, CoStage.Adjusted));
        list.Add("14-employees-page", "Employees page with the six staff", ShowEmployeesAsync);
        list.Add("15-payroll-setup", "Payroll setup: ARL, caja, PILA operator and nómina numbering", OpenSetupAsync);
        list.Add("16-employee-window", "Employee window: Jhon Fredy Ospina, identity, contract and social security", context => OpenEmployeeAsync(context, toEnd: false));
        list.Add("16b-employee-window-end", "Employee window: Jhon Fredy Ospina, bank and cesantías from before Argo Books", context => OpenEmployeeAsync(context, toEnd: true));
        list.Add("17-run-payroll-hours", "Run payroll: January's days and hours", context => RunJanuaryAsync(context, step: 2, toEnd: false));
        list.Add("18-run-payroll-review", "Run payroll: review, Andrés Felipe Cardona opened out", context => RunJanuaryAsync(context, step: 3, toEnd: false));
        list.Add("18b-run-payroll-review-totals", "Run payroll: review, scrolled to what is owed", context => RunJanuaryAsync(context, step: 3, toEnd: true));
        list.AddDocument("19-payslip", "Colilla de pago, Andrés Felipe Cardona, January 2027", PrintPayslipAsync);
        list.Add("20-nomina-electronica", "Nómina electrónica for January, all accepted after the nota de ajuste", context => OpenNominaAsync(context, CoStage.Adjusted, adjust: false));
        list.Add("21-nota-de-ajuste", "Nómina electrónica: a nota de ajuste replacing NE308 with the right cédula", context => OpenNominaAsync(context, CoStage.Sent, adjust: true));
        list.Add("22-pila", "PILA for January, due 9 February", context => OpenPilaAsync(context, toEnd: false));
        list.Add("22b-pila-end", "PILA for January, scrolled to each person's lines and the payment", context => OpenPilaAsync(context, toEnd: true));
        list.Add("23-social-benefits", "Social benefits: 2026 cesantías and their interest", context => OpenPrestacionesAsync(context, toEnd: false));
        list.Add("23b-social-benefits-end", "Social benefits: what 2027 has built up so far", context => OpenPrestacionesAsync(context, toEnd: true));
    }

    /// <summary>The running session, which documents use to build the books they print from.</summary>
    public static AppSession Session { get; set; } = null!;

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static T Page<T>(string field) => (T)typeof(App).GetField(field, Any)!.GetValue(null)!;

    private static Invoice Invoice(string number) => Data.Invoices.Single(i => i.InvoiceNumber == number);

    #region Settings

    private static async Task OpenSettingsAsync(ScreenContext context, string? scrollTo)
    {
        context.Use();
        context.ShowAppPage("Invoices");
        await context.WaitAsync(800);
        var settings = context.Shell.SettingsModalViewModel;
        settings.OpenWithTab(10);
        // The sample company keeps e-invoicing off, so the tab is loaded as a saved company file with a password would load it.
        settings.IsSampleCompany = false;
        settings.HasPremium = true;
        typeof(SettingsModalViewModel).GetProperty("HasPassword", Any)!.SetValue(settings, true);
        typeof(SettingsModalViewModel).GetMethod("LoadEInvoicingSettings", Any)!.Invoke(settings, [Data]);
        settings.SelectedTabIndex = 10;
        await context.WaitAsync(1200);
        if (scrollTo != null)
            context.ScrollTo(scrollTo);
    }

    private static async Task OpenResolutionAsync(ScreenContext context)
    {
        await OpenSettingsAsync(context, scrollTo: "Numbering resolutions");
        var resolution = Data.Settings.EInvoicing!.Colombia!.Resolutions.Single(r => r.Prefix == "FEHL");
        context.Shell.DianResolutionModalViewModel.Open(resolution, _ => { });
    }

    #endregion

    #region Customer, invoice and correction windows

    private static async Task OpenCustomerAsync(ScreenContext context)
    {
        context.Use();
        context.ShowAppPage("Customers");
        await context.WaitAsync(800);
        var page = Page<CustomersPageViewModel>("_customersPageViewModel");
        App.CustomerModalsViewModel!.OpenEditModal(page.Customers.Single(c => c.Id == Hotel));
        App.CustomerModalsViewModel.EInvoicingFields.IsOpen = true;
        await context.WaitAsync(1200);
        context.ScrollTo("Document type");
    }

    private static async Task OpenEditorAsync(ScreenContext context)
    {
        context.Use();
        context.ShowAppPage("Invoices");
        await context.WaitAsync(800);
        var page = Page<InvoicesPageViewModel>("_invoicesPageViewModel");
        var editor = App.InvoiceModalsViewModel!;
        editor.ContinueDraftInvoice(page.Invoices.Single(i => i.Id == DraftId));
        editor.IsPortalReady = true;
        await context.WaitAsync(1500);
        await PaintPaperAsync(context, editor.PreviewHtml);
    }

    /// <summary>Draws the editor's page with Edge, the engine the app's web view uses, where the web view would be, since a window-less run has none.</summary>
    private static async Task PaintPaperAsync(ScreenContext context, string html)
    {
        var preview = context.All<InvoicePreviewControl>().First(p => p.Name == "EditorPreview");
        var root = preview.GetVisualDescendants().OfType<Panel>().First(p => p.Name == "RootPanel");
        var width = (int)Math.Round(root.Bounds.Width);
        var height = (int)Math.Round(root.Bounds.Height);
        var background = context.IsDark ? "#1f2937" : "#e5e7eb";
        var page = html.Replace("</head>", $"<style>html,body{{background:{background} !important;}} body{{padding:24px 0 !important;}}</style></head>");
        var png = await Edge.PictureAsync(page, width, height, 1.5);
        var picture = new Image
        {
            Source = new Bitmap(png),
            Stretch = Stretch.Fill,
            Width = width,
            Height = height,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        root.Children.Add(picture);
        context.OnDone(() => root.Children.Remove(picture));
    }

    private static async Task OpenDetailsAsync(ScreenContext context, string number)
    {
        context.Use();
        context.ShowAppPage("Invoices");
        await context.WaitAsync(600);
        context.Shell.EInvoiceDetailsModalViewModel.Open(Data, Invoice(number));
    }

    private static async Task OpenCorrectionAsync(ScreenContext context, CorrectionKind kind)
    {
        context.Use();
        context.ShowAppPage("Invoices");
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        typeof(EInvoiceCorrectionModalViewModel).GetField("_today", Any)!.SetValue(window, (Func<DateTime>)(() => AsOf));
        window.Open(Data, Invoice("FEHL1284"), kind);
        if (kind == CorrectionKind.CreditPart)
        {
            window.Rows[0].QuantityText = "1";
            window.ReasonText = "Una torta llegó con la caja aplastada y el café la devolvió.";
        }
        else
        {
            window.AddLineCommand.Execute(null);
            var added = window.Rows[^1];
            added.Description = "Domicilio a Envigado";
            added.QuantityText = "1";
            added.PriceText = "25000";
            window.DianConcept = window.DianConcepts.Single(c => c.Value == "2");
            window.ReasonText = "Cobro del domicilio del pedido, que la factura no incluyó.";
        }
        await context.WaitAsync(300);
    }

    #endregion

    #region Printed documents

    private static InvoiceHtmlRenderer Renderer => new(SalesTaxRulesService.Shared);

    private static async Task PrintInvoiceAsync(DocumentContext document)
    {
        Session.Use(CoStage.Adjusted);
        var invoice = Invoice(PrintedInvoice);
        var html = Renderer.RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, Data), Data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
        await document.SavePrintedPageAsync(html);
    }

    private static async Task PrintNoteAsync(DocumentContext document, string number)
    {
        Session.Use(CoStage.Adjusted);
        var note = Data.CorrectionNotes!.Single(n => n.Number == number);
        var original = Data.GetInvoice(note.InvoiceId)!;
        var html = Renderer.RenderCorrectionNote(note, original, InvoiceTemplateFactory.TemplateOf(original, Data), Data, CurrencyInfo.GetSymbol("COP"));
        await document.SavePrintedPageAsync(html);
    }

    private static async Task PrintSupportDocumentAsync(DocumentContext document)
    {
        Session.Use(CoStage.Adjusted);
        var expense = Data.Expenses.Single(e => e.Id == SupportExpense);
        var seller = Data.Suppliers.Single(s => s.Id == expense.SupplierId);
        var template = InvoiceTemplateFactory.DefaultFor(Data)!;
        var html = Renderer.RenderSupportDocument(expense, seller, template, Data, CurrencyInfo.GetSymbol("COP"));
        await document.SavePrintedPageAsync(html);
    }

    private static async Task PrintPayslipAsync(DocumentContext document)
    {
        Session.Use(CoStage.Adjusted);
        var run = Data.PayRuns.Single(r => CoPayrollService.IsColombian(r));
        await document.SavePdfAsync(CoPayslipPdfRenderer.Render(Data, run, run.Lines.Single(l => l.EmployeeId == Andres)));
    }

    #endregion

    #region The expense window

    private static async Task OpenExpenseAsync(ScreenContext context, string expenseId, bool tick)
    {
        context.Use();
        context.ShowAppPage("Expenses");
        await context.WaitAsync(800);
        var window = context.Shell.ExpenseModalsViewModel;
        // The supplier box draws empty the first time the window opens in a window-less run, so it is opened twice.
        window.OpenEditModal(new ExpenseDisplayItem { Id = expenseId });
        await context.WaitAsync(800);
        window.IsAddEditModalOpen = false;
        await context.WaitAsync(300);
        window.OpenEditModal(new ExpenseDisplayItem { Id = expenseId });
        await context.WaitAsync(800);
        if (tick)
            window.ColombiaSupportDocument.IsNeeded = true;
        await context.WaitAsync(400);
        context.ScrollTo("DOCUMENTO SOPORTE TO DIAN");
    }

    #endregion

    #region Payroll

    private static CoPayrollHubViewModel Hub => App.CoPayrollHub!;

    /// <summary>The app's own Pay Runs page as it stands on the stage's day.</summary>
    private static async Task ShowPayRunsAsync(ScreenContext context, CoStage stage)
    {
        context.Use(stage);
        var today = stage == CoStage.BeforeRun ? PayDay : AsOf;
        Hub.PayRun.AsOf = Hub.Nomina.AsOf = Hub.Pila.AsOf = Hub.Prestaciones.AsOf = today;
        context.OnDone(() => Hub.PayRun.AsOf = Hub.Nomina.AsOf = Hub.Pila.AsOf = Hub.Prestaciones.AsOf = null);
        context.ShowAppPage("PayRuns");
        await context.WaitAsync(300);
        if (context.All<CoPayRunsPage>().FirstOrDefault()?.DataContext is not PayRunsPageViewModel page)
            throw new InvalidOperationException("The app did not show the Colombian Pay Runs page.");
        page.CoAsOf = today;
        context.OnDone(() => page.CoAsOf = null);
        page.Load();
        await context.WaitAsync(200);
    }

    private static async Task ShowEmployeesAsync(ScreenContext context)
    {
        context.Use();
        context.ShowAppPage("Employees");
        await context.WaitAsync(300);
        if (!context.All<CoEmployeesPage>().Any())
            throw new InvalidOperationException("The app did not show the Colombian Employees page.");
    }

    private static async Task OpenSetupAsync(ScreenContext context)
    {
        await ShowPayRunsAsync(context, CoStage.Adjusted);
        Hub.Setup.Open();
    }

    private static async Task OpenEmployeeAsync(ScreenContext context, bool toEnd)
    {
        await ShowEmployeesAsync(context);
        Hub.Employee.OpenEdit(Data.Employees.Single(e => e.Id == Jhon));
        if (!toEnd)
            return;
        await context.WaitAsync(900);
        context.ScrollToEnd(context.All<ArgoBooks.Modals.CoEmployeeModal>().First());
    }

    /// <summary>Runs January's payroll in the app's own window up to the step, with the holiday and overtime hours typed in and Andrés Felipe opened out on the review.</summary>
    private static async Task RunJanuaryAsync(ScreenContext context, int step, bool toEnd)
    {
        await ShowPayRunsAsync(context, CoStage.BeforeRun);
        var window = Hub.PayRun;
        window.Open();
        window.NextCommand.Execute(null);
        window.SetHours("Andrés Felipe Cardona Ríos", holiday: "16");
        window.SetHours("Luisa Fernanda Arango Vélez", overtime: "6");
        if (step == 3)
        {
            window.NextCommand.Execute(null);
            foreach (var employee in window.ReviewEmployees)
                employee.IsExpanded = employee.Name == "Andrés Felipe Cardona Ríos";
        }
        if (!toEnd)
            return;
        await context.WaitAsync(900);
        context.ScrollToEnd(context.All<ArgoBooks.Modals.CoPayRunModal>().First());
    }

    private static async Task OpenNominaAsync(ScreenContext context, CoStage stage, bool adjust)
    {
        await ShowPayRunsAsync(context, stage);
        Hub.Nomina.Open();
        if (!adjust)
            return;
        Hub.Nomina.OpenAdjustment("NE308");
        Hub.Nomina.AdjustReason = "La cédula quedó mal digitada: 71.654.980 en vez de 71.654.908.";
        await context.WaitAsync(900);
        context.ScrollToEnd(context.All<ArgoBooks.Modals.CoNominaModal>().First());
    }

    private static async Task OpenPilaAsync(ScreenContext context, bool toEnd)
    {
        await ShowPayRunsAsync(context, CoStage.Adjusted);
        Hub.Pila.Open();
        if (!toEnd)
            return;
        await context.WaitAsync(900);
        context.ScrollToEnd(context.All<ArgoBooks.Modals.CoPilaModal>().First());
    }

    private static async Task OpenPrestacionesAsync(ScreenContext context, bool toEnd)
    {
        await ShowPayRunsAsync(context, CoStage.Adjusted);
        Hub.Prestaciones.Open();
        if (!toEnd)
            return;
        await context.WaitAsync(900);
        context.ScrollToEnd(context.All<ArgoBooks.Modals.CoPrestacionesModal>().First());
    }

    #endregion
}
