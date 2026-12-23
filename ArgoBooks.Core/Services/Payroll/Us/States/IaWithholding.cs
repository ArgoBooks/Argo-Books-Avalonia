using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Iowa income tax withholding, by the Department of Revenue's four-step formula (T1 = G - D, T2 = T1 x rate, T3 = T2 - W / P, T4 = T3 + A).</summary>
public sealed class IaWithholding : IUsStateWithholding
{
    public string State => "IA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("other", "Other (including single)"),
            new UsStateFormOption("headOfHousehold", "Head of household"),
            new UsStateFormOption("marriedSpouseWorks", "Married filing jointly or qualifying surviving spouse, spouse has earned income"),
            new UsStateFormOption("marriedSpouseNotWorking", "Married filing jointly or qualifying surviving spouse, spouse has no earned income"),
        ]),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total allowances", UsStateFormFieldKind.Money, Help: "Line 7 of the IA W-4, in dollars. For a 2023 or earlier form, the number of allowances times 40."),
        new UsStateFormField("militarySpouse", "Military spouse exemption", UsStateFormFieldKind.Toggle, Help: "The box for a military spouse who keeps a home in another state."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        if (input.Form.Toggle("militarySpouse"))
        {
            return 0m;
        }

        var formula = input.Rates.Formula<IaFormula>();
        decimal allowances = Math.Max(0m, input.Form.Number(UsStateForm.AllowancesKey));
        IaDeductions deductions = input.Form.Choice(UsStateForm.FilingStatusKey, "other") switch
        {
            "headOfHousehold" => formula.Deductions.HeadOfHousehold,
            "marriedSpouseNotWorking" => formula.Deductions.MarriedNoSpouseIncome,
            _ => formula.Deductions.Other,
        };

        decimal bonus = Math.Max(0m, input.SupplementalWages);

        // Iowa's withholding page: a bonus included with the regular wage payment is combined with it and run through the formula.
        if (input.Wages > 0m)
        {
            return Regular(formula.Rate, deductions, allowances, input.PayPeriodsPerYear, input.Wages + bonus);
        }

        // Rule 701-307.2(1)"c": a bonus paid on its own takes the flat rate when federal tax on it is flat, and otherwise goes through the formula as a payment of its own.
        return input.FlatRateAllowed
            ? Round(bonus * formula.SupplementalRate)
            : Regular(formula.Rate, deductions, allowances, input.PayPeriodsPerYear, bonus);
    }

    private static decimal Regular(decimal rate, IaDeductions deductions, decimal allowances, int periods, decimal wages)
    {
        decimal? published = periods switch
        {
            260 => deductions.Daily,
            52 => deductions.Weekly,
            26 => deductions.Biweekly,
            24 => deductions.Semimonthly,
            12 => deductions.Monthly,
            1 => deductions.Annual,
            _ => null,
        };

        // Any other pay frequency works out the year on the annual table, then divides by the periods.
        if (published == null)
        {
            decimal yearTax = Math.Max(0m, (Math.Max(0m, (wages * periods) - deductions.Annual) * rate) - allowances);
            return Round(yearTax / periods);
        }

        return Tax(rate, published.Value, allowances, periods, wages);
    }

    private static decimal Tax(decimal rate, decimal deduction, decimal allowances, int periods, decimal wages)
    {
        decimal t1 = Math.Max(0m, wages - deduction);
        // The guide's examples show T2 to the cent but carry it unrounded into T3, and round only the result.
        return Math.Max(0m, Round((t1 * rate) - (allowances / periods)));
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class IaFormula
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("deductions")]
        public IaDeductionTable Deductions { get; set; } = new();
    }

    private sealed class IaDeductionTable
    {
        [JsonPropertyName("other")]
        public IaDeductions Other { get; set; } = new();

        [JsonPropertyName("headOfHousehold")]
        public IaDeductions HeadOfHousehold { get; set; } = new();

        [JsonPropertyName("marriedNoSpouseIncome")]
        public IaDeductions MarriedNoSpouseIncome { get; set; } = new();
    }

    private sealed class IaDeductions
    {
        [JsonPropertyName("daily")]
        public decimal Daily { get; set; }

        [JsonPropertyName("weekly")]
        public decimal Weekly { get; set; }

        [JsonPropertyName("biweekly")]
        public decimal Biweekly { get; set; }

        [JsonPropertyName("semimonthly")]
        public decimal Semimonthly { get; set; }

        [JsonPropertyName("monthly")]
        public decimal Monthly { get; set; }

        [JsonPropertyName("annual")]
        public decimal Annual { get; set; }
    }
}
