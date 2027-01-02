using ArgoBooks.Core.Models.Payroll.Us;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Kansas income tax withholding by the percentage formula in the KW-100 guide.</summary>
public sealed class KsWithholding : IUsStateWithholding
{
    public string State => "KS";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Allowance rate", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single"),
            new UsStateFormOption("joint", "Joint"),
        ], Help: "K-4 line 3. Married with a working spouse marks Single."),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total allowances", UsStateFormFieldKind.Count,
            Help: "K-4 line 4, from line F of the worksheet."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        var formula = input.Rates.Formula<KsFormula>();
        bool joint = input.Form.Choice(UsStateForm.FilingStatusKey, "single") == "joint";
        int allowances = Math.Max(0, (int)input.Form.Number(UsStateForm.AllowancesKey));

        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal exempt = formula.Exemption(joint, allowances) / periods;
        decimal Formula(decimal wages) => wages > 0m ? formula.Tax(Math.Max(0m, wages - exempt), periods, joint) : 0m;

        // KW-100 follows the federal method, so when federal adds the bonus to the regular wages instead of taking a flat rate, Kansas does too.
        if (!input.FlatRateAllowed && input.SupplementalWages > 0m)
        {
            decimal PeriodTax(decimal wages) => Math.Round(Formula(wages), 0, MidpointRounding.AwayFromZero);
            return UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.Wages + input.SupplementalWages);
        }

        // A bonus stated separately is withheld at a flat rate with no allowances.
        decimal tax = Formula(input.Wages) + input.SupplementalWages * formula.SupplementalRate;

        return Math.Round(tax, 0, MidpointRounding.AwayFromZero);
    }

    private sealed class KsFormula
    {
        [JsonPropertyName("personalExemption")]
        public decimal PersonalExemption { get; set; }

        [JsonPropertyName("additionalExemption")]
        public decimal AdditionalExemption { get; set; }

        [JsonPropertyName("lowRate")]
        public decimal LowRate { get; set; }

        [JsonPropertyName("highRate")]
        public decimal HighRate { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("tables")]
        public Dictionary<string, KsTable> Tables { get; set; } = [];

        /// <summary>The first allowance is one personal exemption (two for a joint certificate); each further one is the smaller additional exemption.</summary>
        public decimal Exemption(bool joint, int allowances)
        {
            int full = Math.Min(allowances, joint ? 2 : 1);
            return full * PersonalExemption + (allowances - full) * AdditionalExemption;
        }

        public decimal Tax(decimal net, int periods, bool joint)
        {
            decimal lower, upper, baseTax;
            if (Tables.TryGetValue(periods.ToString(System.Globalization.CultureInfo.InvariantCulture), out KsTable? table))
            {
                KsBrackets b = joint ? table.Married : table.Single;
                (lower, upper, baseTax) = (b.Lower, b.Upper, b.BaseTax);
            }
            else
            {
                // A period count the guide has no table for uses the annual table cut to the period.
                KsBrackets b = joint ? Tables["1"].Married : Tables["1"].Single;
                (lower, upper, baseTax) = (b.Lower / periods, b.Upper / periods, b.BaseTax / periods);
            }

            if (net <= lower)
            {
                return 0m;
            }

            return net <= upper
                ? (net - lower) * LowRate
                : baseTax + (net - upper) * HighRate;
        }
    }

    private sealed class KsTable
    {
        [JsonPropertyName("single")]
        public KsBrackets Single { get; set; } = new();

        [JsonPropertyName("married")]
        public KsBrackets Married { get; set; } = new();
    }

    private sealed class KsBrackets
    {
        [JsonPropertyName("lower")]
        public decimal Lower { get; set; }

        [JsonPropertyName("upper")]
        public decimal Upper { get; set; }

        [JsonPropertyName("baseTax")]
        public decimal BaseTax { get; set; }
    }
}
