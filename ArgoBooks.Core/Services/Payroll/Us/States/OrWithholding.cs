using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Oregon income tax withholding by the Department of Revenue's annual wages formula (150-206-436).</summary>
public sealed class OrWithholding : IUsStateWithholding
{
    private const string NoCertificateKey = "noCertificate";

    public string State => "OR";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("filingStatus", "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single"),
            new UsStateFormOption("married", "Married"),
            new UsStateFormOption("marriedHigherSingle", "Married, but withhold at the higher single rate"),
        ], Help: "Form OR-W-4 line 1"),
        new UsStateFormField("allowances", "Allowances", UsStateFormFieldKind.Count, Help: "Form OR-W-4 line 2"),
        new UsStateFormField(NoCertificateKey, "OR-W-4 not on file", UsStateFormFieldKind.Toggle,
            Help: "HB 2119: 8% of wages until the employee files an OR-W-4"),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        var formula = input.Rates.Formula<OrFormula>();
        if (input.Form.Toggle(NoCertificateKey))
        {
            return Math.Round((Math.Max(0m, input.Wages) + Math.Max(0m, input.SupplementalWages)) * formula.NoCertificateRate, 2, MidpointRounding.AwayFromZero);
        }

        if (input.Wages > 0m)
        {
            // 150-206-436 counts a bonus paid on the regular payday as wages for the formula, less the federal tax withheld on both.
            decimal wages = input.Wages + Math.Max(0m, input.SupplementalWages);
            return Math.Round(Regular(formula, input, wages, input.FederalWithholding), 0, MidpointRounding.AwayFromZero);
        }

        // The 8% rate is only for supplemental wages paid at a different time than the regular payday.
        return input.SupplementalWages > 0m
            ? Math.Round(input.SupplementalWages * formula.SupplementalRate, 2, MidpointRounding.AwayFromZero)
            : 0m;
    }

    private static decimal Regular(OrFormula f, UsStateWithholdingInput input, decimal periodWages, decimal periodFederal)
    {
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal wages = periodWages * periods;
        decimal federal = Math.Max(0m, periodFederal * periods);

        string status = input.Form.Choice("filingStatus", "single");
        bool married = status == "married";
        int allowances = (int)Math.Max(0m, Math.Floor(input.Form.Number("allowances")));
        bool marriedTable = married || allowances >= 3;
        bool high = wages >= f.HighWagesFrom;

        if (high && (married ? wages > f.NoAllowancesAboveMarried : wages > f.NoAllowancesAboveSingle))
        {
            allowances = 0;
        }

        decimal cap = high ? PhaseOut(married ? f.PhaseOutMarried : f.PhaseOutSingle, wages) : f.FederalTaxSubtractionMax;
        decimal deduction = marriedTable ? f.StandardDeductionMarried : f.StandardDeductionSingle;
        decimal baseWage = Math.Max(0m, wages - Math.Min(federal, cap) - deduction);

        List<OrStep> steps = (marriedTable, high) switch
        {
            (false, false) => f.SingleLower,
            (true, false) => f.MarriedLower,
            (false, true) => f.SingleHigher,
            _ => f.MarriedHigher,
        };
        OrStep step = steps.LastOrDefault(s => baseWage >= s.Over) ?? steps[0];
        decimal annual = step.Plus + Math.Max(0m, baseWage - step.Over) * step.Rate - f.CreditPerAllowance * allowances;
        return Math.Max(0m, annual) / periods;
    }

    private static decimal PhaseOut(List<OrPhaseOut> steps, decimal wages) =>
        steps.LastOrDefault(s => wages >= s.Over)?.Cap ?? steps[0].Cap;

    private sealed class OrFormula
    {
        [JsonPropertyName("creditPerAllowance")] public decimal CreditPerAllowance { get; set; }
        [JsonPropertyName("standardDeductionSingle")] public decimal StandardDeductionSingle { get; set; }
        [JsonPropertyName("standardDeductionMarried")] public decimal StandardDeductionMarried { get; set; }
        [JsonPropertyName("federalTaxSubtractionMax")] public decimal FederalTaxSubtractionMax { get; set; }
        [JsonPropertyName("highWagesFrom")] public decimal HighWagesFrom { get; set; }
        [JsonPropertyName("noAllowancesAboveSingle")] public decimal NoAllowancesAboveSingle { get; set; }
        [JsonPropertyName("noAllowancesAboveMarried")] public decimal NoAllowancesAboveMarried { get; set; }
        [JsonPropertyName("supplementalRate")] public decimal SupplementalRate { get; set; }
        [JsonPropertyName("noCertificateRate")] public decimal NoCertificateRate { get; set; }
        [JsonPropertyName("phaseOutSingle")] public List<OrPhaseOut> PhaseOutSingle { get; set; } = [];
        [JsonPropertyName("phaseOutMarried")] public List<OrPhaseOut> PhaseOutMarried { get; set; } = [];
        [JsonPropertyName("singleLower")] public List<OrStep> SingleLower { get; set; } = [];
        [JsonPropertyName("marriedLower")] public List<OrStep> MarriedLower { get; set; } = [];
        [JsonPropertyName("singleHigher")] public List<OrStep> SingleHigher { get; set; } = [];
        [JsonPropertyName("marriedHigher")] public List<OrStep> MarriedHigher { get; set; } = [];
    }

    private sealed class OrPhaseOut
    {
        [JsonPropertyName("over")] public decimal Over { get; set; }
        [JsonPropertyName("cap")] public decimal Cap { get; set; }
    }

    // Tax is Plus + (BASE - Over) x Rate for the last step whose Over the base reaches.
    private sealed class OrStep
    {
        [JsonPropertyName("over")] public decimal Over { get; set; }
        [JsonPropertyName("plus")] public decimal Plus { get; set; }
        [JsonPropertyName("rate")] public decimal Rate { get; set; }
    }
}
