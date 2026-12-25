using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Pennsylvania's local taxes on wages: the Act 32 earned income tax, Philadelphia's wage tax and the local services tax.</summary>
public sealed class PaLocalTax : IUsLocalTax
{
    private const string EitFamily = "pa-eit";
    private const string PhiladelphiaFamily = "pa-philadelphia";
    private const string LstFamily = "pa-lst";
    private const string LstExemptKey = "lstExempt";

    // At or under this combined amount the whole tax is taken from the year's first pay.
    private const decimal LumpSumLimit = 10m;

    public string State => "PA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(LstExemptKey, "Local services tax exemption certificate filed", UsStateFormFieldKind.Toggle,
            Help: "The employee expects to earn less than the work area's exemption limit this year. The tax starts, with what was held back, once their pay from you reaches it."),
    ];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        var lines = new List<UsTaxLine>();
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return lines;
        }

        if ((Philadelphia(input, wages) ?? Earned(input, wages)) is { } earned)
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

    // Act 32 doesn't cover Philadelphia: its residents pay the resident rate wherever they work, others working there pay the non-resident rate, and both go to Philadelphia.
    private static UsTaxLine? Philadelphia(UsLocalTaxInput input, decimal wages)
    {
        if (input.HomeAreas.FirstOrDefault(a => a.Family == PhiladelphiaFamily) is { } home)
        {
            return home.ResidentRate > 0m ? Line(input, home, Round(wages * home.ResidentRate), wages) : null;
        }

        if (input.WorkAreas.FirstOrDefault(a => a.Family == PhiladelphiaFamily) is { } work)
        {
            return work.NonresidentRate > 0m ? Line(input, work, Round(wages * work.NonresidentRate), wages) : null;
        }

        return null;
    }

    // The employer withholds the higher of the home resident rate and the work location's non-resident rate, and files with the work location's collector.
    private static UsTaxLine? Earned(UsLocalTaxInput input, decimal wages)
    {
        UsLocalAreaRates? home = input.HomeAreas.FirstOrDefault(a => a.Family == EitFamily);
        UsLocalAreaRates? work = input.WorkAreas.FirstOrDefault(a => a.Family == EitFamily);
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

        decimal paid = input.YearToDate.EmployeeFor(UsTaxCodes.Local(area.Id));
        decimal share = annual <= LumpSumLimit ? annual : Round(annual / Math.Max(input.PayPeriodsPerYear, 1));
        decimal amount = Math.Min(share, annual - paid);

        // The low-income exemption needs the employee's certificate; once their pay from this employer reaches the limit, the shares held back are taken at once.
        if (input.Form?.Toggle(LstExemptKey) == true && area.Threshold is > 0m and var limit)
        {
            // Both sides count only taxed tips, since the pay passed in leaves out tips the monthly minimum didn't tax.
            if (input.YearToDate.Gross - input.YearToDate.UntaxedTips + (input.GrossWages ?? wages) < limit)
            {
                return null;
            }

            decimal dueSoFar = annual <= LumpSumLimit ? annual : Math.Min(annual, share * PeriodsSoFar(input));
            amount = Math.Min(dueSoFar, annual) - paid;
        }

        return amount > 0m ? Line(input, area, amount, wages) : null;
    }

    /// <summary>The pay periods from the later of January 1 and the employee's start date up to this pay date, counting this one.</summary>
    private static int PeriodsSoFar(UsLocalTaxInput input)
    {
        int periods = Math.Max(input.PayPeriodsPerYear, 1);
        var yearStart = new DateTime(input.PayDate.Year, 1, 1);
        DateTime from = input.Employee.StartDate is { } start && start.Date > yearStart ? start.Date : yearStart;
        int days = Math.Max(1, (input.PayDate.Date - from).Days + 1);
        int daysInYear = DateTime.IsLeapYear(input.PayDate.Year) ? 366 : 365;
        return Math.Clamp((int)Math.Ceiling(days * (decimal)periods / daysInYear), 1, periods);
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
