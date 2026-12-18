using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>West Virginia income tax withholding by the percentage method of IT-100.2A.</summary>
public sealed class WvWithholding : IUsStateWithholding
{
    private const int AnnualPeriods = 1;

    public string State => "WV";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("exemptions", "Total exemptions claimed", UsStateFormFieldKind.Count,
            Help: "IT-104 line 4: one for yourself, one for a spouse and one for each dependent."),
        new UsStateFormField("lowerRate", "Withhold at the lower one-earner rate", UsStateFormFieldKind.Toggle,
            Help: "IT-104 line 5: single, head of household, or married with a spouse who does not work, and only one job."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        WvFormula formula = input.Rates.Formula<WvFormula>();
        int exemptions = (int)Math.Max(0m, input.Form.Number("exemptions"));
        bool oneEarner = input.Form.Toggle("lowerRate");
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        WvTable? table = formula.Tables.FirstOrDefault(t => t.PeriodsPerYear == periods);
        decimal regular;
        if (table != null)
        {
            regular = Tax(Bracket(table, oneEarner), input.Wages - exemptions * table.Exemption);
        }
        else
        {
            // A frequency the state publishes no table for is worked on the annual table and divided back.
            WvTable annualTable = formula.Tables.First(t => t.PeriodsPerYear == AnnualPeriods);
            regular = Tax(Bracket(annualTable, oneEarner), input.Wages * periods - exemptions * annualTable.Exemption) / periods;
        }

        decimal supplemental = 0m;
        if (input.SupplementalWages > 0m)
        {
            // The bonus is the extra tax on the annual table over the year's standard pay.
            WvTable annual = formula.Tables.First(t => t.PeriodsPerYear == AnnualPeriods);
            List<WvBracket> brackets = Bracket(annual, oneEarner);
            decimal regularWages = input.Wages > 0m ? input.Wages : Math.Max(0m, input.EarlierRegularWages);
            decimal standard = regularWages * periods - exemptions * annual.Exemption;
            supplemental = Tax(brackets, standard + input.SupplementalWages) - Tax(brackets, standard);
        }

        return Math.Round(regular + supplemental, 0, MidpointRounding.AwayFromZero);
    }

    private static List<WvBracket> Bracket(WvTable table, bool oneEarner) => oneEarner ? table.OneEarner : table.TwoEarner;

    private static decimal Tax(List<WvBracket> brackets, decimal taxable)
    {
        if (taxable <= 0m)
        {
            return 0m;
        }

        WvBracket row = brackets.Last(b => taxable > b.Over || b.Over == 0m);
        return row.TaxBase + row.Rate * (taxable - row.Over);
    }

    private sealed class WvFormula
    {
        [JsonPropertyName("tables")]
        public List<WvTable> Tables { get; set; } = [];
    }

    private sealed class WvTable
    {
        [JsonPropertyName("periodsPerYear")]
        public int PeriodsPerYear { get; set; }

        [JsonPropertyName("exemption")]
        public decimal Exemption { get; set; }

        [JsonPropertyName("twoEarner")]
        public List<WvBracket> TwoEarner { get; set; } = [];

        [JsonPropertyName("oneEarner")]
        public List<WvBracket> OneEarner { get; set; } = [];
    }

    private sealed class WvBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("taxBase")]
        public decimal TaxBase { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
