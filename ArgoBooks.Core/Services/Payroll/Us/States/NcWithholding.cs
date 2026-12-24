using ArgoBooks.Core.Models.Payroll.Us;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>North Carolina income tax withholding: NC-30's percentage method, or its annualized method for pay periods the tables don't list.</summary>
public sealed class NcWithholding : IUsStateWithholding
{
    public string State => "NC";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single or Married Filing Separately"),
            new UsStateFormOption("head", "Head of Household"),
            new UsStateFormOption("married", "Married Filing Jointly or Surviving Spouse"),
        ]),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total number of allowances you are claiming", UsStateFormFieldKind.Count,
            Help: "Line 1 of Form NC-4 or NC-4EZ. Leave at 0 if you have no certificate."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        NcFormula formula = input.Rates.Formula<NcFormula>();
        bool head = input.Form.Choice(UsStateForm.FilingStatusKey, "single") == "head";
        int allowances = Math.Max(0, (int)input.Form.Number(UsStateForm.AllowancesKey));

        decimal regular = Tax(formula, input, input.Wages, head, allowances);

        if (input.SupplementalWages <= 0m)
        {
            return regular;
        }

        // Section 12: a flat rate on the bonus when North Carolina tax is withheld from the regular wages, otherwise the bonus is the extra tax on the combined wages.
        decimal regularWages = input.Wages > 0m ? input.Wages : Math.Max(0m, input.EarlierRegularWages);
        decimal regularTax = input.Wages > 0m ? regular : Tax(formula, input, regularWages, head, allowances);
        if (regularWages > 0m ? regularTax > 0m : input.FlatRateAllowed)
        {
            return regular + WholeDollar(input.SupplementalWages * formula.SupplementalRate);
        }

        return regular + Tax(formula, input, regularWages + input.SupplementalWages, head, allowances) - regularTax;
    }

    private static decimal Tax(NcFormula formula, UsStateWithholdingInput input, decimal wages, bool head, int allowances)
    {
        if (wages <= 0m)
        {
            return 0m;
        }

        NcPeriod? period = formula.Periods.FirstOrDefault(p => p.PerYear == input.PayPeriodsPerYear);
        if (period != null)
        {
            decimal deduction = (head ? period.StandardDeductionHead : period.StandardDeductionSingle) + allowances * period.Allowance;
            return WholeDollar(Math.Max(0m, wages - deduction) * formula.Rate);
        }

        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal annualDeduction = (head ? formula.AnnualStandardDeductionHead : formula.AnnualStandardDeductionSingle)
                                  + allowances * formula.AnnualAllowance;
        return WholeDollar(Math.Max(0m, wages * periods - annualDeduction) * formula.Rate / periods);
    }

    private static decimal WholeDollar(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private sealed class NcFormula
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("annualAllowance")]
        public decimal AnnualAllowance { get; set; }

        [JsonPropertyName("annualStandardDeductionSingle")]
        public decimal AnnualStandardDeductionSingle { get; set; }

        [JsonPropertyName("annualStandardDeductionHead")]
        public decimal AnnualStandardDeductionHead { get; set; }

        [JsonPropertyName("periods")]
        public List<NcPeriod> Periods { get; set; } = [];
    }

    private sealed class NcPeriod
    {
        [JsonPropertyName("perYear")]
        public int PerYear { get; set; }

        [JsonPropertyName("standardDeductionSingle")]
        public decimal StandardDeductionSingle { get; set; }

        [JsonPropertyName("standardDeductionHead")]
        public decimal StandardDeductionHead { get; set; }

        [JsonPropertyName("allowance")]
        public decimal Allowance { get; set; }
    }
}
