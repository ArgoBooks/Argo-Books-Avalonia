using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>
/// TD17 to TD19: the self-invoice an Italian business sends SdI for a purchase from a supplier abroad, adding the Italian VAT it owes
/// under reverse charge. The supplier is the seller and the business itself the buyer and sender.
/// </summary>
public static class ItalySelfInvoices
{
    /// <summary>TD17 services from abroad, TD18 goods from another EU country, TD19 goods already in Italy bought from a foreign supplier.</summary>
    public static readonly IReadOnlyList<string> Types = ["TD17", "TD18", "TD19"];

    public static EInvoiceDocument FromPurchase(CompanyData data, Expense purchase, string documentType, string number, DateTime issueDate,
        SalesTaxRulesService? rules = null)
    {
        if (!Types.Contains(documentType))
            throw new ArgumentException("A self-invoice for a purchase from abroad is TD17, TD18 or TD19.", nameof(documentType));

        rules ??= SalesTaxRulesService.Shared;
        var catalog = new TaxCodeCatalog(data, rules);
        var supplier = purchase.SupplierId == null ? null : data.GetSupplier(purchase.SupplierId);
        var items = purchase.LineItems.Count > 0
            ? purchase.LineItems
            : [new LineItem { Description = purchase.Description, Quantity = 1, UnitPrice = purchase.Amount, TaxCodeId = purchase.TaxCodeId }];

        // The builder gives the business's own party, which becomes the buyer once the supplier takes the seller's place.
        var stand = new Invoice
        {
            Id = purchase.Id,
            InvoiceNumber = number,
            IssueDate = issueDate,
            DueDate = issueDate,
            OriginalCurrency = "EUR",
            LineItems = [.. items.Select(l => l.Clone())]
        };
        var document = EInvoiceBuilder.FromInvoice(data, stand, new EInvoiceBuildOptions { Rules = rules });
        document.BuildProblems.RemoveAll(p => p.Code == EInvoiceRules.CustomerMissing);
        document.Buyer = document.Seller;
        document.Seller = Supplier(supplier);
        document.PaymentInstructions.Clear();
        document.DueDate = null;
        document.AllowancesCharges.Clear();

        for (var i = 0; i < document.Lines.Count && i < items.Count; i++)
        {
            var line = document.Lines[i];
            var percent = catalog.Resolve(items[i].TaxCodeId, issueDate)?.Percent ?? 0m;
            line.VatCategory = percent > 0 ? EInvoiceVatCategories.Standard : line.VatCategory;
            line.VatRate = percent > 0 ? percent : line.VatRate;
            line.VatCategoryName = null;
        }
        EInvoiceCalculator.Complete(document);

        document.Country.Italy = new EInvoiceItalyData { DocumentType = documentType, CodiceDestinatario = "0000000" };
        if (!string.IsNullOrWhiteSpace(purchase.ReferenceNumber))
            document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice { Number = purchase.ReferenceNumber.Trim(), IssueDate = DateOnly.FromDateTime(purchase.Date) });
        return document;
    }

    private static EInvoiceParty Supplier(Models.Entities.Supplier? supplier)
    {
        var country = Countries.Find(supplier?.Address.Country)?.Code ?? string.Empty;
        var tax = supplier?.TaxNumber?.Replace(" ", "").ToUpperInvariant();
        return new EInvoiceParty
        {
            Name = !string.IsNullOrWhiteSpace(supplier?.TaxLegalName) ? supplier.TaxLegalName.Trim() : supplier?.Name ?? string.Empty,
            VatId = string.IsNullOrWhiteSpace(tax) ? null : EInvoiceBuilder.VatId(tax, country),
            Address = new EInvoiceAddress
            {
                Line1 = supplier?.Address.Street,
                City = supplier?.Address.City,
                PostCode = supplier?.Address.ZipCode,
                CountryCode = country
            }
        };
    }
}
