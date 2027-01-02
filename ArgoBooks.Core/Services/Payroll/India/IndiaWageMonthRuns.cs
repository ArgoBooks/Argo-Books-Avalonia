using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>An employee's earlier runs for the same wage month, so the PF ceiling and the state levies are worked out once on the whole month.</summary>
public static class IndiaWageMonthRuns
{
    /// <summary>The employee's earlier lines whose wages are for the same month.</summary>
    public static List<PayRunLine> Earlier(IndiaPayInput input, DateTime wageMonth) =>
        [.. input.EarlierInWageYear.Where(l => l.India is { } india && india.WageMonth.Year == wageMonth.Year && india.WageMonth.Month == wageMonth.Month)];

    /// <summary>The earlier lines' pay, as earnings to add to this run's for the whole month, without their monthly rates so the salary isn't counted twice.</summary>
    public static IEnumerable<IndiaEarning> EarningsOf(IReadOnlyList<PayRunLine> earlier) =>
        earlier.SelectMany(l => l.India?.Earnings ?? []).Select(e => new IndiaEarning
        {
            ComponentId = e.ComponentId,
            Name = e.Name,
            CodeWages = e.CodeWages,
            Taxable = e.Taxable,
            PaidAs = e.PaidAs,
            Amount = e.Amount,
        });

    /// <summary>The whole month's lines less what the earlier runs took on each, keeping only those with something left.</summary>
    /// <param name="keepWages">Keep a line with wages left but nothing taken yet, as EDLI and the admin charge are shared out later on their wages.</param>
    public static List<IndiaStatutoryLine> Less(IEnumerable<IndiaStatutoryLine> month, IReadOnlyList<PayRunLine> earlier, bool keepWages)
    {
        List<IndiaStatutoryLine> before = [.. earlier.SelectMany(l => l.India?.Statutory ?? [])];
        var left = new List<IndiaStatutoryLine>();
        foreach (IndiaStatutoryLine line in month)
        {
            List<IndiaStatutoryLine> taken = [.. before.Where(s => s.Code == line.Code)];

            // A catch-up or top-up is worked out on its own after this, so it doesn't count as part of the month's amount.
            line.Employee = Math.Max(0m, line.Employee - taken.Sum(s => s.Employee - s.CatchUpEmployee));
            line.Employer = Math.Max(0m, line.Employer - taken.Sum(s => s.Employer - s.CatchUpEmployer - s.TopUp));
            line.Wages = Math.Max(0m, line.Wages - taken.Sum(s => s.Wages));
            if (line.Employee > 0m || line.Employer > 0m || (keepWages && line.Wages > 0m))
                left.Add(line);
        }

        return left;
    }
}
