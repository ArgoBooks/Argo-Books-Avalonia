using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Alabama income tax withholding by the formula in the Department of Revenue's withholding tax booklet, using Form A-4.</summary>
public sealed class AlWithholding : IUsStateWithholding
{
    public string State => "AL";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Exemption claimed", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("0", "0 (no personal exemption)"),
            new UsStateFormOption("S", "S (single)"),
            new UsStateFormOption("MS", "MS (married filing separately)"),
            new UsStateFormOption("M", "M (married, both exemptions)"),
            new UsStateFormOption("H", "H (head of family)"),
        ], Help: "Line 1, 2 or 3 of Form A-4. Without a certificate Alabama withholds as 0."),
        new UsStateFormField("dependents", "Dependents", UsStateFormFieldKind.Count,
            Help: "Line 4 of Form A-4: dependents other than a spouse."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        AlFormula formula = input.Rates.Formula<AlFormula>();
        string status = input.Form.Choice(UsStateForm.FilingStatusKey, "0");
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        decimal tax = Regular(formula, status, input, periods);
        tax += Math.Round(Math.Max(0m, input.SupplementalWages) * formula.SupplementalRate, 2, MidpointRounding.AwayFromZero);
        return tax;
    }

    private static decimal Regular(AlFormula formula, string status, UsStateWithholdingInput input, int periods)
    {
        decimal grossIncome = Math.Max(0m, input.Wages) * periods;
        if (grossIncome <= 0m)
        {
            return 0m;
        }

        bool married = status == "M";
        AlDeduction schedule = status switch
        {
            "MS" => formula.StandardDeduction.MarriedSeparate,
            "M" => formula.StandardDeduction.Married,
            "H" => formula.StandardDeduction.HeadOfFamily,
            _ => formula.StandardDeduction.Single,
        };
        decimal exemption = status switch
        {
            "MS" => formula.PersonalExemption.MarriedSeparate,
            "M" => formula.PersonalExemption.Married,
            "H" => formula.PersonalExemption.HeadOfFamily,
            "S" => formula.PersonalExemption.Single,
            _ => 0m,
        };

        decimal dependentAmount = formula.DependentAmounts
            .First(d => d.IncomeThrough is not { } through || grossIncome <= through).Amount;
        decimal dependents = Math.Max(0, (int)input.Form.Number("dependents")) * dependentAmount;

        decimal taxable = grossIncome - StandardDeduction(schedule, grossIncome)
            - Math.Max(0m, input.FederalRegularWithholding) * periods - exemption - dependents;
        if (taxable <= 0m)
        {
            return 0m;
        }

        List<AlBracket> brackets = married ? formula.Brackets.Married : formula.Brackets.Other;
        decimal annual = 0m;
        for (int i = 0; i < brackets.Count; i++)
        {
            decimal upper = i + 1 < brackets.Count ? brackets[i + 1].Over : decimal.MaxValue;
            if (taxable > brackets[i].Over)
            {
                annual += (Math.Min(taxable, upper) - brackets[i].Over) * brackets[i].Rate;
            }
        }

        return Math.Round(annual / periods, 2, MidpointRounding.AwayFromZero);
    }

    // The deduction falls by a set amount for each step, or part of a step, of income above the start.
    private static decimal StandardDeduction(AlDeduction schedule, decimal grossIncome)
    {
        if (grossIncome <= schedule.Above)
        {
            return schedule.Max;
        }

        decimal steps = Math.Ceiling((grossIncome - schedule.Above) / schedule.Step);
        return Math.Max(schedule.Min, schedule.Max - steps * schedule.PerStep);
    }

    private sealed class AlFormula
    {
        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("standardDeduction")]
        public AlDeductions StandardDeduction { get; set; } = new();

        [JsonPropertyName("personalExemption")]
        public AlExemptions PersonalExemption { get; set; } = new();

        [JsonPropertyName("dependentAmounts")]
        public List<AlDependentAmount> DependentAmounts { get; set; } = [];

        [JsonPropertyName("brackets")]
        public AlBrackets Brackets { get; set; } = new();
    }

    private sealed class AlDeductions
    {
        [JsonPropertyName("single")]
        public AlDeduction Single { get; set; } = new();

        [JsonPropertyName("marriedSeparate")]
        public AlDeduction MarriedSeparate { get; set; } = new();

        [JsonPropertyName("married")]
        public AlDeduction Married { get; set; } = new();

        [JsonPropertyName("headOfFamily")]
        public AlDeduction HeadOfFamily { get; set; } = new();
    }

    private sealed class AlDeduction
    {
        [JsonPropertyName("max")]
        public decimal Max { get; set; }

        [JsonPropertyName("min")]
        public decimal Min { get; set; }

        [JsonPropertyName("above")]
        public decimal Above { get; set; }

        [JsonPropertyName("step")]
        public decimal Step { get; set; } = 1m;

        [JsonPropertyName("perStep")]
        public decimal PerStep { get; set; }
    }

    private sealed class AlExemptions
    {
        [JsonPropertyName("single")]
        public decimal Single { get; set; }

        [JsonPropertyName("marriedSeparate")]
        public decimal MarriedSeparate { get; set; }

        [JsonPropertyName("married")]
        public decimal Married { get; set; }

        [JsonPropertyName("headOfFamily")]
        public decimal HeadOfFamily { get; set; }
    }

    private sealed class AlDependentAmount
    {
        [JsonPropertyName("incomeThrough")]
        public decimal? IncomeThrough { get; set; }

        [JsonPropertyName("amount")]
        public decimal Amount { get; set; }
    }

    private sealed class AlBrackets
    {
        [JsonPropertyName("married")]
        public List<AlBracket> Married { get; set; } = [];

        [JsonPropertyName("other")]
        public List<AlBracket> Other { get; set; } = [];
    }

    private sealed class AlBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
