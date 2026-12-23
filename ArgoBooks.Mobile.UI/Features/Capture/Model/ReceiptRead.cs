using ArgoBooks.Core.Services;

namespace ArgoBooks.Mobile.UI.Features.Capture.Model;

/// <summary>What the AI read off one receipt, kept beside the draft so reopening it never reads it twice.</summary>
public sealed class ReceiptRead
{
    public string? Supplier { get; set; }

    public DateOnly? Date { get; set; }

    public decimal? Subtotal { get; set; }

    public decimal? Tax { get; set; }

    public List<ReadTaxLine> TaxLines { get; set; } = [];

    public decimal? Total { get; set; }

    public decimal? Discount { get; set; }

    public decimal? Shipping { get; set; }

    /// <summary>The ISO code the receipt is in, such as "CAD", or null when it gave no clue.</summary>
    public string? Currency { get; set; }

    /// <summary>The method as the AI names it: "Credit Card", "Debit Card", "Cash", "Check" or null.</summary>
    public string? PaymentMethod { get; set; }

    public List<ReadLine> Lines { get; set; } = [];

    public double Confidence { get; set; }

    public double? SupplierConfidence { get; set; }

    public double? DateConfidence { get; set; }

    public double? TotalConfidence { get; set; }

    public double? TaxConfidence { get; set; }

    public string? ReceiptNumber { get; set; }

    public string? CardLast4 { get; set; }

    public string? SupplierTaxNumber { get; set; }

    public List<string> ImageProblems { get; set; } = [];

    public bool HasExtras { get; set; }

    public static ReceiptRead From(ReceiptScanResult result) => new()
    {
        Supplier = string.IsNullOrWhiteSpace(result.SupplierName) ? null : result.SupplierName.Trim(),
        Date = result.TransactionDate is { } date ? DateOnly.FromDateTime(date) : null,
        Subtotal = result.Subtotal,
        Tax = result.TaxAmount,
        TaxLines = result.TaxLines.Select(t => new ReadTaxLine { Name = t.Name, Amount = t.Amount, Percent = t.Percent }).ToList(),
        Total = result.TotalAmount,
        Discount = result.Discount,
        Shipping = result.Shipping,
        Currency = string.IsNullOrWhiteSpace(result.CurrencyCode) ? null : result.CurrencyCode.Trim().ToUpperInvariant(),
        PaymentMethod = result.PaymentMethod,
        Lines = result.LineItems.Select(l => new ReadLine
        {
            Description = l.Description,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice,
            Total = l.TotalPrice,
            Confidence = l.Confidence
        }).ToList(),
        Confidence = result.Confidence,
        SupplierConfidence = result.SupplierConfidence,
        DateConfidence = result.DateConfidence,
        TotalConfidence = result.TotalConfidence,
        TaxConfidence = result.TaxConfidence,
        ReceiptNumber = result.ReceiptNumber,
        CardLast4 = result.CardLast4,
        SupplierTaxNumber = result.SupplierTaxNumber,
        ImageProblems = result.ImageProblems.ToList(),
        HasExtras = result.HasExtras
    };
}

public sealed class ReadTaxLine
{
    public string Name { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public decimal? Percent { get; set; }

    public ScannedTaxLine ToScanned() => new(Name, Amount, Percent);
}

public sealed class ReadLine
{
    public string Description { get; set; } = string.Empty;

    public decimal Quantity { get; set; } = 1;

    public decimal UnitPrice { get; set; }

    public decimal Total { get; set; }

    public double Confidence { get; set; }
}
