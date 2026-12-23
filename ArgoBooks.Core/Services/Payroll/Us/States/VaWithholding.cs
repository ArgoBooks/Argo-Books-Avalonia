using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Virginia income tax withholding by the Virginia Tax employer guide's formula.</summary>
public sealed class VaWithholding : IUsStateWithholding
{
    public string State => "VA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("personalExemptions", "Personal exemptions", UsStateFormFieldKind.Count,
            Help: "VA-4 line 1a: yourself, a spouse not claimed on their own certificate, and dependents."),
        new UsStateFormField("ageBlindExemptions", "Age 65 and blind exemptions", UsStateFormFieldKind.Count,
            Help: "VA-4 line 1b: one each for being 65 or older and for being legally blind, and the same for a claimed spouse."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        VaFormula formula = input.Rates.Formula<VaFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        int personal = (int)Math.Max(0m, input.Form.Number("personalExemptions"));
        int ageBlind = (int)Math.Max(0m, input.Form.Number("ageBlindExemptions"));

        decimal PeriodTax(decimal gross) => PerPeriod(formula, gross, periods, personal, ageBlind);

        // The guide adds a bonus included with a regular wage payment to the gross wages and taxes the total.
        if (input.Wages > 0m || input.SupplementalWages <= 0m)
        {
            return PeriodTax(input.Wages + Math.Max(0m, input.SupplementalWages));
        }

        // A bonus paid separately takes the flat rate only when Virginia tax was withheld from the regular wages; otherwise it is the extra tax over them.
        decimal earlier = Math.Max(0m, input.EarlierRegularWages);
        return (earlier > 0m ? PeriodTax(earlier) > 0m : input.FlatRateAllowed)
            ? Round(input.SupplementalWages * formula.SupplementalRate)
            : UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.SupplementalWages);
    }

    private static decimal PerPeriod(VaFormula formula, decimal gross, int periods, int personal, int ageBlind)
    {
        decimal taxable = gross * periods
            - (formula.StandardDeduction + personal * formula.PersonalExemption + ageBlind * formula.AgeBlindExemption);
        if (taxable <= 0m)
        {
            return 0m;
        }

        VaBracket row = formula.Brackets.Last(b => taxable > b.Over || b.Over == 0m);
        // The guide rounds the annual tax to a whole dollar before dividing by the pay periods.
        decimal annual = Math.Round(row.TaxBase + row.Rate * (taxable - row.Over), 0, MidpointRounding.AwayFromZero);
        return Round(annual / periods);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class VaFormula
    {
        [JsonPropertyName("standardDeduction")]
        public decimal StandardDeduction { get; set; }

        [JsonPropertyName("personalExemption")]
        public decimal PersonalExemption { get; set; }

        [JsonPropertyName("ageBlindExemption")]
        public decimal AgeBlindExemption { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("brackets")]
        public List<VaBracket> Brackets { get; set; } = [];
    }

    private sealed class VaBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("taxBase")]
        public decimal TaxBase { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
