using System.Globalization;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Montana income tax withholding, by the formula W = A + (B x (G - C)) in the Employer and Information Agent Guide.</summary>
public sealed class MtWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string MarriedJointly = "marriedJointly";
    private const string HeadOfHousehold = "headOfHousehold";
    private const string BothSpousesWorking = "bothSpousesWorking";
    private const string SpecifiedKey = "specifiedWithholding";

    public string State => "MT";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Federal filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption(Single, "Single or married filing separately"),
            new UsStateFormOption(MarriedJointly, "Married filing jointly or qualifying surviving spouse"),
            new UsStateFormOption(HeadOfHousehold, "Head of household"),
            new UsStateFormOption(BothSpousesWorking, "Married filing jointly with both spouses working"),
        ], Help: "Form MW-4 line 1, or line 2 for both spouses working"),
        new UsStateFormField(SpecifiedKey, "Specified withholding", UsStateFormFieldKind.Money,
            Help: "Form MW-4 line 4: withhold only this amount each pay"),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        decimal specified = input.Form.Number(SpecifiedKey);
        if (specified > 0m)
        {
            return specified;
        }

        MtFormula formula = input.Rates.Formula<MtFormula>();
        string status = input.Form.Choice(UsStateForm.FilingStatusKey, Single);

        // Line 2 (both spouses working) uses the single tables, as the guide says.
        string table = status switch
        {
            MarriedJointly => MarriedJointly,
            HeadOfHousehold => HeadOfHousehold,
            _ => Single,
        };

        decimal PeriodTax(decimal gross)
        {
            if (formula.Tables[table].TryGetValue(input.PayPeriodsPerYear.ToString(CultureInfo.InvariantCulture), out var brackets))
            {
                return Round(Tax(brackets, gross));
            }

            // A pay frequency the guide does not list spreads the annual table over its periods.
            decimal annual = Tax(formula.Tables[table]["1"], gross * input.PayPeriodsPerYear);
            return Round(annual / input.PayPeriodsPerYear);
        }

        // The guide's supplemental wages rule: a bonus paid on its own is added to the period's earlier regular wages, or taxed at the flat rate when there are none.
        if (input.Wages <= 0m && input.SupplementalWages > 0m)
        {
            return UsStateBonus.Aggregate(input, PeriodTax) ?? Round(input.SupplementalWages * formula.SupplementalRate);
        }

        return PeriodTax(input.Wages + input.SupplementalWages);
    }

    private static decimal Tax(List<MtBracket> brackets, decimal gross)
    {
        MtBracket bracket = brackets.Where(b => gross >= b.Over).MaxBy(b => b.Over) ?? brackets[0];
        return bracket.TaxBase + bracket.Rate * (gross - bracket.Over);
    }

    // Montana's examples round to the nearest dollar.
    private static decimal Round(decimal value) => Math.Max(0m, Math.Round(value, 0, MidpointRounding.AwayFromZero));

    private sealed class MtFormula
    {
        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("tables")]
        public Dictionary<string, Dictionary<string, List<MtBracket>>> Tables { get; set; } = [];
    }

    private sealed class MtBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("taxBase")]
        public decimal TaxBase { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
