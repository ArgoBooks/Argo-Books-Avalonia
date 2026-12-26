using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One sale or refund counted toward a bloc's distance-sales threshold: the member country, its signed amount before tax in the threshold's currency, and whether it waits for a rate.</summary>
internal readonly record struct DistanceSale(string Country, decimal Amount, bool Pending);

/// <summary>The sales a bloc's distance-sales threshold counts, shared by the code chooser and the unregistered sales list so both read the same figure.</summary>
internal static class BlocDistanceSales
{
    private const string DigitalServices = "digitalServices";
    private const string ServiceItem = "Service";

    /// <summary>Sales before tax, less refunds, of what other member countries tax for a seller abroad, to consumers there, dated between the two days.</summary>
    public static List<DistanceSale> Between(CompanyData data, SalesTaxRulesService rules, DateTime start, DateTime end, string member, string currency, SupplyPlace home)
    {
        var counted = new List<DistanceSale>();
        foreach (Revenue sale in data.Revenues.Where(r => r.Date.Date >= start && r.Date.Date <= end))
        {
            if (DistanceShare(data, rules, sale, sale.CustomerId, member, home) is { } share)
            {
                bool same = string.Equals(sale.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase);
                counted.Add(new DistanceSale(share.Country, share.Share * (same
                        ? sale.Total - sale.TaxAmount
                        : DisplayCurrency.FromUSD(sale.EffectiveSubtotalUSD, currency, sale.Date)),
                    !same && (sale.IsPendingConversion || !HasRate(currency, sale.Date))));
            }
        }

        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        Dictionary<Payment, decimal> fees = RefundAggregator.FeesReturned(data.Payments);
        foreach (Payment refund in data.Payments.Where(p => p.IsRefund && !p.IsBadDebt && p.Date.Date >= start && p.Date.Date <= end))
        {
            Revenue? sale = data.Revenues.FirstOrDefault(r => r.Id == refund.RevenueId)
                            ?? (string.IsNullOrEmpty(refund.InvoiceId) ? null : data.Revenues.FirstOrDefault(r => r.InvoiceId == refund.InvoiceId));
            string? customerId = string.IsNullOrEmpty(refund.CustomerId) ? sale?.CustomerId : refund.CustomerId;
            if (DistanceShare(data, rules, sale, customerId, member, home) is { } share)
            {
                decimal sales = RefundAggregator.SalesBeforeTax(refund, invoices, fees.GetValueOrDefault(refund));
                bool same = string.Equals(refund.OriginalCurrency, currency, StringComparison.OrdinalIgnoreCase);
                decimal salesUsd = refund.Amount == 0 ? 0m : sales * Math.Abs(refund.EffectiveAmountUSD) / Math.Abs(refund.Amount);
                counted.Add(new DistanceSale(share.Country, -share.Share * (same
                        ? sales
                        : DisplayCurrency.FromUSD(salesUsd, currency, refund.Date)),
                    !same && (refund.IsPendingConversion || !HasRate(currency, refund.Date))));
            }
        }

        return counted;
    }

    /// <summary>The business's own country and region as a place of supply.</summary>
    public static SupplyPlace HomePlace(CompanyData data, SalesTaxRulesService rules)
    {
        string? country = data.Settings.Company.Country;
        string code = rules.For(country)?.Country ?? Countries.Find(country)?.Code ?? country?.Trim().ToUpperInvariant() ?? string.Empty;
        return new SupplyPlace { Country = code, Region = RegionCodes.Normalize(country, data.Settings.Company.ProvinceState) };
    }

    // A customer in the home country with no region given is most likely local, so the business's own region stands in.
    public static SupplyPlace? PlaceOf(Address? address, SupplyPlace home, SalesTaxRulesService rules)
    {
        if (address == null || string.IsNullOrWhiteSpace(address.Country))
        {
            return null;
        }

        string country = rules.For(address.Country)?.Country ?? Countries.Find(address.Country)?.Code ?? address.Country.Trim().ToUpperInvariant();
        if (rules.CoveringCountry(country, address.ZipCode) is { } covering)
        {
            return new SupplyPlace { Country = covering, Region = string.Equals(covering, home.Country, StringComparison.OrdinalIgnoreCase) ? home.Region : null };
        }

        string? region = RegionCodes.Normalize(country, address.State);
        if (region == null && string.Equals(country, home.Country, StringComparison.OrdinalIgnoreCase))
        {
            region = home.Region;
        }

        return new SupplyPlace { Country = country, Region = region };
    }

    /// <summary>Whether a country taxes a foreign seller's goods or services to consumers there.</summary>
    public static bool Taxes(ForeignSellerRule? foreign, bool isService, string? kind) =>
        isService
            ? foreign?.ServicesToConsumers == ForeignSellerRule.Owed
              || (foreign?.ServicesToConsumers == ForeignSellerRule.DigitalOnly && kind == DigitalServices)
            : foreign?.GoodsToConsumers == ForeignSellerRule.Owed;

    /// <summary>The member country and the share of a sale the threshold counts, by line subtotal, or null when the sale is not to a consumer in another member country.</summary>
    private static (string Country, decimal Share)? DistanceShare(CompanyData data, SalesTaxRulesService rules, Revenue? sale, string? customerId, string member,
        SupplyPlace home)
    {
        Customer? customer = customerId is { } id ? data.GetCustomer(id) : null;
        SupplyPlace? place = PlaceOf(customer?.Address, home, rules) ?? sale?.SupplyPlace;
        if (place == null || string.Equals(place.Country, home.Country, StringComparison.OrdinalIgnoreCase) || rules.MemberOf(place.Country) != member)
        {
            return null;
        }

        string country = rules.For(place.Country)?.Country ?? place.Country.ToUpperInvariant();
        if (VatNumbers.CouldBeFrom(country, customer?.TaxNumber))
        {
            return null;
        }

        ForeignSellerRule? foreign = rules.ForeignSellersIn(place.Country, member);

        // A sale with no lines can't say what it sold, so it counts as goods.
        List<LineItem> lines = sale?.LineItems ?? [];
        decimal all = lines.Sum(l => l.Subtotal);
        if (all == 0)
        {
            return (country, Taxes(foreign, false, null) ? 1 : 0);
        }

        decimal counted = lines.Where(l => TaxedForSellerAbroad(data, l, foreign)).Sum(l => l.Subtotal);
        return (country, counted / all);
    }

    private static bool TaxedForSellerAbroad(CompanyData data, LineItem line, ForeignSellerRule? foreign)
    {
        Product? product = line.ProductId is { } productId ? data.GetProduct(productId) : null;
        return Taxes(foreign, product?.ItemType == ServiceItem, product?.TaxKind);
    }

    private static bool HasRate(string currency, DateTime date) =>
        UsdConversion.IsUsd(currency) || ExchangeRateService.Instance?.GetExchangeRate("USD", currency, date.Date) > 0;
}
