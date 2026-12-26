using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Minnesota income tax withholding, from the Computer Formula in the Minnesota withholding booklet and Form W-4MN.</summary>
public sealed class MnWithholding : IUsStateWithholding
{
    public string State => "MN";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("filingStatus", "Marital status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single; married but legally separated; or spouse is a nonresident alien"),
            new UsStateFormOption("married", "Married"),
            new UsStateFormOption("marriedHigherSingle", "Married, but withhold at higher Single rate"),
        ]),
        new UsStateFormField("allowances", "Minnesota allowances", UsStateFormFieldKind.Count,
            Help: "Section 1, line 1 of Form W-4MN. With no form, use single and 0."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        MnFormula formula = input.Rates.Formula<MnFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        // A nonresident expected to earn under the yearly minimum has nothing withheld; a bonus on its own check is judged by the period's regular pay, and pay already made this year counts.
        decimal expected = Math.Max(input.Wages, input.EarlierRegularWages) * periods + input.SupplementalWages;
        decimal paidThisYear = input.YearToDateWages + input.Wages + input.SupplementalWages;
        if (!input.IsResident && expected < formula.NonresidentMinimum && paidThisYear < formula.NonresidentMinimum)
        {
            return 0m;
        }

        decimal tax = Regular(formula, input, periods);

        // A bonus is withheld at the flat rate whatever the allowances (the booklet's Method 2).
        return tax + Round(Math.Max(0m, input.SupplementalWages) * formula.SupplementalRate);
    }

    private static decimal Regular(MnFormula formula, UsStateWithholdingInput input, int periods)
    {
        string status = input.Form.Choice("filingStatus", "single");
        List<MnBracket> chart = status == "married" ? formula.Married : formula.Single;
        decimal allowances = Math.Max(0m, Math.Floor(input.Form.Number("allowances")));

        decimal annual = input.Wages * periods - allowances * formula.AllowanceAmount;
        MnBracket? row = chart.LastOrDefault(b => annual > b.Over);
        if (row == null)
        {
            return 0m;
        }

        decimal yearly = row.Base + (annual - row.Over) * row.Rate;

        // The formula's step 6 rounds the per-period tax to a whole dollar, as the tables are printed.
        return Math.Round(yearly / periods, 0, MidpointRounding.AwayFromZero);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class MnFormula
    {
        [JsonPropertyName("allowanceAmount")]
        public decimal AllowanceAmount { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("nonresidentMinimum")]
        public decimal NonresidentMinimum { get; set; }

        [JsonPropertyName("single")]
        public List<MnBracket> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<MnBracket> Married { get; set; } = [];
    }

    private sealed class MnBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("base")]
        public decimal Base { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
