using ArgoBooks.Core.Models.Franchise;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>One line of the template's report layout with a location's amount for the month.</summary>
public sealed record LayoutFigure(string Title, decimal Amount, decimal? Share, bool IsTotal);

/// <summary>Reads a location's report through the template's report layout, so every location's profit and loss has the same lines.</summary>
public static class ReportLayoutFigures
{
    /// <summary>The pseudo-account a layout line names to take the month's refunds off sales.</summary>
    public const string Refunds = "refunds";

    public static List<LayoutFigure> For(FranchiseTemplate template, MonthlyReport report)
    {
        var amounts = new Dictionary<string, decimal>();
        var figures = new List<LayoutFigure>();
        foreach (var line in template.ReportLayout)
        {
            decimal amount;
            if (line.IsTotal)
            {
                amount = line.TotalOf.Sum(title => title.StartsWith('-')
                    ? -amounts.GetValueOrDefault(title[1..])
                    : amounts.GetValueOrDefault(title));
            }
            else
            {
                amount = line.Accounts.Sum(account => account == Refunds
                    ? -report.Refunds
                    : report.ProfitAndLoss.Where(p => p.Account == account).Sum(p => p.Amount));
            }
            amounts[line.Title] = amount;
            decimal? share = line.ShowShare && report.GrossSales != 0 ? amount / report.GrossSales : null;
            figures.Add(new LayoutFigure(line.Title, amount, share, line.IsTotal));
        }
        return figures;
    }

    /// <summary>One line's share of net sales, such as the cost of sales, for comparing locations.</summary>
    public static decimal? Share(FranchiseTemplate template, MonthlyReport report, string title) =>
        For(template, report).FirstOrDefault(f => f.Title == title)?.Share;
}
