using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Services.LedgerImport;

/// <summary>Writes the import's sentences in the user's language, with dates and amounts the way the company shows them.</summary>
public sealed class LedgerText(ITranslationProvider? translations = null, string? dateFormat = null, string? currency = null)
{
    private readonly ITranslationProvider _t = translations ?? DefaultTranslationProvider.Instance;

    /// <summary>The text for a company, in its date format and currency.</summary>
    public static LedgerText For(CompanyData data, ITranslationProvider? translations = null) =>
        new(translations, data.Settings.Localization.DateFormat, data.Settings.Localization.Currency);

    public string Tr(string text) => _t.Translate(text);

    public string Tr(string text, params object?[] args) => string.Format(CultureInfo.CurrentCulture, _t.Translate(text), args);

    public string Date(DateTime date) => DateFormats.Format(date, dateFormat);

    public string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, currency ?? "USD");
}
