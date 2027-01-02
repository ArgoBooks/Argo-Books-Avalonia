using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>One customer: what they owe, how to reach them, this year's figures, invoices, payments and sales.</summary>
public sealed class CustomerViewModel : ContactDetailViewModel
{
    public const int MaxRows = 5;

    public CustomerViewModel(string id, IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(id, hub, launcher)
    {
        Start();
    }

    public override string Title => ContactsText.Customer;

    public override Geometry MissingIcon => Icons.Person;

    public override string MissingTitle => ContactsText.MissingCustomerTitle;

    /// <summary>The new invoice form, with this customer already picked.</summary>
    public string NewInvoiceRoute => Routes.NewInvoice + "?customerId=" + Uri.EscapeDataString(Id);

    protected override void RunActionCore() => Navigate(NewInvoiceRoute);

    protected override DetailContent? Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending)
    {
        if (books.Lists.Customers.FirstOrDefault(c => c.Id == Id) is not { } customer)
            return null;
        var today = Today;
        var waiting = PendingLinks.Waiting(pending, books).ToList();
        var invoices = ContactFigures.InvoicesFor(books, Id).ToList();

        var overdue = customer.Overdue > 0;
        return new DetailContent
        {
            Name = customer.Name,
            AvatarName = customer.Name,
            Subtitle = ContactsText.First(Different(customer.CompanyName, customer.Name), customer.Email, customer.Phone),
            HeroLabel = ContactsText.OwesYou,
            HeroAmount = customer.Balance,
            PillText = overdue ? ContactsText.ChipOverdue : null,
            PillKind = PillKind.Critical,
            PillIcon = overdue ? Icons.WarningOutline : null,
            HeroNote = BalanceNote(customer),
            ActionText = ContactsText.NewInvoice,
            ActionIcon = Icons.Add,
            ContactLines = ContactLinesFor(customer.Phone, customer.Email, customer.Address),
            Facts = Facts(books, customer, today),
            Sections = new[]
            {
                InvoiceSection(invoices, waiting, today),
                PaymentSection(invoices, waiting, today),
                SalesSection(books, waiting, today)
            }.Where(s => s is not null).Select(s => s!).ToList(),
            Notes = customer.Notes
        };
    }

    /// <summary>"2 open invoices · $764.82 overdue", "1 open invoice, overdue", or that nothing is owed.</summary>
    public static string BalanceNote(SnapCustomer customer)
    {
        if (customer.Balance <= 0)
            return ContactsText.NothingOwed;
        var open = ContactsText.Count(customer.OpenInvoiceCount, "1 open invoice".Translate(), "{0} open invoices".Translate());
        var text = customer.Overdue <= 0 ? open
            : customer.Overdue >= customer.Balance ? "{0}, all overdue".TranslateFormat(open)
            : "{0} · {1} overdue".TranslateFormat(open, Money.Display(customer.Overdue));
        return customer.Pending ? "{0} · part waits for an exchange rate".TranslateFormat(text) : text;
    }

    private static List<Fact> Facts(PhoneSnapshot books, SnapCustomer customer, DateOnly today)
    {
        var facts = new List<Fact>();
        if (ContactFigures.HasOlderSales(books, customer))
            facts.Add(new Fact("Customer since".Translate(), "Before {0}".TranslateFormat(DateText.Month(books.HistoryFrom))));
        else if (ContactFigures.FirstSeen(books, customer.Id) is { } first)
            facts.Add(new Fact("Customer since".Translate(), DateText.Month(first)));
        if (customer.LastActivity is { } last)
            facts.Add(new Fact("Last activity".Translate(), ContactsText.Day(last, today)));
        facts.Add(new Fact("Billed this year".Translate(), Money.Display(ContactFigures.BilledTo(books, customer.Id, today.Year))));
        facts.Add(new Fact("Paid this year".Translate(), Money.Display(ContactFigures.PaidBy(books, customer.Id, today.Year))));
        facts.Add(new Fact("Lifetime sales".Translate(), Money.Display(customer.LifetimeSales)));
        if (!string.Equals(customer.Status, "Active", StringComparison.OrdinalIgnoreCase) && customer.Status.Length > 0)
            facts.Add(new Fact("Status".Translate(), ContactsText.StatusText(customer.Status)));
        if (customer.Tags.Count > 0)
            facts.Add(new Fact("Tags".Translate(), string.Join(", ", customer.Tags)));
        return facts;
    }

    private DetailSection? InvoiceSection(List<SnapInvoice> invoices, List<PendingItem> waiting, DateOnly today)
    {
        var rows = waiting
            .Where(i => i.Kind == PhoneOpKinds.InvoiceCreate && PendingLinks.Data<InvoiceCreateData>(i)?.CustomerId == Id)
            .Select(i => PendingRow(i, ContactsText.NewInvoice, Icons.ReceiptLong))
            .ToList();
        var open = invoices.Where(i => i.IsOpen).OrderByDescending(i => i.IsOverdue).ThenBy(i => i.DueDate).ToList();
        var others = invoices.Where(i => !i.IsOpen).OrderByDescending(i => i.IssueDate).Take(Math.Max(0, MaxRows - open.Count - rows.Count));
        rows.AddRange(open.Concat(others).Select(i => InvoiceRow(i, today)));
        return rows.Count == 0 ? null : new DetailSection(ContactsText.SectionInvoices, rows,
            invoices.Count > rows.Count(r => r.Pending is null) ? "Showing {0} of {1} invoices".TranslateFormat(rows.Count(r => r.Pending is null), invoices.Count) : null);
    }

    public static ContactRow InvoiceRow(SnapInvoice invoice, DateOnly today)
    {
        var (pill, kind, icon) = ContactsText.InvoicePill(invoice.Status, invoice.StatusLabel);
        var when = invoice.IsDraft ? "Not sent yet".Translate()
            : invoice.IsOpen ? DateText.Due(invoice.DueDate, today)
            : "Issued {0}".TranslateFormat(ContactsText.Day(invoice.IssueDate, today));
        var amount = invoice.IsOpen ? invoice.Balance : invoice.Total;
        return new ContactRow
        {
            Key = invoice.Id,
            Route = Routes.Invoice(invoice.Id),
            Title = ContactsText.Number(invoice.Number),
            Subtitle = when,
            Meta = invoice.Pending ? ContactsText.RatePending : null,
            Icon = Icons.ReceiptLong,
            IconTint = -1,
            Amount = invoice.Pending ? null : amount,
            ValueText = invoice.Pending ? ContactsText.Foreign(invoice.IsOpen ? invoice.OriginalBalance : invoice.OriginalTotal, invoice.Currency) : null,
            PillText = pill,
            PillKind = kind,
            PillIcon = icon
        };
    }

    private static DetailSection? PaymentSection(List<SnapInvoice> invoices, List<PendingItem> waiting, DateOnly today)
    {
        var byId = invoices.ToDictionary(i => i.Id);
        var rows = waiting
            .Where(i => i.Kind == PhoneOpKinds.PaymentRecord && PendingLinks.Data<PaymentRecordData>(i) is { } data && byId.ContainsKey(data.InvoiceId))
            .Select(i => PendingRow(i, "Payment".Translate(), Icons.Payments, MoneyDirection.In))
            .ToList();
        var paid = invoices
            .SelectMany(i => i.Payments.Select(p => (Invoice: i, Payment: p)))
            .OrderByDescending(x => x.Payment.Date)
            .ToList();
        rows.AddRange(paid.Take(Math.Max(0, MaxRows - rows.Count)).Select(x => PaymentRow(x.Invoice, x.Payment, today)));
        return rows.Count == 0 ? null : new DetailSection(ContactsText.SectionPayments, rows,
            paid.Count > rows.Count(r => r.Pending is null) ? "Showing {0} of {1} payments".TranslateFormat(rows.Count(r => r.Pending is null), paid.Count) : null);
    }

    public static ContactRow PaymentRow(SnapInvoice invoice, SnapPayment payment, DateOnly today)
    {
        var kind = ContactFigures.KindOf(payment);
        var title = kind switch
        {
            ContactFigures.PaymentKind.WriteOff => "Written off".Translate(),
            ContactFigures.PaymentKind.CreditNote => "Credit note".Translate(),
            ContactFigures.PaymentKind.Refund => "Refund".Translate(),
            _ => ContactsText.First(payment.PaymentMethodLabel, payment.PaymentMethod) ?? "Payment".Translate()
        };
        return new ContactRow
        {
            Key = invoice.Id + "/" + payment.Id,
            Route = Routes.Invoice(invoice.Id),
            Title = title,
            Subtitle = ContactsText.Join([ContactsText.Number(invoice.Number), ContactsText.Day(payment.Date, today)]),
            Meta = invoice.Pending ? ContactsText.RatePending : null,
            Icon = kind == ContactFigures.PaymentKind.Payment ? Icons.Payments : Icons.Undo,
            IconTint = kind == ContactFigures.PaymentKind.Payment ? -1 : 5,
            Amount = invoice.Pending ? null : payment.Amount,
            ValueText = invoice.Pending ? ContactsText.Foreign(payment.Amount, invoice.Currency) : null,
            Direction = kind == ContactFigures.PaymentKind.Payment ? MoneyDirection.In : MoneyDirection.None
        };
    }

    private DetailSection? SalesSection(PhoneSnapshot books, List<PendingItem> waiting, DateOnly today)
    {
        var rows = waiting
            .Where(i => i.Kind == PhoneOpKinds.RevenueAdd && PendingLinks.Data<TransactionAddData>(i)?.CounterpartyId == Id)
            .Select(i => PendingRow(i, PendingLinks.Data<TransactionAddData>(i) is { } d ? ContactsText.First(d.Description, i.Title) ?? i.Title : i.Title, Icons.Sell, MoneyDirection.In))
            .ToList();
        var sales = ContactFigures.SalesTo(books, Id).OrderByDescending(t => t.Date).ToList();
        rows.AddRange(sales.Take(Math.Max(0, MaxRows - rows.Count)).Select(t => TransactionRow(t, today)));
        return rows.Count == 0 ? null : new DetailSection(ContactsText.SectionSales, rows,
            sales.Count > rows.Count(r => r.Pending is null) ? "Showing {0} of {1} sales".TranslateFormat(rows.Count(r => r.Pending is null), sales.Count) : null);
    }

    private static string? Different(string? value, string other) =>
        string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase) ? null : value;
}
