using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Pakistani;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Pakistan;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Pakistan;

/// <summary>FBR's figures for each line, note, date and number, with the design doc's amounts as the expected values.</summary>
public sealed class FbrRulesTests
{
    private static LineItem Metres(decimal metres, decimal price, string hs = "5209.3200") =>
        new() { Description = "Cloth", Quantity = metres, UnitPrice = price, Unit = "Meter", HsnCode = hs };

    private static Invoice Sale(FbrBuyerType buyer, string? saleType = null, params LineItem[] lines) => new()
    {
        IssueDate = new DateTime(2027, 2, 6), LineItems = [.. lines],
        Pakistan = new InvoicePakistan { BuyerType = buyer, SaleType = saleType ?? FbrDigitalInvoicing.StandardSaleType }
    };

    [Fact]
    public void ARegisteredBuyer_PaysSalesTaxAlone()
    {
        var lines = FbrDigitalInvoicing.Lines(Sale(FbrBuyerType.Registered, null, Metres(4000, 346m)), FbrBuyerType.Registered);

        var line = Assert.Single(lines);
        Assert.Equal((1_384_000m, 249_120m, 0m, 0m, 1_633_120m), (line.Value, line.SalesTax, line.FurtherTax, line.Withheld, line.Total));
        Assert.Equal("18%", line.RateText);
    }

    [Fact]
    public void AnUnregisteredBuyer_AlsoPaysFurtherTax_OnEachLine()
    {
        var draft = FbrDigitalInvoicing.Lines(Sale(FbrBuyerType.Unregistered, null, Metres(300, 420m), Metres(250, 310m)), FbrBuyerType.Unregistered);
        var printed = FbrDigitalInvoicing.Lines(Sale(FbrBuyerType.Unregistered, null, Metres(250, 380m), Metres(200, 420m)), FbrBuyerType.Unregistered);

        Assert.Equal((203_500m, 36_630m, 8_140m, 248_270m), (draft.Sum(l => l.Value), draft.Sum(l => l.SalesTax), draft.Sum(l => l.FurtherTax), draft.Sum(l => l.Total)));
        Assert.Equal((179_000m, 32_220m, 7_160m, 218_380m), (printed.Sum(l => l.Value), printed.Sum(l => l.SalesTax), printed.Sum(l => l.FurtherTax), printed.Sum(l => l.Total)));
        Assert.Equal([5_040m, 3_100m], draft.Select(l => l.FurtherTax));
    }

    [Fact]
    public void Withholding_TakesAllTheSalesTaxOrNone()
    {
        var invoice = Sale(FbrBuyerType.Registered, null, Metres(2000, 346m), Metres(800, 380m));

        Assert.All(FbrDigitalInvoicing.Lines(invoice, FbrBuyerType.Registered), l => Assert.Equal(0m, l.Withheld));

        invoice.Pakistan!.Withheld = 1m;
        Assert.All(FbrDigitalInvoicing.Lines(invoice, FbrBuyerType.Registered), l => Assert.Equal(l.SalesTax, l.Withheld));
    }

    [Fact]
    public void ThirdScheduleGoods_AreTaxedOnTheRetailPrice_WithNoFurtherTax()
    {
        var line = Metres(10, 900m);
        line.RetailPrice = 1_250m;

        var fbr = Assert.Single(FbrDigitalInvoicing.Lines(Sale(FbrBuyerType.Unregistered, FbrDigitalInvoicing.ThirdScheduleSaleType, line), FbrBuyerType.Unregistered));

        Assert.Equal((9_000m, 12_500m, 2_250m, 0m), (fbr.Value, fbr.RetailValue, fbr.SalesTax, fbr.FurtherTax));
    }

    [Theory]
    [InlineData(FbrDigitalInvoicing.ExemptSaleType, "Exempt")]
    [InlineData(FbrDigitalInvoicing.ZeroRatedSaleType, "0%")]
    public void ExemptAndZeroRatedGoods_CarryNoTax(string saleType, string rate)
    {
        var fbr = Assert.Single(FbrDigitalInvoicing.Lines(Sale(FbrBuyerType.Unregistered, saleType, Metres(100, 500m)), FbrBuyerType.Unregistered));

        Assert.Equal((50_000m, 0m, 0m, rate), (fbr.Value, fbr.SalesTax, fbr.FurtherTax, fbr.RateText));
        Assert.True(FbrDigitalInvoicing.NeedsSro(saleType));
    }

    [Fact]
    public void AReducedRate_IsTheOneOnTheInvoice_AndFurtherTaxStillApplies()
    {
        var invoice = Sale(FbrBuyerType.Unregistered, FbrDigitalInvoicing.ReducedSaleType, Metres(100, 1_000m));
        invoice.Pakistan!.ReducedRate = 5m;

        var fbr = Assert.Single(FbrDigitalInvoicing.Lines(invoice, FbrBuyerType.Unregistered));

        Assert.Equal((5_000m, 4_000m, "5%"), (fbr.SalesTax, fbr.FurtherTax, fbr.RateText));
    }

    [Fact]
    public void ADebitNote_SendsWhatComesOff_AsPositiveFigures()
    {
        var invoice = Sale(FbrBuyerType.Registered, null, Metres(2000, 346m), Metres(1000, 285m, "5513.1100"));
        var note = new CorrectionNote
        {
            Kind = DocumentKind.CreditNote, Before = [.. invoice.LineItems.Select(l => l.Clone())],
            After = [invoice.LineItems[0].Clone(), Metres(850, 285m, "5513.1100")]
        };

        var lines = FbrDigitalInvoicing.NoteLines(note, invoice);
        var fbr = Assert.Single(FbrDigitalInvoicing.Lines(invoice, FbrBuyerType.Registered, lines));

        Assert.Equal((150m, 285m, "5513.1100"), (fbr.Item.Quantity, fbr.Item.UnitPrice, fbr.Item.HsnCode));
        Assert.Equal((42_750m, 7_695m, 50_445m), (fbr.Value, fbr.SalesTax, fbr.Total));
        Assert.True(FbrPayload.IsDebitNote(note));
    }

    [Fact]
    public void SixtyMetresOfLawnComingOff_IsTheDesignsDebitNote()
    {
        var invoice = Sale(FbrBuyerType.Registered, null, Metres(1000, 420m, "5208.3100"));
        var note = new CorrectionNote { Kind = DocumentKind.CreditNote, Before = [invoice.LineItems[0].Clone()], After = [Metres(940, 420m, "5208.3100")] };

        var fbr = Assert.Single(FbrDigitalInvoicing.Lines(invoice, FbrBuyerType.Registered, FbrDigitalInvoicing.NoteLines(note, invoice)));

        Assert.Equal((60m, 25_200m, 4_536m, 29_736m), (fbr.Item.Quantity, fbr.Value, fbr.SalesTax, fbr.Total));
    }

    [Fact]
    public void APriceCut_SendsTheSameQuantityAtTheDifference_AndACharge_GoesAsANewSaleInvoice()
    {
        var invoice = Sale(FbrBuyerType.Registered, null, Metres(1000, 420m));
        var cut = new CorrectionNote { Kind = DocumentKind.CreditNote, Before = [invoice.LineItems[0].Clone()], After = [Metres(1000, 400m)] };
        var more = new CorrectionNote { Kind = DocumentKind.DebitNote, Before = [invoice.LineItems[0].Clone()], After = [Metres(1100, 420m)] };

        var down = Assert.Single(FbrDigitalInvoicing.NoteLines(cut, invoice));
        var up = Assert.Single(FbrDigitalInvoicing.NoteLines(more, invoice));

        Assert.Equal((1000m, 20m), (down.Quantity, down.UnitPrice));
        Assert.Equal((100m, 420m), (up.Quantity, up.UnitPrice));
        Assert.False(FbrPayload.IsDebitNote(more));
    }

    [Fact]
    public void ALineWhoseQuantityAndPriceBothFall_TellsFbrWhatTheBooksTakeOff()
    {
        var invoice = Sale(FbrBuyerType.Registered, null, Metres(100, 420m));
        var note = new CorrectionNote { Kind = DocumentKind.CreditNote, Before = [invoice.LineItems[0].Clone()], After = [Metres(90, 400m)] };

        var fbr = Assert.Single(FbrDigitalInvoicing.Lines(invoice, FbrBuyerType.Registered, FbrDigitalInvoicing.NoteLines(note, invoice)));

        Assert.Equal((10m, 6_000m, 1_080m), (fbr.Item.Quantity, fbr.Value, fbr.SalesTax));
    }

    [Theory]
    [InlineData(CorrectionKind.FixDetails)]
    [InlineData(CorrectionKind.CancelInFull)]
    public void FixingDetailsOrCancelling_TakesTheWholeInvoiceOff_AsTheBooksDo(CorrectionKind kind)
    {
        var invoice = Sale(FbrBuyerType.Registered, null, Metres(1000, 420m), Metres(500, 285m, "5513.1100"));
        var note = new CorrectionNote
        {
            Kind = DocumentKind.CreditNote, Correction = kind,
            Before = [.. invoice.LineItems.Select(l => l.Clone())], After = [.. invoice.LineItems.Select(l => l.Clone())]
        };

        var lines = FbrDigitalInvoicing.Lines(invoice, FbrBuyerType.Registered, FbrDigitalInvoicing.NoteLines(note, invoice));

        Assert.Equal([(1000m, 420_000m), (500m, 142_500m)], lines.Select(l => (l.Item.Quantity, l.Value)));
        Assert.Equal(562_500m, lines.Sum(l => l.Value));
    }

    [Fact]
    public void FbrsNumber_IsTheNtnDiAndTheMillisecondItWasReceived()
    {
        Assert.Equal("4821736DI1801912807413", FbrDigitalInvoicing.InvoiceNumber("4821736", new DateTime(2027, 2, 6, 16, 20, 7, 413)));
    }

    [Fact]
    public void APostedInvoice_CanBeCancelledInIris_For72Hours()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Pakistan, Status = EInvoiceStatus.Accepted, DecidedAt = new DateTime(2027, 2, 6, 16, 20, 9) };

        Assert.Equal(new DateTime(2027, 2, 9, 16, 20, 9), FbrDigitalInvoicing.CancelBy(record));

        record.Ids.FbrCancelledInIrisAt = new DateTime(2027, 2, 7, 10, 0, 0);
        Assert.Null(FbrDigitalInvoicing.CancelBy(record));
    }

    [Theory]
    [InlineData(2027, 1, 29, 2027, 7, 28)]
    [InlineData(2027, 2, 6, 2027, 8, 5)]
    public void ADebitNote_MustFollowWithin180Days(int y, int m, int d, int ey, int em, int ed)
    {
        Assert.Equal(new DateTime(ey, em, ed), FbrDigitalInvoicing.NoteBy(new Invoice { IssueDate = new DateTime(y, m, d) }));
    }

    [Fact]
    public void JanuarysAnnexC_TaxAndReturn_AreDueOnThe10th15thAnd18thOfFebruary()
    {
        Assert.Equal((new DateTime(2027, 2, 10), new DateTime(2027, 2, 15), new DateTime(2027, 2, 18)), FbrDigitalInvoicing.ReturnDates(new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void AnInvoiceIssuedOffline_IsPostedByTheEndOfTheNextDay()
    {
        var deadline = EInvoiceDeadlines.ToSend(EInvoiceCountry.Pakistan, new DateTime(2027, 2, 6), offline: true)!.Value;

        Assert.Equal(new DateTime(2027, 2, 7), deadline.Date);
        Assert.True(deadline.TimeOfDay > TimeSpan.FromHours(23));
    }

    [Theory]
    [InlineData("5208.5200", true)]
    [InlineData("5208.52", false)]
    [InlineData("520852000", false)]
    [InlineData("5208-5200", false)]
    [InlineData(null, false)]
    public void HsCodes_AreFourDigitsAPointAndFourDigits(string? code, bool valid) => Assert.Equal(valid, FbrDigitalInvoicing.IsHsCode(code));

    [Theory]
    [InlineData("4821736", true)]
    [InlineData("35202-4417893-5", true)]
    [InlineData("482173", false)]
    [InlineData("", false)]
    public void BuyerNumbers_AreAnNtnOrACnic(string number, bool valid) =>
        Assert.Equal(valid, FbrDigitalInvoicing.IsNtnOrCnic(FbrDigitalInvoicing.Digits(number)));

    [Theory]
    [InlineData("Wholesaler", null, FbrBuyerType.Registered, "SN001")]
    [InlineData("Wholesaler", null, FbrBuyerType.Unregistered, "SN002")]
    [InlineData("Wholesaler", FbrDigitalInvoicing.ThirdScheduleSaleType, FbrBuyerType.Unregistered, "SN008")]
    [InlineData("Wholesaler", FbrDigitalInvoicing.ReducedSaleType, FbrBuyerType.Registered, "SN005")]
    [InlineData("Wholesaler", FbrDigitalInvoicing.ExemptSaleType, FbrBuyerType.Registered, "SN006")]
    [InlineData("Wholesaler", FbrDigitalInvoicing.ZeroRatedSaleType, FbrBuyerType.Registered, "SN007")]
    [InlineData("Retailer", null, FbrBuyerType.Unregistered, "SN026")]
    [InlineData("Retailer", FbrDigitalInvoicing.ThirdScheduleSaleType, FbrBuyerType.Unregistered, "SN027")]
    [InlineData("Retailer", FbrDigitalInvoicing.ReducedSaleType, FbrBuyerType.Unregistered, "SN028")]
    public void EachSandboxInvoice_PassesItsScenario(string activity, string? saleType, FbrBuyerType buyer, string scenario) =>
        Assert.Equal(scenario, FbrPayload.ScenarioFor(activity, saleType, buyer));

    [Fact]
    public void AWholesalerInWholesaleAndRetails_PassesSN001SN002AndSN008()
    {
        Assert.Equal(["SN001", "SN002", "SN008"], FbrDigitalInvoicing.ScenariosFor("Wholesaler", "Wholesale / Retails").Select(s => s.Id));
    }
}
