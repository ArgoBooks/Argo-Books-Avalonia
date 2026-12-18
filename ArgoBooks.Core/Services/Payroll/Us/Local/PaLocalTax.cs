using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Pennsylvania's local taxes on wages: the Act 32 earned income tax and the local services tax.</summary>
public sealed class PaLocalTax : IUsLocalTax
{
    private const string EitFamily = "pa-eit";
    private const string LstFamily = "pa-lst";

    // At or under this combined amount the whole tax is taken from the year's first pay.
    private const decimal LumpSumLimit = 10m;

    public string State => "PA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        var lines = new List<UsTaxLine>();
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return lines;
        }

        UsLocalAreaRates? home = input.HomeAreas.FirstOrDefault(a => a.Family == EitFamily);
        UsLocalAreaRates? work = input.WorkAreas.FirstOrDefault(a => a.Family == EitFamily);
        if (Earned(input, home, work, wages) is { } earned)
        {
            lines.Add(earned);
        }

        foreach (UsLocalAreaRates area in input.WorkAreas.Where(a => a.Family == LstFamily))
        {
            if (Services(input, area, wages) is { } services)
            {
                lines.Add(services);
            }
        }

        return lines;
    }

    // The employer withholds the higher of the home resident rate and the work location's non-resident rate, and files with the work location's collector.
    private static UsTaxLine? Earned(UsLocalTaxInput input, UsLocalAreaRates? home, UsLocalAreaRates? work, decimal wages)
    {
        decimal resident = home?.ResidentRate ?? 0m;
        decimal nonresident = work?.NonresidentRate ?? 0m;
        decimal rate = Math.Max(resident, nonresident);
        UsLocalAreaRates? collectedBy = work ?? home;
        if (rate <= 0m || collectedBy == null)
        {
            return null;
        }

        // The quarterly return lists the tax under each employee's resident PSD, so the collector can pass it on.
        return Line(input, home ?? collectedBy, Round(wages * rate), wages, collectedBy);
    }

    private static UsTaxLine? Services(UsLocalTaxInput input, UsLocalAreaRates area, decimal wages)
    {
        decimal annual = area.FlatAmount ?? 0m;
        if (annual <= 0m)
        {
            return null;
        }

        // The pay is annualized to test the low-income exemption, which is on the year's earnings.
        if (wages * input.PayPeriodsPerYear < (area.Threshold ?? 0m))
        {
            return null;
        }

        decimal paid = input.YearToDate.EmployeeFor(UsTaxCodes.Local(area.Id));
        decimal share = annual <= LumpSumLimit ? annual : Round(annual / Math.Max(input.PayPeriodsPerYear, 1));
        decimal amount = Math.Min(share, annual - paid);
        return amount > 0m ? Line(input, area, amount, wages) : null;
    }

    private static UsTaxLine Line(UsLocalTaxInput input, UsLocalAreaRates area, decimal amount, decimal wages,
        UsLocalAreaRates? collectedBy = null)
    {
        string collectorId = (collectedBy ?? area).CollectorId;
        string collector = input.Rates.Collectors
            .FirstOrDefault(c => string.Equals(c.Id, collectorId, StringComparison.OrdinalIgnoreCase))?.Name ?? collectorId;
        return new UsTaxLine
        {
            Code = UsTaxCodes.Local(area.Id),
            Name = area.Name,
            AgencyId = UsTaxCodes.LocalAgency(collectorId),
            AgencyName = collector,
            Employee = amount,
            TaxableWages = wages,
        };
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
