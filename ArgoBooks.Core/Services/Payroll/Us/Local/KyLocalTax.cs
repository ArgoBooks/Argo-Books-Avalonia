using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Kentucky's occupational license taxes on wages, charged by each county or city where the employee works.</summary>
public sealed class KyLocalTax : IUsLocalTax
{
    public string State => "KY";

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

        foreach (UsLocalAreaRates area in input.WorkAreas)
        {
            string code = UsTaxCodes.Local(area.Id);
            decimal taxable = wages;
            if (WageCap(area) is { } cap)
            {
                taxable = Math.Min(wages, Math.Max(0m, cap - input.YearToDate.WagesFor(code)));
            }

            if (taxable <= 0m)
            {
                continue;
            }

            // A resident of the same district pays its resident rate; everyone else working there pays the non-resident rate.
            bool resident = input.HomeAreas.Any(h => string.Equals(h.Id, area.Id, StringComparison.OrdinalIgnoreCase));
            decimal rate = resident ? area.ResidentRate : area.NonresidentRate;
            string collector = input.Rates.Collectors.FirstOrDefault(c => c.Id == area.CollectorId)?.Name ?? area.Name;
            lines.Add(new UsTaxLine
            {
                Code = code,
                Name = $"{area.Name} occupational tax",
                AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
                AgencyName = collector,
                Employee = Math.Round(taxable * rate, 2, MidpointRounding.AwayFromZero),
                TaxableWages = taxable,
            });
        }

        return lines;
    }

    private static decimal? WageCap(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object && area.Parameters.TryGetProperty("wageCap", out JsonElement cap)
            ? cap.GetDecimal()
            : null;
}
