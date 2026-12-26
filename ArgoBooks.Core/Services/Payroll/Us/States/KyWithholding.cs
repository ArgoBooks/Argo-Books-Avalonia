using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Kentucky income tax withholding by the Department of Revenue's computer formula: a flat rate after the standard deduction.</summary>
public sealed class KyWithholding : IUsStateWithholding
{
    public string State => "KY";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("exemption", "Exempt from Kentucky withholding", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption("none", "Not exempt"),
                new UsStateFormOption("noLiability", "No Kentucky income tax liability expected"),
                new UsStateFormOption("fortCampbell", "Fort Campbell exemption (not a Kentucky resident)"),
                new UsStateFormOption("militarySpouse", "Nonresident military spouse"),
                new UsStateFormOption("reciprocal", "Works in Kentucky and lives in a reciprocal state"),
            ],
            Help: "K-4 boxes 1 to 4: the employee must file the signed K-4 before withholding stops."),
    ];

    public bool ClaimsReciprocity(UsStateForm form) => form.Choice("exemption", "none") == "reciprocal";

    public decimal Withhold(UsStateWithholdingInput input)
    {
        string exemption = input.Form.Choice("exemption", "none");

        if (exemption is "noLiability" or "fortCampbell" or "militarySpouse")
        {
            return 0m;
        }

        var formula = input.Rates.Formula<KyFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        decimal PeriodTax(decimal wages)
        {
            decimal taxableWages = wages * periods - formula.StandardDeduction;
            return taxableWages <= 0m ? 0m : Math.Round(taxableWages * formula.Rate / periods, 2, MidpointRounding.AwayFromZero);
        }

        // 103 KAR 18:070 section 3(2) adds a bonus paid on its own to the regular wages of the current or last preceding payroll period.
        return UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.Wages + input.SupplementalWages);
    }

    private sealed class KyFormula
    {
        [JsonPropertyName("standardDeduction")]
        public decimal StandardDeduction { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
