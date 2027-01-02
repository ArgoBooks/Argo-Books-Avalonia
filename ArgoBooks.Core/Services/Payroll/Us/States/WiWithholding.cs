using ArgoBooks.Core.Models.Payroll.Us;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Wisconsin income tax withholding: Publication W-166's alternate method, read from the WT-4.</summary>
public sealed class WiWithholding : IUsStateWithholding
{
    public string State => "WI";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Withholding status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single"),
            new UsStateFormOption("married", "Married"),
            new UsStateFormOption("marriedHigherSingle", "Married, but withhold at higher Single rate"),
        ], Help: "WT-4 box at the top right. Leave at Single if no certificate was filed."),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total withholding exemptions", UsStateFormFieldKind.Count,
            Help: "WT-4 line 1(d). Leave at 0 if no certificate was filed."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        WiFormula formula = input.Rates.Formula<WiFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        bool married = input.Form.Choice(UsStateForm.FilingStatusKey, "single") == "married";
        WiDeduction deduction = married ? formula.Married : formula.Single;

        decimal exemptions = formula.ExemptionAmount * Math.Max(0m, Math.Floor(input.Form.Number(UsStateForm.AllowancesKey)));

        decimal PeriodTax(decimal wages)
        {
            decimal annual = wages * periods;
            decimal net = annual - deduction.Amount(annual) - exemptions;
            if (net <= 0m)
            {
                return 0m;
            }

            WiBracket bracket = formula.Brackets.OrderBy(b => b.Over).Last(b => net > b.Over || b.Over == 0m);
            decimal annualTax = Math.Round(bracket.TaxBase + (net - bracket.Over) * bracket.Rate, 2, MidpointRounding.AwayFromZero);
            return Math.Round(annualTax / periods, 2, MidpointRounding.AwayFromZero);
        }

        // The guide treats a bonus paid with regular wages as one wage payment, and adds a bonus paid on its own to the period's earlier regular wages.
        return UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.Wages + input.SupplementalWages);
    }
}

/// <summary>Wisconsin's figures from the state file's withholding section.</summary>
public sealed class WiFormula
{
    [JsonPropertyName("exemptionAmount")]
    public decimal ExemptionAmount { get; set; }

    [JsonPropertyName("single")]
    public WiDeduction Single { get; set; } = new();

    [JsonPropertyName("married")]
    public WiDeduction Married { get; set; } = new();

    [JsonPropertyName("brackets")]
    public List<WiBracket> Brackets { get; set; } = [];
}

/// <summary>The standard deduction: a flat amount under the phase-out start, falling by a share of the excess, and nothing from the end.</summary>
public sealed class WiDeduction
{
    [JsonPropertyName("deductionBase")]
    public decimal DeductionBase { get; set; }

    [JsonPropertyName("phaseOutStart")]
    public decimal PhaseOutStart { get; set; }

    [JsonPropertyName("phaseOutRate")]
    public decimal PhaseOutRate { get; set; }

    [JsonPropertyName("noDeductionFrom")]
    public decimal NoDeductionFrom { get; set; }

    public decimal Amount(decimal annual)
    {
        if (annual >= NoDeductionFrom)
        {
            return 0m;
        }

        return annual < PhaseOutStart ? DeductionBase : DeductionBase - PhaseOutRate * (annual - PhaseOutStart);
    }
}

public sealed class WiBracket
{
    [JsonPropertyName("over")]
    public decimal Over { get; set; }

    [JsonPropertyName("taxBase")]
    public decimal TaxBase { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}
