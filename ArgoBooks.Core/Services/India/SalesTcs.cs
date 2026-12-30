using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>The TCS a sale collects under section 394(1): which lines take it, at what rate and on what amount.</summary>
public static class SalesTcs
{
    /// <summary>Whether the company collects TCS on its sales.</summary>
    public static bool Collects(CompanyData? data) => data != null && IndiaCompany.Is(data) && IndiaTcs.MustCollect(data.Settings.Company);

    /// <summary>Whether a document of this kind is a sale that collects TCS; notes and the business's own purchase documents never do.</summary>
    public static bool IsSale(IndiaDocumentKind? kind) =>
        kind is null or IndiaDocumentKind.TaxInvoice or IndiaDocumentKind.BillOfSupply or IndiaDocumentKind.Invoice;

    /// <summary>The buyer's PAN: the one inside their GSTIN, else the one on their record, or null.</summary>
    public static string? PanOf(Customer? customer)
    {
        if (IndiaInvoices.CustomerGstin(customer) is { Length: 15 } gstin && IndianIds.IsPan(gstin[2..12]))
            return gstin[2..12];
        return IndianIds.IsPan(customer?.India?.Pan) ? IndianIds.Clean(customer!.India!.Pan) : null;
    }

    /// <summary>Whether the buyer is outside India, which section 397(2)(d) spares the higher rate for a missing PAN.</summary>
    public static bool IsNonResident(Customer? customer) => customer?.India?.GstStatus == GstStatus.Overseas;

    /// <summary>The TCS goods on each line, or null for a line that takes none: every line when the company doesn't collect, the sale isn't in rupees or the document isn't a sale.</summary>
    public static IReadOnlyList<TcsLineMark?> Marks(CompanyData data, Customer? customer, IReadOnlyList<(LineItem Line, Product? Product)> lines,
        string? currency, IndiaDocumentKind? kind)
    {
        if (!Collects(data) || !IsSale(kind) || !MoneyFormat.IsRupees(string.IsNullOrEmpty(currency) ? "INR" : currency))
            return lines.Select(_ => (TcsLineMark?)null).ToList();
        var noPan = PanOf(customer) == null && !IsNonResident(customer);
        return lines.Select(l =>
        {
            if (l.Product?.India?.Tcs is not { } goods)
                return null;
            var charged = IndiaInvoices.ChargesGst(l.Line.TaxCodeId);
            return new TcsLineMark(goods, noPan ? IndiaTcs.NoPanRateFor(goods) : IndiaTcs.RateFor(goods), noPan, charged,
                charged ? IndiaInvoices.GstRate(l.Line, l.Product) : 0m, goods == TcsGoods.MotorVehicle ? IndiaTcs.MotorVehicleLimit : null);
        }).ToList();
    }

    /// <summary>The TCS on each kind of goods, in whole rupees, from the lines and their marks.</summary>
    public static List<InvoiceTcs> Rows(IReadOnlyList<LineItem> lines, IReadOnlyList<TcsLineMark?> marks, bool pricesIncludeTax)
    {
        var amounts = new List<(TcsLineMark Mark, decimal Amount)>();
        for (var i = 0; i < lines.Count && i < marks.Count; i++)
        {
            if (marks[i] is not { } mark)
                continue;
            var amount = mark.AmountOf(lines[i], pricesIncludeTax);
            if (mark.Takes(lines[i], amount))
                amounts.Add((mark, amount));
        }
        return amounts
            .GroupBy(a => a.Mark.Goods)
            .Select(g =>
            {
                var mark = g.First().Mark;
                var amount = g.Sum(a => a.Amount);
                return new InvoiceTcs
                {
                    Goods = g.Key, Code = IndiaTcs.CollectionCode(g.Key), Base = amount, Rate = mark.Rate,
                    Tcs = Math.Round(amount * mark.Rate / 100m, 0, MidpointRounding.AwayFromZero), NoPan = mark.NoPan
                };
            })
            .Where(t => t.Tcs > 0)
            .ToList();
    }

    /// <summary>The marks for a saved invoice's lines.</summary>
    public static IReadOnlyList<TcsLineMark?> Marks(CompanyData data, Invoice invoice, IndiaDocumentKind? kind) =>
        Marks(data, data.GetCustomer(invoice.CustomerId), Products(data, invoice.LineItems), invoice.OriginalCurrency, kind);

    /// <summary>Works an invoice made outside the editor out again, as a recurring copy or a converted quote, keeping its total in step.</summary>
    public static void Apply(CompanyData data, Invoice invoice, SalesTaxRulesService? rules = null)
    {
        var before = invoice.India?.TcsTotal ?? 0m;
        if (before == 0m && !Collects(data))
            return;
        var kind = invoice.India?.Kind ?? IndiaInvoices.DefaultKind(data, invoice.LineItems.Select(l => l.TaxCodeId), rules ?? SalesTaxRulesService.Shared);
        var rows = Rows(invoice.LineItems, Marks(data, invoice, kind), invoice.PricesIncludeTax);
        if (rows.Count == 0 && before == 0m)
            return;
        invoice.India ??= new InvoiceIndia { Kind = kind };
        invoice.India.Tcs = rows.Count == 0 ? null : rows;
        invoice.Total += invoice.India.TcsTotal - before;
    }

    /// <summary>The part of an invoice's figures that is TCS: what the buyer pays for the government rather than for the goods.</summary>
    public static decimal On(Invoice invoice) => invoice.India is { } india && IsSale(india.Kind) ? india.TcsTotal : 0m;

    /// <summary>The part of <paramref name="amount"/>, an invoice's total in any currency, that is TCS.</summary>
    public static decimal Collected(Invoice invoice, decimal amount) =>
        On(invoice) is > 0 and var tcs && invoice.Total != 0 ? amount * tcs / invoice.Total : 0m;

    private static List<(LineItem Line, Product? Product)> Products(CompanyData data, IEnumerable<LineItem> lines) =>
        lines.Select(l => (l, l.ProductId is { Length: > 0 } id ? data.GetProduct(id) : null)).ToList();
}
