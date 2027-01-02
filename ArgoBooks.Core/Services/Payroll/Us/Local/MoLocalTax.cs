using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Missouri's local taxes on wages: the 1% earnings taxes of Kansas City and St. Louis, and St. Louis' 0.5% payroll expense tax paid by the employer.</summary>
public sealed class MoLocalTax : IUsLocalTax
{
    public string State => "MO";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return [];
        }

        // St. Louis lists deferred compensation and cafeteria plans as taxable for the payroll expense tax, while the earnings tax excludes them (RSMo 92.113).
        decimal compensation = input.GrossWages ?? wages;

        // Both cities require withholding for work done in the city; a resident working elsewhere files the city return alone.
        var lines = new List<UsTaxLine>();
        foreach (UsLocalAreaRates area in input.WorkAreas.DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase))
        {
            // Resident and non-resident rates are the same, so the work city's rate applies to everyone.
            lines.Add(new UsTaxLine
            {
                Code = UsTaxCodes.Local(area.Id),
                Name = $"{area.Name} earnings tax",
                AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
                AgencyName = AgencyName(input.Rates, area),
                Employee = Round(wages * area.NonresidentRate),
                Employer = Round(compensation * PayrollExpenseRate(area)),
                TaxableWages = wages,
            });
        }

        return lines;
    }

    private static decimal PayrollExpenseRate(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == System.Text.Json.JsonValueKind.Object
        && area.Parameters.TryGetProperty("payrollExpenseRate", out System.Text.Json.JsonElement rate)
            ? rate.GetDecimal()
            : 0m;

    private static string AgencyName(UsPayrollRateTable rates, UsLocalAreaRates area) =>
        rates.Collectors.FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase))?.Name
        ?? area.CollectorId;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
