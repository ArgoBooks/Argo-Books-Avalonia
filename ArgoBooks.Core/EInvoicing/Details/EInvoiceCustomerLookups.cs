using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Details;

/// <summary>What a customer lookup came back with: the business, or the reason there is none.</summary>
public sealed record EInvoiceCustomerLookupResult(EInvoiceCustomerFound? Found, string? Problem);

/// <summary>Finds a customer's details in the tax system of a company's e-invoicing country, where that system offers it.</summary>
public static class EInvoiceCustomerLookups
{
    public const string NotFound = "The tax system has no business with this tax number.";
    public const string CouldNotReach = "Couldn't reach the tax system. Try again in a moment.";
    public const string NoTaxNumber = "Enter the customer's tax number first.";

    /// <summary>The lookup of the company's released e-invoicing country, or null when its tax system has none.</summary>
    public static IEInvoiceCustomerLookup? For(CompanyData? data) =>
        EInvoiceCountries.For(data) is { } country && EInvoiceModules.For(country) is IEInvoiceCustomerLookup lookup ? lookup : null;

    public static bool Offers(CompanyData? data) => For(data) != null;

    public static async Task<EInvoiceCustomerLookupResult> LookUpAsync(CompanyData data, string? taxNumber, HttpClient? http = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taxNumber))
            return new EInvoiceCustomerLookupResult(null, NoTaxNumber);
        if (For(data) is not { } lookup || EInvoiceCountries.For(data) is not { } country)
            return new EInvoiceCustomerLookupResult(null, NotFound);

        try
        {
            var found = await lookup.LookUpCustomerAsync(EInvoiceRouteContext.For(data, country, http), taxNumber.Trim(), cancellationToken);
            return found == null ? new EInvoiceCustomerLookupResult(null, NotFound) : new EInvoiceCustomerLookupResult(found, null);
        }
        catch (InvalidOperationException ex)
        {
            return new EInvoiceCustomerLookupResult(null, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new EInvoiceCustomerLookupResult(null, CouldNotReach);
        }
    }
}
