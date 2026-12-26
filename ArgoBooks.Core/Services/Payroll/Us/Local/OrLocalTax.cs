using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Oregon's local taxes on wages: the statewide transit tax, Metro's Supportive Housing Services tax, Multnomah County's Preschool for All tax, and the TriMet and Lane Transit District taxes the employer pays.</summary>
public sealed class OrLocalTax : IUsLocalTax
{
    private const string TransitAreaId = "OR-STT";
    private const string MetroAreaId = "OR-METRO";
    private const string MultnomahAreaId = "OR-MULT";

    private const string AutomaticChoice = "auto";
    private const string OptInChoice = "in";
    private const string OptOutChoice = "out";

    public string State => "OR";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("shsChoice", "Metro supportive housing tax withholding", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption(AutomaticChoice, "Automatic (withhold once pay is over $200,000 a year)"),
                new UsStateFormOption(OptInChoice, "Opt in"),
                new UsStateFormOption(OptOutChoice, "Opt out"),
            ],
            Help: "From the employee's Metro and Multnomah County opt in or out form."),
        new UsStateFormField("shsAnnualAmount", "Metro supportive housing tax to withhold each year", UsStateFormFieldKind.Money,
            Help: "Only when opting in with a set yearly amount; leave at zero to use the standard calculation."),
        new UsStateFormField("pfaChoice", "Multnomah County Preschool for All tax withholding", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption(AutomaticChoice, "Automatic (withhold once pay is over $200,000 a year)"),
                new UsStateFormOption(OptInChoice, "Opt in"),
                new UsStateFormOption(OptOutChoice, "Opt out"),
            ],
            Help: "From the employee's Metro and Multnomah County opt in or out form."),
        new UsStateFormField("pfaAnnualAmount", "Preschool for All tax to withhold each year", UsStateFormFieldKind.Money,
            Help: "Only when opting in with a set yearly amount; leave at zero to use the standard calculation."),
    ];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        var lines = new List<UsTaxLine>();
        decimal wages = input.Wages + input.SupplementalWages;

        // Out-of-state employers are not required to withhold the transit tax from Oregon residents.
        if (UsTaxCodes.Normalize(input.Employee.Province) == State)
        {
            UsLocalAreaRates transit = input.Rates.Area(TransitAreaId)
                ?? throw new UsPayrollNotSupportedException("This rate edition has no Oregon statewide transit tax.");
            AddLine(lines, input, transit, wages, Round(wages * transit.ResidentRate));
        }

        foreach (UsLocalAreaRates area in input.WorkAreas)
        {
            if (area.Id.Equals(MetroAreaId, StringComparison.OrdinalIgnoreCase))
            {
                AddLine(lines, input, area, wages, Withholding(input, area, "shs", [(area.Threshold ?? 0m, area.ResidentRate)]));
            }
            else if (area.Id.Equals(MultnomahAreaId, StringComparison.OrdinalIgnoreCase))
            {
                AddLine(lines, input, area, wages, Withholding(input, area, "pfa", Brackets(area)));
            }
            else if (EmployerRate(area) is > 0m and var employerRate)
            {
                // The district taxes fall on the employer alone, on all pay for work done in the district (DOR 150-211-503).
                AddLine(lines, input, area, wages, 0m, Round(wages * employerRate));
            }
        }

        return lines;
    }

    // The county's second step is read from the area, as the rate above it replaces the first rate rather than adding to it.
    private static (decimal Over, decimal Rate)[] Brackets(UsLocalAreaRates area)
    {
        decimal first = area.Threshold ?? 0m;
        if (area.Parameters.ValueKind == JsonValueKind.Object
            && area.Parameters.TryGetProperty("upperThreshold", out JsonElement upper)
            && area.Parameters.TryGetProperty("upperRate", out JsonElement upperRate))
        {
            return [(first, area.ResidentRate), (upper.GetDecimal(), upperRate.GetDecimal())];
        }

        return [(first, area.ResidentRate)];
    }

    /// <summary>The employee's opted-in yearly amount spread over the pays, or the yearly tax on base pay spread over the pays plus the tax on a bonus when base pay is over the first step.</summary>
    private static decimal Withholding(UsLocalTaxInput input, UsLocalAreaRates area, string prefix, (decimal Over, decimal Rate)[] brackets)
    {
        string choice = input.Form?.Choice(prefix + "Choice", AutomaticChoice) ?? AutomaticChoice;
        if (choice == OptOutChoice)
        {
            return 0m;
        }

        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal designated = input.Form?.Number(prefix + "AnnualAmount") ?? 0m;
        if (choice == OptInChoice && designated > 0m)
        {
            return Round(designated / periods);
        }

        decimal baseAnnual = input.Wages * periods;
        if (baseAnnual <= brackets[0].Over)
        {
            return 0m;
        }

        decimal perPay = YearlyTax(baseAnnual, brackets) / periods;
        decimal bonus = input.SupplementalWages > 0m ? YearlyTax(baseAnnual + input.SupplementalWages, brackets) - YearlyTax(baseAnnual, brackets) : 0m;
        return Round(perPay) + Round(bonus);
    }

    private static decimal YearlyTax(decimal annual, (decimal Over, decimal Rate)[] brackets)
    {
        decimal tax = 0m;
        for (int i = 0; i < brackets.Length; i++)
        {
            decimal top = i + 1 < brackets.Length ? brackets[i + 1].Over : decimal.MaxValue;
            tax += Math.Max(0m, Math.Min(annual, top) - brackets[i].Over) * brackets[i].Rate;
        }

        return tax;
    }

    private static decimal EmployerRate(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object && area.Parameters.TryGetProperty("employerRate", out JsonElement rate) ? rate.GetDecimal() : 0m;

    private static void AddLine(List<UsTaxLine> lines, UsLocalTaxInput input, UsLocalAreaRates area, decimal wages, decimal tax, decimal employer = 0m)
    {
        if (tax <= 0m && employer <= 0m)
        {
            return;
        }

        string collector = input.Rates.Collectors
            .FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase))?.Name ?? area.CollectorId;
        lines.Add(new UsTaxLine
        {
            Code = UsTaxCodes.Local(area.Id),
            Name = area.Name,
            AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
            AgencyName = collector,
            Employee = tax,
            Employer = employer,
            TaxableWages = wages,
        });
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
