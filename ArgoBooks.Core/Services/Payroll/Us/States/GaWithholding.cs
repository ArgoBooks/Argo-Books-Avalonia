using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Georgia income tax withholding by the percentage method of the Employer's Tax Guide (Tables E and F).</summary>
public sealed class GaWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string MarriedBothWorking = "marriedBothWorking";
    private const string MarriedOneWorking = "marriedOneWorking";
    private const string HeadOfHousehold = "headOfHousehold";

    public string State => "GA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("filingStatus", "Marital status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption(Single, "Single"),
            new UsStateFormOption(MarriedBothWorking, "Married filing separate, or married filing joint with both spouses working"),
            new UsStateFormOption(MarriedOneWorking, "Married filing joint, one spouse working"),
            new UsStateFormOption(HeadOfHousehold, "Head of household"),
        ], Help: "Line 3 of Form G-4."),
        new UsStateFormField("dependents", "Dependent allowances", UsStateFormFieldKind.Count, Help: "Line 4 of Form G-4."),
        new UsStateFormField("adjustmentAllowances", "Georgia adjustments allowances", UsStateFormFieldKind.Count, Help: "Line 5 of Form G-4, from its worksheet."),
        new UsStateFormField("servicemembersRelief", "Exempt under the Servicemembers Civil Relief Act", UsStateFormFieldKind.Toggle, Help: "Line 8b of Form G-4."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        if (input.Form.Toggle("servicemembersRelief"))
        {
            return 0m;
        }

        GaFormula formula = input.Rates.Formula<GaFormula>();
        string status = input.Form.Choice("filingStatus", Single);
        decimal standard = StandardDeduction(formula, status, input.PayPeriodsPerYear);
        decimal allowance = Allowance(formula, input.PayPeriodsPerYear);
        decimal allowances = Math.Max(0m, input.Form.Number("dependents")) + Math.Max(0m, input.Form.Number("adjustmentAllowances"));

        decimal regular = 0m;
        if (input.Wages > 0m)
        {
            regular = Math.Max(0m, input.Wages - standard - allowances * allowance) * formula.Rate;
        }

        decimal supplemental = Math.Max(0m, input.SupplementalWages) * formula.SupplementalRate;
        return Math.Round(regular + supplemental, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal StandardDeduction(GaFormula formula, string status, int periods)
    {
        UsGaAmounts annual = formula.Annual;
        UsGaPeriod? row = formula.Periods.FirstOrDefault(p => p.PeriodsPerYear == periods);
        return status switch
        {
            MarriedOneWorking => row?.MarriedJoint ?? PerPeriod(annual.MarriedJoint, periods),
            MarriedBothWorking => row?.MarriedSeparate ?? PerPeriod(annual.MarriedSeparate, periods),
            _ => row?.Single ?? PerPeriod(annual.Single, periods),
        };
    }

    private static decimal Allowance(GaFormula formula, int periods) =>
        formula.Periods.FirstOrDefault(p => p.PeriodsPerYear == periods)?.Dependent ?? PerPeriod(formula.Annual.Dependent, periods);

    // The guide's table is the annual figure over the periods, to the cent.
    private static decimal PerPeriod(decimal annual, int periods) =>
        Math.Round(annual / Math.Max(1, periods), 2, MidpointRounding.AwayFromZero);

    private sealed class GaFormula
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("annual")]
        public UsGaAmounts Annual { get; set; } = new();

        [JsonPropertyName("periods")]
        public List<UsGaPeriod> Periods { get; set; } = [];
    }

    private class UsGaAmounts
    {
        [JsonPropertyName("marriedJoint")]
        public decimal MarriedJoint { get; set; }

        [JsonPropertyName("single")]
        public decimal Single { get; set; }

        [JsonPropertyName("marriedSeparate")]
        public decimal MarriedSeparate { get; set; }

        [JsonPropertyName("dependent")]
        public decimal Dependent { get; set; }
    }

    private sealed class UsGaPeriod : UsGaAmounts
    {
        [JsonPropertyName("periodsPerYear")]
        public int PeriodsPerYear { get; set; }
    }
}
