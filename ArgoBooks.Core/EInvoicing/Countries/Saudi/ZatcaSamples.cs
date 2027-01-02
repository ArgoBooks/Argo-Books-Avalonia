using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>The sample documents the unit signs for ZATCA's compliance checks: the company as seller, a sample buyer, one line at 15%.</summary>
public static class ZatcaSamples
{
    public static bool IsSimplified(ZatcaCheckDocument document) =>
        document is ZatcaCheckDocument.SimplifiedInvoice or ZatcaCheckDocument.SimplifiedCreditNote or ZatcaCheckDocument.SimplifiedDebitNote;

    public static EInvoiceDocument Build(CompanyData data, ZatcaCheckDocument kind, TimeProvider clock)
    {
        var company = data.Settings.Company;
        var identity = company.EInvoicing;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(3));
        var typeCode = kind switch
        {
            ZatcaCheckDocument.StandardCreditNote or ZatcaCheckDocument.SimplifiedCreditNote => EInvoiceTypeCodes.CreditNote,
            ZatcaCheckDocument.StandardDebitNote or ZatcaCheckDocument.SimplifiedDebitNote => EInvoiceTypeCodes.DebitNote,
            _ => EInvoiceTypeCodes.Invoice
        };
        var document = new EInvoiceDocument
        {
            Number = "ARGO-CHECK-" + ((int)kind + 1),
            IssueDate = today,
            TypeCode = typeCode,
            Currency = "SAR",
            Seller = new EInvoiceParty
            {
                Name = company.Name,
                VatId = EInvoiceSettingsDraft.HomeRegistration(data)?.Number,
                LegalRegistrationId = identity?.LegalRegistrationId is { Length: > 0 } cr ? new EInvoiceId(cr) : null,
                Address = new EInvoiceAddress { Line1 = company.Address, City = company.City, PostCode = company.PostalCode, CountryCode = "SA" }
            },
            Buyer = IsSimplified(kind)
                ? new EInvoiceParty { Name = "Sample customer", IsConsumer = true, Address = new EInvoiceAddress { CountryCode = "SA" } }
                : new EInvoiceParty
                {
                    Name = "Sample Trading Co.",
                    VatId = "300000000000003",
                    Address = new EInvoiceAddress { Line1 = "King Fahd Road", City = "Riyadh", PostCode = "12211", CountryCode = "SA" }
                },
            Delivery = new EInvoiceDelivery { Date = today },
            PaymentInstructions = [new EInvoicePaymentInstruction { MeansCode = "10" }],
            Lines =
            [
                new EInvoiceLine
                {
                    Id = "1", Name = "Compliance check item", Quantity = 1m, UnitCode = "PCE", NetPrice = 100m,
                    VatCategory = EInvoiceVatCategories.Standard, VatRate = 15m
                }
            ],
            Country = new EInvoiceCountryData
            {
                Gulf = new EInvoiceGulfData
                {
                    SellerNameArabic = identity?.NameArabic,
                    Seller = new EInvoiceNationalAddress
                    {
                        BuildingNumber = identity?.BuildingNumber, AdditionalNumber = identity?.AdditionalNumber, District = identity?.District
                    },
                    Buyer = IsSimplified(kind) ? new EInvoiceNationalAddress() : new EInvoiceNationalAddress { BuildingNumber = "1234", District = "Al Olaya" }
                }
            }
        };
        if (typeCode != EInvoiceTypeCodes.Invoice)
        {
            document.PrecedingInvoices = [new EInvoicePrecedingInvoice { Number = "ARGO-CHECK-" + (IsSimplified(kind) ? 4 : 1), IssueDate = today }];
            document.CorrectionReason = ZatcaFacts.Reason(typeCode == EInvoiceTypeCodes.CreditNote ? "returned" : "amended")!.English;
        }
        EInvoiceCalculator.Complete(document);
        return document;
    }
}
