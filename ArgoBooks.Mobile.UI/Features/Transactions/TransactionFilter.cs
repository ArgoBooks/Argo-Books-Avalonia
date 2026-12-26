using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

public enum TransactionSegment { All, MoneyIn, MoneyOut }

public enum PeriodChoice { AllTime, ThisMonth, LastMonth, ThisQuarter, ThisYear, LastYear, Last12Months, Custom }

public enum ReceiptChoice { Any, With, Without }

/// <summary>Days from From to To, both included.</summary>
public readonly record struct DayRange(DateOnly From, DateOnly To)
{
    public bool Contains(DateOnly day) => day >= From && day <= To;

    /// <summary>The range with its ends in order, whichever way they were picked.</summary>
    public static DayRange Between(DateOnly a, DateOnly b) => a <= b ? new DayRange(a, b) : new DayRange(b, a);
}

/// <summary>What the transactions list shows: the segment, the search and the filters under the chips.</summary>
public sealed record TransactionFilter
{
    public static TransactionFilter Default { get; } = new();

    public TransactionSegment Segment { get; init; }

    public PeriodChoice Period { get; init; }

    /// <summary>The days picked for <see cref="PeriodChoice.Custom"/>.</summary>
    public DayRange? Custom { get; init; }

    /// <summary>A category name, as the books name it.</summary>
    public string? Category { get; init; }

    /// <summary>A payment method value, such as "CreditCard".</summary>
    public string? PaymentMethod { get; init; }

    public ReceiptChoice Receipt { get; init; }

    public string? CounterpartyId { get; init; }

    /// <summary>The supplier or customer name the counterparty chip shows.</summary>
    public string? CounterpartyName { get; init; }

    public string Search { get; init; } = string.Empty;

    /// <summary>How many filters narrow the list, leaving out the segment and the search.</summary>
    public int Count =>
        (Period != PeriodChoice.AllTime ? 1 : 0) +
        (Category is null ? 0 : 1) +
        (PaymentMethod is null ? 0 : 1) +
        (Receipt != ReceiptChoice.Any ? 1 : 0) +
        (CounterpartyId is null ? 0 : 1);

    public bool HasFilters => Count > 0;

    public bool IsSearching => !string.IsNullOrWhiteSpace(Search);

    /// <summary>The same segment and search with every filter taken off.</summary>
    public TransactionFilter WithoutFilters() => this with
    {
        Period = PeriodChoice.AllTime,
        Custom = null,
        Category = null,
        PaymentMethod = null,
        Receipt = ReceiptChoice.Any,
        CounterpartyId = null,
        CounterpartyName = null
    };

    public DayRange? Range(DateOnly today) => Periods.Range(Period, today, Custom);
}

/// <summary>The period chip's choices, their words and their days, counted the way the computer's dashboard counts them.</summary>
public static class Periods
{
    /// <summary>The choices in the order the period sheet lists them; custom dates come last on their own row.</summary>
    public static IReadOnlyList<PeriodChoice> Choices { get; } =
    [
        PeriodChoice.AllTime, PeriodChoice.ThisMonth, PeriodChoice.LastMonth, PeriodChoice.ThisQuarter,
        PeriodChoice.ThisYear, PeriodChoice.LastYear, PeriodChoice.Last12Months
    ];

    /// <summary>The days a period covers on a given day; null for all time. Periods that are still running end today, as on the computer.</summary>
    public static DayRange? Range(PeriodChoice period, DateOnly today, DayRange? custom = null)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        return period switch
        {
            PeriodChoice.ThisMonth => new DayRange(monthStart, today),
            PeriodChoice.LastMonth => new DayRange(monthStart.AddMonths(-1), monthStart.AddDays(-1)),
            PeriodChoice.ThisQuarter => new DayRange(new DateOnly(today.Year, (today.Month - 1) / 3 * 3 + 1, 1), today),
            PeriodChoice.ThisYear => new DayRange(new DateOnly(today.Year, 1, 1), today),
            PeriodChoice.LastYear => new DayRange(new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31)),
            PeriodChoice.Last12Months => new DayRange(today.AddYears(-1).AddDays(1), today),
            PeriodChoice.Custom => custom,
            _ => null
        };
    }

    public static string Label(PeriodChoice period, DayRange? custom = null, DateOnly? today = null) => period switch
    {
        PeriodChoice.ThisMonth => "This month".Translate(),
        PeriodChoice.LastMonth => "Last month".Translate(),
        PeriodChoice.ThisQuarter => "This quarter".Translate(),
        PeriodChoice.ThisYear => "This year".Translate(),
        PeriodChoice.LastYear => "Last year".Translate(),
        PeriodChoice.Last12Months => "Last 12 months".Translate(),
        PeriodChoice.Custom when custom is { } range => RangeText(range, today),
        PeriodChoice.Custom => "Custom dates".Translate(),
        _ => "All time".Translate()
    };

    /// <summary>"Dec 1 – Dec 23", or one day when both ends are the same.</summary>
    public static string RangeText(DayRange range, DateOnly? today = null) =>
        range.From == range.To
            ? DateText.Short(range.From, today)
            : DateText.Short(range.From, today) + " \u2013 " + DateText.Short(range.To, today);

    /// <summary>Reads a period from a route argument: the snapshot's keys ("this-month") plus "all" and "custom".</summary>
    public static PeriodChoice? FromKey(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "all" or "all-time" => PeriodChoice.AllTime,
        SnapPeriodKeys.ThisMonth => PeriodChoice.ThisMonth,
        SnapPeriodKeys.LastMonth => PeriodChoice.LastMonth,
        SnapPeriodKeys.ThisQuarter => PeriodChoice.ThisQuarter,
        SnapPeriodKeys.ThisYear => PeriodChoice.ThisYear,
        SnapPeriodKeys.LastYear => PeriodChoice.LastYear,
        SnapPeriodKeys.Last12Months => PeriodChoice.Last12Months,
        "custom" => PeriodChoice.Custom,
        _ => null
    };

    public static string Key(PeriodChoice period) => period switch
    {
        PeriodChoice.ThisMonth => SnapPeriodKeys.ThisMonth,
        PeriodChoice.LastMonth => SnapPeriodKeys.LastMonth,
        PeriodChoice.ThisQuarter => SnapPeriodKeys.ThisQuarter,
        PeriodChoice.ThisYear => SnapPeriodKeys.ThisYear,
        PeriodChoice.LastYear => SnapPeriodKeys.LastYear,
        PeriodChoice.Last12Months => SnapPeriodKeys.Last12Months,
        PeriodChoice.Custom => "custom",
        _ => "all"
    };
}
