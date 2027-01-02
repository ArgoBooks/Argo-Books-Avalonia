using System.Globalization;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Formatting;

/// <summary>The company's currency as the snapshot gives it.</summary>
public sealed record CurrencyInfo(string Code, string Symbol, int DecimalPlaces)
{
    public static CurrencyInfo Default { get; } = new("USD", "$", 2);

    public static CurrencyInfo From(SnapCurrency currency) => new(currency.Code, currency.Symbol, currency.DecimalPlaces);
}

/// <summary>Exact for lists and details, Signed to mark money in with "+", Headline for hero and KPI numbers, Compact for axes.</summary>
public enum MoneyStyle { Exact, Signed, Headline, Compact }

public enum MoneyDirection { None, In, Out }

public static class Money
{
    public const string MinusSign = "\u2212";

    /// <summary>What every amount shows while "hide amounts" is on.</summary>
    public const string HiddenText = "\u2022\u2022\u2022\u2022\u2022";

    /// <summary>Writes an amount the way the computer does ("$1,234.56"), with a real minus sign and the style's rounding.</summary>
    public static string Format(decimal amount, MoneyStyle style = MoneyStyle.Exact, MoneyDirection direction = MoneyDirection.None, CurrencyInfo? currency = null)
    {
        var c = currency ?? DisplaySettings.Current.Currency;
        var negative = amount < 0;
        var size = Math.Abs(amount);
        var body = style switch
        {
            MoneyStyle.Compact => Compact(size),
            MoneyStyle.Headline when size >= 1_000_000m => Compact(size),
            MoneyStyle.Headline when size >= 1_000m => Number(size, 0),
            _ => Number(size, c.DecimalPlaces)
        };
        var text = c.Symbol + body;
        if (negative && body.Any(ch => ch is >= '1' and <= '9'))
            return MinusSign + text;
        if (style == MoneyStyle.Signed && direction == MoneyDirection.In && amount != 0)
            return "+" + text;
        return text;
    }

    /// <summary>The amount with "hide amounts" applied.</summary>
    public static string Display(decimal amount, MoneyStyle style = MoneyStyle.Exact, MoneyDirection direction = MoneyDirection.None, CurrencyInfo? currency = null) =>
        DisplaySettings.Current.HideAmounts ? HiddenText : Format(amount, style, direction, currency);

    /// <summary>The number alone with grouping, such as "1,234.56", for the amount pad.</summary>
    public static string Number(decimal amount, int decimals) =>
        amount.ToString("N" + Math.Clamp(decimals, 0, 4).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Compact(decimal size)
    {
        if (size >= 1_000_000_000m)
            return Scaled(size / 1_000_000_000m) + "B";
        if (size >= 1_000_000m)
            return Scaled(size / 1_000_000m) + "M";
        if (size >= 1_000m)
            return Scaled(size / 1_000m) + "K";
        return Number(size, 0);
    }

    // Three significant figures at most: 1.28M, 12.5K, 128K.
    private static string Scaled(decimal value)
    {
        var decimals = value < 10 ? 2 : value < 100 ? 1 : 0;
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        return rounded.ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);
    }
}
