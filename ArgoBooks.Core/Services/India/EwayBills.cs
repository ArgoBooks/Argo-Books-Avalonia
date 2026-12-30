using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.India;

/// <summary>Where an invoice's e-way bill stands.</summary>
public enum EwayBillStatus
{
    NeedsOne,
    /// <summary>It has a number, and the goods arrived, or can still arrive, before it runs out.</summary>
    Valid,
    /// <summary>It ran out before the goods were delivered, which is for information only.</summary>
    Expired,
    /// <summary>It has a number but the invoice has no distance, so how long it lasts is not known.</summary>
    Made
}

/// <summary>An e-way bill's status and the last day it is valid, when that is known.</summary>
public sealed record EwayBillState(EwayBillStatus Status, DateTime? ValidUntil);

/// <summary>An invoice in a month's list of goods that need an e-way bill: its goods' value with GST in rupees and the state they travel to.</summary>
public sealed record EwayBillEntry(Invoice Invoice, Customer? Customer, decimal GoodsValue, GstState Destination, bool IsExport);

/// <summary>The invoices whose goods need an e-way bill, month by month, and where each one's e-way bill stands.</summary>
public static class EwayBills
{
    private const int MonthsBack = 24;

    /// <summary>True for a GST-registered Indian business with goods to sell, the only one whose goods need e-way bills.</summary>
    public static bool SellsGoods(CompanyData data) =>
        IndiaCompany.Is(data) && IndiaCompany.GstRegistration(data) != null
        && data.Products.Any(p => p.Type == CategoryType.Revenue && IndiaInvoices.IsGoods(new LineItem(), p));

    /// <summary>The sales in <paramref name="month"/> whose goods need an e-way bill or already have one, in date order.</summary>
    public static IReadOnlyList<EwayBillEntry> InMonth(CompanyData data, EwayBillRule rule, DateTime month,
        Func<string, string, DateTime, decimal?> rate)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        return Entries(data, rule, rate, i => i.IssueDate >= first && i.IssueDate < first.AddMonths(1))
            .OrderBy(e => e.Invoice.IssueDate)
            .ThenBy(e => e.Invoice.InvoiceNumber, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The first day of the current month, then of each earlier month in the last two years with an invoice in the list, newest first.</summary>
    public static IReadOnlyList<DateTime> Months(CompanyData data, EwayBillRule rule, DateTime today, Func<string, string, DateTime, decimal?> rate)
    {
        var current = new DateTime(today.Year, today.Month, 1);
        var earliest = current.AddMonths(-MonthsBack);
        var earlier = Entries(data, rule, rate, i => i.IssueDate >= earliest && i.IssueDate < current)
            .Select(e => new DateTime(e.Invoice.IssueDate.Year, e.Invoice.IssueDate.Month, 1))
            .Distinct()
            .OrderByDescending(m => m);
        return [current, .. earlier];
    }

    /// <summary>Where the e-way bill numbered <paramref name="number"/> stands on <paramref name="today"/>; it runs from the invoice date, as the editor shows it.</summary>
    public static EwayBillState Status(Invoice invoice, string? number, EwayBillRule rule, DateTime today)
    {
        if (string.IsNullOrWhiteSpace(number))
            return new EwayBillState(EwayBillStatus.NeedsOne, null);
        if (invoice.India?.DistanceKm is not > 0)
            return new EwayBillState(EwayBillStatus.Made, null);
        var validUntil = rule.ValidUntil(invoice.IssueDate, invoice.India.DistanceKm.Value);
        // The goods count as delivered on the invoice's supply date, which is the issue date unless the owner gave another.
        var delivered = (invoice.SupplyDate ?? invoice.IssueDate).Date;
        var expired = today.Date > validUntil && delivered > validUntil;
        return new EwayBillState(expired ? EwayBillStatus.Expired : EwayBillStatus.Valid, validUntil);
    }

    private static IEnumerable<EwayBillEntry> Entries(CompanyData data, EwayBillRule rule, Func<string, string, DateTime, decimal?> rate,
        Func<Invoice, bool> when)
    {
        if (!IndiaCompany.Is(data) || IndiaCompany.GstRegistration(data) == null || IndiaInvoices.HomeState(data) is not { } home)
            yield break;

        foreach (var invoice in data.Invoices.Where(i => when(i) && IsIssuedSale(i)))
        {
            if (Sale.Of(data, invoice, home, rate) is not { } sale)
                continue;
            var lines = sale.Lines.Select(l => (Line: Scaled(l.Line, sale.ToRupees * sale.AfterDiscount), l.Product));
            var check = IndiaInvoices.EwayBill(lines, invoice.PricesIncludeTax, sale.ChargesGst, home, sale.Destination, rule);
            var hasNumber = !string.IsNullOrWhiteSpace(invoice.India?.EwayBillNumber);
            if (check.HasGoods && (check.Needed || hasNumber))
                yield return new EwayBillEntry(invoice, sale.Customer, check.GoodsValue, sale.Destination, sale.IsExport);
        }
    }

    private static bool IsIssuedSale(Invoice invoice) =>
        invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled)
        && invoice.India?.Kind is null or IndiaDocumentKind.TaxInvoice or IndiaDocumentKind.BillOfSupply or IndiaDocumentKind.Invoice;

    // The limit is in rupees, so a line in another currency counts at the rate given, which scales its quantity and discount alike, as the whole invoice's discount does.
    private static LineItem Scaled(LineItem line, decimal toRupees)
    {
        if (toRupees == 1m)
            return line;
        var copy = line.Clone();
        copy.Quantity = line.Quantity * toRupees;
        copy.Discount = line.Discount * toRupees;
        return copy;
    }
}

/// <summary>An issued sale as the e-way bill sees it: who it is to, where it is supplied, where the goods go and its lines with their products.</summary>
internal sealed record Sale(
    Invoice Invoice,
    Customer? Customer,
    GstState Home,
    GstState Place,
    GstState Destination,
    Address? ShipTo,
    IndiaDocumentKind Kind,
    decimal ToRupees,
    IReadOnlyList<(LineItem Line, Product? Product, int Number)> Lines)
{
    public bool IsExport => Place.Code == GstStates.OtherCountryCode;

    /// <summary>Whether the document charges GST: a tax invoice, except an export under LUT or one whose buyer pays the GST under reverse charge.</summary>
    public bool ChargesGst => Kind == IndiaDocumentKind.TaxInvoice && !IsExport && Invoice.India?.ReverseCharge != true;

    /// <summary>What is left of each line's value once the whole invoice's discount comes off it.</summary>
    public decimal AfterDiscount => IndiaInvoices.AfterDiscount(InvoiceMath.Subtotal(Invoice.LineItems), Invoice.DiscountAmount, Invoice.DiscountIsPercent);

    /// <summary>The sale, or null when it is in another currency with no rate to rupees.</summary>
    public static Sale? Of(CompanyData data, Invoice invoice, GstState home, Func<string, string, DateTime, decimal?> rate)
    {
        var currency = string.IsNullOrEmpty(invoice.OriginalCurrency) ? "INR" : invoice.OriginalCurrency;
        var toRupees = MoneyFormat.IsRupees(currency) ? 1m : rate(currency, "INR", invoice.IssueDate);
        if (toRupees is not > 0)
            return null;

        var customer = data.GetCustomer(invoice.CustomerId);
        var place = IndiaInvoices.PlaceOfSupply(invoice, customer, home);
        var shipTo = invoice.India?.ShipTo is { } address && !IndiaInvoices.IsAbroad(address) ? address : null;
        var destination = GstStates.ForRegion(shipTo?.State) ?? place;
        var kind = invoice.India?.Kind
                   ?? (IndiaCompany.GstRegistration(data) is { } registration && IndiaCompany.IsComposition(registration)
                       ? IndiaDocumentKind.BillOfSupply
                       : IndiaDocumentKind.TaxInvoice);
        var lines = invoice.LineItems
            .Select((l, i) => (Line: l, Product: l.ProductId is { Length: > 0 } id ? data.GetProduct(id) : null, Number: i + 1))
            .ToList();
        return new Sale(invoice, customer, home, place, destination, shipTo, kind, toRupees.Value, lines);
    }
}
