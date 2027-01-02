using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;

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

    /// <summary>Sets the record's code, parts and place for one record imported on its own; see the overload taking an <see cref="ImportTaxContext"/>.</summary>
    public static void Apply(CompanyData data, Transaction record, SalesTaxRulesService? rules = null, string? codeId = null,
        bool? pricesIncludeTax = null, bool taxGiven = true) =>
        Apply(new ImportTaxContext(data, rules), record, codeId, pricesIncludeTax, taxGiven);

    /// <summary>Sets the record's code, parts and place from the code given or the chooser's, keeping its tax; a tax of 0 with no code given takes the home no-tax code, and a record with no tax figure follows <see cref="Set"/>.</summary>
    public static void Apply(ImportTaxContext tax, Transaction record, string? codeId = null, bool? pricesIncludeTax = null, bool taxGiven = true) =>
        Set(tax, record, codeId, pricesIncludeTax, taxGiven, zeroTaxIsNoTax: true);

    /// <summary>Sets the record's code, parts and place; with no tax figure, a total above the amount gives the tax as the difference, and otherwise the tax is worked out from inside the total when its country's prices include tax.</summary>
    internal static void Set(ImportTaxContext tax, Transaction record, string? codeId, bool? pricesIncludeTax, bool taxGiven, bool zeroTaxIsNoTax)
    {
        DateTime date = record.Date;
        TaxChoice choice = Choose(tax.Data, record, tax.Chooser);
        ResolvedTaxCode? named = tax.Catalog.Resolve(codeId, date);
        ResolvedTaxCode? code = named ?? tax.Catalog.Resolve(choice.CodeId, date);

        decimal charged = record.Amount + record.ShippingCost + record.Fee - record.Discount;
        // A total apart from the amount already says what the tax is, and that the prices leave it out.
        if (!taxGiven && record.Total != 0 && TaxPartMath.Round(record.Total) != TaxPartMath.Round(charged))
        {
            record.TaxAmount = Math.Max(0m, record.Total - charged);
            record.TaxRate = RateOf(record.TaxAmount, charged);
            pricesIncludeTax = false;
            taxGiven = true;
        }

        bool inside = pricesIncludeTax ?? (taxGiven ? record.PricesIncludeTax : tax.Chooser.PricesIncludeTaxByDefault(record is Revenue sale ? sale.CustomerId : null));
        record.PricesIncludeTax = inside;

        string? chosenId;
        List<RecordedTaxPart> parts;
        if (!taxGiven && inside && code != null)
        {
            decimal total = record.Total != 0 ? record.Total : charged;
            parts = TaxPartMath.Compute(code, total, amountIncludesTax: true);
            decimal worked = TaxPartMath.Tax(parts);
            record.TaxAmount = worked;
            record.Total = total;
            record.TaxRate = RateOf(worked, total - worked);
            chosenId = code.Id;
        }
        else if (zeroTaxIsNoTax && named == null && TaxPartMath.Round(record.TaxAmount) == 0 && Charges(code))
        {
            chosenId = IntegrationTaxCodes.HomeNoTax(tax.Data, tax.Catalog, tax.Rules, date, tax.NewCodes);
            parts = [];
        }
        else
        {
            decimal taxable = record.Total != 0
                ? record.Total - record.TaxAmount
                : charged - (inside ? record.TaxAmount : 0m);
            (chosenId, parts) = ScannedTaxMatcher.Match([], [], code, record.TaxAmount, taxable, tax.Rules);
        }

        record.TaxCodeId = chosenId;
        record.TaxParts = parts;
        // A record left with no code keeps the chooser's place, so tax paid abroad is never claimed at home.
        record.SupplyPlace = chosenId == null ? choice.Place : ScannedTaxMatcher.PlaceOf(choice, chosenId, tax.Catalog.Resolve(chosenId, date));
        if (record is Revenue revenue)
        {
            tax.Chooser.Remember(revenue);
        }
    }

    /// <summary>The code a record's sale starts with from its customer and first product, or its purchase from its supplier, first product and category.</summary>
    internal static TaxChoice Choose(CompanyData data, Transaction record, TaxCodeChooser chooser)
    {
        Product? product = record.LineItems.Select(l => l.ProductId).FirstOrDefault(id => !string.IsNullOrEmpty(id)) is { } productId
            ? data.GetProduct(productId)
            : null;
        bool isService = product?.ItemType == "Service";
        return record is Revenue revenue
            ? chooser.ForSale(new SaleContext(record.Date, revenue.CustomerId, product?.Id, isService, UnsavedBeforeTax(data, revenue)))
            : chooser.ForPurchase(new PurchaseContext(record.Date, (record as Expense)?.SupplierId, product?.Id, product?.CategoryId, isService));
    }

    /// <summary>A sale's amount before tax in the company's currency when it is not saved yet, so it counts toward a distance-sales threshold as the saved sales do; null for a saved sale, which they already count.</summary>
    private static decimal? UnsavedBeforeTax(CompanyData data, Revenue revenue)
    {
        return data.Revenues.Any(r => ReferenceEquals(r, revenue) || (!string.IsNullOrEmpty(revenue.Id) && r.Id == revenue.Id))
            ? null
            : InCompanyCurrency(data, revenue.Total - revenue.TaxAmount, revenue.OriginalCurrency, revenue.Date);
    }

    private static decimal InCompanyCurrency(CompanyData data, decimal amount, string currency, DateTime date) =>
        DisplayCurrency.FromNative(amount, currency, data.Settings.Localization.Currency, date) ?? amount;

    /// <summary>The home no-tax code when a record imported with a tax of 0 would otherwise sit on a code that charges tax, as the heal and the Shopify import do; null when the chosen code stands.</summary>
    public static string? NoTaxCodeFor(ImportTaxContext tax, ResolvedTaxCode? chosen, decimal taxAmount, DateTime date) =>
        TaxPartMath.Round(taxAmount) == 0 && Charges(chosen)
            ? IntegrationTaxCodes.HomeNoTax(tax.Data, tax.Catalog, tax.Rules, date, tax.NewCodes)
            : null;

    // A reverse-charge code charges the record nothing, as the buyer accounts for the tax.
    private static bool Charges(ResolvedTaxCode? code) => code is { Percent: > 0 } && code.Treatment != TaxTreatment.ReverseCharge;

    private static decimal RateOf(decimal tax, decimal beforeTax) =>
        beforeTax == 0 ? 0m : Math.Round(tax / beforeTax * 100m, 3, MidpointRounding.AwayFromZero);

    /// <summary>Gives an imported invoice's lines a code and parts for one invoice imported on its own; see the overload taking an <see cref="ImportTaxContext"/>.</summary>
    public static string? ApplyToInvoice(CompanyData data, Invoice invoice, SalesTaxRulesService? rules = null, string? codeId = null, bool taxGiven = true) =>
        ApplyToInvoice(new ImportTaxContext(data, rules), invoice, codeId, taxGiven);

    /// <summary>Gives an imported invoice's uncoded lines the given or chosen code and parts that keep its tax, under the same rules as <see cref="Apply(ImportTaxContext, Transaction, string?, bool?, bool)"/>; returns the code.</summary>
    public static string? ApplyToInvoice(ImportTaxContext tax, Invoice invoice, string? codeId = null, bool taxGiven = true)
    {
        DateTime date = invoice.IssueDate;
        LineItem? productLine = invoice.LineItems.FirstOrDefault(l => !string.IsNullOrEmpty(l.ProductId));
        Product? product = productLine != null ? tax.Data.GetProduct(productLine.ProductId!) : null;
        // An invoice whose sale is saved is counted toward a distance-sales threshold already.
        decimal? unsaved = !string.IsNullOrEmpty(invoice.Id) && tax.Data.Revenues.Any(r => r.InvoiceId == invoice.Id)
            ? null
            : InCompanyCurrency(tax.Data, invoice.Total - invoice.SecurityDeposit - invoice.TaxAmount, invoice.OriginalCurrency, date);
        TaxChoice choice = tax.Chooser.ForSale(new SaleContext(date, string.IsNullOrEmpty(invoice.CustomerId) ? null : invoice.CustomerId,
            product?.Id, product?.ItemType == "Service", unsaved, UnitPrice: productLine?.UnitPrice));
        ResolvedTaxCode? named = tax.Catalog.Resolve(codeId, date);
        ResolvedTaxCode? code = named ?? tax.Catalog.Resolve(choice.CodeId, date);
        if (code == null)
        {
            return null;
        }

        decimal held = invoice.Total - invoice.SecurityDeposit;
        decimal subtotal = invoice.Subtotal != 0 ? invoice.Subtotal : InvoiceMath.Subtotal(invoice.LineItems);
        decimal charged = InvoiceMath.TaxableBase(subtotal, InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent),
            InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent), invoice.ShippingAmount);
        // A total apart from the taxable amount already says what the tax is, and that the prices leave it out.
        if (!taxGiven && held != 0 && TaxPartMath.Round(held) != TaxPartMath.Round(charged))
        {
            invoice.TaxAmount = Math.Max(0m, held - charged);
            invoice.TaxRate = RateOf(invoice.TaxAmount, charged);
            invoice.TaxIsFixed = false;
            invoice.PricesIncludeTax = false;
            taxGiven = true;
        }

        if (!taxGiven && tax.Chooser.PricesIncludeTaxByDefault(invoice.CustomerId))
        {
            CodeUncodedLines(invoice, code.Id);
            invoice.PricesIncludeTax = true;
            invoice.TaxParts = TaxPartMath.Compute(code, held, amountIncludesTax: true);
            invoice.TaxAmount = TaxPartMath.Tax(invoice.TaxParts);
            invoice.TaxRate = RateOf(invoice.TaxAmount, held - invoice.TaxAmount);
            invoice.TaxIsFixed = false;
        }
        else if (named == null && NoTaxCodeFor(tax, code, invoice.TaxAmount, date) is { } noTax && tax.Catalog.Resolve(noTax, date) is { } none)
        {
            code = none;
            CodeUncodedLines(invoice, code.Id);
            invoice.TaxParts = [];
        }
        else
        {
            var (chosenId, parts) = ScannedTaxMatcher.Match([], [], code, invoice.TaxAmount, held - invoice.TaxAmount, tax.Rules);
            if (chosenId == null)
            {
                return null;
            }

            CodeUncodedLines(invoice, code.Id);
            invoice.TaxParts = parts;
        }

        invoice.SupplyPlace = ScannedTaxMatcher.PlaceOf(choice, code.Id, code);
        tax.Chooser.Remember(invoice);
        return code.Id;
    }

    private static void CodeUncodedLines(Invoice invoice, string codeId)
    {
        foreach (LineItem line in invoice.LineItems.Where(l => string.IsNullOrEmpty(l.TaxCodeId)))
        {
            line.TaxCodeId = codeId;
        }
    }
}
