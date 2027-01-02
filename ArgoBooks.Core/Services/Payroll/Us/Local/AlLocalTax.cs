using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>
/// Alabama's city occupational taxes: a percent of the pay earned for work done in the city, withheld by the employer from residents and non-residents alike.
/// </summary>
public sealed class AlLocalTax : IUsLocalTax
{
    public string State => "AL";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        decimal earnings = input.Wages + input.SupplementalWages;
        if (earnings <= 0)
        {
            return [];
        }

        // The fee is for working in the city, so the home areas are not read.
        var lines = new List<UsTaxLine>();
        foreach (var area in input.WorkAreas)
        {
            decimal tax = Math.Round(earnings * area.NonresidentRate, 2, MidpointRounding.AwayFromZero);
            if (tax == 0m)
            {
                continue;
            }

            lines.Add(new UsTaxLine
            {
                Code = UsTaxCodes.Local(area.Id),
                Name = $"{area.Name} occupational tax",
                AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
                AgencyName = input.Rates.Collectors.FirstOrDefault(c => c.Id == area.CollectorId)?.Name ?? string.Empty,
                Employee = tax,
                TaxableWages = earnings,
            });
        }

        return lines;
    }
}
