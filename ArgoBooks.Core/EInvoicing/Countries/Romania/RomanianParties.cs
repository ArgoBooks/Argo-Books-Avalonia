using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>Puts the seller's and buyer's codes and addresses in the places CIUS-RO and ANAF's code guide expect them.</summary>
internal static class RomanianParties
{
    public static void Prepare(CompanyData data, EInvoiceDocument d)
    {
        var ro = d.Country.Romania ??= new EInvoiceRomaniaData();
        // The code guide (3.4) keeps category O for sellers not registered for VAT, and BR-O-02 then forbids both VAT identifiers.
        var notRegistered = d.Lines.Count > 0 && d.Lines.All(l => l.VatCategory == EInvoiceVatCategories.OutOfScope);
        Seller(data, d.Seller, notRegistered);
        Buyer(d.Buyer, ro, notRegistered);

        Address(d.Seller.Address);
        Address(d.Buyer.Address);
        if (d.Delivery?.Address is { } delivery)
            Address(delivery);
        if (d.SellerTaxRepresentative?.Address is { } representative)
            Address(representative);
    }

    private static void Seller(CompanyData data, EInvoiceParty seller, bool notRegistered)
    {
        if (RomanianCui.Of(data) is not { } cui)
            return;
        if (notRegistered)
        {
            seller.VatId = null;
            seller.TaxRegistrationId = cui.Digits;
            return;
        }
        seller.VatId = "RO" + cui.Digits;
        if (RomanianCui.Parse(seller.TaxRegistrationId)?.Digits == cui.Digits)
            seller.TaxRegistrationId = null;
    }

    private static void Buyer(EInvoiceParty buyer, EInvoiceRomaniaData ro, bool notRegistered)
    {
        if (buyer.IsConsumer)
        {
            // Law 88/2026: a consumer who gives no tax code is written as thirteen zeros, and a CNP is the buyer's code when given.
            var cnp = RomanianCodes.Cnp(ro.BuyerTaxNumber) ?? RomanianCodes.Cnp(buyer.TaxRegistrationId) ?? RomanianCodes.Cnp(buyer.LegalRegistrationId?.Value);
            buyer.VatId = null;
            buyer.TaxRegistrationId = null;
            buyer.LegalRegistrationId = new EInvoiceId(cnp ?? RomanianCodes.NoCode);
            ro.ConsumerWithoutCode = cnp == null;
            return;
        }

        ro.ConsumerWithoutCode = false;
        var country = buyer.Address.CountryCode;
        if (string.IsNullOrEmpty(country) || country == "RO")
        {
            // BR-RO-120: a Romanian buyer's CUI is its legal registration identifier, and only a VAT payer's RO code is a VAT identifier.
            if ((RomanianCui.Parse(ro.BuyerTaxNumber) ?? RomanianCui.Parse(buyer.TaxRegistrationId)) is { } cui)
            {
                buyer.LegalRegistrationId = new EInvoiceId(cui.Digits);
                buyer.VatId = cui.VatPayer && !notRegistered ? "RO" + cui.Digits : null;
            }
            return;
        }

        if (notRegistered && !string.IsNullOrWhiteSpace(buyer.VatId))
        {
            buyer.LegalRegistrationId ??= new EInvoiceId(buyer.VatId);
            buyer.VatId = null;
        }
    }

    private static void Address(EInvoiceAddress address)
    {
        var sector = RomanianCodes.Sector(address.City);
        if (string.IsNullOrEmpty(address.CountryCode) || address.CountryCode != "RO")
            return;
        if (RomanianCodes.County(address.Subdivision) is { } county)
            address.Subdivision = county;
        else if (address.Subdivision == null && (sector != null || RomanianCodes.County(address.City) == "RO-B"))
            address.Subdivision = "RO-B";
        if (address.Subdivision == "RO-B" && sector != null)
            address.City = sector;
    }
}
