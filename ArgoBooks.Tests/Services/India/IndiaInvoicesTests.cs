using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>What an Indian invoice is and asks for, worked through on the sample shop's invoices to Café Mocha and Ravi Menon.</summary>
public class IndiaInvoicesTests
{
    private static readonly Core.Services.SalesTax.SalesTaxRulesService Rules = SalesTaxTestRules.Service("IN");

    private static GstState State(string code) => GstStates.ByCode(code)!;

    private static IReadOnlyList<(LineItem, Core.Models.Entities.Product?)> WithProducts(CompanyData data, Invoice invoice) =>
        invoice.LineItems.Select(l => (l, l.ProductId == null ? null : data.GetProduct(l.ProductId))).ToList();

    [Fact(DisplayName = "The shop is in Maharashtra (27), from its GSTIN")]
    public void HomeState_FromGstin()
    {
        Assert.Equal("27", IndiaInvoices.HomeState(Books())!.Code);
    }

    [Fact(DisplayName = "Place of supply defaults to the customer's state, a consumer's ship-to state, a registered buyer's own state whatever the ship-to, and 96 abroad")]
    public void PlaceOfSupply_Defaults()
    {
        var data = Books();
        var home = State("27");

        Assert.Equal("27", IndiaInvoices.DefaultPlaceOfSupply(data.GetCustomer(Cafe), null, home).Code);
        Assert.Equal("30", IndiaInvoices.DefaultPlaceOfSupply(data.GetCustomer(Goa), null, home).Code);
        Assert.Equal("29", IndiaInvoices.DefaultPlaceOfSupply(data.GetCustomer(Ravi), null, home).Code);
        Assert.Equal("96", IndiaInvoices.DefaultPlaceOfSupply(data.GetCustomer(Harbourline), null, home).Code);
        Assert.Equal("27", IndiaInvoices.DefaultPlaceOfSupply(data.GetCustomer(Cafe), new Address { State = "KA", Country = "India" }, home).Code);
        Assert.Equal("30", IndiaInvoices.DefaultPlaceOfSupply(data.GetCustomer(Ravi), new Address { State = "GA", Country = "India" }, home).Code);
    }

    [Fact(DisplayName = "The place of supply saved on the invoice wins over the customer's")]
    public void PlaceOfSupply_Saved()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.India = new InvoiceIndia { PlaceOfSupply = "29" };

        Assert.Equal("29", IndiaInvoices.PlaceOfSupply(invoice, data.GetCustomer(Cafe), State("27")).Code);
    }

    [Theory(DisplayName = "The line under the place of supply: same state, another state or export")]
    [InlineData("27", IndiaSupplyKind.SameState)]
    [InlineData("29", IndiaSupplyKind.OtherState)]
    [InlineData("96", IndiaSupplyKind.Export)]
    public void SupplyKind(string place, IndiaSupplyKind expected)
    {
        Assert.Equal(expected, IndiaInvoices.SupplyKind(State(place), State("27")));
    }

    [Theory(DisplayName = "The document follows the registration and the lines")]
    [InlineData("regular", true, "IN:cgst-sgst-18", IndiaDocumentKind.TaxInvoice)]
    [InlineData("regular", true, "IN:exempt", IndiaDocumentKind.BillOfSupply)]
    [InlineData("composition", true, "IN:composition", IndiaDocumentKind.BillOfSupply)]
    [InlineData("regular", false, "", IndiaDocumentKind.Invoice)]
    public void DefaultKind(string method, bool registered, string code, IndiaDocumentKind expected)
    {
        var data = Books(method, registered);

        Assert.Equal(expected, IndiaInvoices.DefaultKind(data, [code], Rules));
    }

    [Theory(DisplayName = "A code's GST rate: CGST and SGST or IGST at their rate, exempt and nil-rated at 0, any other none")]
    [InlineData("IN:cgst-sgst-18", 18)]
    [InlineData("IN:igst-0.25", 0.25)]
    [InlineData("IN:cgst-sgst-1.5", 1.5)]
    [InlineData("IN:exempt", 0)]
    [InlineData("IN:nil-rated", 0)]
    public void RateInCode(string code, decimal rate)
    {
        Assert.Equal(rate, IndiaInvoices.RateInCode(code));
    }

    [Fact(DisplayName = "An export or reverse-charge line keeps the product's rate")]
    public void GstRate_FromLineOrProduct()
    {
        var data = Books();
        var line = Line(data, Stool, 1, code: "IN:export");
        Assert.Null(IndiaInvoices.RateInCode("IN:export"));
        Assert.Equal(18m, IndiaInvoices.GstRate(line, data.GetProduct(Stool)));
        line.GstRate = null;
        Assert.Equal(18m, IndiaInvoices.GstRate(line, data.GetProduct(Stool)));
    }

    [Fact(DisplayName = "S7: Café Mocha's goods are ₹39,412 inside Maharashtra, under its own ₹1,00,000 limit, so no e-way bill")]
    public void EwayBill_CafeMocha_NotNeeded()
    {
        var data = Books();
        var check = IndiaInvoices.EwayBill(WithProducts(data, CafeMocha(data)), false, true, State("27"), State("27"), Rules.For("IN")!.EwayBill!);

        Assert.True(check.HasGoods);
        Assert.Equal(39_412m, check.GoodsValue);
        Assert.Equal(1_00_000m, check.Limit);
        Assert.False(check.LimitChecked);
        Assert.False(check.Needed);
    }

    [Fact(DisplayName = "S7: Ravi Menon's goods are ₹1,34,992 going to Karnataka, over ₹50,000, so they need an e-way bill valid 5 days for 840 km")]
    public void EwayBill_Ravi_Needed()
    {
        var data = Books();
        var rule = Rules.For("IN")!.EwayBill!;
        var check = IndiaInvoices.EwayBill(WithProducts(data, RaviMenon(data)), false, true, State("27"), State("29"), rule);

        Assert.Equal(1_34_992m, check.GoodsValue);
        Assert.Equal(50_000m, check.Limit);
        Assert.True(check.Needed);
        Assert.Equal(new DateTime(2026, 12, 31), rule.ValidUntil(new DateTime(2026, 12, 26), 840));
    }

    [Fact(DisplayName = "Fitting alone is a service, so no transport section")]
    public void EwayBill_ServicesOnly()
    {
        var data = Books();
        var invoice = Invoice("X", Cafe, 3_068m, Line(data, Fitting, 1, 2_600m));

        Assert.False(IndiaInvoices.EwayBill(WithProducts(data, invoice), false, true, State("27"), State("27"), Rules.For("IN")!.EwayBill!).HasGoods);
    }

    [Fact(DisplayName = "S7: a business's invoice with no HSN on line 2 is caught; a consumer's is not")]
    public void LineMissingHsn()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.LineItems[1].HsnCode = "";

        Assert.Equal(2, IndiaInvoices.LineMissingHsn(WithProducts(data, invoice), toBusiness: true));
        Assert.Null(IndiaInvoices.LineMissingHsn(WithProducts(data, invoice), toBusiness: false));
        Assert.Null(IndiaInvoices.LineMissingHsn(WithProducts(data, CafeMocha(data)), toBusiness: true));
    }

    [Fact(DisplayName = "Rule 46(e): a consumer sale of ₹50,000 or more needs the buyer's address and state")]
    public void ConsumerAddress()
    {
        var data = Books();
        var ravi = data.GetCustomer(Ravi)!;

        Assert.False(IndiaInvoices.NeedsConsumerAddress(ravi, 1_20_000m, IndiaSupplyKind.OtherState));
        ravi.Address = new Address { Country = "India" };
        Assert.True(IndiaInvoices.NeedsConsumerAddress(ravi, 1_20_000m, IndiaSupplyKind.OtherState));
        Assert.True(IndiaInvoices.NeedsConsumerAddress(ravi, 50_000m, IndiaSupplyKind.OtherState));
        Assert.False(IndiaInvoices.NeedsConsumerAddress(ravi, 49_999m, IndiaSupplyKind.OtherState));
        Assert.False(IndiaInvoices.NeedsConsumerAddress(data.GetCustomer(Cafe), 1_20_000m, IndiaSupplyKind.SameState));
    }

    [Fact(DisplayName = "The details carry both GSTINs, the place of supply, each line's HSN and rate, the UPI ID and the LUT for an export")]
    public void Details()
    {
        var data = Books();

        var details = IndiaInvoices.Details(CafeMocha(data), data, Rules, (_, _, _) => null)!;

        Assert.Equal(IndiaDocumentKind.TaxInvoice, details.Kind);
        Assert.Equal(Gstin, details.Gstin);
        Assert.Equal("27AAJFC8821P1ZT", details.PartyGstin);
        Assert.Equal("27", details.PlaceOfSupply.Code);
        Assert.Equal(["9401", "9405", "9987"], details.Lines.Select(l => l.Hsn));
        Assert.Equal([18m, 18m, 18m], details.Lines.Select(l => l.GstRate));
        Assert.Equal(UpiId, details.UpiId);
        Assert.Null(details.LutNumber);

        var export = Invoice("INV/26-27/0470", Harbourline, 12_500m, Line(data, Table, 20, 500m, "IN:export"), Line(data, Stool, 50, 50m, "IN:export"));
        export.OriginalCurrency = "USD";
        export.IssueDate = new DateTime(2027, 1, 12);
        var exportDetails = IndiaInvoices.Details(export, data, Rules, (from, to, _) => from == "USD" && to == "INR" ? 85.40m : null)!;

        Assert.Equal("96", exportDetails.PlaceOfSupply.Code);
        Assert.Equal(Lut, exportDetails.LutNumber);
        Assert.Equal(85.40m, exportDetails.RupeeRate);
    }

    [Fact(DisplayName = "Any other company's invoice gets no Indian details")]
    public void Details_NotIndia()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";

        Assert.Null(IndiaInvoices.Details(new Invoice(), data, Rules, (_, _, _) => null));
    }

    [Fact(DisplayName = "A bill of supply takes its number from the BOS series")]
    public void NextInvoiceId_FollowsKind()
    {
        var data = Books();
        var ids = new IdGenerator(data);

        Assert.Equal("BOS/26-27/0001", ids.PeekNextInvoice(InvoiceDate, IndiaDocumentKind.BillOfSupply).Number);
        Assert.Equal("INV/26-27/0001", ids.PeekNextInvoice(InvoiceDate).Number);
        Assert.Equal("BOS/26-27/0001", ids.NextInvoiceId(issueDate: InvoiceDate, kind: IndiaDocumentKind.BillOfSupply));
        Assert.Equal(IndiaDocumentKind.BillOfSupply, ids.LastInvoiceSeries!.Kind);
    }
}
