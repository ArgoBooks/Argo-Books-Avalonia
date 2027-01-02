using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Mississippi income tax withholding by the Department of Revenue's computer payroll formula, using Form 89-350.</summary>
public sealed class MsWithholding : IUsStateWithholding
{
    public string State => "MS";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Marital status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("0", "No certificate filed (no exemption)"),
            new UsStateFormOption("S", "Single"),
            new UsStateFormOption("M", "Married, spouse not employed"),
            new UsStateFormOption("B", "Married, spouse employed"),
            new UsStateFormOption("H", "Head of family"),
        ], Help: "Line 1, 2(a), 2(b) or 3 of Form 89-350. Without a certificate Mississippi allows no exemption."),
        new UsStateFormField("spouseShare", "Share of the 12,000 claimed (spouse employed)", UsStateFormFieldKind.Money,
            Help: "Line 2(b) of Form 89-350: the part of the joint exemption this employee claims, in multiples of 500."),
        new UsStateFormField("dependents", "Dependents", UsStateFormFieldKind.Count,
            Help: "Line 4 of Form 89-350: dependents other than the employee and spouse."),
        new UsStateFormField("ageBlindBoxes", "Age 65 or older and blind boxes checked", UsStateFormFieldKind.Count,
            Help: "Line 5 of Form 89-350: the number of boxes checked."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        MsFormula formula = input.Rates.Formula<MsFormula>();
        string status = input.Form.Choice(UsStateForm.FilingStatusKey, "0");
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        decimal standardDeduction = status switch
        {
            "H" => formula.StandardDeduction.HeadOfFamily,
            "B" => formula.StandardDeduction.MarriedSpouseEmployed,
            "M" => formula.StandardDeduction.MarriedSpouseNotEmployed,
            _ => formula.StandardDeduction.Single,
        };

        decimal exemptAmount = Exemption(formula.Exemption, status, input.Form) + standardDeduction;

        decimal PeriodTax(decimal wages)
        {
            decimal taxable = Math.Max(0m, wages) * periods - exemptAmount;
            if (taxable <= formula.ZeroBracket)
            {
                return 0m;
            }

            decimal annualTax = (taxable - formula.ZeroBracket) * formula.Rate;
            return Math.Round(annualTax / periods, 0, MidpointRounding.AwayFromZero);
        }

        // Booklet section 9: a bonus is taxed with the regular wages it is paid with, or added to the period's earlier regular wages when paid on its own.
        return UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.Wages + input.SupplementalWages);
    }

    private static decimal Exemption(MsExemptions amounts, string status, UsStateForm form)
    {
        decimal personal = status switch
        {
            "S" => amounts.Single,
            "M" => amounts.Married,
            "B" => Math.Clamp(form.Number("spouseShare"), 0m, amounts.Married),
            "H" => amounts.HeadOfFamily,
            _ => -1m,
        };

        // No certificate means no exemption of any kind.
        if (personal < 0m)
        {
            return 0m;
        }

        return personal
            + Math.Max(0m, form.Number("dependents")) * amounts.Dependent
            + Math.Max(0m, form.Number("ageBlindBoxes")) * amounts.AgeOrBlind;
    }

    private sealed class MsFormula
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("zeroBracket")]
        public decimal ZeroBracket { get; set; }

        [JsonPropertyName("standardDeduction")]
        public MsDeductions StandardDeduction { get; set; } = new();

        [JsonPropertyName("exemption")]
        public MsExemptions Exemption { get; set; } = new();
    }

    private sealed class MsDeductions
    {
        [JsonPropertyName("single")]
        public decimal Single { get; set; }

        [JsonPropertyName("headOfFamily")]
        public decimal HeadOfFamily { get; set; }

        [JsonPropertyName("marriedSpouseEmployed")]
        public decimal MarriedSpouseEmployed { get; set; }

        [JsonPropertyName("marriedSpouseNotEmployed")]
        public decimal MarriedSpouseNotEmployed { get; set; }
    }

    private sealed class MsExemptions
    {
        [JsonPropertyName("single")]
        public decimal Single { get; set; }

        [JsonPropertyName("married")]
        public decimal Married { get; set; }

        [JsonPropertyName("headOfFamily")]
        public decimal HeadOfFamily { get; set; }

        [JsonPropertyName("dependent")]
        public decimal Dependent { get; set; }

        [JsonPropertyName("ageOrBlind")]
        public decimal AgeOrBlind { get; set; }
    }
}
