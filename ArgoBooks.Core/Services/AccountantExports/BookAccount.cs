namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>Which part of the statements an account belongs to.</summary>
public enum BookAccountKind
{
    Asset,
    Liability,
    Equity,
    Revenue,
    CostOfSales,
    Expense
}

/// <summary>One line of the trial balance, keyed so a renamed category keeps its code, with a debit balance positive.</summary>
public sealed record BookAccount(string Key, string Name, BookAccountKind Kind, decimal Balance)
{
    /// <summary>Whether <see cref="Name"/> is the owner's own category name rather than one of the app's fixed account names.</summary>
    public bool IsCategory => Key.StartsWith(BookAccountKeys.RevenuePrefix, StringComparison.Ordinal)
                              || Key.StartsWith(BookAccountKeys.ExpensePrefix, StringComparison.Ordinal);
}

/// <summary>The keys of the fixed accounts, and of the accounts made from the owner's categories.</summary>
public static class BookAccountKeys
{
    public const string Cash = "cash";
    public const string Receivables = "receivables";
    public const string Inventory = "inventory";
    public const string FixedAssets = "fixed-assets";
    public const string AccumulatedDepreciation = "accumulated-depreciation";
    public const string Payables = "payables";
    public const string SalesTaxOwed = "sales-tax-owed";
    public const string UnregisteredTax = "unregistered-tax";
    public const string SecurityDeposits = "security-deposits";
    public const string PayrollOwing = "payroll-owing";
    public const string TdsOwed = "tds-owed";
    public const string TcsOwed = "tcs-owed";
    public const string Loans = "loans";
    public const string OpeningBalance = "opening-balance";
    public const string OwnerContributions = "owner-contributions";
    public const string OwnerDraws = "owner-draws";
    public const string OwnersEquity = "owners-equity";
    public const string RetainedEarnings = "retained-earnings";
    public const string Refunds = "refunds";
    public const string SalesTaxKept = "sales-tax-kept";
    public const string CostOfGoodsSold = "cost-of-goods-sold";
    public const string Wages = "wages";
    public const string EmployerContributions = "employer-contributions";
    public const string Depreciation = "depreciation";
    public const string BadDebts = "bad-debts";
    public const string AssetDisposals = "asset-disposals";

    public const string RevenuePrefix = "revenue:";
    public const string ExpensePrefix = "expense:";

    /// <summary>The account for a revenue category; an empty id is the sales with no category.</summary>
    public static string Revenue(string categoryId) => RevenuePrefix + categoryId;

    /// <summary>The account for an expense category; an empty id is the expenses with no category.</summary>
    public static string Expense(string categoryId) => ExpensePrefix + categoryId;
}
