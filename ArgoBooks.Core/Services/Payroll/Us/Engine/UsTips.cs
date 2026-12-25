using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>The tips already entered in a pay date's calendar month, and how much of them was taxed.</summary>
public record UsMonthTips(decimal Card, decimal Cash, decimal TaxedCard, decimal TaxedCash)
{
    public static UsMonthTips None { get; } = new(0m, 0m, 0m, 0m);
}

/// <summary>Social Security or Medicare left short on the tips paid on <paramref name="PaidOn"/>, still to be collected.</summary>
public record UsTipShortfall(string Code, DateTime PaidOn, decimal Amount);

/// <summary>What became of part of a shortfall: a later pay collected it, a later pay wrote it off, or it is still open.</summary>
public enum UsTipOutcome
{
    Collected,
    WrittenOff,
    Open,
}

/// <summary>Part of the Social Security or Medicare left short on the tips paid on <paramref name="PaidOn"/>, and what became of it.</summary>
public record UsTipPart(string Code, DateTime PaidOn, UsTipOutcome Outcome, decimal Amount);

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
    public static IReadOnlyList<UsTipShortfall> Open(IEnumerable<(DateTime PayDate, UsTaxLine Tax)> lines) =>
        Parts(lines).Where(p => p.Outcome == UsTipOutcome.Open).Select(p => new UsTipShortfall(p.Code, p.PaidOn, p.Amount)).ToList();

    /// <summary>What became of every shortfall, part by part, matching each pay date's write-offs and then its collections to the oldest open shortfalls of their code.</summary>
    public static IReadOnlyList<UsTipPart> Parts(IEnumerable<(DateTime PayDate, UsTaxLine Tax)> lines)
    {
        var open = new List<UsTipShortfall>();
        var parts = new List<UsTipPart>();

        void Take(string code, decimal amount, UsTipOutcome outcome)
        {
            for (int i = 0; i < open.Count && amount > 0m; i++)
            {
                if (open[i].Code == code && open[i].Amount > 0m)
                {
                    decimal part = Math.Min(amount, open[i].Amount);
                    open[i] = open[i] with { Amount = open[i].Amount - part };
                    parts.Add(new UsTipPart(code, open[i].PaidOn, outcome, part));
                    amount -= part;
                }
            }
        }

        // A reversal keeps its run's pay date, so on that date it cancels what the voided line added or took.
        foreach (IGrouping<DateTime, (DateTime PayDate, UsTaxLine Tax)> day in lines.GroupBy(l => l.PayDate.Date).OrderBy(g => g.Key))
        {
            foreach (IGrouping<string, UsTaxLine> code in day.Select(l => l.Tax).GroupBy(t => t.Code))
            {
                // Only a shortfall past its deadline is written off, and those are the oldest, so write-offs come off first.
                Take(code.Key, code.Sum(t => t.WrittenOff), UsTipOutcome.WrittenOff);
                Take(code.Key, code.Sum(t => t.CollectedForEarlier), UsTipOutcome.Collected);

                decimal added = code.Sum(t => t.TipShortfall);
                if (added > 0m)
                {
                    open.Add(new UsTipShortfall(code.Key, day.Key, added));
                }
            }

            open.RemoveAll(s => s.Amount <= 0m);
        }

        parts.AddRange(open.Select(s => new UsTipPart(s.Code, s.PaidOn, UsTipOutcome.Open, s.Amount)));
        return parts;
    }
}
