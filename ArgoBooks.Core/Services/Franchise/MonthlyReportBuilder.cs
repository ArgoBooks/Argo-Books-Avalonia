using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Builds a location's monthly report from its books, by the template's accounts.</summary>
public static class MonthlyReportBuilder
{
    public static MonthlyReport Build(CompanyData data, FranchiseLink link, DateTime month)
    {
        var from = new DateTime(month.Year, month.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var template = link.Template;
        var report = new MonthlyReport
        {
            Location = link.Location,
            LocationName = link.LocationName,
            LegalName = data.Settings.Company.Name,
            Province = link.Province,
            Month = from,
            TemplateVersion = template.Version,
            TemplateId = template.Id
        };

        var sales = Totals(data, data.Revenues.Where(r => Within(r.Date, from, to)));
        foreach (var account in template.Accounts.Where(a => a.Kind == FranchiseAccountKind.Sales))
        {
            report.Sales.Add(new AccountAmount
            {
                Account = account.Number, Name = account.Name, Amount = sales.GetValueOrDefault(account.Number),
                Counts = account.CountsTowardGrossSales, LeftOutBecause = account.LeftOutBecause
            });
        }
        report.Refunds = data.Payments.Where(p => p.IsRefund && Within(p.Date, from, to))
            .Sum(p => Math.Round((Math.Abs(p.Amount) - (p.RefundTaxAmount ?? 0m)) * p.RevenueShare, 2));

        RoyaltyCalculator.Work(report, template, link.Agreement);

        if (template.SendProfitAndLoss)
        {
            // The month's fees are paid the next month, so the profit and loss takes them from this statement rather than from the payment.
            var feeAccounts = report.Fees.Select(f => f.Account).ToHashSet();
            var spent = Totals(data, data.Expenses.Where(e => Within(e.Date, from, to)));
            foreach (var account in template.Accounts.Where(a => a.Kind != FranchiseAccountKind.Sales || a.CountsTowardGrossSales))
            {
                var amount = account.Kind == FranchiseAccountKind.Sales
                    ? sales.GetValueOrDefault(account.Number)
                    : feeAccounts.Contains(account.Number)
                        ? report.Fees.Where(f => f.Account == account.Number).Sum(f => f.Amount)
                        : spent.GetValueOrDefault(account.Number);
                report.ProfitAndLoss.Add(new AccountAmount { Account = account.Number, Name = account.Name, Amount = amount });
            }
        }
        return report;
    }

    /// <summary>Each account's total before tax, with a location's own categories counted in the template account they sit under.</summary>
    private static Dictionary<string, decimal> Totals(CompanyData data, IEnumerable<Transaction> records)
    {
        var totals = new Dictionary<string, decimal>();
        foreach (var record in records)
        {
            if (AccountOf(data, record) is not { } account)
                continue;
            totals[account] = totals.GetValueOrDefault(account) + record.Total - record.TaxAmount;
        }
        return totals;
    }

    public static string? AccountOf(CompanyData data, Transaction record)
    {
        var productId = record.LineItems.FirstOrDefault()?.ProductId;
        var category = productId == null ? null : data.GetCategory(data.GetProduct(productId)?.CategoryId ?? string.Empty);
        while (category is { FranchiseAccount: null, ParentId: { } parent })
            category = data.GetCategory(parent);
        return category?.FranchiseAccount;
    }

    private static bool Within(DateTime date, DateTime from, DateTime to) => date.Date >= from && date.Date <= to;
}
