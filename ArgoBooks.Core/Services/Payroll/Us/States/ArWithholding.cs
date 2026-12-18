using ArgoBooks.Core.Models.Payroll.Us;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Arkansas income tax withholding by the Department of Finance and Administration's formula method, and its low income tables.</summary>
public sealed class ArWithholding : IUsStateWithholding
{
    private const string DependentsKey = "dependents";
    private const string LowIncomeKey = "lowIncome";

    public string State => "AR";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("filingStatus", "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single"),
            new UsStateFormOption("married", "Married filing jointly"),
            new UsStateFormOption("head", "Head of household"),
        ], Help: "Only the low income tables use it."),
        new UsStateFormField("dependents", "Children or dependents", UsStateFormFieldKind.Count, Help: "Line 2 of the AR4EC."),
        new UsStateFormField("allowances", "Total exemptions", UsStateFormFieldKind.Count, Help: "Line 3 of the AR4EC: yourself, your spouse if claimed, and line 2."),
        new UsStateFormField("lowIncome", "I qualify for the low income tax rates", UsStateFormFieldKind.Toggle, Help: "Line 5 of the AR4EC."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        var formula = input.Rates.Formula<Formula>();
        decimal regular = Math.Max(0m, input.Wages);
        decimal supplemental = Math.Max(0m, input.SupplementalWages);

        decimal tax = 0m;
        if (regular > 0m)
        {
            tax = input.Form.Toggle(LowIncomeKey) && LowIncome(formula, input, regular) is { } table
                ? table
                : Regular(formula, regular, input.PayPeriodsPerYear, (int)Math.Max(0m, input.Form.Number(UsStateForm.AllowancesKey)));
        }

        return Round(tax + supplemental * formula.SupplementalRate);
    }

    private static decimal Regular(Formula formula, decimal wages, int periods, int exemptions)
    {
        decimal income = wages * periods - formula.StandardDeduction;
        if (income <= 0m)
        {
            return 0m;
        }

        // Below the exact-dollar threshold the tax is read at the middle of the income's $100 range.
        decimal lookup = income < formula.ExactFrom ? Math.Floor(income / 100m) * 100m + 50m : income;
        Bracket bracket = formula.Brackets.Last(b => b.Over <= lookup);
        decimal gross = Math.Round(lookup * bracket.Rate - bracket.Adjustment, 0, MidpointRounding.AwayFromZero);
        decimal net = Math.Max(0m, gross - exemptions * formula.ExemptionCredit);
        return Round(net / periods);
    }

    /// <summary>The low income table's tax, or null when the wage is above the table and the regular formula applies.</summary>
    private static decimal? LowIncome(Formula formula, UsStateWithholdingInput input, decimal wages)
    {
        int dependents = (int)Math.Max(0m, input.Form.Number(DependentsKey));
        string status = input.Form.Choice(UsStateForm.FilingStatusKey, "single");
        string group = status switch
        {
            "married" => dependents >= 2 ? "married2" : "married1",
            "head" => dependents >= 2 ? "head2" : "head1",
            _ => "single",
        };

        int periods = input.PayPeriodsPerYear;
        string key = periods.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Dictionary<string, List<List<decimal>>> tables = formula.LowIncome[group];

        // The tables cover weekly, biweekly, semi-monthly and monthly pay; any other frequency reads the monthly table at its annual wage.
        decimal wage = Math.Round(wages, 2, MidpointRounding.AwayFromZero);
        int tablePeriods = periods;
        if (!tables.ContainsKey(key))
        {
            tablePeriods = 12;
            key = "12";
            wage = Math.Round(wages * periods / 12m, 2, MidpointRounding.AwayFromZero);
        }

        List<decimal>? row = tables[key].FirstOrDefault(r => wage >= r[0] && wage <= r[1]);
        if (row == null)
        {
            return null;
        }

        // The 1-or-no-dependents tables hold dependents 0 and 1, the others 2 to 6, and the single table 0 to 6.
        int firstColumn = group.EndsWith('2') ? 2 : 0;
        int columns = row.Count - 2;
        int column = Math.Min(dependents, firstColumn + columns - 1);
        decimal tax = row[2 + column - firstColumn];

        // A dependent past the table's last column takes off one more per-period credit, as each column does.
        if (dependents > column)
        {
            decimal credit = Math.Round(formula.ExemptionCredit / tablePeriods, 2, MidpointRounding.AwayFromZero);
            tax = Math.Max(0m, tax - (dependents - column) * credit);
        }

        return tablePeriods == periods ? tax : Round(tax * tablePeriods / periods);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class Formula
    {
        [JsonPropertyName("standardDeduction")]
        public decimal StandardDeduction { get; set; }

        [JsonPropertyName("exemptionCredit")]
        public decimal ExemptionCredit { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("exactFrom")]
        public decimal ExactFrom { get; set; }

        [JsonPropertyName("brackets")]
        public List<Bracket> Brackets { get; set; } = [];

        // Per filing group, then per pay periods a year: rows of from, to and the tax for each dependents column.
        [JsonPropertyName("lowIncome")]
        public Dictionary<string, Dictionary<string, List<List<decimal>>>> LowIncome { get; set; } = [];
    }

    private sealed class Bracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("adjustment")]
        public decimal Adjustment { get; set; }
    }
}
