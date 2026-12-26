using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>One quote: total and status, its lines and taxes as the computer worked them out, the customer, and its history.</summary>
public sealed class QuoteViewModel : ContactDetailViewModel
{
    public QuoteViewModel(string id, IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(id, hub, launcher)
    {
        Start();
    }

    public override string Title => ContactsText.Quote;

    public override Geometry MissingIcon => Icons.RequestQuote;

    public override string MissingTitle => ContactsText.MissingQuoteTitle;

    protected override DetailContent? Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending)
    {
        if (books.Lists.Quotes.FirstOrDefault(q => q.Id == Id) is not { } quote)
            return null;
        var today = Today;
        var foreign = !string.Equals(quote.Currency, books.Company.Currency.Code, StringComparison.OrdinalIgnoreCase) && quote.Currency.Length > 0;
        // Amounts still waiting for a rate are in the quote's own currency, so they are written with its code.
        string Amount(decimal value) => quote.Pending ? ContactsText.Foreign(value, quote.Currency) : Money.Display(value);
        var (pill, kind, icon) = ContactsText.QuotePill(quote.Status, quote.StatusLabel, quote.IsExpired);

        var facts = new List<Fact>
        {
            new("Issued".Translate(), ContactsText.Day(quote.IssueDate, today)),
            new("Valid until".Translate(), ContactsText.Day(quote.ValidUntil, today))
        };
        var invoice = quote.ConvertedInvoiceId is { } invoiceId ? books.Lists.Invoices.FirstOrDefault(i => i.Id == invoiceId) : null;

        var totals = new List<TotalLine> { new(ContactsText.Subtotal, Amount(quote.Subtotal)) };
        if (quote.TaxParts.Count > 0)
            totals.AddRange(quote.TaxParts.Select(p => new TotalLine($"{p.Name} {p.Percent.ToString("0.###", CultureInfo.CurrentCulture)}%", Amount(p.Amount))));
        else if (quote.Tax != 0)
            totals.Add(new TotalLine(ContactsText.Tax, Amount(quote.Tax)));
        totals.Add(new TotalLine(ContactsText.Total, Amount(quote.Total), IsTotal: true));

        var related = new List<ContactRow>();
        if (books.Lists.Customers.FirstOrDefault(c => c.Id == quote.CustomerId) is { } customer)
            related.Add(new ContactRow { Key = customer.Id, Route = Routes.Customer(customer.Id), Title = customer.Name, Subtitle = ContactsText.First(customer.CompanyName, customer.Email) ?? ContactsText.Customer, ShowChevron = true });
        if (quote.ConvertedInvoiceId is { } converted)
        {
            related.Add(new ContactRow
            {
                Key = converted,
                Route = Routes.Invoice(converted),
                Title = invoice is null ? "Invoice".Translate() : "Invoice {0}".TranslateFormat(ContactsText.Number(invoice.Number)),
                Subtitle = "Made from this quote".Translate(),
                Icon = Icons.ReceiptLong,
                IconTint = -1,
                ShowChevron = true
            });
        }

        var sections = new List<DetailSection>();
        if (related.Count > 0)
            sections.Add(new DetailSection(invoice is null && quote.ConvertedInvoiceId is null ? ContactsText.SectionCustomer : "Customer and invoice".Translate(), related));
        if (quote.History.Count > 0)
            sections.Add(new DetailSection(ContactsText.SectionHistory, HistoryRows(quote, books.GeneratedAt, today)));

        return new DetailContent
        {
            Name = string.IsNullOrWhiteSpace(quote.CustomerName) ? ContactsText.Quote : quote.CustomerName,
            AvatarName = quote.CustomerName,
            Subtitle = "Quote {0}".TranslateFormat(ContactsText.Number(quote.Number)),
            HeroLabel = ContactsText.Total,
            HeroAmount = quote.Pending ? null : quote.Total,
            HeroText = quote.Pending ? ContactsText.Foreign(quote.OriginalTotal, quote.Currency) : null,
            PillText = pill,
            PillKind = kind,
            PillIcon = icon,
            HeroNote = QuotesViewModel.WhenText(quote, today),
            Facts = facts,
            Items = quote.Lines.Select(l => Line(l, Amount)).ToList(),
            Totals = totals,
            ItemsNote = quote.Pending ? "Shown in {0} while the exchange rate is pending.".TranslateFormat(quote.Currency)
                : foreign ? "Quoted in {0} as {1}.".TranslateFormat(quote.Currency, ContactsText.Foreign(quote.OriginalTotal, quote.Currency)) : null,
            Sections = sections,
            Notes = quote.Notes
        };
    }

    private static ItemLine Line(SnapLine line, Func<decimal, string> amount)
    {
        var title = ContactsText.First(line.ProductName, line.Description) ?? ContactsText.Quote;
        var each = $"{ProductsViewModel.Quantity(line.Quantity)} × {amount(line.UnitPrice)}";
        var detail = ContactsText.Join([each, line.Discount > 0 ? "{0} off".TranslateFormat(amount(line.Discount)) : null]);
        if (!string.IsNullOrWhiteSpace(line.ProductName) && !string.IsNullOrWhiteSpace(line.Description) && line.Description != line.ProductName)
            detail += "\n" + line.Description.Trim();
        return new ItemLine(title, detail, amount(line.Amount));
    }

    /// <summary>Oldest first, so the history reads as a story; a time after the books were made shows as that moment.</summary>
    public static List<ContactRow> HistoryRows(SnapQuote quote, DateTime generatedAt, DateOnly today) =>
        quote.History.OrderBy(h => h.At).Select((h, i) =>
        {
            var at = h.At > generatedAt ? generatedAt : h.At;
            var local = new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)).ToLocalTime();
            return new ContactRow
            {
                Key = $"{quote.Id}/history/{i}",
                Title = h.Action,
                Subtitle = ContactsText.Join([ContactsText.Day(DateOnly.FromDateTime(local.DateTime), today), DateText.Time(local), h.Details]),
                Icon = h.Action switch
                {
                    "Created" => Icons.Edit,
                    "Sent" => Icons.Outbox,
                    "Accepted" => Icons.CheckCircle,
                    "Declined" => Icons.Close,
                    "Converted" => Icons.ReceiptLong,
                    _ => Icons.History
                },
                IconTint = 5
            };
        }).ToList();
}
