using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Delaware income tax withholding by the Division of Revenue's approved annualized wage method.</summary>
public sealed class DeWithholding : IUsStateWithholding
{
    public string State => "DE";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(
            UsStateForm.FilingStatusKey, "Marital status", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption("single", "Single"),
                new UsStateFormOption("married", "Married"),
            ],
            Help: "Line 3 of Form DE-W4."),
        new UsStateFormField(
            UsStateForm.AllowancesKey, "Dependents", UsStateFormFieldKind.Count,
            Help: "Line 4 of Form DE-W4, the number of withholding allowances."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        DeFormula formula = input.Rates.Formula<DeFormula>();
        bool married = input.Form.Choice(UsStateForm.FilingStatusKey, "single") == "married";
        decimal deduction = married ? formula.MarriedDeduction : formula.SingleDeduction;
        decimal credit = Math.Max(0m, input.Form.Number(UsStateForm.AllowancesKey)) * formula.AllowanceCredit;
        int periods = input.PayPeriodsPerYear;
        if (periods <= 0)
        {
            return 0m;
        }

        if (input.Wages > 0m)
        {
            // Guide section 14: a bonus in the same payment as regular wages is withheld as if the total were one wage payment for the period.
            decimal annual = (input.Wages + Math.Max(0m, input.SupplementalWages)) * periods;
            return Round(Math.Max(0m, AnnualTax(formula, annual - deduction) - credit) / periods);
        }

        if (input.SupplementalWages <= 0m)
        {
            return 0m;
        }

        // Guide section 14: a bonus paid apart from regular wages is the extra annual tax from adding it to the annualized regular wages of the period's earlier pay.
        decimal annualBase = Math.Max(0m, input.EarlierRegularWages) * periods;
        decimal baseTax = Math.Max(0m, AnnualTax(formula, annualBase - deduction) - credit);
        decimal withBonus = Math.Max(0m, AnnualTax(formula, annualBase + input.SupplementalWages - deduction) - credit);
        return Round(withBonus - baseTax);
    }

    private static decimal AnnualTax(DeFormula formula, decimal taxableIncome)
    {
        if (taxableIncome <= 0m)
        {
            return 0m;
        }

        DeBracket bracket = formula.Brackets.Last(b => b.Over <= taxableIncome);
        return bracket.Base + (taxableIncome - bracket.Over) * bracket.Rate;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

public sealed class DeFormula
{
    [JsonPropertyName("singleDeduction")]
    public decimal SingleDeduction { get; set; }

    [JsonPropertyName("marriedDeduction")]
    public decimal MarriedDeduction { get; set; }

    [JsonPropertyName("allowanceCredit")]
    public decimal AllowanceCredit { get; set; }

    [JsonPropertyName("brackets")]
    public List<DeBracket> Brackets { get; set; } = [];
}

public sealed class DeBracket
{
    [JsonPropertyName("over")]
    public decimal Over { get; set; }

    [JsonPropertyName("base")]
    public decimal Base { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}
