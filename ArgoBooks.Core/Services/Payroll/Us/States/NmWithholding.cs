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
        // FYI-104 has employees use the federal W-4 for New Mexico, so an exemption claimed on it exempts them from New Mexico withholding too.
        if (input.FederalW4.Exempt)
        {
            return 0m;
        }

        NmFormula formula = input.Rates.Formula<NmFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal tax = Regular(formula, input.FederalW4.FilingStatus, input.Wages, periods);

        // FYI-104 uses federal's method: the flat rate when federal may use it, otherwise the extra tax on the bonus added to the regular wages.
        if (input.SupplementalWages > 0m)
        {
            decimal regularWages = input.Wages > 0m ? input.Wages : Math.Max(0m, input.EarlierRegularWages);
            tax += input.FlatRateAllowed
                ? input.SupplementalWages * formula.SupplementalRate
                : Regular(formula, input.FederalW4.FilingStatus, regularWages + input.SupplementalWages, periods)
                  - Regular(formula, input.FederalW4.FilingStatus, regularWages, periods);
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
