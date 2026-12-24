using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Ohio's municipal income taxes, charged by work city with the home city's credit rules, and school district income taxes, charged by home district.</summary>
public sealed class OhLocalTax : IUsLocalTax
{
    // Ohio's withholding formula lowers annual wages by $650 for each exemption on the IT 4.
    private const decimal ExemptionAmount = 650m;

    public string State => "OH";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("exemptions", "Exemptions on Ohio IT 4", UsStateFormFieldKind.Count,
            Help: "Lowers the wages a traditional-base school district taxes."),
    ];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        decimal wages = input.Wages + input.SupplementalWages;
        var lines = new List<UsTaxLine>();
        if (wages <= 0)
        {
            return lines;
        }

        List<UsLocalAreaRates> work = input.WorkAreas.Where(a => a.Family == "oh-municipal").ToList();
        List<UsLocalAreaRates> home = input.HomeAreas.Where(a => a.Family == "oh-municipal").ToList();

        decimal workTax = 0m;
        foreach (UsLocalAreaRates area in work)
        {
            decimal tax = Round(wages * area.ResidentRate);
            workTax += tax;
            Add(lines, input, area, tax, wages);
        }

        // A home city already taxed as the work city has nothing more to charge.
        foreach (UsLocalAreaRates area in home.Where(h => !work.Any(w => w.Id == h.Id)))
        {
            if (!TryCredit(area, out decimal factor, out decimal limit))
            {
                continue;
            }

            decimal credit = Math.Min(Round(workTax * factor), Round(wages * limit));
            decimal tax = Round(wages * area.ResidentRate) - credit;
            if (tax > 0)
            {
                Add(lines, input, area, tax, wages);
            }
        }

        // The SD withholding guidelines tax school district wages on the Ohio income tax base, while cities tax box 5 qualifying wages.
        foreach (UsLocalAreaRates area in input.HomeAreas.Where(a => a.Family == "oh-school-district"))
        {
            decimal baseWages = input.StateWages;
            if (IsTraditional(area))
            {
                decimal exemptions = Exemptions(input);
                baseWages = Math.Max(0m, input.StateWages - Round(ExemptionAmount * exemptions / input.PayPeriodsPerYear));
            }

            decimal tax = Round(baseWages * area.ResidentRate);
            if (tax > 0)
            {
                Add(lines, input, area, tax, baseWages);
            }
        }

        return lines;
    }

    // Traditional-base districts use the employer withholding exemptions, so a blank count here falls back to the employee's IT 4.
    private static decimal Exemptions(UsLocalTaxInput input)
    {
        if (input.Form != null && input.Form.Fields.TryGetValue("exemptions", out string? own) && !string.IsNullOrWhiteSpace(own))
        {
            return input.Form.Number("exemptions");
        }

        UsEmployee? us = input.Employee.Us;
        UsStateForm? it4 = UsTaxCodes.Normalize(input.Employee.Province) == "OH" ? us?.StateForm : us?.HomeStateForm;
        if (it4 == null)
        {
            return 0m;
        }

        return Math.Max(0m, it4.Number("yourExemption")) + Math.Max(0m, it4.Number("spouseExemption")) + Math.Max(0m, it4.Number("dependents"));
    }

    private static void Add(List<UsTaxLine> lines, UsLocalTaxInput input, UsLocalAreaRates area, decimal tax, decimal taxableWages)
    {
        if (tax <= 0)
        {
            return;
        }

        UsCollector? collector = input.Rates.Collectors.FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase));
        lines.Add(new UsTaxLine
        {
            Code = UsTaxCodes.Local(area.Id),
            Name = $"{area.Name} income tax",
            AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
            AgencyName = collector?.Name ?? area.CollectorId,
            Employee = tax,
            TaxableWages = taxableWages,
        });
    }

    // Only RITA and CCA members publish credit rules, so a home city without them is left to the employee's own return.
    private static bool TryCredit(UsLocalAreaRates area, out decimal factor, out decimal limit)
    {
        factor = 0m;
        limit = 0m;
        if (area.Parameters.ValueKind != JsonValueKind.Object
            || !area.Parameters.TryGetProperty("creditFactor", out JsonElement f)
            || !area.Parameters.TryGetProperty("creditLimit", out JsonElement l))
        {
            return false;
        }

        factor = f.GetDecimal();
        limit = l.GetDecimal();
        return true;
    }

    private static bool IsTraditional(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object
        && area.Parameters.TryGetProperty("base", out JsonElement b)
        && b.GetString() == "traditional";

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
