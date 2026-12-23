using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Louisiana income tax withholding by the computer formula method of R-1306 and R-1210 (1/26) and the L-4.</summary>
public sealed class LaWithholding : IUsStateWithholding
{
    private const string DeductionsKey = "deductions";
    private const string DecreaseKey = "decrease";

    public string State => "LA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(DeductionsKey, "Standard deduction claimed", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("0", "0: No standard deduction"),
            new UsStateFormOption("1", "1: Single or married filing separately"),
            new UsStateFormOption("2", "2: Married filing jointly, qualifying surviving spouse, or head of household"),
        ], Help: "Block A of Form L-4"),
        new UsStateFormField(DecreaseKey, "Additional or reduced withholding each pay", UsStateFormFieldKind.Money,
            Help: "Line 7 of Form L-4, as written on the certificate: a positive amount adds to the tax, a negative amount reduces it",
            AllowNegative: true),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        LaFormula formula = input.Rates.Formula<LaFormula>();
        string claimed = input.Form.Choice(DeductionsKey, "0");

        // A negative amount counts as zero, and a certificate with no standard deduction takes none.
        decimal deduction = claimed switch
        {
            "1" => formula.StandardDeductionSingle,
            "2" => formula.StandardDeductionJoint,
            _ => 0m,
        };
        decimal PeriodTax(decimal wages) =>
            Math.Round(Math.Max(0m, wages - deduction / input.PayPeriodsPerYear) * formula.Rate, 2, MidpointRounding.AwayFromZero);

        // R-1210 taxes the salary for the pay period, so a bonus paid on its own is added to the period's earlier regular wages.
        decimal tax = UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.Wages + input.SupplementalWages);

        // Line 7 is signed as on the certificate: an increase is positive, a decrease negative, and the tax never goes below zero.
        return Math.Max(0m, tax + input.Form.Number(DecreaseKey));
    }

    private sealed class LaFormula
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("standardDeductionSingle")]
        public decimal StandardDeductionSingle { get; set; }

        [JsonPropertyName("standardDeductionJoint")]
        public decimal StandardDeductionJoint { get; set; }
    }
}
