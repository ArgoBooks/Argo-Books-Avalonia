using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>New Jersey income tax withholding by the NJ-WT percentage method, from the NJ-W4's filing status, rate table letter and allowances.</summary>
public sealed class NjWithholding : IUsStateWithholding
{
    private const string RateTableKey = "rateTable";

    public string State => "NJ";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single"),
            new UsStateFormOption("marriedJoint", "Married/Civil Union Couple Joint"),
            new UsStateFormOption("marriedSeparate", "Married/Civil Union Partner Separate"),
            new UsStateFormOption("headOfHousehold", "Head of Household"),
            new UsStateFormOption("qualifyingWidow", "Qualifying Widow(er)/Surviving Civil Union Partner"),
        ], Help: "Line 2"),
        new UsStateFormField(RateTableKey, "Rate table letter from the wage chart", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("none", "None"),
            new UsStateFormOption("A", "A"),
            new UsStateFormOption("B", "B"),
            new UsStateFormOption("C", "C"),
            new UsStateFormOption("D", "D"),
            new UsStateFormOption("E", "E"),
        ], Help: "Line 3, left blank when the wage chart is not used"),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total allowances claimed", UsStateFormFieldKind.Count, Help: "Line 4"),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        NjFormula formula = input.Rates.Formula<NjFormula>();
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return 0m;
        }

        // A bonus paid with no regular wages is withheld without the allowances.
        int allowances = input.Wages > 0m ? (int)Math.Max(0m, input.Form.Number(UsStateForm.AllowancesKey)) : 0;
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal taxable = wages - allowances * formula.AllowanceValue(periods);
        if (taxable <= 0m)
        {
            return 0m;
        }

        string letter = Letter(input.Form);
        decimal tax;
        if (periods == 52)
        {
            tax = Apply(formula.Weekly[letter], taxable);
        }
        else if (periods == 1)
        {
            tax = Apply(formula.Annual[letter], taxable);
        }
        else
        {
            tax = Apply(formula.Annual[letter], taxable * periods) / periods;
        }

        return Math.Round(tax, 2, MidpointRounding.AwayFromZero);
    }

    // Rate A for single and married separate, B for the other statuses, unless the wage chart letter is given.
    private static string Letter(UsStateForm form)
    {
        string chosen = form.Choice(RateTableKey, "none").ToUpperInvariant();
        if (chosen is "A" or "B" or "C" or "D" or "E")
        {
            return chosen;
        }

        return form.Choice(UsStateForm.FilingStatusKey, "single") is "marriedJoint" or "headOfHousehold" or "qualifyingWidow" ? "B" : "A";
    }

    private static decimal Apply(List<NjBracket> brackets, decimal taxable)
    {
        NjBracket bracket = brackets.Last(b => taxable > b.Over || b.Over == 0m);
        return bracket.TaxBase + bracket.Rate * (taxable - bracket.Over);
    }

    private sealed class NjFormula
    {
        [JsonPropertyName("allowanceValues")]
        public Dictionary<string, decimal> AllowanceValues { get; set; } = [];

        [JsonPropertyName("otherAllowanceValue")]
        public decimal OtherAllowanceValue { get; set; }

        [JsonPropertyName("weekly")]
        public Dictionary<string, List<NjBracket>> Weekly { get; set; } = [];

        [JsonPropertyName("annual")]
        public Dictionary<string, List<NjBracket>> Annual { get; set; } = [];

        // Periods the guide has no allowance value for (daily, other) use its daily-or-miscellaneous figure.
        public decimal AllowanceValue(int periods) =>
            AllowanceValues.TryGetValue(periods.ToString(System.Globalization.CultureInfo.InvariantCulture), out decimal value) ? value : OtherAllowanceValue;
    }

    private sealed class NjBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("taxBase")]
        public decimal TaxBase { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
