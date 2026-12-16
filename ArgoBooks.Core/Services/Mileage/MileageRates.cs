namespace ArgoBooks.Core.Services.Mileage;

/// <summary>The IRS business standard mileage rates, in US dollars per mile.</summary>
public static class MileageRates
{
    private sealed record Period(DateTime From, DateTime To, decimal Rate);

    // Each rate covers a period rather than a year because the IRS can change it partway through one, as Announcement 2026-11 does from 1 July 2026.
    private static readonly Period[] Periods =
    [
        new(new DateTime(2024, 1, 1), new DateTime(2024, 12, 31), 0.67m),
        new(new DateTime(2025, 1, 1), new DateTime(2025, 12, 31), 0.70m),
        new(new DateTime(2026, 1, 1), new DateTime(2026, 6, 30), 0.725m),
        new(new DateTime(2026, 7, 1), new DateTime(2026, 12, 31), 0.76m)
    ];

    /// <summary>The rate for a trip on that day, or null when Argo Books has no rate for it.</summary>
    public static decimal? RateOn(DateTime date) =>
        Periods.FirstOrDefault(p => date.Date >= p.From && date.Date <= p.To)?.Rate;
}
