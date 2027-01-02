using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>South Carolina income tax withholding by the Department of Revenue's WH-1603F formula: allowances and a percent deduction, then two brackets.</summary>
public sealed class ScWithholding : IUsStateWithholding
{
    public string State => "SC";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption("single", "Single"),
                new UsStateFormOption("married", "Married"),
                new UsStateFormOption("marriedHigherSingle", "Married, but withhold at higher Single rate"),
            ],
            Help: "SC W-4 line 3. The formula is the same for every status, so only the allowances change the tax."),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total number of allowances", UsStateFormFieldKind.Count,
            Help: "SC W-4 line 5."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        var formula = input.Rates.Formula<ScFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal annual = (input.Wages + input.SupplementalWages) * periods;
        decimal allowances = Math.Max(0m, Math.Floor(input.Form.Number(UsStateForm.AllowancesKey)));

        // Both deductions apply only when at least one allowance is claimed.
        decimal taxable = annual;
        if (allowances > 0m)
        {
            taxable -= allowances * formula.AllowanceAmount;
            taxable -= Math.Min(annual * formula.DeductionRate, formula.DeductionMax);
        }

        ScBracket? bracket = formula.Brackets.Where(b => taxable > b.Over).MaxBy(b => b.Over);
        if (bracket == null)
        {
            return 0m;
        }

        decimal tax = bracket.TaxBase + (taxable - bracket.Over) * bracket.Rate;
        return Math.Round(tax / periods, 2, MidpointRounding.AwayFromZero);
    }

    private sealed class ScFormula
    {
        [JsonPropertyName("allowanceAmount")]
        public decimal AllowanceAmount { get; set; }

        [JsonPropertyName("deductionRate")]
        public decimal DeductionRate { get; set; }

        [JsonPropertyName("deductionMax")]
        public decimal DeductionMax { get; set; }

        [JsonPropertyName("brackets")]
        public List<ScBracket> Brackets { get; set; } = [];
    }

    private sealed class ScBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("taxBase")]
        public decimal TaxBase { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
