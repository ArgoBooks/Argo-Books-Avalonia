using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>
/// Colorado's occupational privilege taxes: a flat monthly amount withheld from an employee who works in the city and earns over the city's monthly threshold, matched by the employer.
/// Each pay takes its share of the monthly amount, so a year of pays adds up to twelve months.
/// </summary>
public sealed class CoLocalTax : IUsLocalTax
{
    public string State => "CO";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        // The tax is owed to the one city where the employee works the most, so only the first chosen work area is charged.
        UsLocalAreaRates? area = input.WorkAreas.FirstOrDefault(a => a.FlatAmount is > 0);
        if (area?.FlatAmount is not { } monthlyEmployee || input.PayPeriodsPerYear <= 0)
        {
            return [];
        }

        decimal earnings = input.Wages + input.SupplementalWages;
        if (earnings <= 0 || !MeetsThreshold(area, earnings, input.PayPeriodsPerYear))
        {
            return [];
        }

        string code = UsTaxCodes.Local(area.Id);
        decimal employee = Share(monthlyEmployee, input.PayPeriodsPerYear, input.YearToDate.EmployeeFor(code));
        decimal employer = Share(EmployerAmount(area), input.PayPeriodsPerYear, input.YearToDate.EmployerFor(code));
        if (employee == 0m && employer == 0m)
        {
            return [];
        }

        return
        [
            new UsTaxLine
            {
                Code = code,
                Name = $"{area.Name} occupational privilege tax",
                AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
                AgencyName = input.Rates.Collectors.FirstOrDefault(c => c.Id == area.CollectorId)?.Name ?? string.Empty,
                Employee = employee,
                Employer = employer,
                TaxableWages = earnings,
            },
        ];
    }

    // The pay's earnings stand for a month of pay at the same rate; some cities tax "at least" the threshold and Glendale "more than" it.
    private static bool MeetsThreshold(UsLocalAreaRates area, decimal earnings, int periodsPerYear)
    {
        if (area.Threshold is not { } threshold)
        {
            return true;
        }

        decimal perYear = earnings * periodsPerYear;
        decimal limit = threshold * 12m;
        return AtLeast(area) ? perYear >= limit : perYear > limit;
    }

    // One pay's share of the year's twelve months, never past the twelve months in total.
    private static decimal Share(decimal monthly, int periodsPerYear, decimal paidThisYear)
    {
        decimal share = Round(monthly * 12m / periodsPerYear);
        decimal left = Math.Max(0m, monthly * 12m - paidThisYear);
        return Math.Min(share, left);
    }

    private static bool AtLeast(UsLocalAreaRates area) =>
        area.Parameters.ValueKind != JsonValueKind.Object
        || !area.Parameters.TryGetProperty("thresholdAtLeast", out JsonElement flag)
        || flag.ValueKind != JsonValueKind.False;

    private static decimal EmployerAmount(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object && area.Parameters.TryGetProperty("employerAmount", out JsonElement amount)
            ? amount.GetDecimal()
            : 0m;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
