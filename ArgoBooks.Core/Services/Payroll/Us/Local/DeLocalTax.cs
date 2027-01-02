using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Delaware's local taxes on wages: Wilmington's earned income tax.</summary>
public sealed class DeLocalTax : IUsLocalTax
{
    public string State => "DE";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return [];
        }

        // Residents owe on all wages and nonresidents on wages earned in the city, at the same rate, so one area is taxed once.
        List<UsLocalAreaRates> areas = [];
        foreach (UsLocalAreaRates area in input.HomeAreas.Concat(input.WorkAreas))
        {
            if (!areas.Any(a => string.Equals(a.Id, area.Id, StringComparison.OrdinalIgnoreCase)))
            {
                areas.Add(area);
            }
        }

        List<UsTaxLine> lines = [];
        foreach (UsLocalAreaRates area in areas)
        {
            bool resident = input.HomeAreas.Any(a => string.Equals(a.Id, area.Id, StringComparison.OrdinalIgnoreCase));
            decimal rate = resident ? area.ResidentRate : area.NonresidentRate;
            string collector = input.Rates.Collectors
                .FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase))?.Name ?? area.CollectorId;

            lines.Add(new UsTaxLine
            {
                Code = UsTaxCodes.Local(area.Id),
                Name = $"{area.Name} earned income tax",
                AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
                AgencyName = collector,
                Employee = Math.Round(wages * rate, 2, MidpointRounding.AwayFromZero),
                TaxableWages = wages,
            });
        }

        return lines;
    }
}
