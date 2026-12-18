using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Indiana's county income tax: the county the employee lives in on January 1, or the county of principal work for someone living outside Indiana.</summary>
public sealed class InLocalTax : IUsLocalTax
{
    public string State => "IN";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        // The notice taxes the same income as the state tax, after its exemptions, so the base is found from the state tax withheld.
        UsLocalAreaRates? area = input.HomeAreas.FirstOrDefault() ?? input.WorkAreas.FirstOrDefault();
        decimal stateRate = area == null ? 0m : StateRate(area);
        if (area == null || input.StateWithholding <= 0m || stateRate <= 0m)
        {
            return [];
        }

        decimal wages = Math.Min(input.StateWages, input.StateWithholding / stateRate);
        decimal tax = Math.Round(wages * area.ResidentRate, 2, MidpointRounding.AwayFromZero);
        if (tax <= 0m)
        {
            return [];
        }

        string collector = input.Rates.Collectors.FirstOrDefault(c => c.Id == area.CollectorId)?.Name ?? area.Name;
        return
        [
            new UsTaxLine
            {
                Code = UsTaxCodes.Local(area.Id),
                Name = $"{area.Name} income tax",
                AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
                AgencyName = collector,
                Employee = tax,
                TaxableWages = Math.Round(wages, 2, MidpointRounding.AwayFromZero),
            },
        ];
    }

    private static decimal StateRate(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object && area.Parameters.TryGetProperty("stateRate", out JsonElement rate)
            ? rate.GetDecimal()
            : 0m;
}
