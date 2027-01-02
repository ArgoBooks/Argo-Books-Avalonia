using System.Globalization;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.ViewModels;

/// <summary>One plan's price as the upgrade window writes it, in the currency its checkout charges.</summary>
internal sealed record UpgradePlanPrice
{
    /// <summary>Every tax note the website sends beside a price, listed so the translation tool gives each one a translation.</summary>
    internal static readonly string[] ServerTaxNotes =
    [
        "VAT included", "GST included", "Tax included", "Consumption tax included",
        "VAT added at checkout", "GST added at checkout", "Tax added at checkout", "Sales tax added at checkout", "Consumption tax added at checkout",
    ];

    // The website says which currencies it writes as "19 zł", and this list stands in for a server that does not.
    private static readonly HashSet<string> SymbolAfterCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "CZK", "DKK", "HUF", "ISK", "NOK", "PLN", "RON", "SEK",
    };

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public string Currency { get; private init; } = "CAD";

    /// <summary>The symbol as the website writes it, which carries its own trailing space where one belongs, as in "CHF 12".</summary>
    public string Symbol { get; private init; } = "$";

    public bool SymbolAfter { get; private init; }

    /// <summary>The currency code written after a price, or empty when the symbol already names the currency.</summary>
    public string CodeLabel { get; private init; } = "CAD";

    /// <summary>False when the amounts are converted from the Canadian price, which Stripe then charges at its own rate.</summary>
    public bool Exact { get; init; } = true;

    public double Monthly { get; private init; }

    public double Yearly { get; private init; }

    public double YearlyPerMonth { get; private init; }

    public int PerMonthDecimals { get; private init; }

    /// <summary>What a year costs less than twelve months, which for an estimate is the website's own rounded figure.</summary>
    public double Savings { get; private init; }

    /// <summary>The website's English note beside an exact price, such as "VAT included", or null when it sends none.</summary>
    public string? TaxNote { get; private init; }

    public double CadMonthly { get; private init; }

    public double CadYearly { get; private init; }

    public bool IsComplete => !string.IsNullOrEmpty(Currency) && Monthly > 0 && Yearly > 0;

    private int CurrencyDecimals => CurrencyInfo.All.TryGetValue(Currency, out var info) ? info.DecimalPlaces : 2;

    /// <summary>Builds a price from what the server sent, working out anything an older server leaves out the way the website does.</summary>
    public static UpgradePlanPrice Create(string? currency, string? symbol, bool exact, double monthly, double yearly,
        double cadMonthly, double cadYearly, string? taxNote = null, bool? symbolAfter = null, string? codeLabel = null,
        double yearlyPerMonth = 0, int? perMonthDecimals = null, double savings = 0)
    {
        currency = string.IsNullOrWhiteSpace(currency) ? "CAD" : currency.Trim().ToUpperInvariant();
        symbol = string.IsNullOrEmpty(symbol) ? CurrencyInfo.All.GetValueOrDefault(currency)?.Symbol ?? "$" : symbol;
        var after = symbolAfter ?? SymbolAfterCurrencies.Contains(currency);
        var price = new UpgradePlanPrice
        {
            Currency = currency,
            Symbol = symbol,
            SymbolAfter = after,
            CodeLabel = codeLabel ?? (after || symbol.Trim() == currency ? "" : currency),
            Exact = exact,
            Monthly = monthly,
            Yearly = yearly,
            TaxNote = string.IsNullOrWhiteSpace(taxNote) ? null : taxNote,
            CadMonthly = cadMonthly,
            CadYearly = cadYearly,
            Savings = savings > 0 ? savings : monthly * 12 - yearly,
        };
        var decimals = perMonthDecimals ?? price.DefaultPerMonthDecimals();
        return price with
        {
            PerMonthDecimals = decimals,
            YearlyPerMonth = yearlyPerMonth > 0 ? yearlyPerMonth : Math.Round(yearly / 12, decimals, MidpointRounding.AwayFromZero),
        };
    }

    /// <summary>The Canadian price, which every buyer is charged when the server sends nothing for their own currency.</summary>
    public static UpgradePlanPrice Canadian(double monthly, double yearly) =>
        Create("CAD", "$", true, monthly, yearly, monthly, yearly);

    // This is the website's rule, so the app writes €7.50 a month where the website does, and US$10 and ¥817 without cents.
    private int DefaultPerMonthDecimals() =>
        Exact && CurrencyDecimals > 0 && Yearly / 12 < 1000 && Yearly % 12 != 0 ? 2 : 0;

    public string ApproxMark => Exact ? "" : "≈ ";

    /// <summary>What goes before the headline figure: the estimate mark and, for most currencies, the symbol.</summary>
    public string SymbolBeforeAmount => ApproxMark + (SymbolAfter ? "" : Symbol.Trim());

    /// <summary>What goes after the headline figure, which is the symbol for currencies written as "19 zł".</summary>
    public string SymbolAfterAmount => SymbolAfter ? Symbol.Trim() : "";

    /// <summary>An amount without its symbol, in whole units unless it has cents its currency can carry.</summary>
    public string Number(double amount) =>
        amount.ToString(CurrencyDecimals > 0 && amount != Math.Floor(amount) ? "#,0.00" : "#,0", Invariant);

    public string PerMonthNumber => YearlyPerMonth.ToString(PerMonthDecimals > 0 ? "#,0.00" : "#,0", Invariant);

    /// <summary>An amount with its symbol, such as "€9", "19 zł" or "≈ ¥1,690".</summary>
    public string Money(double amount) =>
        ApproxMark + (SymbolAfter ? Number(amount) + " " + Symbol.Trim() : Symbol + Number(amount));

    /// <summary>An amount followed by its currency code where the symbol alone could be another currency's, such as "€90 EUR" or "190 zł".</summary>
    public string MoneyWithCode(double amount) => Money(amount) + (CodeLabel.Length == 0 ? "" : " " + CodeLabel);
}
