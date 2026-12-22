using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Gives an imported sale or purchase a tax code and parts that keep the tax it was imported with (docs/Calculations.md §4).</summary>
public static class ImportedTax
{
    /// <summary>The id of the code a cell names, by its id or its name, or null when it names no code the company can use.</summary>
    public static string? KnownCode(TaxCodeCatalog catalog, string? text, DateTime date, bool sale)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string trimmed = text.Trim();
        if (catalog.Resolve(trimmed, date) is { } byId)
        {
            return byId.Id;
        }

        IReadOnlyList<ResolvedTaxCode> codes = sale ? catalog.ForSales(date) : catalog.ForPurchases(date);
        return codes.FirstOrDefault(c => string.Equals(c.Name, trimmed, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    /// <summary>Sets the record's code, parts and place from the code given or the chooser's, keeping its tax, or working the tax out from inside its total when it has no tax figure and its country's prices include tax.</summary>
    public static void Apply(CompanyData data, Transaction record, SalesTaxRulesService? rules = null, string? codeId = null,
        bool? pricesIncludeTax = null, bool taxGiven = true)
    {
        SalesTaxRulesService service = rules ?? SalesTaxRulesService.Shared;
        var catalog = new TaxCodeCatalog(data, service);
        var chooser = new TaxCodeChooser(data, catalog, service);
        TaxChoice choice = Choose(data, record, chooser);
        ResolvedTaxCode? code = catalog.Resolve(codeId, record.Date) ?? catalog.Resolve(choice.CodeId, record.Date);

        bool inside = pricesIncludeTax ?? (taxGiven ? record.PricesIncludeTax : chooser.PricesIncludeTaxByDefault());
        record.PricesIncludeTax = inside;

        string? chosenId;
        List<RecordedTaxPart> parts;
        if (!taxGiven && inside && code != null)
        {
            decimal total = record.Total != 0 ? record.Total : record.Amount + record.ShippingCost + record.Fee - record.Discount;
            parts = TaxPartMath.Compute(code, total, amountIncludesTax: true);
            decimal tax = TaxPartMath.Tax(parts);
            record.TaxAmount = tax;
            record.Total = total;
            record.TaxRate = total - tax == 0 ? 0m : Math.Round(tax / (total - tax) * 100m, 3, MidpointRounding.AwayFromZero);
            chosenId = code.Id;
        }
        else
        {
            decimal taxable = record.Total != 0
                ? record.Total - record.TaxAmount
                : record.Amount + record.ShippingCost + record.Fee - record.Discount - (inside ? record.TaxAmount : 0m);
            (chosenId, parts) = ScannedTaxMatcher.Match([], [], code, record.TaxAmount, taxable, service);
        }

        record.TaxCodeId = chosenId;
        record.TaxParts = parts;
        record.SupplyPlace = chosenId == null ? null : ScannedTaxMatcher.PlaceOf(choice, chosenId, catalog.Resolve(chosenId, record.Date));
    }

    /// <summary>The code a record's sale starts with from its customer and first product, or its purchase from its supplier, first product and category.</summary>
    internal static TaxChoice Choose(CompanyData data, Transaction record, TaxCodeChooser chooser)
    {
        Product? product = record.LineItems.Select(l => l.ProductId).FirstOrDefault(id => !string.IsNullOrEmpty(id)) is { } productId
            ? data.GetProduct(productId)
            : null;
        bool isService = product?.ItemType == "Service";
        return record is Revenue revenue
            ? chooser.ForSale(new SaleContext(record.Date, revenue.CustomerId, product?.Id, isService))
            : chooser.ForPurchase(new PurchaseContext(record.Date, (record as Expense)?.SupplierId, product?.Id, product?.CategoryId, isService));
    }

    /// <summary>Gives an imported invoice's uncoded lines the given or chosen code and parts that keep its tax, or work it out from inside its total when it has none and its country's prices include tax; returns the code.</summary>
    public static string? ApplyToInvoice(CompanyData data, Invoice invoice, SalesTaxRulesService? rules = null, string? codeId = null, bool taxGiven = true)
    {
        SalesTaxRulesService service = rules ?? SalesTaxRulesService.Shared;
        var catalog = new TaxCodeCatalog(data, service);
        var chooser = new TaxCodeChooser(data, catalog, service);
        Product? product = invoice.LineItems.Select(l => l.ProductId).FirstOrDefault(id => !string.IsNullOrEmpty(id)) is { } productId
            ? data.GetProduct(productId)
            : null;
        TaxChoice choice = chooser.ForSale(new SaleContext(invoice.IssueDate, string.IsNullOrEmpty(invoice.CustomerId) ? null : invoice.CustomerId,
            product?.Id, product?.ItemType == "Service"));
        ResolvedTaxCode? code = catalog.Resolve(codeId, invoice.IssueDate) ?? catalog.Resolve(choice.CodeId, invoice.IssueDate);
        if (code == null)
        {
            return null;
        }

        foreach (LineItem line in invoice.LineItems.Where(l => string.IsNullOrEmpty(l.TaxCodeId)))
        {
            line.TaxCodeId = code.Id;
        }

        decimal held = invoice.Total - invoice.SecurityDeposit;
        if (!taxGiven && chooser.PricesIncludeTaxByDefault())
        {
            invoice.PricesIncludeTax = true;
            invoice.TaxParts = TaxPartMath.Compute(code, held, amountIncludesTax: true);
            invoice.TaxAmount = TaxPartMath.Tax(invoice.TaxParts);
            invoice.TaxRate = held - invoice.TaxAmount == 0 ? 0m : Math.Round(invoice.TaxAmount / (held - invoice.TaxAmount) * 100m, 3, MidpointRounding.AwayFromZero);
            invoice.TaxIsFixed = false;
        }
        else
        {
            var (chosenId, parts) = ScannedTaxMatcher.Match([], [], code, invoice.TaxAmount, held - invoice.TaxAmount, service);
            if (chosenId == null)
            {
                foreach (LineItem line in invoice.LineItems.Where(l => l.TaxCodeId == code.Id))
                {
                    line.TaxCodeId = null;
                }

                return null;
            }

            invoice.TaxParts = parts;
        }

        invoice.SupplyPlace = ScannedTaxMatcher.PlaceOf(choice, code.Id, code);
        return code.Id;
    }
}
