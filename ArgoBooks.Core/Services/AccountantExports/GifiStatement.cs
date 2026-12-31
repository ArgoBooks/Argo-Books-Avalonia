namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>One GIFI item and its amount in whole dollars, signed the way RC4088 reports it.</summary>
public sealed record GifiLine(string Code, long Amount);

/// <summary>A year's balance sheet and income statement as GIFI items in whole dollars, with the totals CRA's guide RC4088 requires.</summary>
public sealed class GifiStatement
{
    private GifiStatement(IReadOnlyList<GifiLine> lines, IReadOnlyDictionary<string, string> codeByAccount)
    {
        Lines = lines;
        CodeByAccount = codeByAccount;
    }

    /// <summary>Every item the file carries, in code order, the required totals included.</summary>
    public IReadOnlyList<GifiLine> Lines { get; }

    /// <summary>The code each account was reported under, keyed by the account's key.</summary>
    public IReadOnlyDictionary<string, string> CodeByAccount { get; }

    public long TotalAssets => AmountOf(GifiCodes.TotalAssets);
    public long TotalLiabilities => AmountOf(GifiCodes.TotalLiabilities);
    public long TotalEquity => AmountOf(GifiCodes.TotalShareholderEquity);
    public long TotalRevenue => AmountOf(GifiCodes.TotalRevenue);
    public long TotalExpenses => AmountOf(GifiCodes.TotalExpenses);
    public long NetIncome => AmountOf(GifiCodes.NetIncomeAfterTaxes);

    public long AmountOf(string code) => Lines.FirstOrDefault(l => l.Code == code)?.Amount ?? 0;

    /// <summary>The code an account is reported under: the owner's pick when it is on the same statement as the account, otherwise the default.</summary>
    public static string CodeFor(BookAccount account, IReadOnlyDictionary<string, string>? chosen)
    {
        if (chosen != null && chosen.TryGetValue(account.Key, out var code)
                           && GifiCodes.Find(code) is { } picked
                           && picked.IsBalanceSheet == GifiCodes.IsBalanceSheet(account.Kind))
            return code;
        return GifiDefaults.CodeFor(account);
    }

    public static GifiStatement Build(IReadOnlyList<BookAccount> accounts, IReadOnlyDictionary<string, string>? chosen = null)
    {
        var codeByAccount = accounts.ToDictionary(a => a.Key, a => CodeFor(a, chosen));
        var amounts = new Dictionary<string, decimal>();
        void Add(string code, decimal amount) => amounts[code] = amounts.GetValueOrDefault(code) + amount;

        decimal netIncome = 0m;
        foreach (var account in accounts)
        {
            var code = codeByAccount[account.Key];
            var side = GifiCodes.SideOf(code);
            Add(code, GifiCodes.IsCreditSide(side) ? -account.Balance : account.Balance);
            if (!GifiCodes.IsBalanceSheet(account.Kind))
                netIncome -= account.Balance;
        }

        // The balance sheet is at the year's end, after the year's profit has gone into retained earnings.
        Add(GifiCodes.RetainedEarnings, netIncome);
        MoveNegative(amounts, ["1000", "1001", "1002", "1003", "1004", "1005", "1006", "1007"], _ => GifiCodes.BankOverdraft);
        MoveNegative(amounts, ["2780", "2781", "2782", "2783"], code => "130" + code[3]);

        var rounded = amounts
            .Select(a => (a.Key, Amount: (long)Math.Round(a.Value, 0, MidpointRounding.AwayFromZero)))
            .Where(a => a.Amount != 0)
            .ToDictionary(a => a.Key, a => a.Amount);

        long Sum(params GifiSide[] sides) => rounded.Where(a => sides.Contains(GifiCodes.SideOf(a.Key))).Sum(a => a.Value);

        // Rounding each item to dollars leaves the sides a dollar or two apart, which retained earnings takes up so the balance sheet balances.
        var assets = Sum(GifiSide.Asset);
        var liabilities = Sum(GifiSide.Liability);
        var roundingGap = assets - liabilities - Sum(GifiSide.Equity);
        if (roundingGap != 0)
            rounded[GifiCodes.RetainedEarnings] = rounded.GetValueOrDefault(GifiCodes.RetainedEarnings) + roundingGap;
        if (rounded.GetValueOrDefault(GifiCodes.RetainedEarnings) == 0)
            rounded.Remove(GifiCodes.RetainedEarnings);
        var equity = Sum(GifiSide.Equity);

        var revenue = Sum(GifiSide.Revenue);
        var expenses = Sum(GifiSide.CostOfSales, GifiSide.Expense);
        var afterTaxes = revenue - expenses + Sum(GifiSide.ExtraordinaryItem) - Sum(GifiSide.IncomeTax);
        var retainedEnd = rounded.GetValueOrDefault(GifiCodes.RetainedEarnings);

        var lines = rounded.Select(a => new GifiLine(a.Key, a.Value)).ToList();
        lines.Add(new GifiLine(GifiCodes.TotalAssets, assets));
        lines.Add(new GifiLine(GifiCodes.TotalLiabilities, liabilities));
        lines.Add(new GifiLine(GifiCodes.TotalShareholderEquity, equity));
        lines.Add(new GifiLine(GifiCodes.RetainedEarningsStart, retainedEnd - afterTaxes));
        lines.Add(new GifiLine(GifiCodes.NetIncomeForRetainedEarnings, afterTaxes));
        lines.Add(new GifiLine(GifiCodes.RetainedEarningsEnd, retainedEnd));
        lines.Add(new GifiLine(GifiCodes.TotalRevenue, revenue));
        lines.Add(new GifiLine(GifiCodes.TotalExpenses, expenses));
        lines.Add(new GifiLine(GifiCodes.NetIncomeAfterTaxes, afterTaxes));
        return new GifiStatement(lines.OrderBy(l => l.Code, StringComparer.Ordinal).ToList(), codeByAccount);
    }

    /// <summary>Moves an amount below zero to the matching item on the other side, such as an overdrawn bank account to bank overdraft.</summary>
    private static void MoveNegative(Dictionary<string, decimal> amounts, string[] codes, Func<string, string> otherSide)
    {
        foreach (var code in codes)
        {
            if (amounts.GetValueOrDefault(code) >= 0)
                continue;
            var target = otherSide(code);
            amounts[target] = amounts.GetValueOrDefault(target) - amounts[code];
            amounts.Remove(code);
        }
    }
}
