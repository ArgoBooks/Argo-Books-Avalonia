using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>New York income tax withholding by NYS-50-T-NYS: the Method II exact calculation, Method III past its limits, and the flat supplemental rate.</summary>
public sealed class NyWithholding : IUsStateWithholding
{
    public string State => "NY";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single or Head of household"),
            new UsStateFormOption("married", "Married"),
            new UsStateFormOption("marriedHigherSingle", "Married, but withhold at higher single rate"),
        ]),
        new UsStateFormField(UsStateForm.AllowancesKey, "Allowances for New York State", UsStateFormFieldKind.Count,
            Help: "Line 1 of Form IT-2104."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        NyFormula formula = input.Rates.Formula<NyFormula>();
        string periodName = input.PayPeriodsPerYear switch
        {
            52 => "weekly",
            26 => "biweekly",
            24 => "semimonthly",
            12 => "monthly",
            _ => throw new UsPayrollNotSupportedException("New York withholding is worked out for weekly, biweekly, semimonthly and monthly pay."),
        };
        NyPeriod period = formula.Periods[periodName];

        // Only an employee who filed as married uses the married tables; "married, but withhold at higher single rate" uses the single ones.
        bool married = input.Form.Choice(UsStateForm.FilingStatusKey, "single") == "married";
        decimal allowance = (married ? period.Deduction.Married : period.Deduction.Single)
            + (Math.Max(0, input.Form.Number(UsStateForm.AllowancesKey)) * period.ExemptionValue);
        decimal PeriodTax(decimal wages) => wages - allowance > 0m ? Regular(formula, period, married, wages - allowance) : 0m;

        decimal tax = PeriodTax(input.Wages);
        decimal bonus = Math.Max(0m, input.SupplementalWages);
        if (bonus <= 0m)
        {
            return tax;
        }

        // The supplemental rate needs New York tax withheld from the regular wages; without it the guide's method b adds the bonus to them.
        decimal earlier = Math.Max(0m, input.EarlierRegularWages);
        if (input.Wages > 0m ? tax > 0m : earlier > 0m ? PeriodTax(earlier) > 0m : input.FlatRateAllowed)
        {
            return tax + Round(bonus * formula.SupplementalRate);
        }

        return UsStateBonus.Aggregate(input, PeriodTax) ?? PeriodTax(input.Wages + bonus);
    }

    private static decimal Regular(NyFormula formula, NyPeriod period, bool married, decimal net)
    {
        NyTable table = married ? period.Married : period.Single;
        if (net < table.MethodIIIFrom)
        {
            NyBracket row = table.Brackets.Last(b => b.Over <= net);
            return Round((net - row.Over) * row.Rate) + row.Plus;
        }

        decimal annualized = net * period.PeriodsPerYear;
        List<NyTopRate> rows = married ? formula.MethodIII.Married : formula.MethodIII.Single;
        NyTopRate top = rows.LastOrDefault(r => r.Over <= annualized) ?? rows[0];
        return Round(annualized * top.Rate / period.PeriodsPerYear);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class NyFormula
    {
        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("periods")]
        public Dictionary<string, NyPeriod> Periods { get; set; } = [];

        [JsonPropertyName("methodIII")]
        public NyMethodIII MethodIII { get; set; } = new();
    }

    private sealed class NyPeriod
    {
        [JsonPropertyName("periodsPerYear")]
        public int PeriodsPerYear { get; set; }

        [JsonPropertyName("deduction")]
        public NyDeduction Deduction { get; set; } = new();

        [JsonPropertyName("exemptionValue")]
        public decimal ExemptionValue { get; set; }

        [JsonPropertyName("single")]
        public NyTable Single { get; set; } = new();

        [JsonPropertyName("married")]
        public NyTable Married { get; set; } = new();
    }

    private sealed class NyDeduction
    {
        [JsonPropertyName("single")]
        public decimal Single { get; set; }

        [JsonPropertyName("married")]
        public decimal Married { get; set; }
    }

    private sealed class NyTable
    {
        [JsonPropertyName("brackets")]
        public List<NyBracket> Brackets { get; set; } = [];

        // Net wages at or above this use Method III.
        [JsonPropertyName("methodIIIFrom")]
        public decimal MethodIIIFrom { get; set; }
    }

    private sealed class NyBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("plus")]
        public decimal Plus { get; set; }
    }

    private sealed class NyMethodIII
    {
        [JsonPropertyName("single")]
        public List<NyTopRate> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<NyTopRate> Married { get; set; } = [];
    }

    private sealed class NyTopRate
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
