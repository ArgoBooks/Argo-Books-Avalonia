using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>One line of the Shopify preview: what comes in and where it goes on the left, the amount on the right, and whether it sits under the line above.</summary>
public sealed record ShopifyPreviewRow(string Label, string Amount, bool IsSub)
{
    /// <summary>A sentence under the rows, such as the orders waiting for a paid plan, with no amount.</summary>
    public bool IsNote => Amount.Length == 0;
}

/// <summary>The lines of the Shopify preview, with every total in the company's currency.</summary>
public static class ShopifyPreviewRows
{
    private const string Minus = "\u2212";

    public static IReadOnlyList<ShopifyPreviewRow> Build(ShopifySyncPreview preview, CompanyData data, int leftOut, SalesTaxRulesService? rules = null)
    {
        var display = data.Settings.Localization.Currency;
        var rows = new List<ShopifyPreviewRow>();
        var sold = preview.Sold;

        int orders = sold.Count;
        if (orders > 0)
        {
            rows.Add(new ShopifyPreviewRow(
                orders == 1 ? "1 order → Revenue".Translate() : "{0} orders → Revenue".TranslateFormat(orders),
                Total(preview.Sales, display), false));

            foreach (var group in TaxGroups(sold, data, rules ?? SalesTaxRulesService.Shared))
                rows.Add(new ShopifyPreviewRow(
                    group.Orders == 1
                        ? "{0}, on 1 order".TranslateFormat(group.Name)
                        : "{0}, on {1} orders".TranslateFormat(group.Name, group.Orders),
                    Total(group.Taxes, display), true));
        }

        int refunds = preview.Refunds.Count;
        if (refunds > 0)
        {
            var total = Total(preview.RefundAmounts, display);
            rows.Add(new ShopifyPreviewRow(
                refunds == 1 ? "1 refund → linked to its order".Translate() : "{0} refunds → linked to their orders".TranslateFormat(refunds),
                total == CurrencyService.PendingMarker ? total : Minus + total, false));
        }

        if (preview.Fees.Count > 0)
            rows.Add(new ShopifyPreviewRow("Shopify fees → Expenses".Translate(), Total(preview.Fees, display), false));

        int payouts = preview.Payouts.Count;
        if (payouts > 0)
        {
            rows.Add(new ShopifyPreviewRow(
                payouts == 1 ? "1 payout → Banking, ready to match".Translate() : "{0} payouts → Banking, ready to match".TranslateFormat(payouts),
                Total(PayoutAmounts(preview), display), false));
        }

        int giftCards = preview.Orders.Count(o => o.Lines?.Any(l => l.IsGiftCard) == true);
        if (giftCards > 0)
            rows.Add(new ShopifyPreviewRow(
                giftCards == 1
                    ? "Gift cards sold on 1 order count as sales when they are spent.".Translate()
                    : "Gift cards sold on {0} orders count as sales when they are spent.".TranslateFormat(giftCards),
                string.Empty, false));

        if (FeesLeftOutText(preview) is { } feesLeftOut)
            rows.Add(new ShopifyPreviewRow(feesLeftOut, string.Empty, false));

        if (preview.HeldForPlan > 0)
            rows.Add(new ShopifyPreviewRow(
                preview.HeldForPlan == 1
                    ? "1 more order this month waits for a paid plan.".Translate()
                    : "{0} more orders this month wait for a paid plan.".TranslateFormat(preview.HeldForPlan),
                string.Empty, false));

        if (leftOut > 0)
            rows.Add(new ShopifyPreviewRow(IntegrationImportFlow.FiledText(leftOut), string.Empty, false));

        return rows;
    }

    /// <summary>The sentence about the orders whose Shopify fees came in another currency and stay out of the books, or null when there are none.</summary>
    internal static string? FeesLeftOutText(ShopifySyncPreview preview) =>
        preview.Orders.Count(o => o.FeesUnknown) switch
        {
            0 => null,
            1 => "Shopify fees on 1 order are in another currency and are left out.".Translate(),
            var n => "Shopify fees on {0} orders are in another currency and are left out.".TranslateFormat(n)
        };

    /// <summary>Each payout's net, in its own currency, on the day it was issued.</summary>
    public static IReadOnlyList<IncomingAmount> PayoutAmounts(ShopifySyncPreview preview) =>
        preview.Payouts.Select(p => Incoming(p.Net, p.Currency, p.IssuedOn)).ToList();

    private sealed record TaxGroup(string Name, List<IncomingAmount> Taxes)
    {
        public int Orders => Taxes.Count;
    }

    /// <summary>The orders by the tax code the import gives each, in the order the codes first appear, with each order's tax.</summary>
    private static List<TaxGroup> TaxGroups(IReadOnlyList<ShopifyOrder> orders, CompanyData data, SalesTaxRulesService rules)
    {
        var catalog = new TaxCodeCatalog(data, rules);
        var mapper = new ShopifyTaxMapper(data, catalog, new TaxCodeChooser(data, catalog, rules), rules);
        var groups = new Dictionary<string, TaxGroup>(StringComparer.Ordinal);
        var result = new List<TaxGroup>();
        var made = new List<TaxCode>();
        try
        {
            foreach (var order in orders)
            {
                var date = ParseDate(order.ProcessedOn);
                var customerId = ImportLookup.FindCustomer(data, null, order.CustomerName?.Trim())?.Id;
                var tax = mapper.Map(order, date, customerId);
                made.AddRange(tax.NewCodes);

                var key = tax.CodeId ?? string.Empty;
                if (!groups.TryGetValue(key, out var group))
                {
                    group = new TaxGroup(catalog.Resolve(tax.CodeId, date)?.Name ?? "No tax code".Translate(), []);
                    groups.Add(key, group);
                    result.Add(group);
                }
                group.Taxes.Add(Incoming(order.Tax, order.Currency, order.ProcessedOn));
            }
        }
        finally
        {
            // The mapper adds a code for taxes no code pairs with, which only the import itself should keep.
            foreach (var code in made)
                data.TaxCodes.Remove(code);
        }

        return result;
    }

    private static IncomingAmount Incoming(long minor, string? currency, string day)
    {
        var code = ImportLookup.NormalizeCurrency(currency);
        return new IncomingAmount(ArgoMoney.ToDecimal(minor, code), code, ParseDate(day));
    }

    private static DateTime ParseDate(string? day) =>
        DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.Today;

    /// <summary>The amounts in the company's currency, each converted at its own date, or Pending while a rate is missing.</summary>
    private static string Total(IEnumerable<IncomingAmount> amounts, string display) =>
        DisplayCurrency.TrySumFromNative(amounts, a => a.Amount, a => a.Currency, a => a.Date,
            (amount, currency, date) => DisplayCurrency.FromNative(amount, currency, display, date), out var total)
            ? CurrencyInfo.GetByCode(display).Format(total)
            : CurrencyService.PendingMarker;
}
