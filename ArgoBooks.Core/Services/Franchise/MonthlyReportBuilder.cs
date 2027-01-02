using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Builds a location's monthly report from its books, by the template's accounts.</summary>
public static class MonthlyReportBuilder
{
    /// <summary>The month's report at the location's current template and agreement.</summary>
    public static MonthlyReport Build(CompanyData data, FranchiseLink link, DateTime month) =>
        Build(data, link, link.TermsFor(link.Template.Version), month);

    /// <summary>The month's report at the given template version and agreement, as it would have been sent under them.</summary>
    public static MonthlyReport Build(CompanyData data, FranchiseLink link, FranchiseTerms terms, DateTime month)
    {
        var from = new DateTime(month.Year, month.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var template = terms.Template;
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
        var counted = template.Accounts.Where(a => a.Kind == FranchiseAccountKind.Sales && a.CountsTowardGrossSales).Select(a => a.Number).ToHashSet();
        report.Refunds = Math.Round(data.Payments.Where(p => p.IsRefund && Within(p.Date, from, to)).Sum(p => CountedRefund(data, p, counted)), 2);

        RoyaltyCalculator.Work(report, template, terms.Agreement);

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

    /// <summary>The categories whose sales in the month sit outside every one of the template's accounts, so they would be left out of gross sales without a word.</summary>
    public static List<string> UnmappedSales(CompanyData data, FranchiseLink link, DateTime month)
    {
        var from = new DateTime(month.Year, month.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var accounts = link.Template.Accounts.Where(a => a.Kind == FranchiseAccountKind.Sales).Select(a => a.Number).ToHashSet();
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var revenue in data.Revenues.Where(r => Within(r.Date, from, to)))
        {
            foreach (var (line, account, amount) in Shares(data, revenue))
            {
                if (amount == 0m || account != null && accounts.Contains(account))
                    continue;
                var category = line?.ProductId is { } productId && data.GetProduct(productId)?.CategoryId is { } categoryId ? data.GetCategory(categoryId) : null;
                names.Add(category?.Name is { Length: > 0 } name ? name : "No category");
            }
        }
        return [.. names];
    }

    /// <summary>Each account's total before tax, with every line in the account of its own product and a location's own categories counted in the template account they sit under.</summary>
    private static Dictionary<string, decimal> Totals(CompanyData data, IEnumerable<Transaction> records)
    {
        var totals = new Dictionary<string, decimal>();
        foreach (var record in records)
        {
            foreach (var (_, account, amount) in Shares(data, record))
            {
                if (account != null)
                    totals[account] = totals.GetValueOrDefault(account) + amount;
            }
        }
        foreach (var account in totals.Keys.ToList())
            totals[account] = Math.Round(totals[account], 2);
        return totals;
    }

    /// <summary>A record's amount before tax shared across its lines by each line's subtotal, the way the accounting reports split it, with each line's template account.</summary>
    private static IEnumerable<(Models.Common.LineItem? Line, string? Account, decimal Amount)> Shares(CompanyData data, Transaction record)
    {
        var beforeTax = record.Total - record.TaxAmount;
        var allocation = LineAllocation.Allocate(record.LineItems, beforeTax);
        if (!allocation.IsSplit)
        {
            var first = record.LineItems.FirstOrDefault();
            yield return (first, AccountOfLine(data, first), beforeTax);
            yield break;
        }
        foreach (var share in allocation.Shares)
            yield return (share.Line, AccountOfLine(data, share.Line), share.AmountUSD);
    }

    /// <summary>The part of a refund before tax that gave back sales counted toward gross sales, found through the account of the sale it refunds.</summary>
    private static decimal CountedRefund(CompanyData data, Payment refund, HashSet<string> counted)
    {
        var revenue = refund.RevenueId.Length > 0
            ? data.Revenues.FirstOrDefault(r => r.Id == refund.RevenueId)
            : refund.InvoiceId.Length > 0 ? data.Revenues.FirstOrDefault(r => r.InvoiceId == refund.InvoiceId) : null;
        if (revenue == null)
            return 0m;
        var revenueBeforeTax = revenue.Total - revenue.TaxAmount;
        if (revenueBeforeTax == 0m)
            return 0m;
        var given = Math.Abs(refund.Amount) * refund.RevenueShare;
        var beforeTax = refund.RefundTaxAmount is { } tax ? given - tax : revenue.Total == 0m ? given : given * revenueBeforeTax / revenue.Total;
        var countedShare = Shares(data, revenue).Where(s => s.Account != null && counted.Contains(s.Account)).Sum(s => s.Amount) / revenueBeforeTax;
        return beforeTax * countedShare;
    }

    /// <summary>The template account of the record's first line, for the one account a whole record is filed under.</summary>
    public static string? AccountOf(CompanyData data, Transaction record) => AccountOfLine(data, record.LineItems.FirstOrDefault());

    private static string? AccountOfLine(CompanyData data, Models.Common.LineItem? line)
    {
        var productId = line?.ProductId;
        var category = productId == null ? null : data.GetCategory(data.GetProduct(productId)?.CategoryId ?? string.Empty);
        while (category is { FranchiseAccount: null, ParentId: { } parent })
            category = data.GetCategory(parent);
        return category?.FranchiseAccount;
    }

    private static bool Within(DateTime date, DateTime from, DateTime to) => date.Date >= from && date.Date <= to;
}
