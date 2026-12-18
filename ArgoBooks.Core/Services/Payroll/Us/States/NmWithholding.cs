using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>New Mexico income tax withholding, from the Taxation and Revenue Department's FYI-104 percentage-method tables.</summary>
public sealed class NmWithholding : IUsStateWithholding
{
    public string State => "NM";

    public bool IsImplemented => true;

    // New Mexico reads the federal W-4, so it has no certificate of its own.
    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        NmFormula formula = input.Rates.Formula<NmFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal tax = Regular(formula, input.FederalW4.FilingStatus, input.Wages, periods);

        // The guide withholds a flat rate on a supplemental payment when federal does.
        if (input.SupplementalWages > 0m)
        {
            tax += input.SupplementalWages * formula.SupplementalRate;
        }

        return Round(tax);
    }

    private static decimal Regular(NmFormula formula, UsFilingStatus status, decimal wages, int periods)
    {
        if (wages <= 0m)
        {
            return 0m;
        }

        // A pay frequency with no printed table is worked out on the annual table and shared back over the pays.
        if (formula.Tables.TryGetValue(periods.ToString(System.Globalization.CultureInfo.InvariantCulture), out var table))
        {
            return Round(Apply(table[status], wages));
        }

        return Round(Apply(formula.Tables["1"][status], wages * periods) / periods);
    }

    private static decimal Apply(List<UsWithholdingBracket> brackets, decimal wages)
    {
        UsWithholdingBracket row = brackets.Last(b => wages > b.Over);
        return row.TaxBase + (wages - row.Over) * row.Rate;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class NmFormula
    {
        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        /// <summary>The printed tables by pay periods a year, then by filing status.</summary>
        [JsonPropertyName("tables")]
        public Dictionary<string, Dictionary<UsFilingStatus, List<UsWithholdingBracket>>> Tables { get; set; } = [];
    }
}
