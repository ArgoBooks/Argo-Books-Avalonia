using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>Converts amounts to pesos, which every BIR book, list and form is kept in, each at its record's own rate.</summary>
public sealed class BirPesos
{
    public const string Code = "PHP";

    /// <summary>True when an amount is still waiting for its exchange rate, so it counts as 0 for now.</summary>
    public bool Pending { get; private set; }

    public decimal Of(decimal amount, string? currency, bool waiting, decimal usdPerUnit, DateTime date)
    {
        if (amount == 0)
            return 0m;
        string from = string.IsNullOrEmpty(currency) ? "USD" : currency;
        if (SalesTaxReturns.InCurrency(amount, from, waiting, usdPerUnit, date, Code) is { } pesos)
            return BirWithholding.Cents(pesos);
        Pending = true;
        return 0m;
    }

    public decimal Of(Invoice invoice, decimal amount) =>
        Of(amount, invoice.OriginalCurrency, invoice.IsPendingConversion, SalesTaxReturns.UsdPerUnit(invoice), invoice.IssueDate);

    public decimal Of(Transaction record, decimal amount) =>
        Of(amount, record.OriginalCurrency, record.IsPendingConversion, SalesTaxReturns.UsdPerUnit(record), record.Date);

    /// <summary>A payment's amount in pesos, at the rate of the day it was made.</summary>
    public decimal Of(Payment payment, decimal amount) =>
        Of(amount, payment.OriginalCurrency, payment.IsPendingConversion, SalesTaxReturns.UsdPerUnit(payment), payment.Date);

    /// <summary>An amount not saved yet in pesos at the day's rate, or null while the rate is missing.</summary>
    public static decimal? AtRate(decimal amount, string? currency, DateTime date)
    {
        if (string.IsNullOrEmpty(currency) || string.Equals(currency, Code, StringComparison.OrdinalIgnoreCase))
            return amount;
        decimal rate = ExchangeRateService.Instance?.GetExchangeRate(currency, Code, date.Date) ?? -1m;
        return rate > 0 ? BirWithholding.Cents(amount * rate) : null;
    }

    public static bool IsPesos(string? currency) => string.Equals(currency, Code, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A sale's amount before VAT split the way BIR lists it: VATable, zero-rated and VAT-exempt, with the VAT, in the sale's currency.</summary>
public sealed record BirSaleSplit(decimal Vatable, decimal ZeroRated, decimal Exempt, decimal Vat)
{
    public decimal Net => Vatable + ZeroRated + Exempt;

    public BirSaleSplit Times(decimal share) => new(Vatable * share, ZeroRated * share, Exempt * share, Vat * share);

    public BirSaleSplit In(Func<decimal, decimal> pesos)
    {
        decimal zero = pesos(ZeroRated), exempt = pesos(Exempt), vat = pesos(Vat);
        return new BirSaleSplit(pesos(Net + Vat) - vat - zero - exempt, zero, exempt, vat);
    }
}

/// <summary>A Philippine company's sales as BIR counts them: each line under its tax code's treatment.</summary>
public static class BirSales
{
    /// <summary>An invoice's lines split by the treatment of their tax codes, the fee, shipping and discount shared over them as the invoice shared them.</summary>
    public static BirSaleSplit Split(CompanyData data, Invoice invoice)
    {
        decimal net = invoice.Total - invoice.TaxAmount - Math.Max(0m, invoice.SecurityDeposit);
        var catalog = new TaxCodeCatalog(data);
        List<LineItem> lines = invoice.LineItems;
        if (lines.All(l => string.IsNullOrEmpty(l.TaxCodeId)))
            return Whole(net, invoice.TaxAmount, null);

        decimal subtotal = InvoiceMath.Subtotal(lines);
        decimal zero = 0m, exempt = 0m, all = 0m;
        foreach (LineItem line in lines)
        {
            ResolvedTaxCode? code = catalog.Resolve(line.TaxCodeId, invoice.IssueDate);
            decimal share = subtotal != 0 ? line.Subtotal / subtotal : 1m / lines.Count;
            decimal amount = share * (invoice.PricesIncludeTax && code != null ? 100m / (100m + code.Percent) : 1m);
            all += amount;
            if (code?.Treatment == TaxTreatment.ZeroRated)
                zero += amount;
            else if (code?.Treatment is TaxTreatment.Exempt or TaxTreatment.OutOfScope)
                exempt += amount;
        }

        if (all == 0)
            return Whole(net, invoice.TaxAmount, null);
        decimal zeroRated = BirWithholding.Cents(net * zero / all), exemptSales = BirWithholding.Cents(net * exempt / all);
        return new BirSaleSplit(net - zeroRated - exemptSales, zeroRated, exemptSales, invoice.TaxAmount);
    }

    /// <summary>A sale without an invoice under its own tax code.</summary>
    public static BirSaleSplit Split(CompanyData data, Revenue sale) =>
        Whole(sale.Total - sale.TaxAmount, sale.TaxAmount, new TaxCodeCatalog(data).Resolve(sale.TaxCodeId, sale.Date)?.Treatment);

    private static BirSaleSplit Whole(decimal net, decimal vat, TaxTreatment? treatment) => treatment switch
    {
        TaxTreatment.ZeroRated => new BirSaleSplit(0m, net, 0m, vat),
        TaxTreatment.Exempt or TaxTreatment.OutOfScope => new BirSaleSplit(0m, 0m, net, vat),
        _ => vat != 0 ? new BirSaleSplit(net, 0m, 0m, vat) : new BirSaleSplit(0m, 0m, net, 0m),
    };

    /// <summary>The sales the books count: revenue a customer paid without an invoice, since an invoiced sale is counted from its invoice.</summary>
    public static IEnumerable<Revenue> WithoutInvoice(CompanyData data) =>
        data.Revenues.Where(r => string.IsNullOrEmpty(r.InvoiceId) && r.Total != 0);

    /// <summary>The withholding a customer takes on each collection of an invoice, in the invoice's currency: its share of the payment, and on the collection that settles the invoice what is left.</summary>
    public static Dictionary<string, decimal> WithheldByCollection(CompanyData data, Invoice invoice)
    {
        var shares = new Dictionary<string, decimal>(StringComparer.Ordinal);
        decimal full = invoice.BirCwt?.Tax ?? 0m;
        if (full <= 0)
            return shares;
        decimal due = invoice.Total - full;
        decimal paid = 0m, given = 0m;
        foreach (Payment payment in Collections(data, invoice))
        {
            paid += payment.Amount;
            decimal share = paid >= due - 0.005m ? full - given : Math.Min(full - given, BirWithholding.Cents(due > 0 ? full * payment.Amount / due : 0m));
            shares[payment.Id] = share;
            given += share;
        }

        return shares;
    }

    public static IEnumerable<Payment> Collections(CompanyData data, Invoice invoice) =>
        data.Payments.Where(p => p.InvoiceId == invoice.Id && !p.IsRefund && !p.IsCreditNote && p.Amount > 0).OrderBy(p => p.Date).ThenBy(p => p.Id, StringComparer.Ordinal);
}
