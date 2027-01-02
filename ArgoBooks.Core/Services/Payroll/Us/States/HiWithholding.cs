using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Hawaii income tax withholding by Booklet A's annualized method (Appendix Part 1).</summary>
public sealed class HiWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string Married = "married";
    private const string MarriedHigherSingle = "marriedHigherSingle";
    private const string Disabled = "disabled";
    private const string MilitarySpouse = "militarySpouse";

    public string State => "HI";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Marital status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption(Single, "Single"),
            new UsStateFormOption(Married, "Married"),
            new UsStateFormOption(MarriedHigherSingle, "Married, but withhold at higher Single rate"),
            new UsStateFormOption(Disabled, "Certified Disabled Person (not subject to withholding)"),
            new UsStateFormOption(MilitarySpouse, "Nonresident Military Spouse (not subject to withholding)"),
        ], Help: "Line 3 of Form HW-4. Heads of household choose Single."),
        new UsStateFormField(UsStateForm.AllowancesKey, "Withholding allowances", UsStateFormFieldKind.Count,
            Help: "Line 4 of Form HW-4, the total from line I of its worksheet."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        string status = input.Form.Choice(UsStateForm.FilingStatusKey, Single);
        if (status is Disabled or MilitarySpouse)
        {
            return 0m;
        }

        Formula formula = input.Rates.Formula<Formula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal allowances = Math.Max(0m, Math.Floor(input.Form.Number(UsStateForm.AllowancesKey)));
        List<Bracket> table = status == Married ? formula.Married : formula.Single;

        // Booklet A section 15(a): under ten cents is not withheld.
        decimal Withheld(decimal tax) => tax < formula.MinimumWithheld ? 0m : tax;

        decimal PeriodTax(decimal wages)
        {
            // Wages are annualized, so a bonus paid with regular wages is simply part of the one payment.
            decimal taxable = wages * periods - allowances * formula.AllowanceAnnual - formula.ExtraAllowanceAnnual;
            if (taxable <= 0m)
            {
                return 0m;
            }

            Bracket bracket = table.Last(b => taxable > b.Over || b.Over == 0m);
            decimal annualTax = Round(bracket.TaxBase + (taxable - bracket.Over) * bracket.Rate);
            return Withheld(Round(annualTax / periods));
        }

        // Booklet A section 14(e): a bonus paid on its own is added to the regular wages of the period's earlier pay.
        return Withheld(UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.Wages + input.SupplementalWages));
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class Formula
    {
        [JsonPropertyName("allowanceAnnual")]
        public decimal AllowanceAnnual { get; set; }

        [JsonPropertyName("extraAllowanceAnnual")]
        public decimal ExtraAllowanceAnnual { get; set; }

        [JsonPropertyName("minimumWithheld")]
        public decimal MinimumWithheld { get; set; }

        [JsonPropertyName("single")]
        public List<Bracket> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<Bracket> Married { get; set; } = [];
    }

    private sealed class Bracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("taxBase")]
        public decimal TaxBase { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
