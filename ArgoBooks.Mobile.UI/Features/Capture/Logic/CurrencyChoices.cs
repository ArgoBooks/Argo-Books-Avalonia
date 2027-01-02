using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Logic;

/// <summary>The currencies an expense or revenue can be typed in, as the paired computer lists them.</summary>
public static class CurrencyChoices
{
    /// <summary>The computer's list by code, with the company's currency and the receipt's always in it.</summary>
    public static IReadOnlyList<SnapCurrency> All(PhoneSnapshot? books, string? read = null)
    {
        var list = (books?.Capabilities.Currencies ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Code)).ToList();
        void Ensure(SnapCurrency? currency)
        {
            if (currency is { Code.Length: > 0 } && list.All(c => !Same(c.Code, currency.Code)))
                list.Add(currency);
        }
        Ensure(books?.Company.Currency);
        // An older computer sends no list, so the receipt's own currency is still offered.
        if (list.Count <= 1 && read is { Length: > 0 })
            Ensure(new SnapCurrency { Code = read.Trim().ToUpperInvariant() });
        return list.OrderBy(c => c.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The entry for a code, or null when the computer doesn't list it.</summary>
    public static SnapCurrency? Find(PhoneSnapshot? books, string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : All(books).FirstOrDefault(c => Same(c.Code, code.Trim()));

    /// <summary>How an amount in a currency other than the company's is written: its code in front, so it is never read as the company's money.</summary>
    public static CurrencyInfo Foreign(PhoneSnapshot? books, string code)
    {
        var upper = code.Trim().ToUpperInvariant();
        return new CurrencyInfo(upper, upper + " ", Find(books, upper)?.DecimalPlaces ?? 2);
    }

    /// <summary>"EUR · Euro", or the code alone when the computer gave no name.</summary>
    public static string Label(PhoneSnapshot? books, string code)
    {
        var upper = code.Trim().ToUpperInvariant();
        return Find(books, upper)?.Name is { Length: > 0 } name ? $"{upper} \u00b7 {name}" : upper;
    }

    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
