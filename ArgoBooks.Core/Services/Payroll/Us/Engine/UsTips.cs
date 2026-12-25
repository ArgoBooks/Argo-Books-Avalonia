namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>The tips already entered in a pay date's calendar month, and how much of them was taxed.</summary>
public record UsMonthTips(decimal Card, decimal Cash, decimal TaxedCard, decimal TaxedCash)
{
    public static UsMonthTips None { get; } = new(0m, 0m, 0m, 0m);
}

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
}
