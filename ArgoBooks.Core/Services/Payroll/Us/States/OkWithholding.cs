using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Oklahoma income tax withholding by the percentage method of Packet OW-2.</summary>
public sealed class OkWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string Married = "married";
    private const string MarriedHigherSingle = "marriedHigherSingle";

    public string State => "OK";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption(Single, "Single"),
            new UsStateFormOption(Married, "Married"),
            new UsStateFormOption(MarriedHigherSingle, "Married, but withhold at higher Single rate"),
        ]),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total number of allowances", UsStateFormFieldKind.Count,
            Help: "Line 5 of Form OK-W-4: yourself, your spouse, dependents and additional allowances"),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        OkFormula formula = input.Rates.Formula<OkFormula>();
        string status = input.Form.Choice(UsStateForm.FilingStatusKey, Single);
        int allowances = (int)Math.Max(0m, input.Form.Number(UsStateForm.AllowancesKey));
        decimal gross = input.Wages + input.SupplementalWages;
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        OkPeriodTable? table = formula.Periods.FirstOrDefault(p => p.PerYear == periods);
        if (table != null)
        {
            decimal net = Math.Max(0m, gross - allowances * table.Allowance);
            return Round(Tax(Brackets(table, status), net));
        }

        // A period count the packet has no table for is annualized and taxed on the annual table.
        OkPeriodTable annual = formula.Periods.First(p => p.PerYear == 1);
        decimal annualNet = Math.Max(0m, (gross - allowances * Math.Round(annual.Allowance / periods, 2, MidpointRounding.AwayFromZero)) * periods);
        return Round(Tax(Brackets(annual, status), annualNet) / periods);
    }

    private static List<UsWithholdingBracket> Brackets(OkPeriodTable table, string status) =>
        status == Married ? table.Married : table.Single;

    private static decimal Tax(List<UsWithholdingBracket> brackets, decimal net)
    {
        UsWithholdingBracket row = brackets.Last(b => b.Over <= net);
        return row.TaxBase + row.Rate * (net - row.Over);
    }

    // The packet rounds to the nearest whole dollar, with 50 cents going up.
    private static decimal Round(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private sealed class OkFormula
    {
        [JsonPropertyName("periods")]
        public List<OkPeriodTable> Periods { get; set; } = [];
    }

    private sealed class OkPeriodTable
    {
        [JsonPropertyName("perYear")]
        public int PerYear { get; set; }

        [JsonPropertyName("allowance")]
        public decimal Allowance { get; set; }

        [JsonPropertyName("single")]
        public List<UsWithholdingBracket> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<UsWithholdingBracket> Married { get; set; } = [];
    }
}
