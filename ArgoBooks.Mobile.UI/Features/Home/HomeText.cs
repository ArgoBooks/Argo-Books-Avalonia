using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>Every word Home and its sheets show, with the small rules for plurals, periods and date ranges.</summary>
public static class HomeText
{
    private static CultureInfo En => PhoneLanguage.Culture;

    public static string NeedsALook => "Needs a look".Translate();
    public static string CashFlow => "Cash flow".Translate();
    public static string TopSpending => "Top spending".Translate();
    public static string RecentActivity => "Recent activity".Translate();
    public static string QuickActions => "Quick actions".Translate();
    public static string SeeAll => "See all".Translate();
    public static string SendNow => "Send now".Translate();
    public static string Remind => "Remind".Translate();
    public static string EverythingElse => "Everything else".Translate();
    public static string NoSpending => "No spending in this period.".Translate();
    public static string NothingYet => "Nothing here yet. Expenses, sales and invoices show up here as they're added.".Translate();
    public static string RatesPending => "Not counting amounts that wait for an exchange rate.".Translate();
    public static string RatePending => "Rate pending".Translate();
    public static string NoSales => "No sales in this period".Translate();
    public static string PeriodSheetTitle => "Period".Translate();
    public static string CompaniesSheetTitle => "Companies".Translate();
    public static string AddCompany => "Add a company".Translate();
    public static string AddCompanyDetail => "Pair this phone with another company".Translate();
    public static string NotPairedTitle => "Connect to your computer".Translate();
    public static string NotPairedMessage => "Pair this phone with Argo Books on your computer to see your books here.".Translate();
    public static string NotPairedAction => "Pair this phone".Translate();
    public const string AppStoreUrl = "https://play.google.com/store/apps/details?id=com.argorobots.argobooks";

    /// <summary>"1 receipt" or "3 receipts", from the two texts already translated.</summary>
    public static string Count(int count, string one, string many) => StringExtensions.Plural(count, one, many);

    /// <summary>The chip and sheet name of a period: "This month", "Last 12 months".</summary>
    public static string PeriodName(string key, string? fallback = null) => key switch
    {
        SnapPeriodKeys.ThisMonth => "This month".Translate(),
        SnapPeriodKeys.LastMonth => "Last month".Translate(),
        SnapPeriodKeys.ThisQuarter => "This quarter".Translate(),
        SnapPeriodKeys.ThisYear => "This year".Translate(),
        SnapPeriodKeys.LastYear => "Last year".Translate(),
        SnapPeriodKeys.Last12Months => "Last 12 months".Translate(),
        _ => string.IsNullOrWhiteSpace(fallback) ? key : Sentence(fallback).Translate()
    };

    /// <summary>The hero's label: "Profit this month", "Loss last month", "Profit in the last 12 months".</summary>
    public static string HeroLabel(string key, bool loss, string? fallback = null)
    {
        return (key, loss) switch
        {
            (SnapPeriodKeys.ThisMonth, false) => "Profit this month".Translate(),
            (SnapPeriodKeys.ThisMonth, true) => "Loss this month".Translate(),
            (SnapPeriodKeys.LastMonth, false) => "Profit last month".Translate(),
            (SnapPeriodKeys.LastMonth, true) => "Loss last month".Translate(),
            (SnapPeriodKeys.ThisQuarter, false) => "Profit this quarter".Translate(),
            (SnapPeriodKeys.ThisQuarter, true) => "Loss this quarter".Translate(),
            (SnapPeriodKeys.ThisYear, false) => "Profit this year".Translate(),
            (SnapPeriodKeys.ThisYear, true) => "Loss this year".Translate(),
            (SnapPeriodKeys.LastYear, false) => "Profit last year".Translate(),
            (SnapPeriodKeys.LastYear, true) => "Loss last year".Translate(),
            (SnapPeriodKeys.Last12Months, false) => "Profit in the last 12 months".Translate(),
            (SnapPeriodKeys.Last12Months, true) => "Loss in the last 12 months".Translate(),
            (_, false) => "Profit, {0}".TranslateFormat(PhoneLanguage.MidSentence(PeriodName(key, fallback))),
            (_, true) => "Loss, {0}".TranslateFormat(PhoneLanguage.MidSentence(PeriodName(key, fallback)))
        };
    }

    /// <summary>What the hero compares with: "November", "last quarter", "2025", "the 12 months before".</summary>
    public static string PreviousLong(string key, SnapPeriodTotals? previous) => key switch
    {
        SnapPeriodKeys.ThisMonth or SnapPeriodKeys.LastMonth when previous is not null => previous.From.ToString("MMMM", En),
        SnapPeriodKeys.ThisQuarter => "last quarter".Translate(),
        SnapPeriodKeys.ThisYear => "last year".Translate(),
        SnapPeriodKeys.LastYear when previous is not null => previous.From.Year.ToString(CultureInfo.InvariantCulture),
        SnapPeriodKeys.Last12Months => "the 12 months before".Translate(),
        _ => "the period before".Translate()
    };

    /// <summary>The same comparison short enough for a tile: "Nov", "Q3", "2025".</summary>
    public static string PreviousShort(string key, SnapPeriodTotals? previous)
    {
        if (previous is null)
            return "before".Translate();
        return key switch
        {
            SnapPeriodKeys.ThisMonth or SnapPeriodKeys.LastMonth => previous.From.ToString("MMM", En),
            SnapPeriodKeys.ThisQuarter => "Q{0}".TranslateFormat((previous.From.Month - 1) / 3 + 1),
            SnapPeriodKeys.ThisYear or SnapPeriodKeys.LastYear => previous.From.Year.ToString(CultureInfo.InvariantCulture),
            SnapPeriodKeys.Last12Months => "year before".Translate(),
            _ => "before".Translate()
        };
    }

    /// <summary>A date range the way the company writes dates: "Dec 1 – 23", "Oct 1 – Dec 23", "Dec 24, 2025 – Dec 23, 2026".</summary>
    public static string Range(DateOnly from, DateOnly to, DateOnly today, bool dayFirst)
    {
        if (to < from)
            (from, to) = (to, from);
        var thisYear = from.Year == today.Year && to.Year == today.Year;
        if (from.Year == to.Year && from.Month == to.Month)
        {
            if (from == to)
                return Day(from, dayFirst, !thisYear);
            var month = from.ToString("MMM", En);
            var year = thisYear ? string.Empty : (dayFirst ? " " : ", ") + from.Year.ToString(CultureInfo.InvariantCulture);
            return dayFirst
                ? $"{from.Day} – {to.Day} {month}{year}"
                : $"{month} {from.Day} – {to.Day}{year}";
        }
        if (from.Year == to.Year)
        {
            var year = thisYear ? string.Empty : (dayFirst ? " " : ", ") + to.Year.ToString(CultureInfo.InvariantCulture);
            return $"{Day(from, dayFirst, false)} – {Day(to, dayFirst, false)}{year}";
        }
        return $"{Day(from, dayFirst, true)} – {Day(to, dayFirst, true)}";
    }

    /// <summary>"42 receipts", "1 sale" or "3 items" for the things waiting on this phone.</summary>
    public static string Things(IReadOnlyCollection<PendingItem> items)
    {
        var nouns = items.Select(Noun).Distinct().ToList();
        var (one, many) = nouns.Count == 1 ? nouns[0] : ("1 item".Translate(), "{0} items".Translate());
        return Count(items.Count, one, many);
    }

    /// <summary>How one kind of waiting item is counted: "1 receipt" and "{0} receipts".</summary>
    public static (string One, string Many) Noun(PendingItem item) => item.Kind switch
    {
        PhoneOpKinds.ExpenseAdd when item.Source is PhoneOpSources.Scan or PhoneOpSources.Share => ("1 receipt".Translate(), "{0} receipts".Translate()),
        PhoneOpKinds.ExpenseAdd => ("1 expense".Translate(), "{0} expenses".Translate()),
        PhoneOpKinds.ReceiptAttach => ("1 receipt".Translate(), "{0} receipts".Translate()),
        PhoneOpKinds.RevenueAdd => ("1 sale".Translate(), "{0} sales".Translate()),
        PhoneOpKinds.TripAdd => ("1 trip".Translate(), "{0} trips".Translate()),
        PhoneOpKinds.PaymentRecord => ("1 payment".Translate(), "{0} payments".Translate()),
        PhoneOpKinds.InvoiceCreate => ("1 invoice".Translate(), "{0} invoices".Translate()),
        PhoneOpKinds.InvoiceRemind => ("1 reminder".Translate(), "{0} reminders".Translate()),
        _ => ("1 item".Translate(), "{0} items".Translate())
    };

    /// <summary>"Kevin Lee", "Kevin Lee and Robert Kim", "Kevin Lee, Robert Kim and 2 more".</summary>
    public static string Names(IReadOnlyList<string> names)
    {
        return names.Count switch
        {
            0 => string.Empty,
            1 => names[0],
            2 => "{0} and {1}".TranslateFormat(names[0], names[1]),
            3 => "{0}, {1} and {2}".TranslateFormat(names[0], names[1], names[2]),
            _ => "{0}, {1} and {2} more".TranslateFormat(names[0], names[1], names.Count - 2)
        };
    }

    /// <summary>A whole percentage with a real minus sign: "18%", "−28%".</summary>
    public static string Percent(decimal fraction)
    {
        var whole = Math.Round(fraction * 100m, 0, MidpointRounding.AwayFromZero);
        var text = Math.Abs(whole).ToString("0", CultureInfo.InvariantCulture) + "%";
        return whole < 0 ? Money.MinusSign + text : text;
    }

    /// <summary>A share of a whole for meter rows: "89% of spending", "Under 1% of spending".</summary>
    public static string Share(decimal part, decimal whole)
    {
        if (whole <= 0)
            return string.Empty;
        var fraction = part / whole;
        return fraction > 0 && fraction < 0.005m ? "Under 1% of spending".Translate() : "{0} of spending".TranslateFormat(Percent(fraction));
    }

    private static string Day(DateOnly date, bool dayFirst, bool withYear)
    {
        var pattern = dayFirst ? "d MMM" : "MMM d";
        if (withYear)
            pattern += dayFirst ? " yyyy" : ", yyyy";
        return date.ToString(pattern, En);
    }

    private static string Sentence(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length == 0 ? trimmed : char.ToUpperInvariant(trimmed[0]) + trimmed[1..].ToLowerInvariant();
    }
}
