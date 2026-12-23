using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Nebraska income tax withholding by the percentage method of Circular EN and the employee's Form W-4N.</summary>
public sealed class NeWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string Married = "married";
    private const int AnnualPeriods = 1;
    private const string DocumentedKey = "documented";

    public string State => "NE";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Marital status", UsStateFormFieldKind.Choice,
            [
                new UsStateFormOption(Single, "Single"),
                new UsStateFormOption(Married, "Married filing jointly or qualifying widow(er)"),
            ],
            Help: "If married filing separately, or the spouse is a nonresident alien, or head of household, choose Single."),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total allowances", UsStateFormFieldKind.Count,
            Help: "Line 1 of the Form W-4N, from line 4f of its worksheet."),
        new UsStateFormField(DocumentedKey, "Employee gave documentation for a lower amount", UsStateFormFieldKind.Toggle,
            Help: "Circular EN special withholding procedures: documented dependents, marital status or itemized deductions lift the 1.5% minimum."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        NeFormula formula = input.Rates.Formula<NeFormula>();
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return 0m;
        }

        bool married = input.Form.Choice(UsStateForm.FilingStatusKey, Single) == Married;
        int allowances = (int)Math.Max(0m, Math.Floor(input.Form.Number(UsStateForm.AllowancesKey)));
        bool minimumApplies = input.CompanyEmployeeCount > formula.MinimumAboveEmployees && !input.Form.Toggle(DocumentedKey);

        decimal PeriodTax(decimal pay)
        {
            decimal tax = Tax(formula, pay, input.PayPeriodsPerYear, married, allowances);

            // Circular EN: an employer with more than 24 employees lifts tax below 1.5% of wages to the lesser of 1.5% and half the tax of a single employee with one allowance (married, two), unless the employee documents a lower amount.
            decimal floor = Math.Min(pay * formula.MinimumRate, Tax(formula, pay, input.PayPeriodsPerYear, married, married ? 2 : 1) / 2m);
            if (minimumApplies && tax < floor)
            {
                tax = floor;
            }

            return Round(tax);
        }

        // Circular EN: a bonus paid on its own is added to the period's earlier regular wages, or taxed at the flat rate when there are none.
        if (input.Wages <= 0m)
        {
            return UsStateBonus.Aggregate(input, PeriodTax) ?? Round(input.SupplementalWages * formula.SupplementalRate);
        }

        return PeriodTax(wages);
    }

    private static decimal Tax(NeFormula formula, decimal wages, int periods, bool married, int allowances)
    {
        // A pay frequency the circular has no table for is worked from the annual table.
        if (!formula.Periods.TryGetValue(periods.ToString(System.Globalization.CultureInfo.InvariantCulture), out NePeriod? period))
        {
            period = formula.Periods[AnnualPeriods.ToString(System.Globalization.CultureInfo.InvariantCulture)];
            decimal annual = Percentage(period, wages * periods, married, allowances);
            return Round(annual / periods);
        }

        return Round(Percentage(period, wages, married, allowances));
    }

    private static decimal Percentage(NePeriod period, decimal wages, bool married, int allowances)
    {
        decimal taxable = wages - allowances * period.Allowance;
        List<UsWithholdingBracket> table = married ? period.Married : period.Single;
        UsWithholdingBracket? row = table.LastOrDefault(r => taxable > r.Over);
        return row == null ? 0m : row.TaxBase + (taxable - row.Over) * row.Rate;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class NeFormula
    {
        [JsonPropertyName("minimumRate")]
        public decimal MinimumRate { get; set; }

        [JsonPropertyName("minimumAboveEmployees")]
        public int MinimumAboveEmployees { get; set; }

        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("periods")]
        public Dictionary<string, NePeriod> Periods { get; set; } = [];
    }

    private sealed class NePeriod
    {
        [JsonPropertyName("allowance")]
        public decimal Allowance { get; set; }

        [JsonPropertyName("single")]
        public List<UsWithholdingBracket> Single { get; set; } = [];

        [JsonPropertyName("married")]
        public List<UsWithholdingBracket> Married { get; set; } = [];
    }
}
