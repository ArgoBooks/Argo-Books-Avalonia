using ArgoBooks.Core.Services;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class ReceiptParserTests
{
    private const string Plain = """
        {"supplierName":"Harbourfront Bistro","transactionDate":"2026-12-21","subtotal":44.90,
         "taxes":[{"name":"HST","amount":5.84,"percent":13}],"totalAmount":50.74,"currency":"CAD","paymentMethod":"Credit Card",
         "lineItems":[{"description":"Lunch special","quantity":2,"unitPrice":18.50,"totalPrice":37.00,"confidence":0.9}],
         "confidence":0.92}
        """;

    private const string WithExtras = """
        {"supplierName":"Harbourfront Bistro","transactionDate":"2026-12-21","subtotal":44.90,
         "taxes":[{"name":"HST","amount":5.84,"percent":13}],"totalAmount":50.74,"currency":"CAD","paymentMethod":"Credit Card",
         "lineItems":[{"description":"Lunch special","quantity":2,"unitPrice":18.50,"totalPrice":37.00,"confidence":0.9}],
         "confidence":0.92,
         "fieldConfidence":{"supplierName":0.97,"transactionDate":0.5,"totalAmount":1.4,"taxes":-1},
         "receiptNumber":"4471","cardLast4":4421,"supplierTaxNumber":"81442 7719 RT0001",
         "imageProblems":["faint","glare"],"orientation":90}
        """;

    [Fact]
    public void AReplyWithoutExtrasReadsAsBefore()
    {
        var result = GeminiReceiptScannerService.ParseResponse(Plain);

        Assert.True(result.IsSuccess);
        Assert.Equal("Harbourfront Bistro", result.SupplierName);
        Assert.Equal(50.74m, result.TotalAmount);
        Assert.Equal(44.90m, result.Subtotal);
        Assert.Single(result.LineItems);
        Assert.False(result.HasExtras);
        Assert.Null(result.SupplierConfidence);
        Assert.Null(result.ReceiptNumber);
        Assert.Null(result.CardLast4);
        Assert.Empty(result.ImageProblems);
        Assert.Null(result.Orientation);
    }

    [Fact]
    public void ExtrasAreReadAndKeptInRange()
    {
        var result = GeminiReceiptScannerService.ParseResponse(WithExtras);

        Assert.True(result.IsSuccess);
        Assert.True(result.HasExtras);
        Assert.Equal(0.97, result.SupplierConfidence);
        Assert.Equal(0.5, result.DateConfidence);
        Assert.Equal(1.0, result.TotalConfidence);
        Assert.Equal(0.0, result.TaxConfidence);
        Assert.Equal("4471", result.ReceiptNumber);
        Assert.Equal("4421", result.CardLast4);
        Assert.Equal("81442 7719 RT0001", result.SupplierTaxNumber);
        Assert.Equal(["faint", "glare"], result.ImageProblems);
        Assert.Equal(90, result.Orientation);
        Assert.Equal(50.74m, result.TotalAmount);
    }

    [Fact]
    public void NullExtrasAndOddOrientationsLeaveThemEmpty()
    {
        var result = GeminiReceiptScannerService.ParseResponse("""
            {"supplierName":"Shop","totalAmount":10,"receiptNumber":null,"cardLast4":"null","orientation":45,"imageProblems":null}
            """);

        Assert.True(result.HasExtras);
        Assert.Null(result.ReceiptNumber);
        Assert.Null(result.CardLast4);
        Assert.Null(result.Orientation);
        Assert.Empty(result.ImageProblems);
    }
}
