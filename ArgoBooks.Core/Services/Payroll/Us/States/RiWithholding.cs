using System.Globalization;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Rhode Island income tax withholding by the Division of Taxation's percentage method, worked out from Form RI W-4.</summary>
public sealed class RiWithholding : IUsStateWithholding
{
    public string State => "RI";

    public bool IsImplemented => true;

    // Lines 2 (additional withholding) and 3 (exempt) of the RI W-4 are the shared boxes every state form has.
    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.AllowancesKey, "Allowances", UsStateFormFieldKind.Count,
            Help: "Line 1 of Form RI W-4, the total from line 1E (at most 10)."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        RiFormula formula = input.Rates.Formula<RiFormula>();
        decimal wages = Math.Max(0m, input.Wages);
        decimal supplemental = Math.Max(0m, input.SupplementalWages);
        if (wages + supplemental <= 0m)
        {
            return 0m;
        }

        // A bonus paid on its own has no regular wages to add to, so it is withheld at the supplemental rate.
        if (wages <= 0m)
        {
            return Round(supplemental * formula.SupplementalRate);
        }

        int allowances = Math.Clamp((int)input.Form.Number(UsStateForm.AllowancesKey), 0, formula.MaxAllowances);
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        // The booklet adds a separate bonus to the last pay's wages and withholds the difference, which equals the tax on the total.
        decimal total = wages + supplemental;
        if (formula.Periods.TryGetValue(periods.ToString(CultureInfo.InvariantCulture), out RiPeriod? table))
        {
            return Round(Tax(table, total, allowances));
        }

        // A pay period the booklet has no table for is taxed through the annual table and divided back.
        return Round(Tax(formula.Periods["1"], total * periods, allowances) / periods);
    }

    private static decimal Tax(RiPeriod table, decimal wages, int allowances)
    {
        decimal exemption = wages > table.ExemptionEndsOver ? 0m : allowances * table.Exemption;
        decimal taxable = wages - exemption;
        if (taxable <= 0m)
        {
            return 0m;
        }

        RiBracket bracket = table.Brackets.Last(b => b.Over < taxable);
        return bracket.Base + (taxable - bracket.Over) * bracket.Rate;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class RiFormula
    {
        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("maxAllowances")]
        public int MaxAllowances { get; set; }

        // Keyed by pay periods a year: "52", "26", "24", "12", "4", "2" and "1".
        [JsonPropertyName("periods")]
        public Dictionary<string, RiPeriod> Periods { get; set; } = [];
    }

    private sealed class RiPeriod
    {
        [JsonPropertyName("exemption")]
        public decimal Exemption { get; set; }

        // Wages above this lose the exemption.
        [JsonPropertyName("exemptionEndsOver")]
        public decimal ExemptionEndsOver { get; set; }

        [JsonPropertyName("brackets")]
        public List<RiBracket> Brackets { get; set; } = [];
    }

    private sealed class RiBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("base")]
        public decimal Base { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
