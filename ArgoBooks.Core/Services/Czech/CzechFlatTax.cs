using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Czech;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>One flat tax band's monthly payment and what it pays for.</summary>
public sealed record CzechFlatTaxBand(int Number, decimal Monthly, decimal Tax, decimal Social, decimal Health);

/// <summary>One month's payment: when it is due, how much, and when the owner paid it.</summary>
public sealed record CzechFlatTaxMonth(int Month, DateTime Due, decimal Amount, DateTime? PaidOn);

/// <summary>A year of the flat tax as the tracker shows it.</summary>
public sealed record CzechFlatTaxYear(int Year, CzechFlatTaxBand Band, CzechFlatTaxActivity Activity, decimal Limit, decimal Income, IReadOnlyList<CzechFlatTaxMonth> Months)
{
    public decimal Paid => Months.Where(m => m.PaidOn != null).Sum(m => m.Amount);

    public int PaidCount => Months.Count(m => m.PaidOn != null);

    /// <summary>The first month not yet paid, or null when the year is paid in full.</summary>
    public CzechFlatTaxMonth? Next => Months.FirstOrDefault(m => m.PaidOn == null);
}

/// <summary>The Czech flat tax (paušální daň): one monthly payment for income tax, social insurance and health insurance, in three bands (§ 2a, § 7a and § 38lk of the Income Tax Act).</summary>
public static class CzechFlatTax
{
    // The 2027 amounts the Finanční správa announced on 3 December 2026; the tax part is fixed in § 38lk(6).
    private static readonly IReadOnlyList<CzechFlatTaxBand> Bands2027 =
    [
        new(1, 9_661m, 100m, 6_073m, 3_488m),
        new(2, 16_745m, 4_963m, 8_191m, 3_591m),
        new(3, 27_139m, 9_320m, 12_527m, 5_292m)
    ];

    /// <summary>The monthly surcharge that frees a band 1 payer from recording sales (EET OFF), in force from 2027 (§ 38lk(6)(a)).</summary>
    public const decimal EetOffSurcharge = 1_400m;

    /// <summary>The bands for a year, or an empty list for a year whose amounts are not known yet.</summary>
    public static IReadOnlyList<CzechFlatTaxBand> BandsFor(int year) => year == 2027 ? Bands2027 : [];

    /// <summary>The most a year's income may be for the band, by where the income comes from (§ 2a(5)).</summary>
    public static decimal Limit(int band, CzechFlatTaxActivity activity) => (band, activity) switch
    {
        (1, CzechFlatTaxActivity.MostlyEighty) => 2_000_000m,
        (1, CzechFlatTaxActivity.MostlySixtyOrEighty) => 1_500_000m,
        (1, _) => 1_000_000m,
        (2, CzechFlatTaxActivity.Any) => 1_500_000m,
        _ => 2_000_000m
    };

    /// <summary>The day a month's payment is due: the 20th (§ 38lk(5)), or the next working day when that is a weekend (§ 33(4) of the Tax Code).</summary>
    public static DateTime Due(int year, int month) => WorkingDayFrom(new DateTime(year, month, 20));

    /// <summary>The last day to tell the tax office about the year's band, a band change or leaving: the 10th of January (§ 38lc, § 38lda, § 38le), moved off a weekend.</summary>
    public static DateTime NoticeBy(int year) => WorkingDayFrom(new DateTime(year, 1, 10));

    /// <summary>The year's income in Czech crowns up to and including the day.</summary>
    public static decimal IncomeIn(CompanyData data, int year, DateTime upTo) =>
        data.Revenues.Where(r => r.Date.Year == year && r.Date.Date <= upTo.Date && string.Equals(r.OriginalCurrency, "CZK", StringComparison.OrdinalIgnoreCase))
            .Sum(r => r.Total);

    /// <summary>The year as the tracker shows it, or null when the company is not in the flat tax that year or the year's amounts are not known.</summary>
    public static CzechFlatTaxYear? For(CompanyData data, int year, DateTime today)
    {
        var setup = data.Settings.Company.Czech?.FlatTax;
        var chosen = setup?.Years.FirstOrDefault(y => y.Year == year);
        var band = BandsFor(year).FirstOrDefault(b => b.Number == chosen?.Band);
        if (setup == null || band == null)
            return null;
        if (band.Number == 1 && chosen!.EetOff)
            band = band with { Monthly = band.Monthly + EetOffSurcharge, Tax = band.Tax + EetOffSurcharge };

        var months = Enumerable.Range(1, 12).Select(month =>
            new CzechFlatTaxMonth(month, Due(year, month), band.Monthly,
                setup.Payments.FirstOrDefault(p => p.Year == year && p.Month == month)?.PaidOn)).ToList();
        return new CzechFlatTaxYear(year, band, setup.Activity, Limit(band.Number, setup.Activity), IncomeIn(data, year, today), months);
    }

    private static DateTime WorkingDayFrom(DateTime day)
    {
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            day = day.AddDays(1);
        return day;
    }
}
