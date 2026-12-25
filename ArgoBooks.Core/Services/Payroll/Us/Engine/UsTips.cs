using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>The tips already entered in a pay date's calendar month, and how much of them was taxed.</summary>
public record UsMonthTips(decimal Card, decimal Cash, decimal TaxedCard, decimal TaxedCash)
{
    public static UsMonthTips None { get; } = new(0m, 0m, 0m, 0m);
}

/// <summary>Social Security or Medicare left short on the tips paid on <paramref name="PaidOn"/>, still to be collected.</summary>
public record UsTipShortfall(string Code, DateTime PaidOn, decimal Amount);

/// <summary>Publication 15 section 6: an employee's tips are wages only once their calendar month's tips reach 20.</summary>
public static class UsTips
{
    public const decimal MonthlyMinimum = 20m;

    /// <summary>The last day a later pay may collect Social Security and Medicare left short on tips paid on <paramref name="paidOn"/>.</summary>
    public static DateTime CollectBy(DateTime paidOn) =>
        paidOn.Month == 12 ? new DateTime(paidOn.Year, 12, 31) : new DateTime(paidOn.Year, paidOn.Month, 10).AddMonths(1);

    /// <summary>The tips this pay taxes: none while the month is under the minimum, else this pay's and the month's earlier untaxed ones.</summary>
    public static (decimal Card, decimal Cash) Taxed(UsMonthTips month, decimal card, decimal cash)
    {
        if (month.Card + month.Cash + card + cash < MonthlyMinimum)
        {
            return (0m, 0m);
        }

        return (Math.Max(0m, card + month.Card - month.TaxedCard), Math.Max(0m, cash + month.Cash - month.TaxedCash));
    }

    /// <summary>The shortfalls still open after every line, oldest first: each pay date's collections and write-offs come off the oldest of their code before its own shortfalls are added.</summary>
    public static IReadOnlyList<UsTipShortfall> Open(IEnumerable<(DateTime PayDate, UsTaxLine Tax)> lines)
    {
        var open = new List<UsTipShortfall>();

        // A reversal keeps its run's pay date, so on that date it cancels what the voided line added or took.
        foreach (IGrouping<DateTime, (DateTime PayDate, UsTaxLine Tax)> day in lines.GroupBy(l => l.PayDate.Date).OrderBy(g => g.Key))
        {
            foreach (IGrouping<string, UsTaxLine> code in day.Select(l => l.Tax).GroupBy(t => t.Code))
            {
                decimal taken = code.Sum(t => t.CollectedForEarlier + t.WrittenOff);
                for (int i = 0; i < open.Count && taken > 0m; i++)
                {
                    if (open[i].Code == code.Key)
                    {
                        decimal part = Math.Min(taken, open[i].Amount);
                        open[i] = open[i] with { Amount = open[i].Amount - part };
                        taken -= part;
                    }
                }

                decimal added = code.Sum(t => t.TipShortfall);
                if (added > 0m)
                {
                    open.Add(new UsTipShortfall(code.Key, day.Key, added));
                }
            }

            open.RemoveAll(s => s.Amount <= 0m);
        }

        return open;
    }
}
