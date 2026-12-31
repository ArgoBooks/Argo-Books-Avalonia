using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>Where a GIFI code sits on the statements, which decides the sign its amount is reported with.</summary>
public enum GifiSide
{
    Asset,
    Liability,
    Equity,
    Revenue,
    CostOfSales,
    Expense,
    ExtraordinaryItem,
    IncomeTax
}

/// <summary>One item of CRA's General Index of Financial Information, with its official English and French names.</summary>
public sealed record GifiCode(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("en")] string EnglishName,
    [property: JsonPropertyName("fr")] string FrenchName)
{
    public GifiSide Side => GifiCodes.SideOf(Code);

    public bool IsBalanceSheet => GifiCodes.IsBalanceSheet(Side);

    public string NameIn(bool french) => french ? FrenchName : EnglishName;
}

/// <summary>The GIFI items from CRA's guide RC4088 that an account can go under, without the totals and schedules the export works out itself.</summary>
public static class GifiCodes
{
    private const string ResourceName = "ArgoBooks.Core.Resources.AccountantExports.gifi-codes.json";

    public const string RetainedEarnings = "3600";
    public const string BankOverdraft = "2600";
    public const string TotalAssets = "2599";
    public const string TotalLiabilities = "3499";
    public const string TotalShareholderEquity = "3620";
    public const string RetainedEarningsStart = "3660";
    public const string NetIncomeForRetainedEarnings = "3680";
    public const string RetainedEarningsEnd = "3849";
    public const string TotalRevenue = "8299";
    public const string TotalExpenses = "9368";
    public const string NetIncomeAfterTaxes = "9999";

    private static readonly Lazy<IReadOnlyList<GifiCode>> Codes = new(Load);
    private static readonly Lazy<Dictionary<string, GifiCode>> ByCode = new(() => Codes.Value.ToDictionary(c => c.Code));

    public static IReadOnlyList<GifiCode> All => Codes.Value;

    public static GifiCode? Find(string? code) => code != null ? ByCode.Value.GetValueOrDefault(code) : null;

    /// <summary>Which part of the statements a code belongs to, from the ranges RC4088 lists its items in.</summary>
    public static GifiSide SideOf(string code)
    {
        var number = int.Parse(code, System.Globalization.CultureInfo.InvariantCulture);
        return number switch
        {
            < 2600 => GifiSide.Asset,
            < 3500 => GifiSide.Liability,
            < 3850 => GifiSide.Equity,
            < 8300 => GifiSide.Revenue,
            < 8520 => GifiSide.CostOfSales,
            < 9975 => GifiSide.Expense,
            < 9990 => GifiSide.ExtraordinaryItem,
            _ => GifiSide.IncomeTax
        };
    }

    public static bool IsBalanceSheet(GifiSide side) => side is GifiSide.Asset or GifiSide.Liability or GifiSide.Equity;

    /// <summary>Whether amounts under this code are reported as credits: liabilities, equity, revenue and gains.</summary>
    public static bool IsCreditSide(GifiSide side) => side is GifiSide.Liability or GifiSide.Equity or GifiSide.Revenue or GifiSide.ExtraordinaryItem;

    /// <summary>The codes an account of <paramref name="kind"/> can be reported under: a balance sheet account under any balance sheet item, an income or expense account under any income statement item.</summary>
    public static IEnumerable<GifiCode> ChoicesFor(BookAccountKind kind) =>
        All.Where(c => c.IsBalanceSheet == IsBalanceSheet(kind));

    public static bool IsBalanceSheet(BookAccountKind kind) => kind is BookAccountKind.Asset or BookAccountKind.Liability or BookAccountKind.Equity;

    private static IReadOnlyList<GifiCode> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException("The GIFI code list is missing from the app.");
        var file = JsonSerializer.Deserialize<CodeFile>(stream) ?? throw new InvalidOperationException("The GIFI code list could not be read.");
        return file.Codes;
    }

    private sealed record CodeFile([property: JsonPropertyName("codes")] List<GifiCode> Codes);
}
