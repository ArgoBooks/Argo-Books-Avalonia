using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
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

/// <summary>Reads a nonprofit's revenue and expenses by the fund and grant each is tagged with, in the company's currency. Untagged money belongs to the general fund.</summary>
public sealed class NonprofitLedger(CompanyData data)
{
    public NonprofitBooks Books { get; } = data.Nonprofit ?? new NonprofitBooks();

    public CompanyData Data => data;

    /// <summary>The currency every amount the ledger gives is in.</summary>
    public string Currency { get; } = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "USD" : data.Settings.Localization.Currency;

    /// <summary>The unrestricted fund untagged money belongs to.</summary>
    public Fund? GeneralFund => Books.Funds.FirstOrDefault(f => f.Kind == FundKind.Unrestricted && !f.IsClosed)
                                ?? Books.Funds.FirstOrDefault(f => f.Kind == FundKind.Unrestricted);

    public Fund? FundOf(Transaction transaction) =>
        transaction.FundId is { } id ? Books.Funds.FirstOrDefault(f => f.Id == id) ?? GeneralFund : GeneralFund;

    public Fund? Fund(string? id) => Books.Funds.FirstOrDefault(f => f.Id == id);

    public Grant? Grant(string? id) => Books.Grants.FirstOrDefault(g => g.Id == id);

    /// <summary>
    /// A record's amount before tax, since a nonprofit's statement reports what it spent on goods and not the sales tax on them, in <paramref name="currency"/>:
    /// as entered when it is in that currency, otherwise its USD value at the record's date. Null while that day's rate is missing.
    /// </summary>
    public static decimal? InCurrency(Transaction transaction, string currency)
    {
        if (string.Equals(transaction.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase))
            return transaction.Total - transaction.TaxAmount;
        if (transaction.IsPendingConversion)
            return null;
        if (UsdConversion.IsUsd(currency))
            return transaction.EffectiveSubtotalUSD;
        return ExchangeRateService.Instance is { } rates && rates.TryConvertFromUSD(transaction.EffectiveSubtotalUSD, currency, transaction.Date, out var converted)
            ? converted
            : null;
    }

    /// <summary>A record's amount before tax in the company's currency, or null while the rate for its day is missing.</summary>
    public decimal? ValueOf(Transaction transaction) => InCurrency(transaction, Currency);

    /// <summary>A record's amount before tax in the company's currency, counting as nothing while the rate for its day is missing.</summary>
    public decimal AmountOf(Transaction transaction) => ValueOf(transaction) ?? 0;

    /// <summary>The share of a gift given back to the donor by a refund, a credit note or a return, from 0 to 1.</summary>
    public decimal RefundedShare(Revenue gift)
    {
        if (gift.Total == 0)
            return 0;
        decimal refunded;
        if (!string.IsNullOrEmpty(gift.InvoiceId))
            refunded = data.Payments.Where(p => p.IsRefund && p.InvoiceId == gift.InvoiceId).Sum(p => Math.Abs(p.Amount) * p.RevenueShare);
        else
            refunded = data.Returns.Where(r => r.OriginalTransactionId == gift.Id && r.Status != ReturnStatus.Rejected).Sum(r => r.NetRefund);
        return Math.Clamp(refunded / gift.Total, 0m, 1m);
    }

    /// <summary>Whether the donor has paid the gift in full, which a receipt or a Gift Aid claim needs.</summary>
    public static bool IsCollected(Revenue gift) => RevenueAggregator.IsCollected(gift);

    /// <summary>What the donor gave and kept given, in the company's currency: the gift less what was refunded, or null while the rate for its day is missing.</summary>
    public decimal? GiftValue(Revenue gift) => ValueOf(gift) is { } value ? Math.Round(value * (1 - RefundedShare(gift)), 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>What the donor gave and kept given, in the company's currency, counting as nothing while the rate is missing.</summary>
    public decimal GiftAmount(Revenue gift) => GiftValue(gift) ?? 0;

    /// <summary>What the donor received back for a gift, in the company's currency, since the gift card takes it in the gift's own currency.</summary>
    public decimal AdvantageOf(Revenue gift)
    {
        var advantage = gift.Gift?.AdvantageAmount ?? 0;
        var entered = gift.Total - gift.TaxAmount;
        if (advantage == 0 || entered == 0 || string.Equals(gift.OriginalCurrency, Currency, StringComparison.OrdinalIgnoreCase))
            return advantage;
        return Math.Round(advantage * AmountOf(gift) / entered, 2, MidpointRounding.AwayFromZero);
    }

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

    /// <summary>What came in, went out and moved between funds from one day to another, net.</summary>
    private decimal Net(Fund fund, DateTime from, DateTime to) =>
        Income(fund, from, to) - Spent(fund, from, to) + TransferredIn(fund, from, to) - TransferredOut(fund, from, to);

    /// <summary>The opening balance is what the fund held at the start of its opening day, so a period that starts on another day works out from it in either direction.</summary>
    public FundActivity Activity(Fund fund, DateTime from, DateTime to)
    {
        var opening = fund.OpeningBalance;
        if (from.Date > fund.OpeningDate.Date)
            opening += Net(fund, fund.OpeningDate, from.AddDays(-1));
        else if (from.Date < fund.OpeningDate.Date)
            opening -= Net(fund, from, fund.OpeningDate.AddDays(-1));
        return new FundActivity(fund, opening, Income(fund, from, to), Spent(fund, from, to), TransferredIn(fund, from, to), TransferredOut(fund, from, to));
    }

    /// <summary>What a fund holds at the end of a day, for checking a transfer out of it.</summary>
    public decimal BalanceOn(Fund fund, DateTime day) => Activity(fund, day, day).Closing;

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
