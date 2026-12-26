using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

internal static class InvoicesModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(Routes.Invoices, r => new InvoicesPage { DataContext = new InvoicesViewModel(r.Get("filter")) });

        Routes.Register("invoice/{id}", r => new InvoiceDetailPage { DataContext = new InvoiceDetailViewModel(r.Get("id") ?? string.Empty) },
            RouteKind.FullScreen, "Invoice");
        Routes.Register(Routes.NewInvoice, r => new NewInvoicePage { DataContext = new NewInvoiceViewModel(r.Get("customerId"), r.Get("edit"), customerName: r.Get("customerName")) },
            RouteKind.FullScreen, "New invoice");
        Routes.Register("invoice/{id}/payment",
            r => new RecordPaymentSheet { DataContext = new RecordPaymentViewModel(r.Get("id") ?? string.Empty, r.Get("edit")) },
            RouteKind.Sheet, "Record a payment");
        Routes.Register("invoice/{id}/remind", r => new SendReminderSheet { DataContext = new SendReminderViewModel(r.Get("id") ?? string.Empty) },
            RouteKind.Sheet, "Send a reminder");

        ScreenCatalog.Register("invoices", ctx => ctx.Shell(Routes.Invoices), "Invoices tab, all invoices");
        ScreenCatalog.Register("invoices-overdue", ctx => ctx.Shell("invoices?filter=overdue"), "Invoices tab, overdue ones by age");
        ScreenCatalog.Register("invoices-pending", ctx =>
        {
            ctx.Books.WithSamplePending();
            return ctx.Shell(Routes.Invoices);
        }, "Invoices tab with an invoice and a payment from this phone");
        ScreenCatalog.Register("invoices-empty", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Lists.Invoices.Clear();
            books.Figures.Receivables = new();
            ctx.Books.SetSnapshot(books);
            return ctx.Shell(Routes.Invoices);
        }, "Invoices tab with no invoices yet");
    
        ScreenCatalog.Register("invoices-search-empty", ctx => ctx.Shell(Routes.Invoices, _ =>
        {
            if (TopModel<InvoicesViewModel>() is { } model)
                model.SearchText = "Zebra";
        }), "Invoices tab when a search finds nothing");
        ScreenCatalog.Register("invoices-first-sync", ctx =>
        {
            ctx.Books.SetSnapshot(null);
            ctx.Books.SetStatus(new SyncStatus { Online = true, Refreshing = true });
            return ctx.Shell(Routes.Invoices);
        }, "Invoices tab before the first books arrive");
        ScreenCatalog.Register("invoices-offline", ctx =>
        {
            var now = ctx.Now.UtcDateTime;
            ctx.Books.SetStatus(new SyncStatus { Online = false, BooksUpdatedAt = now.AddDays(-2), Stale = true, AsOf = now });
            return ctx.Shell("invoices?filter=outstanding");
        }, "Invoices tab offline with books two days old, outstanding filter");

        RegisterDetailScreens();
        RegisterFormScreens();
    }

    private static T? TopModel<T>() where T : class => (MobileApp.Navigator.CurrentPage as Control)?.DataContext as T;

    private static void RegisterFormScreens()
    {
        ScreenCatalog.Register("invoice-new-empty", ctx => ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.NewInvoice)), "New invoice, nothing filled in");
        ScreenCatalog.Register("invoice-new-invalid", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.NewInvoice);
            TopModel<NewInvoiceViewModel>()?.Validate();
        }), "New invoice after Save with nothing filled in");
        ScreenCatalog.Register("invoice-new-filled", ctx => ctx.Shell(Routes.Invoices, nav => FilledForm(nav, ctx.Snapshot)), "New invoice with a customer and two items");
        ScreenCatalog.Register("invoice-new-filled-end", ctx => AtEnd(ctx.Shell(Routes.Invoices, nav => FilledForm(nav, ctx.Snapshot))),
            "The bottom of the filled form: notes and the email switch");
        ScreenCatalog.Register("invoice-new-cannot-send", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Capabilities.InvoiceSend = false;
            ctx.Books.SetSnapshot(books);
            return AtEnd(ctx.Shell(Routes.Invoices, nav => FilledForm(nav, books)));
        }, "New invoice when the computer cannot send invoices");

        ScreenCatalog.Register("sheet-customer-picker", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.NewInvoice);
            _ = AppInvoiceUi.Instance.PickCustomerAsync(ctx.Snapshot);
        }), "Customer picker sheet");
        ScreenCatalog.Register("sheet-new-customer", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.NewInvoice);
            var model = new CustomerPickerViewModel(ctx.Snapshot, _ => { }) { SearchText = "Harbour Bakery" };
            model.StartNewCommand.Execute(null);
            model.NewEmail = "orders@harbourbakery";
            model.UseNewCommand.Execute(null);
            _ = MobileApp.Sheets.ShowAsync(new CustomerPickerSheet { DataContext = model }, AppInvoiceUi.CustomerSheetOptions);
        }), "New customer form inside the customer picker, with a typing slip in the email");
        ScreenCatalog.Register("sheet-product-picker", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.NewInvoice);
            _ = AppInvoiceUi.Instance.PickProductAsync(ctx.Snapshot);
        }), "Product picker sheet with prices");
        ScreenCatalog.Register("sheet-invoice-line", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.NewInvoice);
            var line = new LineEdit("PRD-002", "ProBook 7400 Laptop", 2, 1420.41m, "Last sold at $1,420.41");
            _ = AppInvoiceUi.Instance.EditLineAsync(line, isNew: true, DisplaySettings.Current.Currency);
        }), "Line sheet for a product with its last price");
        ScreenCatalog.Register("sheet-invoice-date", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.NewInvoice);
            _ = AppInvoiceUi.Instance.PickDateAsync("Due date", DateText.Today.AddDays(30));
        }), "Date sheet");
        ScreenCatalog.Register("sheet-payment-method", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.Invoice("INV-2025-022"));
            _ = AppInvoiceUi.Instance.PickOptionAsync("Payment method", ctx.Snapshot.Capabilities.PaymentMethods, "BankTransfer");
        }), "Payment method sheet");
        ScreenCatalog.Register("sheet-discard-invoice", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.NewInvoice);
            _ = AppInvoiceUi.Instance.ConfirmAsync("Discard this invoice?", "What you've added so far won't be kept.", "Discard", destructive: true);
        }), "Asking before a half-made invoice is closed");
        ScreenCatalog.Register("sheet-record-payment", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.Invoice("INV-2025-022"));
            nav.Open(InvoiceRoutes.Payment("INV-2025-022"));
        }), "Record a payment, prefilled with what is left to pay");
        ScreenCatalog.Register("sheet-record-payment-over", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.Invoice("INV-2025-022"));
            var model = new RecordPaymentViewModel("INV-2025-022") { Amount = 900m };
            _ = MobileApp.Sheets.ShowAsync(new RecordPaymentSheet { DataContext = model }, model.SheetOptions);
        }), "Record a payment with more than is left to pay");
        ScreenCatalog.Register("sheet-reminder", ctx => ctx.Shell(Routes.Invoices, nav =>
        {
            nav.Open(Routes.Invoice("INV-2025-024"));
            nav.Open(InvoiceRoutes.Reminder("INV-2025-024"));
        }), "Send a reminder");
    }

    /// <summary>Fills the new invoice form the way a person would, through the pickers, with fixed answers.</summary>
    private static void FilledForm(Navigator nav, PhoneSnapshot books)
    {
        nav.Open(Routes.NewInvoice);
        if (MobileApp.Navigator.CurrentPage is not Control page)
            return;
        var customer = books.Lists.Customers.First(c => c.Id == "CUS-014");
        var products = books.Lists.Products.Where(p => p.Id is "PRD-002" or "PRD-020").ToList();
        var ui = new ScriptedInvoiceUi(new CustomerChoice(customer, null),
            [
                new LineEdit(products.FirstOrDefault(p => p.Id == "PRD-002")?.Id, products.FirstOrDefault(p => p.Id == "PRD-002")?.Name ?? "Laptop", 2, 1420.41m),
                new LineEdit(products.FirstOrDefault(p => p.Id == "PRD-020")?.Id, products.FirstOrDefault(p => p.Id == "PRD-020")?.Name ?? "Data migration", 1, 4113.88m)
            ]);
        var model = new NewInvoiceViewModel(ui: ui);
        page.DataContext = model;
        model.PickCustomerCommand.Execute(null);
        model.AddLineCommand.Execute(null);
        model.AddLineCommand.Execute(null);
        model.Notes = "Thank you for your business.";
    }

    /// <summary>Answers the form's pickers with fixed choices so a render can show a filled form.</summary>
    private sealed class ScriptedInvoiceUi(CustomerChoice customer, List<LineEdit> lines) : IInvoiceUi
    {
        public void Open(string route) => AppInvoiceUi.Instance.Open(route);

        public void CloseModal() => AppInvoiceUi.Instance.CloseModal();

        public void CloseSheet(object? result = null) => AppInvoiceUi.Instance.CloseSheet(result);

        public void Toast(string message) => AppInvoiceUi.Instance.Toast(message);

        public Task<CustomerChoice?> PickCustomerAsync(PhoneSnapshot books) => Task.FromResult<CustomerChoice?>(customer);

        public Task<ProductChoice?> PickProductAsync(PhoneSnapshot books) => Task.FromResult<ProductChoice?>(new ProductChoice(null, 0));

        public Task<LineEditResult?> EditLineAsync(LineEdit line, bool isNew, CurrencyInfo currency)
        {
            var next = lines.Count > 0 ? lines[0] : line;
            if (lines.Count > 0)
                lines.RemoveAt(0);
            return Task.FromResult<LineEditResult?>(new LineEditResult(next, false));
        }

        public Task<DateOnly?> PickDateAsync(string title, DateOnly selected, DateOnly? latest = null) => Task.FromResult<DateOnly?>(null);

        public Task<string?> PickOptionAsync(string title, IReadOnlyList<SnapChoice> options, string? selected) => Task.FromResult<string?>(null);

        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive) => Task.FromResult(false);

        public Task DialAsync(string number) => Task.CompletedTask;

        public Task EmailAsync(string address, string? subject) => Task.CompletedTask;

        public Task OpenUrlAsync(string url) => Task.CompletedTask;
    }

    /// <summary>Shows the bottom of the page that opened last, for renders of what sits below the first screenful.</summary>
    private static Control AtEnd(Control root)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (MobileApp.Navigator.CurrentPage is Control page)
                page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.ScrollToEnd();
        }, DispatcherPriority.Background);
        return root;
    }

    private static void RegisterDetailScreens()
    {
        ScreenCatalog.Register("invoice-detail", ctx =>
        {
            var books = ctx.CopySnapshot();
            var invoice = books.Lists.Invoices.First(i => i.Id == "INV-2025-024");
            var issued = invoice.IssueDate.ToDateTime(new TimeOnly(15, 0), DateTimeKind.Utc);
            invoice.History =
            [
                new SnapHistoryEntry { Action = "Created", At = issued },
                new SnapHistoryEntry { Action = "Published to Portal", At = issued.AddMinutes(2), Details = "Invoice published to online payment portal" },
                new SnapHistoryEntry { Action = "Sent", At = issued.AddMinutes(3), Details = "Invoice sent to kevin@leearchitecture.com" },
                new SnapHistoryEntry { Action = "Resent", At = issued.AddDays(16), Details = "Invoice re-sent to kevin@leearchitecture.com" }
            ];
            ctx.Books.SetSnapshot(books);
            return ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice(invoice.Id)));
        }, "An overdue invoice with its history");
        ScreenCatalog.Register("invoice-detail-history", ctx => AtEnd(ScreenCatalog.All.First(d => d.Name == "invoice-detail").Build(ctx)),
            "The bottom of the overdue invoice: totals and history");
        ScreenCatalog.Register("invoice-detail-attention-end", ctx => AtEnd(ScreenCatalog.All.First(d => d.Name == "invoice-detail-attention").Build(ctx)),
            "The payments of an invoice with a payment from this phone");
        ScreenCatalog.Register("invoice-detail-refunded-end", ctx => AtEnd(ScreenCatalog.All.First(d => d.Name == "invoice-detail-refunded").Build(ctx)),
            "The payments of a refunded invoice");
        ScreenCatalog.Register("invoice-detail-attention", ctx =>
        {
            ctx.Books.WithSamplePending();
            return ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice("INV-2025-024")));
        }, "An invoice whose payment from this phone needs a look");
        ScreenCatalog.Register("invoice-detail-partial", ctx => ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice("INV-2025-022"))),
            "A part-paid overdue invoice");
        ScreenCatalog.Register("invoice-detail-paid", ctx => ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice("INV-2025-021"))),
            "A paid invoice");
        ScreenCatalog.Register("invoice-detail-refunded", ctx => ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice("INV-2025-004"))),
            "A paid invoice with a refund");
        ScreenCatalog.Register("invoice-detail-draft", ctx => ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice("INV-2025-025"))),
            "A draft invoice");
        ScreenCatalog.Register("invoice-detail-pending", ctx =>
        {
            ctx.Books.WithSamplePending();
            var item = ctx.Books.Pending.First(p => p.Kind == PhoneOpKinds.InvoiceCreate);
            return ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice(item.Id)));
        }, "An invoice made on this phone that the computer has not added");
        ScreenCatalog.Register("invoice-detail-cannot-send", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Capabilities.InvoiceSend = false;
            ctx.Books.SetSnapshot(books);
            return ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice("INV-2025-023")));
        }, "An open invoice when the computer cannot send invoices");
    }
}
