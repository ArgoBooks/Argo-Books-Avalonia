using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>One line of the Statement of Cash Received and Cash Paid, worded as Form 4B asks for it and as the XRB's Table 1 prints it.</summary>
/// <param name="Sum">For a total, the keys it adds, with a leading minus for one it takes away.</param>
public sealed record CashLine(string Key, string FormLabel, string StatementLabel, string[]? Sum = null)
{
    public bool IsTotal => Sum != null;
}

public sealed record CashSection(string FormHeading, string StatementHeading, IReadOnlyList<CashLine> Lines);

/// <summary>One year's Form 4B financial boxes in the order the form gives them, so a new form is one new entry.</summary>
/// <param name="Year">The first year, by the calendar year its balance date falls in, the layout applies to.</param>
public sealed record AnnualReturnForm(int Year, IReadOnlyList<CashSection> Sections)
{
    public const string Bank = "bank";

    /// <summary>Form 4B, Annual return for a Tier 4 charitable entity (F v4), "Statement of Cash Received and Cash Paid", beside the Tier 4 (NFP) Standard's Table 1.</summary>
    private static readonly AnnualReturnForm Form4B = new(2025,
    [
        new("Cash received from operating activities", "Plus: Cash received from operating activities",
        [
            new("donations", "Donations, koha, bequests, and other fundraising", "Donations, koha, bequests, and other fundraising"),
            new("generalGrants", "General grants received", "General grants received"),
            new("serviceGrants", "Service delivery grants/contracts", "Service delivery grants/contracts"),
            new("membership", "Membership fees and subscriptions", "Membership fees or subscriptions"),
            new("sales", "Sale of goods and services (commercial activities)", "Sale of goods and services (commercial activities)"),
            new("interest", "Interest or dividends received", "Interest or dividends received"),
            new("otherReceived", "Other cash received", "Other cash received"),
            new("totalReceived", "Total cash received from operating activities", "Total cash received from operating activities",
                ["donations", "generalGrants", "serviceGrants", "membership", "sales", "interest", "otherReceived"]),
        ]),
        new("Cash paid for operating activities", "Less: Cash paid for operating activities",
        [
            new("fundraising", "Fundraising costs", "Fundraising costs"),
            new("employees", "Employee remuneration and other employee related costs", "Employee remuneration and other employee related costs"),
            new("volunteers", "Volunteer related costs", "Volunteer related costs"),
            new("saleCosts", "Costs related to the sale of goods or services (commercial activities)", "Costs related to sale of goods or services (commercial activities)"),
            new("delivery", "Other costs related to delivery of entity objectives", "Other costs related to delivery of entity objectives"),
            new("grantsPaid", "Grants and donations paid", "Grants and donations paid"),
            new("otherPaid", "Other cash paid", "Other cash paid"),
            new("totalPaid", "Total cash paid for operating activities", "Total cash paid for operating activities",
                ["fundraising", "employees", "volunteers", "saleCosts", "delivery", "grantsPaid", "otherPaid"]),
            new("gst", "Total GST paid or refunded in the financial year", "Total GST paid or refunded in the financial year"),
            new("operating", "Cash surplus (or deficit) from operating activities", "Cash surplus or (deficit) from operating activities", ["totalReceived", "-totalPaid"]),
        ]),
        new("Cash received from other activities", "Plus: Cash received from other activities",
        [
            new("saleInvestments", "Sale of investments", "Sale of investments"),
            new("saleAssets", "Sale of other assets", "Sale of other assets"),
            new("loansIn", "Cash received from loans and borrowings", "Cash received from loans and borrowings"),
            new("totalOtherReceived", "Total cash received from Other Activities", "Total cash received from other activities", ["saleInvestments", "saleAssets", "loansIn"]),
        ]),
        new("Cash paid for other activities", "Less: Cash paid for other activities",
        [
            new("buyInvestments", "Purchase of investments", "Purchase of investments"),
            new("buyAssets", "Purchase of other assets", "Purchase of other assets"),
            new("loansRepaid", "Repayment of loans and borrowings", "Repayment of loans and borrowings"),
            new("totalOtherPaid", "Total cash paid for other activities", "Total cash paid for other activities", ["buyInvestments", "buyAssets", "loansRepaid"]),
            new("other", "Cash surplus or (deficit) from other activities", "Cash surplus or (deficit) from other activities", ["totalOtherReceived", "-totalOtherPaid"]),
            new("incomeTax", "Income tax paid or refunded (if applicable)", "Income tax paid or refunded (if applicable)"),
            new("increase", "Increase or decrease in cash for the year", "Increase or (decrease) in cash for the financial year", ["operating", "other", "incomeTax"]),
        ]),
        new("Bank accounts and cash", "Closing balance",
        [
            new(Bank, "Bank accounts and cash", "Closing balance in bank account(s) and any cash on hand"),
        ]),
    ]);

    private static readonly AnnualReturnForm[] ByYear = [Form4B];

    public static AnnualReturnForm For(int year) => ByYear.LastOrDefault(f => f.Year <= year) ?? ByYear[0];

    public IEnumerable<CashLine> Lines => Sections.SelectMany(s => s.Lines);
}

/// <summary>One line's figures: this year and last year as the books have them, the whole dollars Form 4B takes, and the categories they came from.</summary>
public sealed record CashAnswer(CashLine Line, decimal Current, decimal Previous, long Dollars, IReadOnlyList<string> From);

/// <summary>A restricted fund with money left at the balance date, which the Tier 4 notes list as received with an expectation over its use.</summary>
public sealed record RestrictedBalance(string Fund, string? Purpose, decimal Received, decimal Spent, decimal Unspent);

/// <summary>What a New Zealand charity reports for one year: its Tier 4 cash statement and the Form 4B boxes.</summary>
public sealed record NewZealandReturnFigures(
    string Organization, string? CharitiesNumber, DateTime From, DateTime To, DateTime DueDate, decimal Opening, decimal PreviousOpening,
    AnnualReturnForm Form, IReadOnlyList<CashAnswer> Answers, IReadOnlyList<RestrictedBalance> Restricted, NewZealandFigures Figures)
{
    public CashAnswer this[string key] => Answers.Single(a => a.Line.Key == key);

    public decimal Closing => this[AnnualReturnForm.Bank].Current;

    public decimal PreviousClosing => this[AnnualReturnForm.Bank].Previous;

    /// <summary>True when operating payments are under the Tier 4 limit, so the cash statement is the performance report's main statement.</summary>
    public bool Tier4 => this["totalPaid"].Current < Figures.Tier4PaymentsUnder;

    /// <summary>True when operating receipts reach the fee limit, since loans and sales of assets are not income.</summary>
    public bool FeeDue => this["totalReceived"].Current >= Figures.FeeFreeIncomeUnder;
}

/// <summary>Works out the Tier 4 Statement of Cash Received and Cash Paid and the Form 4B figures from the books, each receipt and payment on the line Form 4B's help describes.</summary>
public static partial class NewZealandAnnualReturn
{
    /// <summary>When the annual return for the year with a 31 March balance date in <paramref name="year"/> is due: six months after it.</summary>
    public static DateTime DueDate(int year) => DueAfter(new DateTime(year, 3, 31));

    private static DateTime DueAfter(DateTime balanceDate)
    {
        var month = balanceDate.Date.AddMonths(NewZealandFigures.For(balanceDate).ReturnDueMonths);
        return new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);
    }

    public static NewZealandReturnFigures For(CompanyData data, int year)
    {
        ArgumentNullException.ThrowIfNull(data);
        var financialYear = FinancialYear.For(data);
        var (from, to) = financialYear.Ending(year);
        var (lastFrom, lastTo) = financialYear.Ending(year - 1);
        var form = AnnualReturnForm.For(year);
        var ledger = new NonprofitLedger(data);
        var current = Totals(data, ledger, from, to);
        var previous = Totals(data, ledger, lastFrom, lastTo);
        var opening = OpeningCash(data, ledger, from);
        var previousOpening = OpeningCash(data, ledger, lastFrom);

        var answers = new List<CashAnswer>();
        var dollars = new Dictionary<string, long>();
        var exact = new Dictionary<string, (decimal Current, decimal Previous)>();
        foreach (var line in form.Lines)
        {
            decimal now, then;
            long whole;
            if (line.Sum is { } parts)
            {
                now = parts.Sum(p => Signed(p, k => exact.GetValueOrDefault(k).Current));
                then = parts.Sum(p => Signed(p, k => exact.GetValueOrDefault(k).Previous));
                // Form 4B's help says to add up the boxes above, so a total is the sum of the whole-dollar parts.
                whole = parts.Sum(p => (long)Signed(p, k => dollars.GetValueOrDefault(k)));
            }
            else if (line.Key == AnnualReturnForm.Bank)
            {
                now = opening + exact.GetValueOrDefault("increase").Current;
                then = previousOpening + exact.GetValueOrDefault("increase").Previous;
                whole = (long)Math.Truncate(now);
            }
            else
            {
                now = current.Amounts.GetValueOrDefault(line.Key);
                then = previous.Amounts.GetValueOrDefault(line.Key);
                // Form 4B asks for whole dollars "by dropping off any cents".
                whole = (long)Math.Truncate(now);
            }
            exact[line.Key] = (now, then);
            dollars[line.Key] = whole;
            answers.Add(new CashAnswer(line, now, then, whole, current.Sources.TryGetValue(line.Key, out var named) ? [.. named] : []));
        }

        var restricted = ledger.Books.Funds.Where(f => f.Kind == FundKind.Restricted)
            .Select(f => (Fund: f, Activity: ledger.Activity(f, from, to)))
            .Where(f => f.Activity.Closing > 0)
            .Select(f => new RestrictedBalance(f.Fund.Name, f.Fund.Purpose, f.Activity.Income, f.Activity.Spent, f.Activity.Closing))
            .ToList();

        var setup = data.Settings.Company.Nonprofit;
        var charities = setup?.RegistrationNumber is { Length: > 0 } cc ? cc.Trim().ToUpperInvariant() : null;
        return new NewZealandReturnFigures(ReceiptIssuer.From(data.Settings, null).Name, charities, from, to, DueAfter(to), opening, previousOpening,
            form, answers, restricted, NewZealandFigures.For(to));
    }

    private static decimal Signed(string part, Func<string, decimal> value) => part.StartsWith('-') ? -value(part[1..]) : value(part);

    /// <summary>The money in the bank accounts and on hand at the start of the year: the balance sheet's cash the day before, less the gifts of goods it counts as paid sales.</summary>
    private static decimal OpeningCash(CompanyData data, NonprofitLedger ledger, DateTime from)
    {
        var balance = data.Settings.OpeningBalance;
        // The company's opening bank balance is the cash at the start of its day, so a year starting that day opens with it.
        if (balance != null && balance.Date.Date == from.Date)
            return DisplayCurrency.FromNative(balance.Amount, balance.Currency, ledger.Currency, balance.Date.Date) ?? 0;

        var dayBefore = from.Date.AddDays(-1);
        var sheet = new AccountingReportDataService(data, new ReportFilters { EndDate = dayBefore }).BalanceSheetFiguresIn(ledger.Currency);
        var counted = balance != null && balance.Date.Date <= dayBefore ? balance.Date.Date : DateTime.MinValue;
        var goods = data.Revenues
            .Where(r => r.Gift is { IsNonCash: true } && NonprofitLedger.IsCollected(r) && string.IsNullOrEmpty(r.InvoiceId) && NonprofitLedger.Within(r.Date, counted, dayBefore))
            .Sum(ledger.AmountOf);
        return (sheet?.Cash ?? 0) - goods;
    }

    private sealed record LineTotals(Dictionary<string, decimal> Amounts, Dictionary<string, SortedSet<string>> Sources);

    private static LineTotals Totals(CompanyData data, NonprofitLedger ledger, DateTime from, DateTime to)
    {
        var totals = new LineTotals([], []);
        void Add(string key, decimal amount, string source)
        {
            totals.Amounts[key] = totals.Amounts.GetValueOrDefault(key) + amount;
            if (!totals.Sources.TryGetValue(key, out var set))
                totals.Sources[key] = set = new SortedSet<string>(StringComparer.CurrentCulture);
            if (amount != 0)
                set.Add(source);
        }

        // A cash statement counts only money received and paid, so a gift of goods stays out whatever value it is recorded at.
        foreach (var revenue in data.Revenues.Where(r => NonprofitLedger.Within(r.Date, from, to) && NonprofitLedger.IsCollected(r) && r.Gift?.IsNonCash != true))
        {
            var (key, source) = ReceivedLine(ledger, revenue);
            Add(key, ledger.AmountOf(revenue), source);
        }
        var payroll = PayrollBooks.ExpenseIds(data);
        foreach (var expense in data.Expenses.Where(e => NonprofitLedger.Within(e.Date, from, to) && e.IsPaid))
        {
            var (key, source) = PaidLine(ledger, expense, payroll);
            Add(key, ledger.AmountOf(expense), source);
        }
        return totals;
    }

    /// <summary>The box cash received goes in: gifts and fundraising, grants by whether they pay for a service, then by the category's name.</summary>
    public static (string Key, string Source) ReceivedLine(NonprofitLedger ledger, Revenue revenue)
    {
        var category = ledger.CategoryOf(revenue)?.Name;
        if (revenue.Gift != null)
            return ("donations", category ?? "Donations");
        if (ledger.Grant(revenue.GrantId) is { } grant)
            return (ServiceWords().IsMatch(grant.Name) || category != null && ServiceWords().IsMatch(category) ? "serviceGrants" : "generalGrants", category ?? grant.Name);
        if (category == null)
            return ("otherReceived", "Receipts with no category");
        if (InterestWords().IsMatch(category))
            return ("interest", category);
        if (MembershipWords().IsMatch(category))
            return ("membership", category);
        if (InvestmentSaleWords().IsMatch(category))
            return ("saleInvestments", category);
        if (AssetSaleWords().IsMatch(category))
            return ("saleAssets", category);
        if (LoanWords().IsMatch(category))
            return ("loansIn", category);
        if (GrantWords().IsMatch(category))
            return (ServiceWords().IsMatch(category) ? "serviceGrants" : "generalGrants", category);
        return FundraisingWords().IsMatch(category) ? ("donations", category) : ("sales", category);
    }

    /// <summary>The box cash paid goes in: pay runs and wages, assets bought, then the category's name, with the charity's running costs as delivery costs.</summary>
    public static (string Key, string Source) PaidLine(NonprofitLedger ledger, Expense expense, HashSet<string> payroll)
    {
        var category = ledger.CategoryOf(expense);
        var name = category?.Name;
        if (payroll.Contains(expense.Id))
            return ("employees", name ?? "Pay runs");
        if (name == null)
            return ("otherPaid", "Payments with no category");
        if (WageWords().IsMatch(name))
            return ("employees", name);
        if (string.Equals(category!.PurchaseKind, "capital", StringComparison.OrdinalIgnoreCase) || AssetWords().IsMatch(name))
            return ("buyAssets", name);
        if (InvestmentBuyWords().IsMatch(name))
            return ("buyInvestments", name);
        if (LoanWords().IsMatch(name))
            return ("loansRepaid", name);
        if (VolunteerWords().IsMatch(name))
            return ("volunteers", name);
        if (FundraisingCostWords().IsMatch(name))
            return ("fundraising", name);
        if (StockWords().IsMatch(name))
            return ("saleCosts", name);
        return GrantsPaidWords().IsMatch(name) ? ("grantsPaid", name) : ("delivery", name);
    }

    [GeneratedRegex(@"\b(contracts?|service delivery|services? agreements?|purchase of services?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ServiceWords();

    [GeneratedRegex(@"\b(interest|dividends?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InterestWords();

    [GeneratedRegex(@"\b(membership|memberships|subscriptions?|subs)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MembershipWords();

    [GeneratedRegex(@"\bsale of (investments?|shares)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InvestmentSaleWords();

    [GeneratedRegex(@"\b(sale of (assets?|equipment|vehicles?|property)|asset sales?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AssetSaleWords();

    [GeneratedRegex(@"\b(loans?|borrowings?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LoanWords();

    [GeneratedRegex(@"\b(grants?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GrantWords();

    [GeneratedRegex(@"\b(donations?|koha|bequests?|fundrais\w*|appeals?|raffles?|tickets?|events?|gala|auctions?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FundraisingWords();

    [GeneratedRegex(@"\b(fundrais\w*|appeal costs?|events?|gala|raffles?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FundraisingCostWords();

    [GeneratedRegex(@"\b(grants?|donations?|koha|scholarships?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GrantsPaidWords();

    [GeneratedRegex(@"\b(wages?|salar(y|ies)|kiwisaver|payroll|staff costs?|employees?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WageWords();

    [GeneratedRegex(@"\b(capital|fixed assets?|equipment purchases?|vehicle purchases?|fit-?out)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AssetWords();

    [GeneratedRegex(@"\b(purchase of investments?|term deposits?|shares bought)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InvestmentBuyWords();

    [GeneratedRegex(@"\bvolunteers?\b", RegexOptions.IgnoreCase)]
    private static partial Regex VolunteerWords();

    [GeneratedRegex(@"\b(cost of (goods|sales)|stock for resale|goods for resale|merchandise)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StockWords();
}
