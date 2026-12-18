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
        decimal regular = AnnualTax(formula, input.Wages * periods - deduction) / periods;
        if (input.SupplementalWages <= 0m)
        {
            return Whole(regular);
        }

        // A bonus on a pay with no tax withheld from the regular wages is the extra tax on them as one payment; otherwise it takes the flat rate.
        if (input.Wages > 0m ? Whole(regular) == 0m : !input.FlatRateAllowed)
        {
            decimal regularWages = input.Wages > 0m ? input.Wages : Math.Max(0m, input.EarlierRegularWages);
            return Whole(AnnualTax(formula, (regularWages + input.SupplementalWages) * periods - deduction) / periods)
                - Whole(AnnualTax(formula, regularWages * periods - deduction) / periods) + Whole(regular);
        }

        return Whole(regular + input.SupplementalWages * formula.SupplementalRate);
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
