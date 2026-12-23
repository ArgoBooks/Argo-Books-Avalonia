using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Colorado income tax withholding by the Colorado Withholding Worksheet for Employers (DR 1098).</summary>
public sealed class CoWithholding : IUsStateWithholding
{
    public string State => "CO";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("allowance", "Annual withholding allowance", UsStateFormFieldKind.Money,
            Help: "Line 2 of Form DR 0004. Leave blank to use the amount for the federal W-4 filing status; enter 0 for no allowance."),
        new UsStateFormField("creditAllowance", "Tax credit allowance", UsStateFormFieldKind.Money,
            Help: "Line 3 of the 2027 Form DR 0004. The 2026 form has no such line."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        string allowanceText = input.Form.Choice("allowance", string.Empty);
        bool allowanceEntered = allowanceText.Length > 0;
        if (input.FederalW4.Exempt && !allowanceEntered)
        {
            return 0m;
        }

        CoFormula formula = input.Rates.Formula<CoFormula>();
        decimal allowance = allowanceEntered
            ? Math.Max(0m, input.Form.Number("allowance"))
            : DefaultAllowance(formula.DefaultAllowance, input.FederalW4.FilingStatus);

        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal credit = formula.CreditAllowance ? Math.Max(0m, input.Form.Number("creditAllowance")) : 0m;

        decimal PeriodTax(decimal wages)
        {
            decimal adjusted = Math.Max(0m, wages * periods - allowance);

            CoBracket bracket = formula.Brackets.FirstOrDefault(b => b.Through is not { } through || adjusted <= through)
                ?? formula.Brackets[^1];
            // The worksheet subtracts the row's printed lower limit, so a wage in the cents between rows has no upper-bracket part.
            decimal tentative = bracket.Base + Math.Max(0m, adjusted - bracket.Over) * bracket.Rate;

            decimal net = Math.Max(0m, tentative - credit);
            return Math.Round(net / periods, 2, MidpointRounding.AwayFromZero);
        }

        // DR 1098 line 1a taxes the period's total wages, so a bonus paid on its own is added to the period's earlier regular wages.
        return UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(Math.Max(0m, input.Wages) + Math.Max(0m, input.SupplementalWages));
    }

    private static decimal DefaultAllowance(CoDefaultAllowance amounts, UsFilingStatus status) => status switch
    {
        UsFilingStatus.MarriedJointly => amounts.MarriedJointly,
        UsFilingStatus.HeadOfHousehold => amounts.HeadOfHousehold,
        _ => amounts.Other,
    };

    private sealed class CoFormula
    {
        [JsonPropertyName("creditAllowance")]
        public bool CreditAllowance { get; set; }

        [JsonPropertyName("defaultAllowance")]
        public CoDefaultAllowance DefaultAllowance { get; set; } = new();

        [JsonPropertyName("brackets")]
        public List<CoBracket> Brackets { get; set; } = [];
    }

    private sealed class CoDefaultAllowance
    {
        [JsonPropertyName("marriedJointly")]
        public decimal MarriedJointly { get; set; }

        [JsonPropertyName("headOfHousehold")]
        public decimal HeadOfHousehold { get; set; }

        [JsonPropertyName("other")]
        public decimal Other { get; set; }
    }

    private sealed class CoBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("through")]
        public decimal? Through { get; set; }

        [JsonPropertyName("base")]
        public decimal Base { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
