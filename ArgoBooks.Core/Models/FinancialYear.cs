using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Models;

/// <summary>The month and day a financial year starts on.</summary>
public readonly record struct YearStart(int Month, int Day)
{
    public static readonly YearStart January = new(1, 1);

    public bool IsJanuary => Month == 1 && Day == 1;

    /// <summary>The first day of the financial year that <paramref name="date"/> falls in.</summary>
    public DateTime StartOn(DateTime date)
    {
        var start = new DateTime(date.Year, Month, Day);
        return date.Date >= start ? start : start.AddYears(-1);
    }

    /// <summary>The calendar year the financial year containing <paramref name="date"/> ends in, which is how a tax return names it.</summary>
    public int EndYearOf(DateTime date) => StartOn(date).AddYears(1).AddDays(-1).Year;

    /// <summary>The financial year that ends in calendar year <paramref name="year"/>.</summary>
    public (DateTime Start, DateTime End) Ending(int year)
    {
        var start = IsJanuary ? new DateTime(year, 1, 1) : new DateTime(year - 1, Month, Day);
        return (start, start.AddYears(1).AddDays(-1));
    }
}

/// <summary>When a company's financial year starts: the one it set, else its country's usual one.</summary>
public static class FinancialYear
{
    /// <summary>The first of every month, and the 6th of April that the United Kingdom's tax year starts on.</summary>
    public static IReadOnlyList<YearStart> Choices { get; } =
        Enumerable.Range(1, 12).Select(m => new YearStart(m, 1)).Append(new YearStart(4, 6))
            .OrderBy(s => s.Month).ThenBy(s => s.Day).ToList();

    /// <summary>The country's income tax year, and January everywhere it is the calendar year.</summary>
    public static YearStart DefaultFor(string? country, string? businessType) => Countries.Find(country)?.Code switch
    {
        "AU" or "PK" or "BD" => new YearStart(7, 1),
        "NZ" or "IN" or "LK" => new YearStart(4, 1),
        // Sole traders and partners are taxed on the tax year from 6 April; a company picks its own accounting date.
        "GB" when BusinessTypes.Is(businessType, CompanyInfo.SoleProprietorship) || BusinessTypes.Is(businessType, CompanyInfo.Partnership)
            => new YearStart(4, 6),
        _ => YearStart.January
    };

    /// <summary>The start the company set, when it is one of the <see cref="Choices"/>, else its country's.</summary>
    public static YearStart For(CompanyInfo company) =>
        Stored(company) ?? DefaultFor(company.Country, company.BusinessType);

    public static YearStart For(CompanyData? data) => data == null ? YearStart.January : For(data.Settings.Company);

    /// <summary>The start the company chose, or null when it follows its country.</summary>
    public static YearStart? Stored(CompanyInfo company) =>
        company.FinancialYearStartMonth is { } month && Choices.Contains(new YearStart(month, company.FinancialYearStartDay ?? 1))
            ? new YearStart(month, company.FinancialYearStartDay ?? 1)
            : null;

    /// <summary>The financial year so far as of <paramref name="today"/>, from its first day to the end of today.</summary>
    public static (DateTime Start, DateTime End) SoFar(CompanyData? data, DateTime today) =>
        (For(data).StartOn(today), today.Date.AddDays(1).AddTicks(-1));
}
