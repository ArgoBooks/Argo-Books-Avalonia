using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>Hungary's customer lookup: NAV's queryTaxpayer, asked with the company's own technical user.</summary>
public sealed partial class HungaryModule : IEInvoiceCustomerLookup
{
    public const string LookUpNeedsLogin = "Connect to NAV in Settings, E-invoicing, to look up customers.";
    public const string LookUpNeedsTaxNumber = "Enter a Hungarian tax number, such as 12345678-2-41, to look it up.";

    public async Task<EInvoiceCustomerFound?> LookUpCustomerAsync(EInvoiceRouteContext context, string taxNumber, CancellationToken cancellationToken)
    {
        if (NavTaxNumber.Parse(taxNumber) == null)
            throw new InvalidOperationException(LookUpNeedsTaxNumber);
        if (!Credentials(context.Company, context.Settings, context.Credentials).IsComplete)
            throw new InvalidOperationException(LookUpNeedsLogin);

        NavTaxpayer? taxpayer;
        try
        {
            taxpayer = await new NavRoute(context).LookUpTaxpayerAsync(taxNumber, cancellationToken);
        }
        catch (NavException ex)
        {
            throw new InvalidOperationException(NavMessages.For(ex.Code).Meaning, ex);
        }

        if (taxpayer is not { Valid: true } || string.IsNullOrWhiteSpace(taxpayer.Name ?? taxpayer.ShortName))
            return null;
        var address = taxpayer.Address;
        return new EInvoiceCustomerFound
        {
            Name = (taxpayer.Name ?? taxpayer.ShortName)!.Trim(),
            TaxNumber = taxpayer.TaxNumber?.ToString() ?? NavTaxNumber.Parse(taxNumber)!.ToString(),
            Street = address?.Line1,
            City = address?.City,
            PostalCode = address?.PostCode,
            CountryCode = string.IsNullOrWhiteSpace(address?.CountryCode) ? "HU" : address.CountryCode,
            VatRegistered = taxpayer.TaxNumber?.VatCode is { } code ? code != "1" : null
        };
    }
}
