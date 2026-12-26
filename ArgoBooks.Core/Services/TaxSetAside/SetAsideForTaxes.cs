using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.TaxSetAside;

/// <summary>Whether the set-aside card is offered to a company, and what it still needs.</summary>
public enum SetAsideAvailability
{
    NotOffered,
    NeedsRegion,
    Offered
}

/// <summary>What the card shows: a figure, or the reason there is none yet.</summary>
public enum SetAsideStatus
{
    Ready,
    NotOffered,
    NeedsRegion,
    NeedsExchangeRates,
    NoRates
}

/// <summary>One line of the breakdown, labelled with English text that the screen translates.</summary>
public sealed record SetAsideLine(string Label, decimal Amount);

/// <summary>The tax on a profit, line by line, for the year it was worked out for.</summary>
public sealed record SetAsideBreakdown(int Year, string Currency, decimal Profit, IReadOnlyList<SetAsideLine> Lines)
{
    public decimal Total => Lines.Sum(l => l.Amount);
}

/// <summary>The card's answer for a company on a day.</summary>
public sealed record SetAsideResult(SetAsideStatus Status, string? CountryCode, SetAsideBreakdown? Breakdown)
{
    public static SetAsideResult Of(SetAsideStatus status, string? countryCode = null) => new(status, countryCode, null);
}

/// <summary>The breakdown's labels, kept here so the translation tool finds them.</summary>
public static class SetAsideLabels
{
    public const string FederalTax = "Federal tax";
    public const string ProvincialTax = "Provincial tax";
    public const string QuebecTax = "Quebec tax";
    public const string CppContributions = "CPP contributions";
    public const string QppContributions = "QPP contributions";
    public const string QpipPremiums = "QPIP premiums";
    public const string HealthServicesFund = "Health services fund";
    public const string FederalIncomeTax = "Federal income tax";
    public const string StateIncomeTax = "State income tax";
    public const string LocalIncomeTax = "Local income tax";
    public const string SelfEmploymentTax = "Self-employment tax";
    public const string ProfitSoFar = "Profit so far this year";
}

/// <summary>The tax on a sole proprietor's profit from 1 January to today, as if it were the owner's only income and they filed alone.</summary>
public static class SetAsideForTaxes
{
    /// <summary>Whether the card is offered: only to a sole proprietorship in Canada or the US, which needs its province or state to work the figure out.</summary>
    public static (SetAsideAvailability Availability, string? CountryCode, string? Region) Availability(CompanyInfo company)
    {
        if (!BusinessTypes.Is(company.BusinessType, CompanyInfo.SoleProprietorship))
        {
            return (SetAsideAvailability.NotOffered, null, null);
        }

        string? country = Countries.Find(company.Country)?.Code;
        if (country is not ("CA" or "US"))
        {
            return (SetAsideAvailability.NotOffered, null, null);
        }

        string? region = RegionCodes.Known(company.Country, company.ProvinceState);
        return region == null
            ? (SetAsideAvailability.NeedsRegion, country, null)
            : (SetAsideAvailability.Offered, country, region);
    }

    public static bool IsOffered(CompanyInfo company) => Availability(company).Availability != SetAsideAvailability.NotOffered;

    /// <summary>The card's figure for the company today, from the Income Statement's profit for the calendar year so far.</summary>
    public static SetAsideResult For(CompanyData data, DateTime today, PayrollRateService canadaRates, UsPayrollRateService usRates)
    {
        var company = data.Settings.Company;
        var (availability, country, region) = Availability(company);
        if (availability == SetAsideAvailability.NotOffered)
        {
            return SetAsideResult.Of(SetAsideStatus.NotOffered);
        }

        if (availability == SetAsideAvailability.NeedsRegion || region == null)
        {
            return SetAsideResult.Of(SetAsideStatus.NeedsRegion, country);
        }

        string currency = country == "CA" ? "CAD" : "USD";
        // A sole proprietor in Canada or the US is taxed on the calendar year, whatever year the books close on.
        var figures = new AccountingReportDataService(data, new ReportFilters { StartDate = new DateTime(today.Year, 1, 1), EndDate = today.Date.AddDays(1).AddTicks(-1) })
            .IncomeStatementFiguresIn(currency);
        if (figures.NeedsRates)
        {
            return SetAsideResult.Of(SetAsideStatus.NeedsExchangeRates, country);
        }

        SetAsideBreakdown? breakdown = country == "CA"
            ? CanadaSetAside.Calculate(figures.NetIncome, region, CanadaEditions(canadaRates, today.Year), today.Year)
            : UsEdition(usRates, today.Year) is { } edition
                ? UsSetAside.Calculate(figures.NetIncome, region, company.PostalCode, edition, today)
                : null;

        return breakdown == null
            ? SetAsideResult.Of(SetAsideStatus.NoRates, country)
            : new SetAsideResult(SetAsideStatus.Ready, country, breakdown);
    }

    /// <summary>Both of the year's CRA editions that the app holds, since a July edition's prorated figures only add up to the year's with January's.</summary>
    public static IReadOnlyList<PayrollRateTable> CanadaEditions(PayrollRateService rates, int year) =>
        new[] { rates.GetEdition($"{year}-01"), rates.GetEdition($"{year}-07") }
            .Where(e => e != null)
            .Cast<PayrollRateTable>()
            .ToList();

    /// <summary>The latest US edition dated within the year.</summary>
    public static UsPayrollRateTable? UsEdition(UsPayrollRateService rates, int year) =>
        rates.GetEdition($"US-{year}-07") ?? rates.GetEdition($"US-{year}-01");

    internal static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
