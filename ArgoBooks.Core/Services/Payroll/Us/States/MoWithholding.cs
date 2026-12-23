using ArgoBooks.Core.Models.Payroll.Us;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Missouri income tax withholding by the Department of Revenue's percentage formula, rounded to whole dollars.</summary>
public sealed class MoWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string MarriedSpouseNotWorking = "marriedSpouseNotWorking";
    private const string HeadOfHousehold = "headOfHousehold";
    private const string ReducedWithholdingKey = "reducedWithholding";

    public string State => "MO";

    public bool IsImplemented => true;

    // Form MO W-4: line 1 filing status and line 3 reduced withholding; line 2 and the exempt box on line 4 are the engine's.
    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single, or married and spouse works, or married filing separate"),
            new UsStateFormOption("marriedSpouseNotWorking", "Married, spouse does not work"),
            new UsStateFormOption("headOfHousehold", "Head of household"),
        ], Help: "Line 1"),
        new UsStateFormField("reducedWithholding", "Reduced withholding per pay", UsStateFormFieldKind.Money,
            Help: "Line 3. Withheld instead of the standard amount when entered."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        MoFormula formula = input.Rates.Formula<MoFormula>();
        decimal periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal total = input.Wages + input.SupplementalWages;

        // The guide uses the standard amount again when the line 3 amount is more than the pay can cover.
        decimal reduced = input.Form.Number(ReducedWithholdingKey);
        if (reduced > 0m && reduced <= total)
        {
            return Whole(reduced);
        }

        decimal deduction = formula.StandardDeduction.For(input.Form.Choice(UsStateForm.FilingStatusKey, Single));
        decimal PeriodTax(decimal wages) => Whole(AnnualTax(formula, wages * periods - deduction) / periods);

        // Form 4282 section 7A: a bonus in the same payment as regular wages is withheld as one wage payment for the regular payroll period.
        if (input.Wages > 0m || input.SupplementalWages <= 0m)
        {
            return PeriodTax(input.Wages + Math.Max(0m, input.SupplementalWages));
        }

        // A bonus paid separately takes the flat rate only when Missouri tax was withheld from the regular wages; otherwise it is added to them.
        decimal earlier = Math.Max(0m, input.EarlierRegularWages);
        return (earlier > 0m ? PeriodTax(earlier) > 0m : input.FlatRateAllowed)
            ? Whole(input.SupplementalWages * formula.SupplementalRate)
            : UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.SupplementalWages);
    }

    // Each bracket below the top one is rounded to whole dollars, as the guide's worked example does.
    private static decimal AnnualTax(MoFormula formula, decimal taxableIncome)
    {
        if (taxableIncome <= 0m)
        {
            return 0m;
        }

        List<MoBracket> brackets = formula.Brackets.OrderBy(b => b.Over).ToList();
        decimal tax = 0m;
        for (int i = 0; i < brackets.Count; i++)
        {
            bool top = i == brackets.Count - 1;
            decimal upper = top ? taxableIncome : Math.Min(taxableIncome, brackets[i + 1].Over);
            decimal part = upper - brackets[i].Over;
            if (part <= 0m)
            {
                break;
            }

            decimal amount = part * brackets[i].Rate;
            tax += top ? amount : Whole(amount);
        }

        return tax;
    }

    private static decimal Whole(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private sealed class MoFormula
    {
        [JsonPropertyName("standardDeduction")]
        public MoStandardDeduction StandardDeduction { get; set; } = new();

        [JsonPropertyName("brackets")]
        public List<MoBracket> Brackets { get; set; } = [];

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }
    }

    private sealed class MoStandardDeduction
    {
        [JsonPropertyName("single")]
        public decimal Single { get; set; }

        [JsonPropertyName("marriedSpouseNotWorking")]
        public decimal MarriedSpouseNotWorking { get; set; }

        [JsonPropertyName("headOfHousehold")]
        public decimal HeadOfHousehold { get; set; }

        public decimal For(string status) => status switch
        {
            MoWithholding.MarriedSpouseNotWorking => MarriedSpouseNotWorking,
            MoWithholding.HeadOfHousehold => HeadOfHousehold,
            _ => Single,
        };
    }

    private sealed class MoBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
