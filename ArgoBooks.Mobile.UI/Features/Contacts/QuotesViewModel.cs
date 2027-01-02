using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Quotes, newest first, with chips for each status the computer gives them.</summary>
public sealed class QuotesViewModel : ContactListViewModel
{
    public const string DraftChip = "draft";
    public const string SentChip = "sent";
    public const string AcceptedChip = "accepted";
    public const string DeclinedChip = "declined";
    public const string ExpiredChip = "expired";

    public QuotesViewModel(IBooksHub? hub = null, IExternalLauncher? launcher = null) : base(hub, launcher)
    {
        Start(
        [
            (DraftChip, "Draft".Translate(), "status"),
            (SentChip, "Sent".Translate(), "status"),
            (AcceptedChip, "Accepted".Translate(), "status"),
            (DeclinedChip, "Declined".Translate(), "status"),
            (ExpiredChip, "Expired".Translate(), "status")
        ]);
    }

    public override string Title => ContactsText.Quotes;

    public override string SearchHint => ContactsText.SearchQuotes;

    public override Geometry EmptyIcon => Icons.RequestQuote;

    public override string EmptyTitle => ContactsText.NoQuotesTitle;

    public override string EmptyMessage => ContactsText.NoQuotesMessage;

    protected override void ApplyArguments(RouteRequest request)
    {
        if (request.Get("status") is { } status && Chips.Any(c => c.Key == status))
            CheckChip(status);
    }

    /// <summary>The chip a quote belongs under; a converted quote was accepted first, so it sits with Accepted.</summary>
    public static string? ChipFor(SnapQuote quote) => quote.IsExpired ? ExpiredChip : quote.Status switch
    {
        "Draft" => DraftChip,
        "Sent" => SentChip,
        "Accepted" or "Converted" => AcceptedChip,
        "Declined" => DeclinedChip,
        _ => null
    };

    protected override ContactListResult Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, string search)
    {
        var today = Today;
        var filtered = AnyOn("status");
        var quotes = books.Lists.Quotes
            .Where(q => Matches(search, q.Number, q.CustomerName, q.Notes, string.Join(' ', q.Lines.Select(l => l.ProductName + " " + l.Description))))
            .Where(q => !filtered || (ChipFor(q) is { } chip && IsOn(chip)))
            .OrderByDescending(q => q.IssueDate)
            .ThenByDescending(q => q.Number, StringComparer.Ordinal)
            .ToList();
        var rows = quotes.Select(q => Row(q, books, today)).ToList();

        var worth = quotes.Where(q => !q.Pending).Sum(q => q.Total);
        var count = ContactsText.Count(rows.Count, "1 quote".Translate(), "{0} quotes".Translate());
        var summary = worth > 0 ? "{0} · {1} in all".TranslateFormat(count, Money.Display(worth)) : count;
        return new ContactListResult(rows, books.Lists.Quotes.Count, summary);
    }

    /// <summary>"Valid until Jan 17" while a quote can still be taken up, otherwise when it was issued.</summary>
    public static string WhenText(SnapQuote quote, DateOnly today)
    {
        if (quote.IsExpired || quote.Status is "Draft" or "Sent")
        {
            var days = quote.ValidUntil.DayNumber - today.DayNumber;
            return days switch
            {
                0 => "Valid until today".Translate(),
                1 => "Valid until tomorrow".Translate(),
                _ => "Valid until {0}".TranslateFormat(ContactsText.Day(quote.ValidUntil, today))
            };
        }
        return "Issued {0}".TranslateFormat(ContactsText.Day(quote.IssueDate, today));
    }

    private static ContactRow Row(SnapQuote quote, PhoneSnapshot books, DateOnly today)
    {
        var (pill, kind, icon) = ContactsText.QuotePill(quote.Status, quote.StatusLabel, quote.IsExpired);
        var name = string.IsNullOrWhiteSpace(quote.CustomerName) ? ContactsText.Quote : quote.CustomerName;
        return new ContactRow
        {
            Key = quote.Id,
            Route = Routes.Quote(quote.Id),
            Title = name,
            Subtitle = WhenText(quote, today),
            Meta = quote.Pending ? ContactsText.RatePending : null,
            Amount = quote.Pending ? null : quote.Total,
            ValueText = quote.Pending ? ContactsText.Foreign(quote.OriginalTotal, quote.Currency, DecimalsFor(books, quote)) : null,
            PillText = pill,
            PillKind = kind,
            PillIcon = icon
        };
    }

    private static int DecimalsFor(PhoneSnapshot books, SnapQuote quote) =>
        string.Equals(quote.Currency, books.Company.Currency.Code, StringComparison.OrdinalIgnoreCase) ? books.Company.Currency.DecimalPlaces : 2;
}
