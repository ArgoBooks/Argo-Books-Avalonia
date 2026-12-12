using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;

namespace ArgoBooks.Helpers;

/// <summary>
/// The line the invoice, quote, sale and rental forms show when the chosen customer has a red tag,
/// such as a customer the business has decided not to serve.
/// </summary>
public static class RedTagWarning
{
    public static string? For(CompanyData? data, string? customerId)
    {
        if (data == null || string.IsNullOrEmpty(customerId))
            return null;

        var red = CustomerTags.RedTags(data.Settings, data.GetCustomer(customerId));
        return red.Count == 0 ? null : "This customer is tagged {0}.".TranslateFormat(string.Join(", ", red));
    }
}
