using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using static ArgoBooks.FrScreens.SampleFrance;

namespace ArgoBooks.FrScreens;

/// <summary>The French e-invoicing design's screens, drawn by the app's own pages and windows as of Tuesday 12 October 2027.</summary>
internal static class FrenchScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private const string DraftInvoiceId = "FA-2027-0310";

    public static void Register(ScreenList list)
    {
        list.Add("01-settings-platform-connected", "Settings, E-invoicing: Lyon firm connected to Super PDP",
            context => OpenSettingsAsync(context, SampleBusiness.Lyon, null));
        list.Add("01b-settings-platform-account", "Settings, E-invoicing: the platform account and the receiving address",
            context => OpenSettingsAsync(context, SampleBusiness.Lyon, "Your registered platform"));
        list.Add("01c-settings-vat-and-e-reporting", "Settings, E-invoicing: VAT regime, e-reporting and the first steps",
            context => OpenSettingsAsync(context, SampleBusiness.Lyon, "VAT and e-reporting"));
        list.Add("01d-settings-sandbox-paris", "Settings, E-invoicing: Paris consultant trying Super PDP's sandbox under the franchise en base",
            context => OpenSettingsAsync(context, SampleBusiness.Paris, null, sandbox: true));

        list.Add("02-customer-directory-lookup", "Customer window: Hôtels Presqu'île looked up in the national directory",
            context => OpenCustomerAsync(context));

        list.Add("03-send-through-platform", "Sending an invoice to a French business through Super PDP",
            context => OpenSendAsync(context, DraftInvoiceId));
        list.Add("03b-send-foreign-customer", "Sending an invoice to a Swiss customer, which goes into e-reporting",
            context => OpenSendAsync(context, ForeignInvoiceId));
        list.Add("03c-send-checks", "Sending an invoice: the payment terms and Argo's checks before it goes",
            context => OpenSendAsync(context, DraftInvoiceId, scrollTo: "Checked before sending"));

        list.Add("04-invoices-page", "Invoices page with each invoice's platform status", context => ShowInvoicesAsync(context));

        list.AddDocument("05-facture-lyon", "Facture FA-2027-0305, Factur-X, with the reform's new mentions", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                var data = App.CompanyManager!.CompanyData!;
                Apply(data, SampleBusiness.Lyon);
                return FileFor(data, data.Invoices.Single(i => i.Id == MainInvoiceId));
            })));
        list.AddDocument("05b-facture-discounts", "Facture FA-2027-0305 with a line discount, an invoice discount and delivery", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                var data = App.CompanyManager!.CompanyData!;
                Apply(data, SampleBusiness.Lyon);
                var invoice = data.Invoices.Single(i => i.Id == MainInvoiceId);
                invoice.LineItems[0].Discount = 80m;
                (invoice.DiscountAmount, invoice.DiscountIsPercent, invoice.ShippingAmount) = (5m, true, 35m);
                var bytes = FileFor(data, invoice);
                Apply(data, SampleBusiness.Lyon);
                return bytes;
            })));
        list.AddDocument("06-facture-paris-franchise", "Facture FA-2027-0041 under the franchise en base", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                var data = App.CompanyManager!.CompanyData!;
                Apply(data, SampleBusiness.Paris);
                var bytes = FileFor(data, data.Invoices.Single(i => i.Id == ParisInvoiceId));
                Apply(data, SampleBusiness.Lyon);
                return bytes;
            })));

        list.Add("07-invoice-statuses", "E-invoice details: FA-2027-0305 with the customer's payment on its way",
            context => OpenDetailsAsync(context, MainInvoiceId));
        list.Add("08-mark-paid", "Mark as paid opens the payment window with the balance due", async context =>
        {
            await OpenDetailsAsync(context, MainInvoiceId, window => window.RunCommand.Execute(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.MarkCashed)));
            // The payment window dates a new payment by the computer's clock, so the screen sets the design's day.
            if (App.PaymentModalsViewModel is { } payments)
                payments.ModalDate = new DateTimeOffset(Now.Date);
            context.OnDone(() => App.PaymentModalsViewModel?.CloseAddModal());
        });
        list.Add("08b-encaissee-sent", "Once the payment is recorded, the Encaissée Argo sent for it", context => OpenDetailsAsync(context, MainInvoiceId, window =>
        {
            var data = App.CompanyManager!.CompanyData!;
            var invoice = data.Invoices.Single(i => i.Id == MainInvoiceId);
            PayInFull(data, invoice);
            window.Open(data, invoice);
        }));
        list.Add("09-invoice-refused", "E-invoice details: an invoice the customer refused", context => OpenDetailsAsync(context, RefusedInvoiceId));
        list.Add("09b-invoice-rejected", "E-invoice details: an invoice the platform rejected", context => OpenDetailsAsync(context, RejectedInvoiceId));
        list.Add("10-what-the-statuses-mean", "E-invoice details: what each status means",
            context => OpenDetailsAsync(context, MainInvoiceId, window => window.IsLegendOpen = true, scrollTo: "What the statuses mean"));

        list.Add("11-incoming-supplier-invoice", "Incoming invoices: Distrisanit's Factur-X, ready to add as an expense",
            context => OpenIncomingAsync(context, DistrisanitNumber));
        list.Add("11b-incoming-refuse", "Incoming invoices: refusing a supplier invoice with a reason",
            context => OpenIncomingAsync(context, DistrisanitNumber, window => window.OpenFrenchReason(FrenchStatuses.Refused), "Refuse this invoice (Refusée)"));
        list.Add("11c-incoming-disputed", "Incoming invoices: a supplier invoice in dispute", context => OpenIncomingAsync(context, "OPV-88213"));
        list.Add("11d-incoming-refuse-expense", "Incoming invoices: refusing an invoice already added as an expense",
            context => OpenIncomingAsync(context, DistrisanitNumber, window => window.OpenFrenchReason(FrenchStatuses.Refused), "Refuse this invoice (Refusée)", AddDistrisanitAsExpense));

        list.Add("12-e-reporting-sales-sent", "E-reporting: sales from 1 to 10 October, sent and waiting",
            context => OpenEReportingAsync(context, SampleBusiness.Lyon, FrenchReportKind.Transactions, new DateOnly(2027, 10, 1)));
        list.Add("12b-e-reporting-sales-open", "E-reporting: sales from 11 to 20 October, still open",
            context => OpenEReportingAsync(context, SampleBusiness.Lyon, FrenchReportKind.Transactions, new DateOnly(2027, 10, 11)));
        list.Add("12c-e-reporting-payments", "E-reporting: payment data for September, accepted",
            context => OpenEReportingAsync(context, SampleBusiness.Lyon, FrenchReportKind.Payments, new DateOnly(2027, 9, 1)));
        list.Add("12d-e-reporting-paris", "E-reporting: the Paris consultant's two months of sales under the franchise en base",
            context => OpenEReportingAsync(context, SampleBusiness.Paris, FrenchReportKind.Transactions, new DateOnly(2027, 10, 1)));
    }

    // What the background work does once the payment is recorded: the Encaissée it owes goes to the platform and the history says so.
    private static void PayInFull(CompanyData data, Invoice invoice)
    {
        data.Payments.Add(new Payment
        {
            Id = "PAY-" + invoice.Id, InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = Now.Date, Amount = invoice.Total,
            PaymentMethod = PaymentMethod.BankTransfer, OriginalCurrency = "EUR", AmountUSD = invoice.TotalUSD, CreatedAt = Now
        });
        var record = invoice.EInvoice!;
        var document = EInvoiceBuilder.FromInvoice(data, invoice);
        new FranceModule().Prepare(data, document);
        foreach (var due in FrenchCashing.Due(data.Payments.Where(p => p.InvoiceId == invoice.Id), record.France!, document, DateOnly.FromDateTime(Now)))
        {
            record.France!.Events.Add(FrenchCashing.Status(due, TimeOnly.FromDateTime(Now)));
            record.Log(Now, FrenchPlatformMessages.CashedSent);
        }
    }

    private static void AddDistrisanitAsExpense(CompanyData data)
    {
        var added = new DateTime(2027, 10, 12, 8, 40, 0);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-FR-0421", SupplierId = "SUP-FR-01", Description = "Fournitures sanitaires", ReferenceNumber = DistrisanitNumber, Date = new DateTime(2027, 10, 11),
            Amount = 1535.50m, UnitPrice = 1535.50m, TaxRate = 20m, TaxAmount = 307.10m, Total = 1842.60m, OriginalCurrency = "EUR", TotalUSD = 2008.43m,
            PaymentMethod = PaymentMethod.BankTransfer, CreatedAt = added, UpdatedAt = added
        });
        var item = data.IncomingEInvoices!.Single(i => i.Number == DistrisanitNumber);
        item.Status = Core.EInvoicing.Incoming.IncomingEInvoiceStatus.AddedAsExpense;
        item.ExpenseId = "EXP-FR-0421";
    }

    // Each screen sets every clock the French windows read, so the figures are those of the design's day.
    private static void SetClocks(ScreenContext context, DateTime now)
    {
        Func<DateTime> clock = () => now;
        SetStatic(typeof(CustomerEInvoicingFieldsViewModel), "Now", clock);
        SetStatic(typeof(FrenchSendModalViewModel), "Now", clock);
        SetStatic(typeof(FrenchEReportingModalViewModel), "Now", clock);
        typeof(IncomingEInvoicesModalViewModel).GetProperty("Now", Any)!.SetValue(context.Shell.IncomingEInvoicesModalViewModel, clock);
        typeof(EInvoiceDetailsModalViewModel).GetField("_now", Any)!.SetValue(context.Shell.EInvoiceDetailsModalViewModel, clock);
    }

    private static void SetStatic(Type type, string name, object value) => type.GetProperty(name, Any)!.SetValue(null, value);

    private static async Task<T> OnUiAsync<T>(Func<T> make) => await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(make);

    private static Task UseAsync(ScreenContext context, SampleBusiness business, DateTime? now = null)
    {
        context.UseBusiness(business);
        SetClocks(context, now ?? Now);
        return context.WaitAsync(100);
    }

    private static async Task OpenSettingsAsync(ScreenContext context, SampleBusiness business, string? scrollTo, bool sandbox = false)
    {
        await UseAsync(context, business, sandbox ? ParisSetUpDay : null);
        var data = App.CompanyManager!.CompanyData!;
        if (sandbox && data.Settings.EInvoicing?.France is { } france)
        {
            france.Environment = EInvoiceEnvironment.Test;
            france.ClientId = "app_sbx_19d4e7a2c60f";
            france.LastConnectedAt = ParisSetUpDay.AddMinutes(-1);
            france.LastAcceptedAt = null;
            data.Settings.EInvoicing.Credentials.FrenchPlatformSecret = "spdp_sk_test_9Wd3Kx7Qp2Lv5Rn8Tc";
        }
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(300);
        context.Shell.SettingsModalViewModel.OpenWithTab(10);
        context.OnDone(() => context.Shell.SettingsModalViewModel.IsOpen = false);
        await context.WaitAsync(1200);
        // The window keeps its scroll from the screen before, so a screen of the top scrolls back to the tab's title.
        context.ScrollTo(scrollTo ?? "Plateforme agréée");
    }

    private static async Task OpenCustomerAsync(ScreenContext context)
    {
        await UseAsync(context, SampleBusiness.Lyon);
        CustomerEInvoicingFieldsViewModel.FrenchDirectoryLookup = _ => Task.FromResult(HotelsDirectory(Now));
        context.ShowAppPage(PageNames.Customers);
        await context.WaitAsync(500);
        var window = context.Shell.CustomerModalsViewModel;
        window.OpenEditModal(new CustomerDisplayItem { Id = HotelsId });
        window.EInvoicingFields.IsOpen = true;
        await window.EInvoicingFields.LookUpDirectoryCommand.ExecuteAsync(null);
        context.OnDone(() => CustomerEInvoicingFieldsViewModel.FrenchDirectoryLookup = null);
        await context.WaitAsync(1000);
        context.ScrollTo("Business");
    }

    private static async Task OpenSendAsync(ScreenContext context, string invoiceId, string? scrollTo = null)
    {
        await UseAsync(context, SampleBusiness.Lyon);
        var data = App.CompanyManager!.CompanyData!;
        if (invoiceId == DraftInvoiceId)
            data.Invoices.Add(DraftForHotels());
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(800);
        context.Shell.FrenchSendModalViewModel.Open(data.Invoices.Single(i => i.Id == invoiceId));
        if (scrollTo == null)
            return;
        await context.WaitAsync(900);
        context.ScrollTo(scrollTo);
    }

    /// <summary>A new job for Hôtels Presqu'île, ready to send on the screens' day.</summary>
    private static Invoice DraftForHotels()
    {
        var lines = new List<LineItem>
        {
            new() { Description = "Remplacement de mitigeurs thermostatiques, chambres 201 à 206", Quantity = 6, UnitPrice = 212m, TaxCodeId = "FR:standard", TaxRate = 20m, ProductId = "PRD-FR-02" },
            new() { Description = "Main-d'œuvre", Quantity = 5, UnitPrice = 58m, TaxCodeId = "FR:standard", TaxRate = 20m, ProductId = "PRD-FR-01", Unit = "h" },
            new() { Description = "Déplacement", Quantity = 1, UnitPrice = 45m, TaxCodeId = "FR:standard", TaxRate = 20m, ProductId = "PRD-FR-03" }
        };
        return new Invoice
        {
            Id = DraftInvoiceId, InvoiceNumber = "FA-2027-0310", CustomerId = HotelsId, IssueDate = Today, DueDate = Today.AddDays(30), SupplyDate = Today,
            LineItems = lines, Subtotal = 1607m, TaxAmount = 321.40m, Total = 1928.40m, Balance = 1928.40m, Status = InvoiceStatus.Draft,
            OriginalCurrency = "EUR", TotalUSD = 2101.96m,
            TaxParts = [new Core.Models.SalesTax.RecordedTaxPart { AgencyId = "fr-dgfip", PartId = "fr-tva-normal", Name = "TVA", Percent = 20m, Taxable = 1607m, Amount = 321.40m }],
            EInvoiceDetails = new Core.EInvoicing.Details.InvoiceEInvoiceDetails
            {
                OrderReference = "BC-2027-0988",
                FranceDelivery = new FrenchDeliveryAddress { Name = "Hôtel Presqu'île Bellecour", Line1 = "9 rue Gasparin", PostCode = "69002", City = "Lyon" }
            }
        };
    }

    private static async Task ShowInvoicesAsync(ScreenContext context)
    {
        await UseAsync(context, SampleBusiness.Lyon);
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(1200);
        // Widens the Invoice column the way dragging its edge does, so the full numbers show.
        App.InvoicesColumnWidths.ResizeColumn("Id", 25);
        context.OnDone(() => App.InvoicesColumnWidths.ResizeColumn("Id", -25));
        await context.WaitAsync(300);
        context.ScrollTo("FA-2027-0306");
    }

    private static async Task OpenDetailsAsync(ScreenContext context, string invoiceId, Action<EInvoiceDetailsModalViewModel>? then = null, string? scrollTo = null)
    {
        await UseAsync(context, SampleBusiness.Lyon);
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(800);
        var data = App.CompanyManager!.CompanyData!;
        var window = context.Shell.EInvoiceDetailsModalViewModel;
        window.Open(data, data.Invoices.Single(i => i.Id == invoiceId));
        then?.Invoke(window);
        if (scrollTo == null)
            return;
        await context.WaitAsync(900);
        context.ScrollTo(scrollTo);
    }

    private static async Task OpenIncomingAsync(ScreenContext context, string number, Action<IncomingEInvoicesModalViewModel>? then = null, string? scrollTo = null,
        Action<CompanyData>? prepare = null)
    {
        await UseAsync(context, SampleBusiness.Lyon);
        prepare?.Invoke(App.CompanyManager!.CompanyData!);
        context.ShowAppPage(PageNames.Expenses);
        await context.WaitAsync(800);
        var window = context.Shell.IncomingEInvoicesModalViewModel;
        window.Open();
        window.SelectedRow = window.Rows.Single(r => r.Item.Number == number);
        then?.Invoke(window);
        if (scrollTo == null)
            return;
        await context.WaitAsync(900);
        context.ScrollTo(scrollTo);
    }

    private static async Task OpenEReportingAsync(ScreenContext context, SampleBusiness business, FrenchReportKind kind, DateOnly day)
    {
        await UseAsync(context, business);
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(800);
        context.Shell.FrenchEReportingModalViewModel.Open(kind, day);
        if (business == SampleBusiness.Paris)
            context.OnDone(() => context.UseBusiness(SampleBusiness.Lyon));
    }
}
