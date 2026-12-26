using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Idaho income tax withholding by the State Tax Commission's percentage computation method.</summary>
public sealed class IdWithholding : IUsStateWithholding
{
    public string State => "ID";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(
            UsStateForm.FilingStatusKey, "Withholding status", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption("A", "A (Single, or head of household)"),
                new UsStateFormOption("B", "B (Married)"),
                new UsStateFormOption("C", "C (Married, but withhold at Single rate)"),
            ],
            Help: "Box A, B or C at the top of Form ID W-4."),
        new UsStateFormField(
            UsStateForm.AllowancesKey, "Idaho allowances", UsStateFormFieldKind.Count,
            Help: "Line 1 of Form ID W-4."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        IdFormula formula = input.Rates.Formula<IdFormula>();
        bool married = input.Form.Choice(UsStateForm.FilingStatusKey, "A") == "B";

        decimal wages = input.Wages - input.Form.Number(UsStateForm.AllowancesKey) * formula.AllowanceAmount;
        decimal regular = RegularTax(formula, Math.Max(0m, wages), input.PayPeriodsPerYear, married);
        decimal supplemental = Round(Math.Max(0m, input.SupplementalWages) * formula.SupplementalRate);
        return regular + supplemental;
    }

    private static decimal RegularTax(IdFormula formula, decimal wages, int periods, bool married)
    {
        IdPeriod? row = formula.Periods.FirstOrDefault(p => p.PerYear == periods);
        if (row != null)
        {
            decimal threshold = married ? row.Married : row.Single;
            return Round(Math.Max(0m, wages - threshold) * formula.Rate);
        }

        // A pay period with no published table uses the annualized wage method.
        if (periods <= 0)
        {
            return 0m;
        }

        decimal annualThreshold = married ? formula.AnnualMarried : formula.AnnualSingle;
        decimal annualTax = Math.Max(0m, wages * periods - annualThreshold) * formula.Rate;
        return Round(annualTax / periods);
    }

    // The guide says to round to the nearest whole dollar.
    private static decimal Round(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);
}

public sealed class IdFormula
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("supplementalRate")]
    public decimal SupplementalRate { get; set; }

    [JsonPropertyName("allowanceAmount")]
    public decimal AllowanceAmount { get; set; }

    [JsonPropertyName("annualSingle")]
    public decimal AnnualSingle { get; set; }

    [JsonPropertyName("annualMarried")]
    public decimal AnnualMarried { get; set; }

    [JsonPropertyName("periods")]
    public List<IdPeriod> Periods { get; set; } = [];
}

public sealed class IdPeriod
{
    [JsonPropertyName("perYear")]
    public int PerYear { get; set; }

    [JsonPropertyName("single")]
    public decimal Single { get; set; }

    [JsonPropertyName("married")]
    public decimal Married { get; set; }
}
