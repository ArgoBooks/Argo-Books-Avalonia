using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Utah income tax withholding from Pub 14's Schedules 1 to 8, read off the federal W-4.</summary>
public sealed class UtWithholding : IUsStateWithholding
{
    // Schedule 8 covers daily and miscellaneous periods; this many pays a year or more is treated as daily.
    private const int DailyPeriodsFrom = 260;

    public string State => "UT";

    public bool IsImplemented => true;

    // Utah reads the federal W-4, so it has no certificate of its own.
    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        // Utah has no certificate of its own, so an exemption claimed on the federal W-4 exempts the employee from Utah withholding too (R865-9I-15).
        if (input.FederalW4.Exempt)
        {
            return 0m;
        }

        UtFormula formula = input.Rates.Formula<UtFormula>();
        decimal wages = input.Wages + input.SupplementalWages;
        bool married = input.FederalW4.FilingStatus == UsFilingStatus.MarriedJointly;
        int periods = input.PayPeriodsPerYear;

        if (periods >= DailyPeriodsFrom)
        {
            return Schedule(formula, formula.Daily, wages, married);
        }

        UtSchedule? schedule = formula.Schedules.FirstOrDefault(s => s.Periods == periods);
        if (schedule != null)
        {
            return Schedule(formula, schedule, wages, married);
        }

        // A pay period count Pub 14 has no schedule for is worked out on the annual schedule and divided back.
        UtSchedule annual = formula.Schedules.First(s => s.Periods == 1);
        return Round(Schedule(formula, annual, wages * periods, married) / Math.Max(1, periods), 2);
    }

    private static decimal Schedule(UtFormula formula, UtSchedule schedule, decimal wages, bool married)
    {
        UtColumn column = married ? schedule.Married : schedule.Single;
        decimal line2 = Round(wages * formula.Rate, 0);
        decimal line5 = Round(Math.Max(0m, wages - column.Threshold) * formula.AllowanceRate, 0);
        decimal line6 = Math.Max(0m, column.BaseAllowance - line5);
        return Math.Max(0m, line2 - line6);
    }

    private static decimal Round(decimal value, int places) => Math.Round(value, places, MidpointRounding.AwayFromZero);

    private sealed class UtFormula
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("allowanceRate")]
        public decimal AllowanceRate { get; set; }

        [JsonPropertyName("schedules")]
        public List<UtSchedule> Schedules { get; set; } = [];

        [JsonPropertyName("daily")]
        public UtSchedule Daily { get; set; } = new();
    }

    private sealed class UtSchedule
    {
        [JsonPropertyName("periods")]
        public int Periods { get; set; }

        [JsonPropertyName("single")]
        public UtColumn Single { get; set; } = new();

        [JsonPropertyName("married")]
        public UtColumn Married { get; set; } = new();
    }

    private sealed class UtColumn
    {
        [JsonPropertyName("baseAllowance")]
        public decimal BaseAllowance { get; set; }

        [JsonPropertyName("threshold")]
        public decimal Threshold { get; set; }
    }
}
