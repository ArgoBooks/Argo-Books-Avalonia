using System.Globalization;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Vermont income tax withholding by the percentage method tables of GB-1210 and the employee's Form W-4VT.</summary>
public sealed class VtWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string MarriedJointly = "marriedJointly";
    private const string MarriedSeparately = "marriedSeparately";
    private const string MarriedHigherSingle = "marriedHigherSingle";
    private const int AnnualPeriods = 1;

    public string State => "VT";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption(Single, "Single"),
                new UsStateFormOption(MarriedJointly, "Married/Civil Union Filing Jointly"),
                new UsStateFormOption(MarriedSeparately, "Married/Civil Union Filing Separately"),
                new UsStateFormOption(MarriedHigherSingle, "Married, but withhold at higher single rate"),
            ],
            Help: "Check one box at the top of the Form W-4VT."),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total Vermont allowances", UsStateFormFieldKind.Count,
            Help: "Line 5 of the Form W-4VT allowances worksheet."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        VtFormula formula = input.Rates.Formula<VtFormula>();
        string status = input.Form.Choice(UsStateForm.FilingStatusKey, Single);
        bool married = status is MarriedJointly or MarriedSeparately;
        int allowances = (int)Math.Max(0m, Math.Floor(input.Form.Number(UsStateForm.AllowancesKey)));

        decimal tax = input.Wages > 0m ? Tax(formula, input.Wages, input.PayPeriodsPerYear, married, allowances) : 0m;

        // A bonus is a non-periodic payment, which GB-1210 withholds at 30% of its federal withholding.
        if (input.SupplementalWages > 0m)
        {
            tax += formula.SupplementalFederalShare * Math.Max(0m, input.FederalWithholding - input.FederalRegularWithholding);
        }

        return Round(tax);
    }

    private static decimal Tax(VtFormula formula, decimal wages, int periods, bool married, int allowances)
    {
        // A pay frequency the guide has no table for is worked from the annual table.
        if (!formula.Periods.TryGetValue(periods.ToString(CultureInfo.InvariantCulture), out VtPeriod? period))
        {
            period = formula.Periods[AnnualPeriods.ToString(CultureInfo.InvariantCulture)];
            return Round(Round(Percentage(period, wages * periods, married, allowances)) / periods);
        }

        return Round(Percentage(period, wages, married, allowances));
    }

    private static decimal Percentage(VtPeriod period, decimal wages, bool married, int allowances)
    {
        decimal taxable = wages - allowances * period.Allowance;
        List<UsWithholdingBracket> table = married ? period.Married : period.Single;
        UsWithholdingBracket? row = table.LastOrDefault(r => taxable > r.Over);
        return row == null ? 0m : row.TaxBase + (taxable - row.Over) * row.Rate;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class VtFormula
    {
        [JsonPropertyName("supplementalFederalShare")]
        public decimal SupplementalFederalShare { get; set; }

        [JsonPropertyName("periods")]
        public Dictionary<string, VtPeriod> Periods { get; set; } = [];
    }

    private sealed class VtPeriod
    {
        [JsonPropertyName("allowance")]
        public decimal Allowance { get; set; }

        [JsonPropertyName("single")]
        public List<UsWithholdingBracket> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<UsWithholdingBracket> Married { get; set; } = [];
    }
}
