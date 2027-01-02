using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>One answer of the Annual Information Statement's income, expenses and balance sheet questions.</summary>
/// <param name="Letter">The letter the ACNC's guide gives it, such as "b".</param>
/// <param name="Sum">For a line the Charity Portal adds up itself, the letters it adds, with a leading minus for one it takes away.</param>
public sealed record AisQuestion(string Letter, string Label, string[]? Sum = null)
{
    public bool IsTotal => Sum != null;
}

/// <summary>One year's Annual Information Statement: its questions in order and when it is due, so a new year is one new entry.</summary>
/// <param name="Year">The AIS year, which is the calendar year its reporting period ends in.</param>
/// <param name="Extended">Due dates the Commissioner extended, by the last day of the reporting period.</param>
public sealed record AisForm(int Year, IReadOnlyList<AisQuestion> Questions, IReadOnlyDictionary<DateTime, DateTime> Extended)
{
    /// <summary>An AIS is due within six months of the end of the reporting period, as the ACNC's due dates page says.</summary>
    public const int DueMonths = 6;

    /// <summary>The 2026 AIS Guide, "Income, expenses and balance sheet (small charities)", question 16, in the ACNC's words.</summary>
    private static readonly AisForm Ais2026 = new(2026,
    [
        new("a", "Revenue from government (including grants)"),
        new("b", "Donations and bequests"),
        new("c", "Revenue from providing goods or services"),
        new("d", "Revenue from investments"),
        new("e", "Other revenue/receipts"),
        new("f", "Total revenue/receipts (a+b+c+d+e)", ["a", "b", "c", "d", "e"]),
        new("g", "Other income (for example, gains)"),
        new("h", "Total income/receipts (f+g)", ["f", "g"]),
        new("i", "Employee expenses/payments"),
        new("k", "Grants and donations made for use in Australia"),
        new("l", "Grants and donations made for use outside Australia"),
        new("m", "Other expenses/payments"),
        new("n", "Total expenses/payments (i+k+l+m)", ["i", "k", "l", "m"]),
        new("o", "Net surplus/(deficit) (h-n)", ["h", "-n"]),
        new("v", "Total assets"),
        new("aa", "Total liabilities"),
        new("ab", "Net assets/liabilities (v-aa)", ["v", "-aa"]),
    ],
        // The ACNC's due dates page: the Commissioner extended the 2026 AIS for a 1 July to 30 June year to 31 January 2027.
        new Dictionary<DateTime, DateTime> { [new DateTime(2026, 6, 30)] = new DateTime(2027, 1, 31) });

    private static readonly AisForm[] ByYear = [Ais2026];

    /// <summary>The AIS for the reporting period ending in <paramref name="year"/>, or the nearest year's read so far.</summary>
    public static AisForm For(int year) => ByYear.LastOrDefault(f => f.Year <= year) ?? ByYear[0];

    /// <summary>When the AIS for a reporting period ending on <paramref name="end"/> is due: the last day of the sixth month after it, or the extended day.</summary>
    public DateTime DueAfter(DateTime end)
    {
        if (Year == end.Year && Extended.TryGetValue(end.Date, out var extended))
            return extended;
        var month = end.Date.AddMonths(DueMonths);
        return new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);
    }
}

/// <summary>One line's figure: the amount in the books, the whole dollars the portal takes, and the categories it came from.</summary>
public sealed record AisAnswer(AisQuestion Question, decimal Books, long Dollars, IReadOnlyList<string> From);

/// <summary>What a charity enters in the Annual Information Statement for one reporting year.</summary>
public sealed record AisFigures(string Organization, string? Abn, DateTime From, DateTime To, DateTime DueDate, IReadOnlyList<AisAnswer> Answers)
{
    public AisAnswer this[string letter] => Answers.Single(a => a.Question.Letter == letter);

    /// <summary>The ACNC's size: small under $500,000 of revenue, medium under $3 million, large from then on.</summary>
    public string Size => this["f"].Books switch
    {
        < 500_000m => "Small",
        < 3_000_000m => "Medium",
        _ => "Large"
    };
}

/// <summary>Works out a charity's Annual Information Statement figures from its books, with each revenue and expense put on the line the ACNC's guide describes.</summary>
public static partial class AustralianAis
{
    /// <summary>The tag on a customer that marks a government body, whose grants and payments go in line a.</summary>
    public const string GovernmentTag = "Government";

    /// <summary>When the AIS for the standard reporting year, ending on 30 June of <paramref name="year"/>, is due.</summary>
    public static DateTime DueDate(int year) => AisForm.For(year).DueAfter(new DateTime(year, 6, 30));

    /// <summary>The figures for the reporting year that ends in <paramref name="year"/>, which the ACNC calls that year's AIS.</summary>
    public static AisFigures For(CompanyData data, int year)
    {
        ArgumentNullException.ThrowIfNull(data);
        var (from, to) = FinancialYear.For(data).Ending(year);
        var form = AisForm.For(year);
        var ledger = new NonprofitLedger(data);
        var books = new Dictionary<string, decimal>();
        var sources = new Dictionary<string, SortedSet<string>>();
        void Add(string letter, decimal amount, string source)
        {
            books[letter] = books.GetValueOrDefault(letter) + amount;
            if (!sources.TryGetValue(letter, out var set))
                sources[letter] = set = new SortedSet<string>(StringComparer.CurrentCulture);
            set.Add(source);
        }

        foreach (var revenue in data.Revenues.Where(r => NonprofitLedger.Within(r.Date, from, to)))
        {
            var (letter, source) = RevenueLine(data, ledger, revenue);
            Add(letter, ledger.AmountOf(revenue), source);
        }
        var payroll = PayrollBooks.ExpenseIds(data);
        foreach (var expense in data.Expenses.Where(e => NonprofitLedger.Within(e.Date, from, to)))
        {
            var (letter, source) = ExpenseLine(data, ledger, expense, payroll);
            Add(letter, ledger.AmountOf(expense), source);
        }

        // Net assets are what the funds hold, so the balance sheet agrees with the funds page; the app's balance sheet gives what is owed.
        var sheet = new AccountingReportDataService(data, new ReportFilters { StartDate = from, EndDate = to }).BalanceSheetFiguresIn(ledger.Currency);
        var owed = sheet == null ? 0 : sheet.TaxOwed + sheet.OtherOwed + sheet.Loans;
        var held = ledger.Books.Funds.Count > 0 ? ledger.Books.Funds.Sum(f => ledger.Activity(f, from, to).Closing) : sheet?.NetAssets ?? 0;
        Add("v", held + owed, ledger.Books.Funds.Count > 0 ? "Fund balances" : "Balance sheet");
        if (owed != 0)
        {
            Add("v", 0, "What is owed");
            Add("aa", owed, "Bills, tax and loans owed");
        }

        var dollars = new Dictionary<string, long>();
        var answers = new List<AisAnswer>();
        foreach (var question in form.Questions)
        {
            long whole;
            decimal exact;
            if (question.Sum is { } parts)
            {
                // The portal adds up the whole-dollar answers itself, so a total is the sum of the rounded parts.
                whole = parts.Sum(p => p.StartsWith('-') ? -dollars.GetValueOrDefault(p[1..]) : dollars.GetValueOrDefault(p));
                exact = parts.Sum(p => p.StartsWith('-') ? -Exact(answers, p[1..]) : Exact(answers, p));
            }
            else
            {
                exact = books.GetValueOrDefault(question.Letter);
                whole = (long)Math.Round(exact, 0, MidpointRounding.AwayFromZero);
            }
            dollars[question.Letter] = whole;
            answers.Add(new AisAnswer(question, exact, whole, sources.TryGetValue(question.Letter, out var named) ? [.. named] : []));
        }

        var setup = data.Settings.Company.Nonprofit;
        var abn = setup?.RegistrationNumber is { Length: > 0 } number ? AustraliaNonprofitRules.FormatAbn(number) : null;
        return new AisFigures(ReceiptIssuer.From(data.Settings, null).Name, abn, from, to, form.DueAfter(to), answers);
    }

    private static decimal Exact(List<AisAnswer> answers, string letter) => answers.FirstOrDefault(a => a.Question.Letter == letter)?.Books ?? 0;

    /// <summary>The line a revenue goes on: government money first, then gifts, tickets and everything else by the guide's descriptions.</summary>
    public static (string Letter, string Source) RevenueLine(CompanyData data, NonprofitLedger ledger, Revenue revenue)
    {
        var category = ledger.CategoryOf(revenue)?.Name;
        var grant = ledger.Grant(revenue.GrantId);
        var payer = data.GetCustomer(grant?.FunderId ?? revenue.CustomerId ?? string.Empty);
        if (payer?.Tags.Any(t => string.Equals(t.Trim(), GovernmentTag, StringComparison.OrdinalIgnoreCase)) == true)
            return ("a", category ?? payer.Name);
        // A ticket or a winning bid is a sale, not a donation, even where part of it is deductible.
        if (revenue.Gift != null)
            return revenue.Gift.AdvantageAmount > 0 ? ("c", category ?? "Fund-raising tickets and auctions") : ("b", category ?? "Donations");
        // A grant from a funder that isn't a government body, with no service to provide in return, counts as a donation.
        if (grant != null)
            return ("b", category ?? grant.Name);
        if (category == null)
            return ("e", "Revenue with no category");
        if (InvestmentWords().IsMatch(category))
            return ("d", category);
        if (GainWords().IsMatch(category))
            return ("g", category);
        return GiftWords().IsMatch(category) ? ("b", category) : ("c", category);
    }

    /// <summary>The line an expense goes on: pay runs and wages, grants made in or outside Australia, and everything else.</summary>
    public static (string Letter, string Source) ExpenseLine(CompanyData data, NonprofitLedger ledger, Expense expense, HashSet<string> payroll)
    {
        var category = ledger.CategoryOf(expense)?.Name;
        if (payroll.Contains(expense.Id))
            return ("i", category ?? "Pay runs");
        if (category == null)
            return ("m", "Expenses with no category");
        if (WageWords().IsMatch(category))
            return ("i", category);
        if (GrantWords().IsMatch(category))
        {
            var country = data.GetSupplier(expense.SupplierId ?? string.Empty)?.Address.Country;
            var abroad = OverseasWords().IsMatch(category) || !string.IsNullOrWhiteSpace(country) && Countries.Find(country)?.Code is { } code && code != "AU";
            return (abroad ? "l" : "k", category);
        }
        return ("m", category);
    }

    [GeneratedRegex(@"\b(interest|dividends?|distributions?|investments?|term deposits?|franking)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InvestmentWords();

    [GeneratedRegex(@"\b(gains?|sale of (assets?|equipment|vehicles?|property))\b", RegexOptions.IgnoreCase)]
    private static partial Regex GainWords();

    [GeneratedRegex(@"\b(donations?|gifts?|bequests?|legac(y|ies)|appeals?|collections?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GiftWords();

    [GeneratedRegex(@"\b(wages?|salar(y|ies)|superannuation|payroll|staff costs?|employees?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WageWords();

    [GeneratedRegex(@"\b(grants?|donations?|scholarships?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GrantWords();

    [GeneratedRegex(@"\b(overseas|outside australia|international|abroad)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OverseasWords();
}
