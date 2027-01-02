namespace ArgoBooks.Core.Services.Integrations;

// Wire types for argorobots.com/api/salla, which reads the store's orders and refunds from Salla's Merchant API. Money is in SAR halalas.

public record SallaLine(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("sku")] string? Sku,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("unit_price")] long UnitPrice);

/// <summary>An order as the store has it, with the ZATCA invoice Salla issued for it.</summary>
/// <param name="PaymentMethod">How it was paid: mada, credit_card, stc_pay, apple_pay, google_pay, bank, cod, tabby or tamara.</param>
/// <param name="CardScheme">For Apple Pay and Google Pay, the card behind it, which sets Salla's rate: mada or credit.</param>
/// <param name="InvoiceNumber">The number of the simplified tax invoice Salla issued and reported to ZATCA for the order.</param>
public record SallaOrder(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("reference_id")] string ReferenceId,
    [property: JsonPropertyName("date")] string Date,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("customer_name")] string? CustomerName,
    [property: JsonPropertyName("city")] string? City,
    [property: JsonPropertyName("payment_method")] string PaymentMethod,
    [property: JsonPropertyName("card_scheme")] string? CardScheme,
    [property: JsonPropertyName("sub_total")] long SubTotal,
    [property: JsonPropertyName("shipping")] long Shipping,
    [property: JsonPropertyName("discount")] long Discount,
    [property: JsonPropertyName("tax")] long Tax,
    [property: JsonPropertyName("total")] long Total,
    [property: JsonPropertyName("invoice_number")] string? InvoiceNumber,
    [property: JsonPropertyName("invoice_uuid")] string? InvoiceUuid,
    [property: JsonPropertyName("lines")] IReadOnlyList<SallaLine> Lines);

/// <summary>A refund, with the credit note Salla issued for it.</summary>
public record SallaRefund(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("order_id")] string OrderId,
    [property: JsonPropertyName("order_reference")] string OrderReference,
    [property: JsonPropertyName("date")] string Date,
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("tax")] long Tax,
    [property: JsonPropertyName("credit_note_number")] string? CreditNoteNumber);

public record SallaCounts(
    [property: JsonPropertyName("orders")] int Orders,
    [property: JsonPropertyName("refunds")] int Refunds);

/// <summary>One page of a sync.</summary>
public record SallaPendingPage(
    [property: JsonPropertyName("orders")] IReadOnlyList<SallaOrder> Orders,
    [property: JsonPropertyName("refunds")] IReadOnlyList<SallaRefund> Refunds,
    [property: JsonPropertyName("counts")] SallaCounts? Counts,
    [property: JsonPropertyName("has_more")] bool HasMore,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);
