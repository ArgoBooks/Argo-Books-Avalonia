using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Connecticut income tax withholding by the 16-step Withholding Calculation Rules (TPG-211).</summary>
public sealed class CtWithholding : IUsStateWithholding
{
    public string State => "CT";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("code", "Withholding code", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("none", "No certificate returned (flat 6.99%)"),
            new UsStateFormOption("A", "A: Married filing jointly with both spouses working, or married filing separately"),
            new UsStateFormOption("B", "B: Head of household"),
            new UsStateFormOption("C", "C: Married filing jointly with one spouse working, or qualifying surviving spouse"),
            new UsStateFormOption("D", "D: Highest withholding (large nonwage income, or a nonresident with other income)"),
            new UsStateFormOption("E", "E: No withholding is necessary"),
            new UsStateFormOption("F", "F: Single"),
        ],
            Help: "Line 1 of Form CT-W4."),
        new UsStateFormField("reducedWithholding", "Reduced withholding per pay period", UsStateFormFieldKind.Money,
            Help: "Line 3 of Form CT-W4. Line 2 is the additional withholding box."),
        new UsStateFormField("msrra", "Claiming the Military Spouses Residency Relief Act exemption", UsStateFormFieldKind.Toggle,
            Help: "The check box beside lines 1 to 3 of Form CT-W4."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        string code = input.Form.Choice("code", "none");
        if (code == "E" || input.Form.Toggle("msrra"))
        {
            return 0m;
        }

        CtFormula formula = input.Rates.Formula<CtFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        decimal PerPeriod(decimal wages)
        {
            decimal annual = Math.Max(0m, wages) * periods;
            if (code is "A" or "B" or "C" or "D" or "F")
            {
                return Round(AnnualTax(formula, code, annual) / periods);
            }

            // Without a completed certificate the guide withholds the top rate on every dollar.
            return Round(annual * formula.FlatRate / periods);
        }

        if (input.Wages <= 0m && input.SupplementalWages > 0m)
        {
            // Circular CT adds a bonus paid on its own to the last regular pay; with none to add it to, the bonus takes the flat top rate.
            return UsStateBonus.Aggregate(input, PerPeriod) ?? Round(input.SupplementalWages * formula.FlatRate);
        }

        decimal reduced = Math.Max(0m, input.Form.Number("reducedWithholding"));
        return Math.Max(0m, PerPeriod(Math.Max(0m, input.Wages) + Math.Max(0m, input.SupplementalWages)) - reduced);
    }

    private static decimal AnnualTax(CtFormula f, string code, decimal salary)
    {
        decimal taxable = salary - Exemption(f, code, salary);
        if (taxable <= 0m)
        {
            return 0m;
        }

        // Codes A, D and F share the Table B brackets, the Table D recapture and, for A and D, the Table C add-back.
        string bracketKey = code is "A" or "D" or "F" ? "ADF" : code;
        decimal tax = Initial(f.Brackets[bracketKey], taxable)
            + AddBack(f.PhaseOutAddBack[code is "A" or "D" ? "AD" : code], salary)
            + Recapture(f.Recapture[bracketKey], salary);

        return tax * (1m - Credit(f, code, salary));
    }

    private static decimal Exemption(CtFormula f, string code, decimal salary)
    {
        if (!f.Exemptions.TryGetValue(code, out CtExemption? e))
        {
            return 0m;
        }

        if (salary <= e.FullThrough)
        {
            return e.Amount;
        }

        // Each further band of the step size lowers the exemption by one step until it reaches zero.
        decimal bands = Math.Ceiling((salary - e.FullThrough) / e.StepSize);
        return Math.Max(0m, e.Amount - bands * e.StepSize);
    }

    private static decimal Initial(List<CtBracket> brackets, decimal taxable)
    {
        CtBracket row = brackets[0];
        foreach (CtBracket bracket in brackets)
        {
            if (taxable > bracket.Over)
            {
                row = bracket;
            }
        }

        return row.Base + (taxable - row.Over) * row.Rate;
    }

    private static decimal AddBack(CtAddBack a, decimal salary) =>
        salary <= a.StartsAfter ? 0m : Math.Min(a.Max, Math.Ceiling((salary - a.StartsAfter) / a.BandSize) * a.StepAmount);

    private static decimal Recapture(List<decimal?[]> rows, decimal salary)
    {
        foreach (decimal?[] row in rows)
        {
            if (row[0] is not { } through || salary <= through)
            {
                return row[1] ?? 0m;
            }
        }

        return 0m;
    }

    private static decimal Credit(CtFormula f, string code, decimal salary)
    {
        if (!f.Credits.TryGetValue(code, out List<decimal[]>? rows))
        {
            return 0m;
        }

        foreach (decimal[] row in rows)
        {
            if (salary <= row[0])
            {
                return row[1];
            }
        }

        return 0m;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class CtFormula
    {
        [JsonPropertyName("flatRate")]
        public decimal FlatRate { get; set; }

        [JsonPropertyName("brackets")]
        public Dictionary<string, List<CtBracket>> Brackets { get; set; } = [];

        [JsonPropertyName("exemptions")]
        public Dictionary<string, CtExemption> Exemptions { get; set; } = [];

        [JsonPropertyName("phaseOutAddBack")]
        public Dictionary<string, CtAddBack> PhaseOutAddBack { get; set; } = [];

        // Each row is [annual salary it runs through, amount], and the last row's null covers everything above.
        [JsonPropertyName("recapture")]
        public Dictionary<string, List<decimal?[]>> Recapture { get; set; } = [];

        // Each row is [annual salary it runs through, decimal credit]; a salary above the last row has no credit.
        [JsonPropertyName("credits")]
        public Dictionary<string, List<decimal[]>> Credits { get; set; } = [];
    }

    private sealed class CtBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("base")]
        public decimal Base { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }

    private sealed class CtExemption
    {
        [JsonPropertyName("fullThrough")]
        public decimal FullThrough { get; set; }

        [JsonPropertyName("amount")]
        public decimal Amount { get; set; }

        [JsonPropertyName("stepSize")]
        public decimal StepSize { get; set; }
    }

    private sealed class CtAddBack
    {
        [JsonPropertyName("startsAfter")]
        public decimal StartsAfter { get; set; }

        [JsonPropertyName("bandSize")]
        public decimal BandSize { get; set; }

        [JsonPropertyName("stepAmount")]
        public decimal StepAmount { get; set; }

        [JsonPropertyName("max")]
        public decimal Max { get; set; }
    }
}
