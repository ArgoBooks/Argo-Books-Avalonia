using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>A fund's balance at the start of a period, what came in and went out during it, what was moved in from or out to other funds, and its balance at the end.</summary>
public sealed record FundActivity(Fund Fund, decimal Opening, decimal Income, decimal Spent, decimal TransfersIn = 0, decimal TransfersOut = 0)
{
    public decimal Closing => Opening + Income - Spent + TransfersIn - TransfersOut;
}

/// <summary>One line of a grant's budget against what was spent on it in a reporting period and since the grant began.</summary>
public sealed record GrantBudgetFigure(string? CategoryId, string Label, decimal Budget, decimal InPeriod, decimal ToDate)
{
    public decimal Left => Budget - ToDate;

    /// <summary>The share of the budget spent so far, or null for spending outside the budget.</summary>
    public decimal? Used => Budget == 0 ? null : ToDate / Budget;
}

/// <summary>Reads a nonprofit's revenue and expenses by the fund and grant each is tagged with. Untagged money belongs to the general fund.</summary>
public sealed class NonprofitLedger(CompanyData data)
{
    public NonprofitBooks Books { get; } = data.Nonprofit ?? new NonprofitBooks();

    public CompanyData Data => data;

    /// <summary>The unrestricted fund untagged money belongs to.</summary>
    public Fund? GeneralFund => Books.Funds.FirstOrDefault(f => f.Kind == FundKind.Unrestricted && !f.IsClosed)
                                ?? Books.Funds.FirstOrDefault(f => f.Kind == FundKind.Unrestricted);

    public Fund? FundOf(Transaction transaction) =>
        transaction.FundId is { } id ? Books.Funds.FirstOrDefault(f => f.Id == id) ?? GeneralFund : GeneralFund;

    public Fund? Fund(string? id) => Books.Funds.FirstOrDefault(f => f.Id == id);

    public Grant? Grant(string? id) => Books.Grants.FirstOrDefault(g => g.Id == id);

    /// <summary>The amount before tax, since a nonprofit's statement reports what it spent on goods, not the sales tax on them.</summary>
    public static decimal AmountOf(Transaction transaction) => transaction.Total - transaction.TaxAmount;

    public Category? CategoryOf(Transaction transaction)
    {
        var productId = transaction.LineItems.FirstOrDefault()?.ProductId;
        var categoryId = productId == null ? null : data.GetProduct(productId)?.CategoryId;
        return categoryId == null ? null : data.GetCategory(categoryId);
    }

    public static bool Within(DateTime date, DateTime from, DateTime to) => date.Date >= from.Date && date.Date <= to.Date;

    public decimal Income(Fund fund, DateTime from, DateTime to) =>
        data.Revenues.Where(r => Within(r.Date, from, to) && FundOf(r) == fund).Sum(AmountOf);

    public decimal Spent(Fund fund, DateTime from, DateTime to) =>
        data.Expenses.Where(e => Within(e.Date, from, to) && FundOf(e) == fund).Sum(AmountOf);

    public decimal TransferredIn(Fund fund, DateTime from, DateTime to) =>
        Books.Transfers.Where(t => t.ToFundId == fund.Id && Within(t.Date, from, to)).Sum(t => t.Amount);

    public decimal TransferredOut(Fund fund, DateTime from, DateTime to) =>
        Books.Transfers.Where(t => t.FromFundId == fund.Id && Within(t.Date, from, to)).Sum(t => t.Amount);

    public FundActivity Activity(Fund fund, DateTime from, DateTime to)
    {
        var opening = fund.OpeningBalance;
        if (from.Date > fund.OpeningDate.Date)
        {
            var before = from.AddDays(-1);
            opening += Income(fund, fund.OpeningDate, before) - Spent(fund, fund.OpeningDate, before)
                       + TransferredIn(fund, fund.OpeningDate, before) - TransferredOut(fund, fund.OpeningDate, before);
        }
        return new FundActivity(fund, opening, Income(fund, from, to), Spent(fund, from, to), TransferredIn(fund, from, to), TransferredOut(fund, from, to));
    }

    /// <summary>What a fund holds at the end of a day, for checking a transfer out of it.</summary>
    public decimal BalanceOn(Fund fund, DateTime day) => Activity(fund, fund.OpeningDate, day).Closing;

    public IEnumerable<Revenue> PaymentsOf(Grant grant) => data.Revenues.Where(r => r.GrantId == grant.Id);

    public IEnumerable<Expense> SpendingOf(Grant grant) => data.Expenses.Where(e => e.GrantId == grant.Id);

    public decimal Received(Grant grant, DateTime to) => PaymentsOf(grant).Where(r => r.Date.Date <= to.Date).Sum(AmountOf);

    public decimal SpentOn(Grant grant, DateTime from, DateTime to) => SpendingOf(grant).Where(e => Within(e.Date, from, to)).Sum(AmountOf);

    /// <summary>Each budget line against the spending in its category, then any spending on the grant in a category the budget leaves out.</summary>
    public List<GrantBudgetFigure> BudgetAgainstActual(Grant grant, DateTime periodStart, DateTime periodEnd)
    {
        var spending = SpendingOf(grant).Where(e => e.Date.Date <= periodEnd.Date).ToList();
        decimal Sum(IEnumerable<Expense> expenses, DateTime from) => expenses.Where(e => e.Date.Date >= from.Date).Sum(AmountOf);

        var lines = new List<GrantBudgetFigure>();
        foreach (var line in grant.Budget)
        {
            var inCategory = spending.Where(e => CategoryOf(e)?.Id == line.CategoryId).ToList();
            lines.Add(new GrantBudgetFigure(line.CategoryId, data.GetCategory(line.CategoryId)?.Name ?? line.CategoryId, line.Amount,
                Sum(inCategory, periodStart), Sum(inCategory, grant.StartDate)));
        }

        var budgeted = grant.Budget.Select(b => b.CategoryId).ToHashSet();
        var outside = spending.Where(e => CategoryOf(e)?.Id is not { } id || !budgeted.Contains(id)).ToList();
        if (outside.Count > 0)
            lines.Add(new GrantBudgetFigure(null, "Not in the budget", 0, Sum(outside, periodStart), Sum(outside, grant.StartDate)));
        return lines;
    }
}
