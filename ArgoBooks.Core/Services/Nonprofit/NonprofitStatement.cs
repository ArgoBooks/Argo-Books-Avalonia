using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;

namespace ArgoBooks.Core.Services.Nonprofit;

public enum StatementRowKind
{
    Section,
    Line,
    Subtotal,
    Total,
    GrandTotal
}

public sealed record StatementRow(string Label, StatementRowKind Kind, decimal[] Values);

/// <summary>A nonprofit's year-end statement: revenue, expenses and the change in what each fund or class of net assets holds.</summary>
public sealed class NonprofitStatementTable
{
    public string Title { get; init; } = string.Empty;

    public string Period { get; init; } = string.Empty;

    public List<string> Columns { get; init; } = [];

    public List<StatementRow> Rows { get; } = [];
}

/// <summary>Builds the statement in the layout and wording the country's rules give, such as the restricted fund method's columns or the two classes of net assets.</summary>
public static class NonprofitStatement
{
    public static NonprofitStatementTable Build(CompanyData data, DateTime from, DateTime to, ITranslationProvider? t = null)
    {
        var ledger = new NonprofitLedger(data);
        var style = NonprofitCountries.For(data).Statement(t ?? DefaultTranslationProvider.Instance);
        return style.Layout switch
        {
            StatementLayout.ByNetAssetClass => ByNetAssetClass(ledger, from, to, style),
            StatementLayout.ByActivity => ByActivity(ledger, from, to, style),
            _ => ByFundKind(ledger, from, to, style)
        };
    }

    /// <summary>The analysis of expenses by nature and function ASU 2016-14 asks for: each expense category split between program services, management and general, and fundraising.</summary>
    public static NonprofitStatementTable ExpensesByFunction(CompanyData data, DateTime from, DateTime to, ITranslationProvider? t = null)
    {
        var ledger = new NonprofitLedger(data);
        var style = NonprofitCountries.For(data).Statement(t ?? DefaultTranslationProvider.Instance);
        var table = new NonprofitStatementTable
        {
            Title = "Statement of Functional Expenses",
            Period = PeriodText(from, to, style, data.Settings.Localization.DateFormat),
            Columns = ["Program services", "Management and general", "Fundraising", "Total expenses"]
        };
        var splits = data.Settings.Company.Nonprofit?.Functions ?? [];
        ExpenseFunctionSplit SplitOf(string? categoryId) => splits.FirstOrDefault(s => s.CategoryId == categoryId) ?? new ExpenseFunctionSplit();

        var expenses = data.Expenses.Where(e => NonprofitLedger.Within(e.Date, from, to)).ToList();
        var order = data.Categories.Where(c => c.Type == CategoryType.Expense).Select(c => c.Id).ToList();
        var lines = new List<(string Label, decimal[] Values)>();
        decimal eventCosts = 0;
        foreach (var group in expenses.GroupBy(e => ledger.CategoryOf(e)?.Id)
                     .OrderBy(g => order.IndexOf(g.Key ?? string.Empty) is var i && i < 0 ? int.MaxValue : i))
        {
            var amount = group.Sum(NonprofitLedger.AmountOf);
            var split = SplitOf(group.Key);
            if (split.IsEventDirectCost)
            {
                eventCosts += amount;
                continue;
            }
            var management = Math.Round(amount * split.ManagementPercent / 100m, 2, MidpointRounding.AwayFromZero);
            var fundraising = Math.Round(amount * split.FundraisingPercent / 100m, 2, MidpointRounding.AwayFromZero);
            lines.Add((data.GetCategory(group.Key ?? string.Empty)?.Name ?? style.OtherExpenses, [amount - management - fundraising, management, fundraising]));
        }

        var total = Add(table, lines, "Expenses", "Total expenses");
        if (eventCosts != 0)
        {
            table.Rows.Add(new StatementRow("Cost of direct benefits to donors, netted against event revenue", StatementRowKind.Line, [0, 0, 0, eventCosts]));
            table.Rows.Add(new StatementRow("Total expenses and cost of direct benefits to donors", StatementRowKind.GrandTotal,
                [.. WithTotal(total).Take(3), total.Sum() + eventCosts]));
        }
        return table;
    }

    public static string PeriodText(DateTime from, DateTime to, StatementStyle style, string? dateSetting = null)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        string Day(DateTime d) => style.NumericDates ? DateFormats.Format(d, dateSetting)
            : style.DayFirst ? d.ToString("d MMMM yyyy", culture) : d.ToString("MMMM d, yyyy", culture);
        return to.Date == from.Date.AddYears(1).AddDays(-1)
            ? string.Format(style.YearEnded, Day(to))
            : string.Format(style.PeriodFromTo, Day(from), Day(to));
    }

    private static NonprofitStatementTable ByFundKind(NonprofitLedger ledger, DateTime from, DateTime to, StatementStyle style)
    {
        var table = new NonprofitStatementTable
        {
            Title = style.Title,
            Period = PeriodText(from, to, style, ledger.Data.Settings.Localization.DateFormat),
            Columns = [.. style.Columns]
        };
        int Column(Fund? fund) => fund?.Kind switch { FundKind.Restricted => 1, FundKind.Endowment => 2, _ => 0 };

        var revenue = ByCategory(ledger, ledger.Data.Revenues.Where(r => NonprofitLedger.Within(r.Date, from, to)), Column, CategoryType.Revenue, style);
        var expenses = ByCategory(ledger, ledger.Data.Expenses.Where(e => NonprofitLedger.Within(e.Date, from, to)), Column, CategoryType.Expense, style);

        var totalRevenue = Add(table, revenue, style.Income, style.TotalIncome);
        var totalExpenses = Add(table, expenses, style.Expenses, style.TotalExpenses);
        var excess = Minus(totalRevenue, totalExpenses);
        table.Rows.Add(new StatementRow(style.Result, StatementRowKind.Total, WithTotal(excess)));
        var transfers = Transfers(ledger, from, to, Column);
        if (transfers.Any(v => v != 0))
            table.Rows.Add(new StatementRow(style.Transfers, StatementRowKind.Line, WithTotal(transfers)));
        Balances(table, ledger, from, to, style, Column, Plus(excess, transfers));
        return table;
    }

    /// <summary>The Charities SORP's activity basis: gifts and grants first among the income, and expenditure as raising funds and charitable activities, each with its share of the running costs.</summary>
    private static NonprofitStatementTable ByActivity(NonprofitLedger ledger, DateTime from, DateTime to, StatementStyle style)
    {
        var table = new NonprofitStatementTable
        {
            Title = style.Title,
            Period = PeriodText(from, to, style, ledger.Data.Settings.Localization.DateFormat),
            Columns = [.. style.Columns]
        };
        int Column(Fund? fund) => fund?.Kind switch { FundKind.Restricted => 1, FundKind.Endowment => 2, _ => 0 };

        var revenues = ledger.Data.Revenues.Where(r => NonprofitLedger.Within(r.Date, from, to)).ToList();
        var donations = new decimal[3];
        foreach (var revenue in revenues.Where(IsGiftOrGrant))
            donations[Column(ledger.FundOf(revenue))] += NonprofitLedger.AmountOf(revenue);
        var income = new List<(string Label, decimal[] Values)> { (style.Donations, donations) };
        income.AddRange(ByCategory(ledger, revenues.Where(r => !IsGiftOrGrant(r)), Column, CategoryType.Revenue, style));
        var totalIncome = Add(table, income, style.Income, style.TotalIncome);

        var splits = ledger.Data.Settings.Company.Nonprofit?.Functions ?? [];
        decimal[] program = new decimal[3], management = new decimal[3], fundraising = new decimal[3];
        foreach (var group in ledger.Data.Expenses.Where(e => NonprofitLedger.Within(e.Date, from, to))
                     .GroupBy(e => (Category: ledger.CategoryOf(e)?.Id, Column: Column(ledger.FundOf(e)))))
        {
            var amount = group.Sum(NonprofitLedger.AmountOf);
            var split = splits.FirstOrDefault(s => s.CategoryId == group.Key.Category) ?? new ExpenseFunctionSplit();
            var toManagement = Math.Round(amount * split.ManagementPercent / 100m, 2, MidpointRounding.AwayFromZero);
            var toFundraising = Math.Round(amount * split.FundraisingPercent / 100m, 2, MidpointRounding.AwayFromZero);
            management[group.Key.Column] += toManagement;
            fundraising[group.Key.Column] += toFundraising;
            program[group.Key.Column] += amount - toManagement - toFundraising;
        }
        // The SORP spreads support costs over the activities they serve, here in proportion to each activity's direct costs.
        var raising = new decimal[3];
        var charitable = new decimal[3];
        for (var c = 0; c < 3; c++)
        {
            var direct = program[c] + fundraising[c];
            var supportToRaising = direct == 0 ? 0 : Math.Round(management[c] * fundraising[c] / direct, 2, MidpointRounding.AwayFromZero);
            raising[c] = fundraising[c] + supportToRaising;
            charitable[c] = program[c] + management[c] - supportToRaising;
        }
        var totalExpenditure = Add(table, [(style.RaisingFunds, raising), (style.CharitableActivities, charitable)], style.Expenses, style.TotalExpenses);

        var net = Minus(totalIncome, totalExpenditure);
        table.Rows.Add(new StatementRow(style.Result, StatementRowKind.Total, WithTotal(net)));
        var transfers = Transfers(ledger, from, to, Column);
        if (transfers.Any(v => v != 0))
            table.Rows.Add(new StatementRow(style.Transfers, StatementRowKind.Line, WithTotal(transfers)));
        var movement = Plus(net, transfers);
        if (style.NetMovement != null)
            table.Rows.Add(new StatementRow(style.NetMovement, StatementRowKind.Total, WithTotal(movement)));
        Balances(table, ledger, from, to, style, Column, movement);
        return table;
    }

    private static bool IsGiftOrGrant(Models.Transactions.Revenue revenue) => revenue.Gift != null || revenue.GrantId != null;

    /// <summary>Each column's net of the transfers between funds in the period; a transfer within one column nets to nothing.</summary>
    private static decimal[] Transfers(NonprofitLedger ledger, DateTime from, DateTime to, Func<Fund?, int> column)
    {
        var sums = new decimal[3];
        foreach (var transfer in ledger.Books.Transfers.Where(t => NonprofitLedger.Within(t.Date, from, to)))
        {
            sums[column(ledger.Fund(transfer.FromFundId))] -= transfer.Amount;
            sums[column(ledger.Fund(transfer.ToFundId))] += transfer.Amount;
        }
        return sums;
    }

    private static void Balances(NonprofitStatementTable table, NonprofitLedger ledger, DateTime from, DateTime to, StatementStyle style,
        Func<Fund?, int> column, decimal[] movement)
    {
        var opening = new decimal[3];
        foreach (var fund in ledger.Books.Funds)
            opening[column(fund)] += ledger.Activity(fund, from, to).Opening;
        if (style.Reconciliation != null)
            table.Rows.Add(new StatementRow(style.Reconciliation, StatementRowKind.Section, []));
        table.Rows.Add(new StatementRow(style.Opening, StatementRowKind.Line, WithTotal(opening)));
        table.Rows.Add(new StatementRow(style.Closing, StatementRowKind.GrandTotal, WithTotal(Plus(opening, movement))));
    }

    private static NonprofitStatementTable ByNetAssetClass(NonprofitLedger ledger, DateTime from, DateTime to, StatementStyle style)
    {
        var table = new NonprofitStatementTable
        {
            Title = style.Title,
            Period = PeriodText(from, to, style, ledger.Data.Settings.Localization.DateFormat),
            Columns = [.. style.Columns]
        };
        int Column(Fund? fund) => fund?.Kind is FundKind.Restricted or FundKind.Endowment ? 1 : 0;
        var splits = ledger.Data.Settings.Company.Nonprofit?.Functions ?? [];
        ExpenseFunctionSplit SplitOf(Category? category) =>
            splits.FirstOrDefault(s => s.CategoryId == category?.Id) ?? new ExpenseFunctionSplit();

        var expenses = ledger.Data.Expenses.Where(e => NonprofitLedger.Within(e.Date, from, to)).ToList();
        var eventCosts = expenses.Where(e => SplitOf(ledger.CategoryOf(e)).IsEventDirectCost).Sum(NonprofitLedger.AmountOf);
        var operating = expenses.Where(e => !SplitOf(ledger.CategoryOf(e)).IsEventDirectCost).ToList();
        // A restriction that ends, or a board moving money across, releases net assets the same way spending does.
        var released = operating.Where(e => Column(ledger.FundOf(e)) == 1).Sum(NonprofitLedger.AmountOf)
                       - Transfers(ledger, from, to, Column)[1];

        var revenue = ByCategory(ledger, ledger.Data.Revenues.Where(r => NonprofitLedger.Within(r.Date, from, to)), Column, CategoryType.Revenue, style);
        if (eventCosts != 0)
            revenue.Add(("Less cost of direct benefits to donors", [-eventCosts, 0, 0]));
        revenue.Add(("Net assets released from restrictions", [released, -released, 0]));
        var totalRevenue = Add(table, revenue, "Revenue, gains and other support", "Total revenue, gains and other support");

        decimal program = 0, management = 0, fundraising = 0;
        foreach (var group in operating.GroupBy(e => ledger.CategoryOf(e)?.Id))
        {
            var amount = group.Sum(NonprofitLedger.AmountOf);
            var split = SplitOf(ledger.Data.GetCategory(group.Key ?? string.Empty));
            var toManagement = Math.Round(amount * split.ManagementPercent / 100m, 2, MidpointRounding.AwayFromZero);
            var toFundraising = Math.Round(amount * split.FundraisingPercent / 100m, 2, MidpointRounding.AwayFromZero);
            management += toManagement;
            fundraising += toFundraising;
            program += amount - toManagement - toFundraising;
        }
        var totalExpenses = Add(table,
        [
            ("Program services", [program, 0, 0]),
            ("Management and general", [management, 0, 0]),
            ("Fundraising", [fundraising, 0, 0])
        ], "Expenses", "Total expenses");

        var change = Minus(totalRevenue, totalExpenses);
        table.Rows.Add(new StatementRow("Change in net assets", StatementRowKind.Total, WithTotal(change)));
        var opening = new decimal[3];
        foreach (var fund in ledger.Books.Funds)
            opening[Column(fund)] += ledger.Activity(fund, from, to).Opening;
        table.Rows.Add(new StatementRow("Net assets, beginning of year", StatementRowKind.Line, WithTotal(opening)));
        table.Rows.Add(new StatementRow("Net assets, end of year", StatementRowKind.GrandTotal, WithTotal(Plus(opening, change))));

        // The sums run over three places like the other layouts; the US statement has two classes, so the unused third is dropped.
        for (var i = 0; i < table.Rows.Count; i++)
        {
            if (table.Rows[i].Values is { Length: 4 } v)
                table.Rows[i] = table.Rows[i] with { Values = [v[0], v[1], v[3]] };
        }
        return table;
    }

    /// <summary>Each category's amounts by column, in the order the categories are listed in the company.</summary>
    private static List<(string Label, decimal[] Values)> ByCategory(NonprofitLedger ledger, IEnumerable<Models.Transactions.Transaction> records,
        Func<Fund?, int> column, CategoryType type, StatementStyle style)
    {
        var sums = new Dictionary<string, decimal[]>();
        foreach (var record in records)
        {
            var key = ledger.CategoryOf(record)?.Id ?? string.Empty;
            if (!sums.TryGetValue(key, out var values))
                sums[key] = values = new decimal[3];
            values[column(ledger.FundOf(record))] += NonprofitLedger.AmountOf(record);
        }

        var order = ledger.Data.Categories.Where(c => c.Type == type).Select(c => c.Id).ToList();
        return sums.OrderBy(s => order.IndexOf(s.Key) is var i && i < 0 ? int.MaxValue : i)
            .Select(s => (ledger.Data.GetCategory(s.Key)?.Name ?? (type == CategoryType.Revenue ? style.OtherIncome : style.OtherExpenses), s.Value))
            .ToList();
    }

    private static decimal[] Add(NonprofitStatementTable table, List<(string Label, decimal[] Values)> lines, string section, string total)
    {
        table.Rows.Add(new StatementRow(section, StatementRowKind.Section, []));
        var sum = new decimal[3];
        foreach (var (label, values) in lines)
        {
            table.Rows.Add(new StatementRow(label, StatementRowKind.Line, WithTotal(values)));
            sum = Plus(sum, values);
        }
        table.Rows.Add(new StatementRow(total, StatementRowKind.Subtotal, WithTotal(sum)));
        return sum;
    }

    private static decimal[] WithTotal(decimal[] values) => [.. values.Take(3), values.Take(3).Sum()];

    private static decimal[] Plus(decimal[] a, decimal[] b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];

    private static decimal[] Minus(decimal[] a, decimal[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
}
