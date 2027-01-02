using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Czech;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>One flat tax band's monthly payment and what it pays for.</summary>
public sealed record CzechFlatTaxBand(int Number, decimal Monthly, decimal Tax, decimal Social, decimal Health);

/// <summary>One month's payment: when it is due, how much, and the payment the owner recorded.</summary>
public sealed record CzechFlatTaxMonth(int Month, DateTime Due, decimal? Amount, CzechFlatTaxPayment? Payment)
{
    public DateTime? PaidOn => Payment?.PaidOn;
}

/// <summary>A year of the flat tax as the tracker shows it; <see cref="Band"/> is null while the year's official amounts are not known.</summary>
public sealed record CzechFlatTaxYear(int Year, int BandNumber, CzechFlatTaxBand? Band, bool EetOff, CzechFlatTaxActivity Activity, decimal Limit, decimal Income, IReadOnlyList<CzechFlatTaxMonth> Months)
{
    public decimal Paid => Months.Sum(m => m.Payment?.Amount ?? 0m);

    public int PaidCount => Months.Count(m => m.Payment != null);

    /// <summary>The first month not yet paid, or null when the year is paid in full.</summary>
    public CzechFlatTaxMonth? Next => Months.FirstOrDefault(m => m.Payment == null);

    public bool IsOverLimit => Income > Limit;

    /// <summary>True when the income is past what any band allows, so no notice keeps the flat tax for the year.</summary>
    public bool IsOverEveryBand => Income > CzechFlatTax.TopLimit;
}

/// <summary>The Czech flat tax (paušální daň): one monthly payment for income tax, social insurance and health insurance, in three bands (§ 2a, § 7a and § 38lk of the Income Tax Act).</summary>
public static class CzechFlatTax
{
    // The Finanční správa's tables for each year; the tax part is fixed in § 38lk(7) and bands 2 and 3 have not changed since 2025.
    private static readonly IReadOnlyList<CzechFlatTaxBand> Bands2025 =
    [
        new(1, 8_716m, 100m, 5_473m, 3_143m),
        new(2, 16_745m, 4_963m, 8_191m, 3_591m),
        new(3, 27_139m, 9_320m, 12_527m, 5_292m)
    ];

    private static readonly IReadOnlyList<CzechFlatTaxBand> Bands2026 =
    [
        new(1, 9_162m, 100m, 5_756m, 3_306m),
        new(2, 16_745m, 4_963m, 8_191m, 3_591m),
        new(3, 27_139m, 9_320m, 12_527m, 5_292m)
    ];

    private static readonly IReadOnlyList<CzechFlatTaxBand> Bands2027 =
    [
        new(1, 9_661m, 100m, 6_073m, 3_488m),
        new(2, 16_745m, 4_963m, 8_191m, 3_591m),
        new(3, 27_139m, 9_320m, 12_527m, 5_292m)
    ];

    /// <summary>The first year with official amounts.</summary>
    public const int FirstYear = 2025;

    /// <summary>The monthly surcharge that frees a band 1 payer from recording sales (EET OFF), § 38lk(8).</summary>
    public const decimal EetOffSurcharge = 1_400m;

    /// <summary>The first year the EET OFF surcharge exists (§ 2b).</summary>
    public const int EetOffFrom = 2027;

    /// <summary>The income past which § 2b(4)(a) takes a payer off the EET OFF surcharge at the end of the year.</summary>
    public const decimal EetOffIncomeLimit = 1_000_000m;

    /// <summary>The highest income any band allows (§ 2a(5)).</summary>
    public const decimal TopLimit = 2_000_000m;

    /// <summary>The bands for a year, or an empty list for a year whose amounts are not known yet.</summary>
    public static IReadOnlyList<CzechFlatTaxBand> BandsFor(int year) => year switch
    {
        2025 => Bands2025,
        2026 => Bands2026,
        2027 => Bands2027,
        _ => []
    };

    /// <summary>The most a year's income may be for the band, by where the income comes from (§ 2a(5)).</summary>
    public static decimal Limit(int band, CzechFlatTaxActivity activity) => (band, activity) switch
    {
        (1, CzechFlatTaxActivity.MostlyEighty) => 2_000_000m,
        (1, CzechFlatTaxActivity.MostlySixtyOrEighty) => 1_500_000m,
        (1, _) => 1_000_000m,
        (2, CzechFlatTaxActivity.Any) => 1_500_000m,
        _ => TopLimit
    };

    /// <summary>The day a month's payment is due: the 20th (§ 38lk(5)), moved to the next working day past a weekend or holiday (§ 33(4) of the Tax Code).</summary>
    public static DateTime Due(int year, int month) => CzechHolidays.NextWorkingDayFrom(new DateTime(year, month, 20));

    /// <summary>The last day to tell the tax office about the year's band, a band change, a different amount or leaving: the 10th of January (§ 38lc, § 38lda, § 38ldb, § 38le), moved to a working day.</summary>
    public static DateTime NoticeBy(int year) => CzechHolidays.NextWorkingDayFrom(new DateTime(year, 1, 10));

    /// <summary>The last day to tell the tax office that becoming a VAT payer ends the flat tax: 15 days on (§ 38lg(1), counted from the next day by § 33(2) of the Tax Code).</summary>
    public static DateTime VatNoticeBy(DateTime vatPayerFrom) => CzechHolidays.NextWorkingDayFrom(vatPayerFrom.Date.AddDays(15));

    /// <summary>The year's income in Czech crowns up to and including the day.</summary>
    public static decimal IncomeIn(CompanyData data, int year, DateTime upTo) =>
        data.Revenues.Where(r => r.Date.Year == year && r.Date.Date <= upTo.Date && string.Equals(r.OriginalCurrency, "CZK", StringComparison.OrdinalIgnoreCase))
            .Sum(r => r.Total);

    /// <summary>The day the owner became a VAT payer, or null when they are not one or have not said when.</summary>
    public static DateTime? VatPayerFrom(CompanyData data) =>
        CzechIds.IsVatPayer(data) ? data.Settings.Company.Czech?.FlatTax?.VatPayerFrom?.Date : null;

    /// <summary>The last year the flat tax can run: the year the owner became a VAT payer, taken as this year until they say when, or null for no end.</summary>
    public static int? LastYear(CompanyData data, DateTime today) =>
        CzechIds.IsVatPayer(data) ? VatPayerFrom(data)?.Year ?? today.Year : null;

    /// <summary>The band and surcharge the owner pays in a year: the year's own choice, or the last year's carried on, as the tax office does without a new notice. Null outside the flat tax.</summary>
    public static CzechFlatTaxYearSetup? ChoiceFor(CompanyData data, int year, DateTime today)
    {
        var setup = data.Settings.Company.Czech?.FlatTax;
        if (setup == null || year > LastYear(data, today))
            return null;
        if (setup.Years.FirstOrDefault(y => y.Year == year) is { } own)
            return own.Band is >= 1 and <= 3 ? own : null;

        var last = setup.Years.Where(y => y.Year < year).MaxBy(y => y.Year);
        if (last is not { Band: >= 1 and <= 3 })
            return null;
        var incomes = Enumerable.Range(last.Year, year - last.Year).Select(y => IncomeIn(data, y, new DateTime(y, 12, 31))).ToList();
        if (incomes.Any(income => income > TopLimit))
            return null;
        return new CzechFlatTaxYearSetup
        {
            Year = year,
            Band = last.Band,
            EetOff = last.EetOff && incomes.All(income => income <= EetOffIncomeLimit)
        };
    }

    /// <summary>The years the owner is in the flat tax, from the first one set up to <paramref name="untilYear"/>.</summary>
    public static IEnumerable<int> Years(CompanyData data, DateTime today, int untilYear)
    {
        var years = data.Settings.Company.Czech?.FlatTax?.Years;
        if (years is not { Count: > 0 })
            return [];
        var first = years.Min(y => y.Year);
        return Enumerable.Range(first, Math.Max(0, untilYear - first + 1)).Where(year => ChoiceFor(data, year, today) != null);
    }

    /// <summary>The year as the tracker shows it, or null when the company is not in the flat tax that year.</summary>
    public static CzechFlatTaxYear? For(CompanyData data, int year, DateTime today)
    {
        var setup = data.Settings.Company.Czech?.FlatTax;
        if (setup == null || ChoiceFor(data, year, today) is not { } choice)
            return null;

        var eetOff = choice.EetOff && choice.Band == 1 && year >= EetOffFrom;
        var band = BandsFor(year).FirstOrDefault(b => b.Number == choice.Band);
        if (band != null && eetOff)
            band = band with { Monthly = band.Monthly + EetOffSurcharge, Tax = band.Tax + EetOffSurcharge };

        var months = Enumerable.Range(1, 12).Select(month =>
            new CzechFlatTaxMonth(month, Due(year, month), MonthlyIn(year, month, band), setup.Payments.FirstOrDefault(p => p.Year == year && p.Month == month))).ToList();
        return new CzechFlatTaxYear(year, choice.Band, band, eetOff, setup.Activity, Limit(choice.Band, setup.Activity), IncomeIn(data, year, today), months);
    }

    // Band 1 drops from 9 984 Kč to 9 162 Kč from July 2026 (Finanční správa, 23 June 2026), so January to June are due at the higher amount.
    private static decimal? MonthlyIn(int year, int month, CzechFlatTaxBand? band) =>
        band is { Number: 1 } && year == 2026 && month <= 6 ? 9_984m : band?.Monthly;
}
