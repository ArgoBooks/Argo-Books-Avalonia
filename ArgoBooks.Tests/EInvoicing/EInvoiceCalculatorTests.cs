using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>Line amounts, the VAT breakdown and totals worked out the way EN 16931 checks them.</summary>
public class EInvoiceCalculatorTests
{
    private static EInvoiceLine Line(decimal quantity, decimal price, string category = "S", decimal? rate = 19m) =>
        new() { Quantity = quantity, NetPrice = price, VatCategory = category, VatRate = rate };

    [Fact]
    public void VatIsWorkedOutOncePerRate_OnTheSumOfRoundedLines()
    {
        var document = new EInvoiceDocument { Lines = [Line(1, 0.335m), Line(1, 0.335m)] };

        EInvoiceCalculator.Complete(document);

        Assert.Equal([0.34m, 0.34m], document.Lines.Select(l => l.NetAmount));
        var row = Assert.Single(document.VatBreakdown);
        Assert.Equal(0.68m, row.TaxableAmount);
        Assert.Equal(0.13m, row.TaxAmount);
        Assert.Equal(0.81m, document.Totals.Payable);
    }

    [Fact]
    public void MixedRates_GetARowEach_WithAllowancesAndChargesInTheirOwnCategory()
    {
        var document = new EInvoiceDocument
        {
            Lines = [Line(2, 50m), Line(1, 20m, rate: 7m), Line(1, 30m, "O", null)],
            AllowancesCharges =
            [
                new EInvoiceAllowanceCharge { Amount = 10m, VatCategory = "S", VatRate = 19m, Reason = "Discount" },
                new EInvoiceAllowanceCharge { IsCharge = true, Amount = 5m, VatCategory = "S", VatRate = 7m, Reason = "Shipping" }
            ]
        };

        EInvoiceCalculator.Complete(document);

        Assert.Equal(3, document.VatBreakdown.Count);
        Assert.Equal((90m, 17.10m), (document.VatBreakdown[0].TaxableAmount, document.VatBreakdown[0].TaxAmount));
        Assert.Equal((25m, 1.75m), (document.VatBreakdown[1].TaxableAmount, document.VatBreakdown[1].TaxAmount));
        Assert.Equal(("O", 30m, 0m), (document.VatBreakdown[2].Category, document.VatBreakdown[2].TaxableAmount, document.VatBreakdown[2].TaxAmount));
        var t = document.Totals;
        Assert.Equal((150m, 10m, 5m, 145m, 18.85m, 163.85m), (t.LineNetTotal, t.AllowanceTotal, t.ChargeTotal, t.TaxExclusive, t.TaxTotal, t.TaxInclusive));
    }

    [Fact]
    public void LineAllowances_AndBaseQuantity_SetTheLineAmount()
    {
        var line = Line(3, 12.5m);
        line.BaseQuantity = 10;
        line.AllowancesCharges.Add(new EInvoiceAllowanceCharge { Amount = 0.5m, Reason = "Discount" });

        Assert.Equal(3.25m, EInvoiceCalculator.LineNet(line));
    }

    [Fact]
    public void ThePriceTheCustomerWasTold_PutsTheCentsLeftOverInRounding()
    {
        var document = new EInvoiceDocument { Lines = [Line(3, 8.403361m)] };

        EInvoiceCalculator.Complete(document, payableTarget: 30.01m);

        Assert.Equal(30.00m, document.Totals.TaxInclusive);
        Assert.Equal(0.01m, document.Totals.Rounding);
        Assert.Equal(30.01m, document.Totals.Payable);
    }

    [Fact]
    public void TheTaxCurrencyTotal_UsesTheRate()
    {
        var document = new EInvoiceDocument { TaxCurrency = "RON", Lines = [Line(1, 100m)] };

        EInvoiceCalculator.Complete(document, taxCurrencyRate: 4.97m);

        Assert.Equal(94.43m, document.Totals.TaxTotalInTaxCurrency);
    }

    [Fact]
    public void ExemptionReasons_StayOnTheirRow()
    {
        var document = new EInvoiceDocument
        {
            Lines = [Line(1, 10m, "E", 0m)],
            VatBreakdown = [new EInvoiceVatBreakdown { Category = "E", Rate = 0m, ExemptionReason = "Article 132", ExemptionReasonCode = "VATEX-EU-132" }]
        };

        EInvoiceCalculator.Complete(document);

        Assert.Equal(("Article 132", "VATEX-EU-132", 10m), (document.VatBreakdown[0].ExemptionReason, document.VatBreakdown[0].ExemptionReasonCode, document.VatBreakdown[0].TaxableAmount));
    }

    [Fact]
    public void Split_AddsUpExactly_AndSharesEquallyWithoutWeights()
    {
        Assert.Equal([3.33m, 3.33m, 3.34m], EInvoiceCalculator.Split(10m, [1m, 1m, 1m]));
        Assert.Equal([8.18m, 1.82m], EInvoiceCalculator.Split(10m, [90m, 20m]));
        Assert.Equal([5m, 5m], EInvoiceCalculator.Split(10m, [0m, 0m]));
        Assert.Empty(EInvoiceCalculator.Split(10m, []));
    }
}
