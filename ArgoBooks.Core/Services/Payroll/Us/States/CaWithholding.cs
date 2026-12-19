using ArgoBooks.Core.Models.Payroll.Us;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>California income tax withholding by the EDD's DE 44 Method B (exact calculation) with the DE 4 certificate.</summary>
public sealed class CaWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string Married = "married";
    private const string HeadOfHousehold = "headOfHousehold";
    private const string EstimatedKey = "estimatedDeductionAllowances";
    private const string MilitaryKey = "militarySpouse";

    public string State => "CA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption(Single, "Single or Married (with two or more incomes)"),
            new UsStateFormOption(Married, "Married (one income)"),
            new UsStateFormOption(HeadOfHousehold, "Head of Household"),
        ], Help: "Filing status box on the DE 4."),
        new UsStateFormField(UsStateForm.AllowancesKey, "Regular withholding allowances", UsStateFormFieldKind.Count,
            Help: "DE 4 line 1a, from Worksheet A."),
        new UsStateFormField(EstimatedKey, "Allowances for estimated deductions", UsStateFormFieldKind.Count,
            Help: "DE 4 line 1b, from Worksheet B."),
        new UsStateFormField(MilitaryKey, "Not subject to California withholding (military spouse)", UsStateFormFieldKind.Toggle,
            Help: "DE 4 line 4, Military Spouses Residency Relief Act."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        UsStateForm form = input.Form;
        if (form.Toggle(MilitaryKey) || input.PayPeriodsPerYear <= 0)
        {
            return 0m;
        }

        CaFormula formula = input.Rates.Formula<CaFormula>();

        // DE 44 supplemental option 1: a bonus paid alone is added to the period's earlier regular wages, less the tax on those wages.
        if (input.Wages <= 0m && input.SupplementalWages > 0m && input.EarlierRegularWages > 0m)
        {
            return Tax(formula, form, input.PayPeriodsPerYear, input.EarlierRegularWages + input.SupplementalWages)
                - Tax(formula, form, input.PayPeriodsPerYear, input.EarlierRegularWages);
        }

        return Tax(formula, form, input.PayPeriodsPerYear, input.Wages + input.SupplementalWages);
    }

    private static decimal Tax(CaFormula formula, UsStateForm form, int periodsPerYear, decimal wages)
    {
        if (wages <= 0m)
        {
            return 0m;
        }

        // A pay period without its own table is annualised, taxed on the annual table and divided back (DE 44 examples E and F).
        CaPeriod? period = formula.Periods.Values.FirstOrDefault(p => p.PeriodsPerYear == periodsPerYear);
        decimal divisor = 1m;
        if (period == null)
        {
            period = formula.Periods.Values.First(p => p.PeriodsPerYear == 1);
            wages *= periodsPerYear;
            divisor = periodsPerYear;
        }

        string status = form.Choice(UsStateForm.FilingStatusKey, Single);
        int regular = Whole(form.Number(UsStateForm.AllowancesKey));
        int estimated = Whole(form.Number(EstimatedKey));

        // The married columns depend on the regular allowances, 0 or 1 against 2 or more.
        (decimal lowIncome, decimal standard, List<CaBracket> brackets) = status switch
        {
            Married => regular >= 2
                ? (period.LowIncome.Married2, period.StandardDeduction.Married2, period.Brackets.Married)
                : (period.LowIncome.Married01, period.StandardDeduction.Married01, period.Brackets.Married),
            HeadOfHousehold => (period.LowIncome.HeadOfHousehold, period.StandardDeduction.HeadOfHousehold, period.Brackets.HeadOfHousehold),
            _ => (period.LowIncome.Single, period.StandardDeduction.Single, period.Brackets.Single),
        };

        if (wages <= lowIncome)
        {
            return 0m;
        }

        decimal taxable = wages - TableAmount(period.EstimatedDeduction, estimated, 0) - standard;
        if (taxable <= 0m)
        {
            return 0m;
        }

        CaBracket row = brackets.Last(b => b.Over <= taxable);
        decimal tax = row.Plus + (row.Rate * (taxable - row.Over));
        tax = Math.Max(0m, tax - TableAmount(period.ExemptionAllowance, regular, 1));

        return Math.Round(tax / divisor, 2, MidpointRounding.AwayFromZero);
    }

    private static int Whole(decimal value) => (int)Math.Max(0m, Math.Floor(value));

    /// <summary>The table's amount for a count of allowances; above ten the guide multiplies the one-allowance amount by the count.</summary>
    private static decimal TableAmount(decimal[] byCount, int count, int offset)
    {
        if (count <= 0)
        {
            return 0m;
        }

        // The estimated deduction table starts at one allowance and the exemption table at zero, so its offset is one.
        return count <= 10 ? byCount[count - 1 + offset] : byCount[offset] * count;
    }

    private sealed class CaFormula
    {
        [JsonPropertyName("periods")]
        public Dictionary<string, CaPeriod> Periods { get; set; } = [];
    }

    private sealed class CaPeriod
    {
        [JsonPropertyName("periodsPerYear")]
        public int PeriodsPerYear { get; set; }

        [JsonPropertyName("lowIncome")]
        public CaColumns LowIncome { get; set; } = new();

        [JsonPropertyName("standardDeduction")]
        public CaColumns StandardDeduction { get; set; } = new();

        [JsonPropertyName("estimatedDeduction")]
        public decimal[] EstimatedDeduction { get; set; } = [];

        [JsonPropertyName("exemptionAllowance")]
        public decimal[] ExemptionAllowance { get; set; } = [];

        [JsonPropertyName("brackets")]
        public CaBrackets Brackets { get; set; } = new();
    }

    private sealed class CaColumns
    {
        [JsonPropertyName("single")]
        public decimal Single { get; set; }

        [JsonPropertyName("married01")]
        public decimal Married01 { get; set; }

        [JsonPropertyName("married2")]
        public decimal Married2 { get; set; }

        [JsonPropertyName("headOfHousehold")]
        public decimal HeadOfHousehold { get; set; }
    }

    private sealed class CaBrackets
    {
        [JsonPropertyName("single")]
        public List<CaBracket> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<CaBracket> Married { get; set; } = [];

        [JsonPropertyName("headOfHousehold")]
        public List<CaBracket> HeadOfHousehold { get; set; } = [];
    }

    private sealed class CaBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("plus")]
        public decimal Plus { get; set; }
    }
}
