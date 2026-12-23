using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>Every word Home and its sheets show, with the small rules for plurals, periods and date ranges.</summary>
public static class HomeText
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public const string NeedsALook = "Needs a look";
    public const string CashFlow = "Cash flow";
    public const string TopSpending = "Top spending";
    public const string RecentActivity = "Recent activity";
    public const string QuickActions = "Quick actions";
    public const string SeeAll = "See all";
    public const string SendNow = "Send now";
    public const string Remind = "Remind";
    public const string EverythingElse = "Everything else";
    public const string NoSpending = "No spending in this period.";
    public const string NothingYet = "Nothing here yet. Expenses, sales and invoices show up here as they're added.";
    public const string RatesPending = "Not counting amounts that wait for an exchange rate.";
    public const string RatePending = "Rate pending";
    public const string NoSales = "No sales in this period";
    public const string PeriodSheetTitle = "Period";
    public const string CompaniesSheetTitle = "Companies";
    public const string AddCompany = "Add a company";
    public const string AddCompanyDetail = "Pair this phone with another company";
    public const string NotPairedTitle = "Connect to your computer";
    public const string NotPairedMessage = "Pair this phone with Argo Books on your computer to see your books here.";
    public const string NotPairedAction = "Pair this phone";
    public const string AppStoreUrl = "https://play.google.com/store/apps/details?id=com.argorobots.argobooks";

    /// <summary>"1 receipt" or "3 receipts".</summary>
    public static string Count(int count, string singular, string plural) =>
        count == 1 ? "1 " + singular : count.ToString(En) + " " + plural;

    /// <summary>The chip and sheet name of a period: "This month", "Last 12 months".</summary>
    public static string PeriodName(string key, string? fallback = null) => key switch
    {
        SnapPeriodKeys.ThisMonth => "This month",
        SnapPeriodKeys.LastMonth => "Last month",
        SnapPeriodKeys.ThisQuarter => "This quarter",
        SnapPeriodKeys.ThisYear => "This year",
        SnapPeriodKeys.LastYear => "Last year",
        SnapPeriodKeys.Last12Months => "Last 12 months",
        _ => string.IsNullOrWhiteSpace(fallback) ? key : Sentence(fallback)
    };

    /// <summary>The hero's label: "Profit this month", "Loss last month", "Profit in the last 12 months".</summary>
    public static string HeroLabel(string key, bool loss, string? fallback = null)
    {
        var word = loss ? "Loss" : "Profit";
        return key switch
        {
            SnapPeriodKeys.ThisMonth => word + " this month",
            SnapPeriodKeys.LastMonth => word + " last month",
            SnapPeriodKeys.ThisQuarter => word + " this quarter",
            SnapPeriodKeys.ThisYear => word + " this year",
            SnapPeriodKeys.LastYear => word + " last year",
            SnapPeriodKeys.Last12Months => word + " in the last 12 months",
            _ => word + ", " + PeriodName(key, fallback).ToLowerInvariant()
        };
    }

    /// <summary>What the hero compares with: "November", "last quarter", "2025", "the 12 months before".</summary>
    public static string PreviousLong(string key, SnapPeriodTotals? previous) => key switch
    {
        SnapPeriodKeys.ThisMonth or SnapPeriodKeys.LastMonth when previous is not null => previous.From.ToString("MMMM", En),
        SnapPeriodKeys.ThisQuarter => "last quarter",
        SnapPeriodKeys.ThisYear => "last year",
        SnapPeriodKeys.LastYear when previous is not null => previous.From.Year.ToString(En),
        SnapPeriodKeys.Last12Months => "the 12 months before",
        _ => "the period before"
    };

    /// <summary>The same comparison short enough for a tile: "Nov", "Q3", "2025".</summary>
    public static string PreviousShort(string key, SnapPeriodTotals? previous)
    {
        if (previous is null)
            return "before";
        return key switch
        {
            SnapPeriodKeys.ThisMonth or SnapPeriodKeys.LastMonth => previous.From.ToString("MMM", En),
            SnapPeriodKeys.ThisQuarter => "Q" + ((previous.From.Month - 1) / 3 + 1).ToString(En),
            SnapPeriodKeys.ThisYear or SnapPeriodKeys.LastYear => previous.From.Year.ToString(En),
            SnapPeriodKeys.Last12Months => "year before",
            _ => "before"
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
            var year = thisYear ? string.Empty : (dayFirst ? " " : ", ") + from.Year.ToString(En);
            return dayFirst
                ? $"{from.Day} – {to.Day} {month}{year}"
                : $"{month} {from.Day} – {to.Day}{year}";
        }
        if (from.Year == to.Year)
        {
            var year = thisYear ? string.Empty : (dayFirst ? " " : ", ") + to.Year.ToString(En);
            return $"{Day(from, dayFirst, false)} – {Day(to, dayFirst, false)}{year}";
        }
        return $"{Day(from, dayFirst, true)} – {Day(to, dayFirst, true)}";
    }

    /// <summary>"42 receipts", "1 sale" or "3 items" for the things waiting on this phone.</summary>
    public static string Things(IReadOnlyCollection<PendingItem> items)
    {
        var nouns = items.Select(Noun).Distinct().ToList();
        var (singular, plural) = nouns.Count == 1 ? nouns[0] : ("item", "items");
        return Count(items.Count, singular, plural);
    }

    /// <summary>What one waiting item is called in a sentence.</summary>
    public static (string Singular, string Plural) Noun(PendingItem item) => item.Kind switch
    {
        PhoneOpKinds.ExpenseAdd when item.Source is PhoneOpSources.Scan or PhoneOpSources.Share => ("receipt", "receipts"),
        PhoneOpKinds.ExpenseAdd => ("expense", "expenses"),
        PhoneOpKinds.ReceiptAttach => ("receipt", "receipts"),
        PhoneOpKinds.RevenueAdd => ("sale", "sales"),
        PhoneOpKinds.TripAdd => ("trip", "trips"),
        PhoneOpKinds.PaymentRecord => ("payment", "payments"),
        PhoneOpKinds.InvoiceCreate => ("invoice", "invoices"),
        PhoneOpKinds.InvoiceRemind => ("reminder", "reminders"),
        _ => ("item", "items")
    };

    /// <summary>"Kevin Lee", "Kevin Lee and Robert Kim", "Kevin Lee, Robert Kim and 2 more".</summary>
    public static string Names(IReadOnlyList<string> names)
    {
        return names.Count switch
        {
            0 => string.Empty,
            1 => names[0],
            2 => names[0] + " and " + names[1],
            3 => $"{names[0]}, {names[1]} and {names[2]}",
            _ => $"{names[0]}, {names[1]} and {names.Count - 2} more"
        };
    }

    /// <summary>A whole percentage with a real minus sign: "18%", "−28%".</summary>
    public static string Percent(decimal fraction)
    {
        var whole = Math.Round(fraction * 100m, 0, MidpointRounding.AwayFromZero);
        var text = Math.Abs(whole).ToString("0", En) + "%";
        return whole < 0 ? Money.MinusSign + text : text;
    }

    /// <summary>A share of a whole for meter rows: "89% of spending", "Under 1% of spending".</summary>
    public static string Share(decimal part, decimal whole)
    {
        if (whole <= 0)
            return string.Empty;
        var fraction = part / whole;
        return fraction > 0 && fraction < 0.005m ? "Under 1% of spending" : Percent(fraction) + " of spending";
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
