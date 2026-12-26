using System.Net;

namespace ArgoBooks.Core.Services.Integrations;

// Wire types for argorobots.com/api/shopify. Money is an integer in minor units of the shop's currency, converted with ArgoMoney.ToDecimal, and every id is a Shopify gid.

public record ShopifyTaxLine(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("rate_percent")] decimal RatePercent,
    [property: JsonPropertyName("amount")] long Amount);

/// <summary>One line of an order; <see cref="IsGiftCard"/> marks a gift card being sold, which the order's subtotal, tax and total still include.</summary>
public record ShopifyLine(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("sku")] string? Sku,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("unit_price")] long UnitPrice,
    [property: JsonPropertyName("discount")] long Discount,
    [property: JsonPropertyName("tax_lines")] IReadOnlyList<ShopifyTaxLine> TaxLines,
    [property: JsonPropertyName("variant_title")] string? VariantTitle = null,
    [property: JsonPropertyName("is_gift_card")] bool IsGiftCard = false);

/// <summary>A payment processing fee and the tax charged on it.</summary>
public record ShopifyFee(
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("tax")] long Tax);

/// <summary>An order as the store has it now; <see cref="FeesUnknown"/> is true when a fee in another currency was left out of <see cref="Fees"/>.</summary>
public record ShopifyOrder(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("processed_on")] string ProcessedOn,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("taxes_included")] bool TaxesIncluded,
    [property: JsonPropertyName("customer_name")] string? CustomerName,
    [property: JsonPropertyName("country")] string? Country,
    [property: JsonPropertyName("region")] string? Region,
    [property: JsonPropertyName("subtotal")] long Subtotal,
    [property: JsonPropertyName("discount")] long Discount,
    [property: JsonPropertyName("shipping")] long Shipping,
    [property: JsonPropertyName("tax")] long Tax,
    [property: JsonPropertyName("total")] long Total,
    [property: JsonPropertyName("lines")] IReadOnlyList<ShopifyLine> Lines,
    [property: JsonPropertyName("shipping_tax_lines")] IReadOnlyList<ShopifyTaxLine> ShippingTaxLines,
    [property: JsonPropertyName("fees")] IReadOnlyList<ShopifyFee> Fees,
    [property: JsonPropertyName("fees_unknown")] bool FeesUnknown)
{
    /// <summary>The order without the gift cards it sold, since a gift card becomes income when it is spent, or null when it sold nothing else.</summary>
    public ShopifyOrder? WithoutGiftCards()
    {
        if (Lines?.Any(l => l.IsGiftCard) != true) return this;

        var cards = Lines.Where(l => l.IsGiftCard).ToList();
        if (cards.Count == Lines.Count) return null;

        long price = cards.Sum(l => l.UnitPrice * l.Quantity - l.Discount);
        long tax = cards.Sum(l => (l.TaxLines ?? []).Sum(t => t.Amount));
        return this with
        {
            Lines = Lines.Where(l => !l.IsGiftCard).ToList(),
            Subtotal = Subtotal - price,
            Discount = Discount - cards.Sum(l => l.Discount),
            Tax = Tax - tax,
            Total = Total - price - (TaxesIncluded ? 0 : tax)
        };
    }
}

public record ShopifyRefund(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("order_id")] string OrderId,
    [property: JsonPropertyName("order_name")] string OrderName,
    [property: JsonPropertyName("created_on")] string CreatedOn,
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("tax")] long Tax,
    [property: JsonPropertyName("currency")] string Currency);

public record ShopifyPayout(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("issued_on")] string IssuedOn,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("net")] long Net,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("order_count")] int OrderCount);

/// <summary>What can be brought in now, and how many orders wait for a paid plan.</summary>
public record ShopifyCounts(
    [property: JsonPropertyName("orders")] int Orders,
    [property: JsonPropertyName("refunds")] int Refunds,
    [property: JsonPropertyName("payouts")] int Payouts,
    [property: JsonPropertyName("held_for_plan")] int HeldForPlan);

/// <summary>One page of a sync; <see cref="Counts"/>, payouts and refunds of orders already in the books come on the first page only.</summary>
public record ShopifyPendingPage(
    [property: JsonPropertyName("orders")] IReadOnlyList<ShopifyOrder> Orders,
    [property: JsonPropertyName("refunds")] IReadOnlyList<ShopifyRefund> Refunds,
    [property: JsonPropertyName("payouts")] IReadOnlyList<ShopifyPayout> Payouts,
    [property: JsonPropertyName("counts")] ShopifyCounts? Counts,
    [property: JsonPropertyName("has_more")] bool HasMore,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("plan")] string? Plan,
    [property: JsonPropertyName("license_key")] string? LicenseKey,
    [property: JsonPropertyName("reading")] bool Reading = false);

public record ShopifyPendingCounts(
    [property: JsonPropertyName("counts")] ShopifyCounts Counts,
    [property: JsonPropertyName("plan")] string? Plan,
    [property: JsonPropertyName("license_key")] string? LicenseKey,
    [property: JsonPropertyName("last_import_at")] DateTime? LastImportAt);

public record ShopifyShopInfo(
    [property: JsonPropertyName("domain")] string Domain,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("currency")] string? Currency,
    [property: JsonPropertyName("timezone")] string? Timezone);

/// <summary>The pair-claim answer as the server sends it, with the store nested.</summary>
public record ShopifyPairClaimResponse(
    [property: JsonPropertyName("connection_token")] string ConnectionToken,
    [property: JsonPropertyName("shop")] ShopifyShopInfo Shop,
    [property: JsonPropertyName("import_from")] DateTime? ImportFrom,
    [property: JsonPropertyName("plan")] string Plan,
    [property: JsonPropertyName("license_key")] string? LicenseKey);

/// <summary>A claimed pairing code: the connection token, the store, the first day offered (null until the store has one), the plan and, on a paid plan, the Premium key.</summary>
public record ShopifyPairResult(
    string ConnectionToken,
    string ShopDomain,
    string ShopName,
    string? Currency,
    string? Timezone,
    DateTime? ImportFrom,
    string Plan,
    string? LicenseKey)
{
    public static ShopifyPairResult From(ShopifyPairClaimResponse wire) => new(
        wire.ConnectionToken,
        wire.Shop.Domain,
        wire.Shop.Name,
        wire.Shop.Currency,
        wire.Shop.Timezone,
        wire.ImportFrom,
        wire.Plan,
        wire.LicenseKey);
}

/// <summary>A refusal from the Shopify endpoints; <see cref="Code"/> is the server's errorCode, such as CONNECTION_REPLACED or SHOP_UNINSTALLED.</summary>
public class ShopifyApiException(string code, string message, HttpStatusCode? status = null, TimeSpan? retryAfter = null)
    : Exception(message)
{
    public string Code { get; } = code;

    public HttpStatusCode? Status { get; } = status;

    /// <summary>How long to wait before trying again, sent with RATE_LIMITED.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
