using System.Globalization;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>North Dakota income tax withholding by the percentage method of the Tax Commissioner's Withholding Rates and Instructions, from the federal W-4.</summary>
public sealed class NdWithholding : IUsStateWithholding
{
    private const string AnnualPeriods = "1";

    public string State => "ND";

    public bool IsImplemented => true;

    // North Dakota reads the federal W-4, so it has no certificate of its own.
    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        // The Tax Commissioner's guideline bases withholding on the federal W-4, and recognizes an exemption claimed on it for North Dakota too.
        if (input.FederalW4.Exempt)
        {
            return 0m;
        }

        NdFormula formula = input.Rates.Formula<NdFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal tax = input.Wages > 0m ? Regular(formula, input.FederalW4, input.Wages, periods) : 0m;

        // Supplemental pay is withheld at the guide's flat rate (option 1), with its cents kept.
        if (input.SupplementalWages > 0m)
        {
            tax += Math.Round(input.SupplementalWages * formula.SupplementalRate, 2, MidpointRounding.AwayFromZero);
        }

        return tax;
    }

    private static decimal Regular(NdFormula formula, UsW4 w4, decimal wages, int periods)
    {
        if (w4.Version == UsW4Version.Before2020)
        {
            return RegularBefore2020(formula, w4, wages, periods);
        }

        // The worksheet annualizes the pay, takes the annual table's tax and divides it back, rounding to the dollar.
        decimal annual = Apply(formula.Annual[w4.FilingStatus], wages * periods);
        return Dollar(annual / periods);
    }

    private static decimal RegularBefore2020(NdFormula formula, UsW4 w4, decimal wages, int periods)
    {
        int allowances = Math.Max(0, w4.Allowances);
        bool married = w4.FilingStatus == UsFilingStatus.MarriedJointly;

        if (formula.Before2020.TryGetValue(periods.ToString(CultureInfo.InvariantCulture), out NdPeriod? period))
        {
            return Dollar(Apply(married ? period.Married : period.Single, wages - allowances * period.Allowance));
        }

        // A pay frequency with no printed table is worked out on the annual table and divided back over the pays.
        NdPeriod year = formula.Before2020[AnnualPeriods];
        decimal annual = Apply(married ? year.Married : year.Single, wages * periods - allowances * year.Allowance);
        return Dollar(annual / periods);
    }

    private static decimal Apply(List<UsWithholdingBracket> brackets, decimal wages)
    {
        UsWithholdingBracket? row = brackets.LastOrDefault(b => wages > b.Over);
        return row == null ? 0m : row.TaxBase + (wages - row.Over) * row.Rate;
    }

    private static decimal Dollar(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private sealed class NdFormula
    {
        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        /// <summary>The annual percentage tables for a W-4 for 2020 or later, by filing status.</summary>
        [JsonPropertyName("annual")]
        public Dictionary<UsFilingStatus, List<UsWithholdingBracket>> Annual { get; set; } = [];

        /// <summary>The percentage tables for a W-4 from before 2020, by pay periods a year.</summary>
        [JsonPropertyName("before2020")]
        public Dictionary<string, NdPeriod> Before2020 { get; set; } = [];
    }

    private sealed class NdPeriod
    {
        [JsonPropertyName("allowance")]
        public decimal Allowance { get; set; }

        [JsonPropertyName("single")]
        public List<UsWithholdingBracket> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<UsWithholdingBracket> Married { get; set; } = [];
    }
}
