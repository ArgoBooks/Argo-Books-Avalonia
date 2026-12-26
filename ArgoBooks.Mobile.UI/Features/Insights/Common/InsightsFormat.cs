using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>Words and numbers the insights screens share: period names, date ranges, distances, currencies and sentence case.</summary>
public static class InsightsFormat
{
    // Currencies with no minor unit, so an amount in one of them shows no cents.
    private static readonly HashSet<string> WholeCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "JPY", "KRW", "VND", "CLP", "ISK", "HUF", "TWD", "UGX", "XAF", "XOF", "PYG", "IDR"
    };

    /// <summary>"This month", "Last 12 months" and so on for a period key, for chips and sheet rows.</summary>
    public static string PeriodName(string key, string? fallback = null) => key switch
    {
        SnapPeriodKeys.ThisMonth => "This month".Translate(),
        SnapPeriodKeys.LastMonth => "Last month".Translate(),
        SnapPeriodKeys.ThisQuarter => "This quarter".Translate(),
        SnapPeriodKeys.ThisYear => "This year".Translate(),
        SnapPeriodKeys.LastYear => "Last year".Translate(),
        SnapPeriodKeys.Last12Months => "Last 12 months".Translate(),
        _ => SentenceCase(string.IsNullOrWhiteSpace(fallback) ? key : fallback)
    };

    /// <summary>The period inside a sentence: "Spending this month", "Sales in the last 12 months".</summary>
    public static string PeriodPhrase(string key, string? fallback = null) => key switch
    {
        SnapPeriodKeys.Last12Months => "in the last 12 months".Translate(),
        SnapPeriodKeys.ThisMonth => "this month".Translate(),
        SnapPeriodKeys.LastMonth => "last month".Translate(),
        SnapPeriodKeys.ThisQuarter => "this quarter".Translate(),
        SnapPeriodKeys.ThisYear => "this year".Translate(),
        SnapPeriodKeys.LastYear => "last year".Translate(),
        _ => "in {0}".TranslateFormat(PhoneLanguage.MidSentence(PeriodName(key, fallback)))
    };

    /// <summary>"Jan 1 to Dec 23", or "Jan 1 to Dec 31, 2025" for another year.</summary>
    public static string Range(DateOnly from, DateOnly to, DateOnly? today = null)
    {
        var now = today ?? DateText.Today;
        var start = from.Year == to.Year ? DateText.Short(from, from) : DateText.Short(from, now);
        return "{0} to {1}".TranslateFormat(start, DateText.Short(to, now));
    }

    /// <summary>"42.5 km" or "26.4 mi", always with one decimal place as the computer keeps it.</summary>
    public static string Distance(decimal value, string? unit) =>
        value.ToString("#,##0.0", CultureInfo.InvariantCulture) + "\u00A0" + UnitShort(unit);

    public static string UnitShort(string? unit) => IsMiles(unit) ? "mi" : "km";

    /// <summary>"kilometres" or "miles", for captions such as the distance pad's.</summary>
    public static string UnitLong(string? unit) => IsMiles(unit) ? "miles".Translate() : "kilometres".Translate();

    public static bool IsMiles(string? unit) => string.Equals(unit, SnapCompany.Miles, StringComparison.OrdinalIgnoreCase);

    /// <summary>The company's currency for its own code, otherwise the code itself in front ("USD 1,234.50") so it is never read as the company's money.</summary>
    public static CurrencyInfo CurrencyFor(string? code, CurrencyInfo company)
    {
        if (string.IsNullOrWhiteSpace(code) || string.Equals(code, company.Code, StringComparison.OrdinalIgnoreCase))
            return company;
        var upper = code.Trim().ToUpperInvariant();
        return new CurrencyInfo(upper, upper + "\u00A0", WholeCurrencies.Contains(upper) ? 0 : 2);
    }

    /// <summary>"1 trip", "5 trips".</summary>
    public static string Count(int count, string one, string many, params object?[] more) => StringExtensions.Plural(count, one, many, more);

    /// <summary>"NET INCOME" and "Total Revenue" become "Net income" and "Total revenue"; capitals inside a mixed label, such as "GST/HST", stay.</summary>
    public static string SentenceCase(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return label ?? string.Empty;
        var trimmed = label.Trim();
        var letters = trimmed.Where(char.IsLetter).ToList();
        var allCapitals = letters.Count > 1 && letters.All(char.IsUpper);
        var words = trimmed.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (word.Length == 0)
                continue;
            if (allCapitals)
                words[i] = word.ToLowerInvariant();
            else if (i > 0 && IsCapitalisedWord(word))
                words[i] = char.ToLowerInvariant(word[0]) + word[1..];
        }
        var text = string.Join(' ', words);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static bool IsCapitalisedWord(string word) =>
        word.Length > 1 && char.IsUpper(word[0]) && word.Skip(1).All(c => !char.IsLetter(c) || char.IsLower(c));

    /// <summary>"Dec 23, 2026" or "23 Dec 2026", always with the year.</summary>
    public static string DateWithYear(DateOnly date) => DateText.Short(date, date.AddYears(1));

    /// <summary>"Mon, Dec 21" style date for a form field, with "Today" and "Yesterday" spelled out.</summary>
    public static string FieldDate(DateOnly date, DateOnly? today = null) => DateText.Day(date, today);
}
