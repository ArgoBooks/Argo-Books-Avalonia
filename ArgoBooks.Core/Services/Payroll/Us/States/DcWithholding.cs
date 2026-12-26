using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>District of Columbia income tax withholding by the percentage of wages paid method of the FR-230 guide.</summary>
public sealed class DcWithholding : IUsStateWithholding
{
    private const string DomicileKey = "domicileElsewhere";

    public string State => "DC";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Tax filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single"),
            new UsStateFormOption("marriedJointly", "Married or domestic partners filing jointly, or qualifying widow(er) with dependent child"),
            new UsStateFormOption("headOfHousehold", "Head of household"),
            new UsStateFormOption("marriedSeparately", "Married filing separately"),
            new UsStateFormOption("marriedSeparatelySameReturn", "Married or domestic partners filing separately on the same return"),
        ], Help: "D-4 line 1"),
        new UsStateFormField(UsStateForm.AllowancesKey, "Withholding allowances", UsStateFormFieldKind.Count, Help: "D-4 line 2, the total of sections A and B"),
        new UsStateFormField(DomicileKey, "Domicile is a state other than DC", UsStateFormFieldKind.Toggle, Help: "D-4 line 5"),
    ];

    // The District can't tax a nonresident, so the domicile answer is the claim a Maryland or Virginia certificate would make.
    public bool ClaimsReciprocity(UsStateForm form) => form.Toggle(DomicileKey);

    public decimal Withhold(UsStateWithholdingInput input)
    {
        // FR-230 withholds only from employees who live or are domiciled in DC.
        if (!input.IsResident || input.Form.Toggle(DomicileKey))
        {
            return 0m;
        }

        DcFormula formula = input.Rates.Formula<DcFormula>();
        int allowances = (int)Math.Max(0m, Math.Floor(input.Form.Number(UsStateForm.AllowancesKey)));
        decimal wages = input.Wages + input.SupplementalWages;

        DcPeriod? period = formula.Periods.FirstOrDefault(p => p.PeriodsPerYear == input.PayPeriodsPerYear);
        decimal tax;
        if (period != null)
        {
            tax = Tax(period, wages - allowances * period.Allowance);
        }
        else
        {
            // A pay frequency the guide has no table for is worked out on a year of wages with the annual table.
            DcPeriod annual = formula.Periods.First(p => p.PeriodsPerYear == 1);
            int n = Math.Max(1, input.PayPeriodsPerYear);
            tax = Tax(annual, wages * n - allowances * annual.Allowance) / n;
        }

        return Math.Round(tax, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal Tax(DcPeriod period, decimal taxable)
    {
        if (taxable <= 0m)
        {
            return 0m;
        }

        UsWithholdingBracket row = period.Brackets.Last(b => taxable > b.Over);
        return row.TaxBase + row.Rate * (taxable - row.Over);
    }

    private sealed class DcFormula
    {
        [JsonPropertyName("periods")]
        public List<DcPeriod> Periods { get; set; } = [];
    }

    private sealed class DcPeriod
    {
        [JsonPropertyName("periodsPerYear")]
        public int PeriodsPerYear { get; set; }

        [JsonPropertyName("allowance")]
        public decimal Allowance { get; set; }

        [JsonPropertyName("brackets")]
        public List<UsWithholdingBracket> Brackets { get; set; } = [];
    }
}
