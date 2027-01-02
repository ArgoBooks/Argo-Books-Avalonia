using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>Builds the model of a documento soporte from the purchase it backs: the seller not required to invoice sells, the company buys.</summary>
public static class ColombiaSupportDocuments
{
    public static EInvoiceDocument FromPurchase(CompanyData data, Expense purchase, string number, DateTime issueDate, SalesTaxRulesService? rules = null)
    {
        var supplier = purchase.SupplierId == null ? null : data.GetSupplier(purchase.SupplierId);
        var items = purchase.LineItems.Count > 0
            ? purchase.LineItems.Select(l =>
            {
                var line = l.Clone();
                line.TaxCodeId ??= purchase.TaxCodeId;
                return line;
            }).ToList()
            : [new Models.Common.LineItem { Description = purchase.Description, Quantity = 1, UnitPrice = purchase.Amount, TaxCodeId = purchase.TaxCodeId }];

        // The builder gives the business's own party, which becomes the buyer once the seller takes the seller's place.
        var stand = new Invoice
        {
            Id = purchase.Id,
            InvoiceNumber = number,
            IssueDate = issueDate,
            DueDate = issueDate,
            OriginalCurrency = "COP",
            LineItems = items
        };
        var document = EInvoiceBuilder.FromInvoice(data, stand, new EInvoiceBuildOptions { Rules = rules ?? SalesTaxRulesService.Shared });
        document.BuildProblems.RemoveAll(p => p.Code == EInvoiceRules.CustomerMissing);
        document.TypeCode = ColombiaDocuments.SupportDocumentType;
        document.Number = number;
        document.Buyer = document.Seller;
        document.Seller = new EInvoiceParty
        {
            Name = !string.IsNullOrWhiteSpace(supplier?.TaxLegalName) ? supplier.TaxLegalName.Trim() : supplier?.Name ?? string.Empty,
            TaxRegistrationId = supplier?.TaxNumber?.Trim(),
            Address = new EInvoiceAddress
            {
                Line1 = supplier?.Address.Street,
                City = supplier?.Address.City,
                PostCode = supplier?.Address.ZipCode,
                Subdivision = supplier?.Address.State,
                CountryCode = Countries.Find(supplier?.Address.Country)?.Code ?? "CO"
            }
        };
        document.PaymentInstructions.Clear();
        document.DueDate = null;
        return document;
    }
}
