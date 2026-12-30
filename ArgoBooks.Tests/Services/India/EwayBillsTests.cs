using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The E-way bills window's list and the e-way bill portal's upload file, worked through on the sample shop's December invoices.</summary>
public class EwayBillsTests
{
    private static readonly EwayBillRule Rule = SalesTaxTestRules.Load("IN").EwayBill!;
    private static readonly DateTime December = new(2026, 12, 1);
    private static readonly DateTime Today = new(2027, 1, 15);

    public const string Kothari = "CUS-KOTHARI";

    private static decimal? NoRate(string from, string to, DateTime date) => null;

    /// <summary>The shop's books with Kothari Developers, and the December invoices S12 lists plus Café Mocha's, which it doesn't.</summary>
    public static CompanyData December2026()
    {
        var data = Books();
        data.Customers.Add(new Customer
        {
            Id = Kothari, Name = "Kothari Developers LLP", TaxNumber = "27AAKFK3302L1ZA",
            Address = new Address { Street = "Kothari House, Baner Road", City = "Pune", State = "MH", ZipCode = "411045", Country = "India" }
        });
        data.Invoices.Add(KothariInvoice(data));
        data.Invoices.Add(Sent(CafeMocha(data), "27"));
        data.Invoices.Add(GoaInvoice(data));
        data.Invoices.Add(RaviInvoice(data));
        return data;
    }

    private static Invoice Sent(Invoice invoice, string place, DateTime? date = null)
    {
        invoice.Status = InvoiceStatus.Sent;
        invoice.IssueDate = date ?? invoice.IssueDate;
        invoice.India = new InvoiceIndia { Kind = IndiaDocumentKind.TaxInvoice, PlaceOfSupply = place };
        return invoice;
    }

    /// <summary>INV/26-27/0412 to Kothari Developers on 8 December: 20 office chairs and their fitting, ₹1,62,840, with its e-way bill.</summary>
    public static Invoice KothariInvoice(CompanyData data)
    {
        var invoice = Sent(Invoice("INV/26-27/0412", Kothari, 1_62_840m, Line(data, Chair, 20), Line(data, Fitting, 1, 10_000m)), "27", new DateTime(2026, 12, 8));
        invoice.India!.DistanceKm = 12;
        invoice.India.VehicleNumber = "MH12AB4521";
        invoice.India.EwayBillNumber = "1412 0987 6543";
        return invoice;
    }

    /// <summary>INV/26-27/0445 to Goa Coastal Resorts on 23 December: 2 dining tables and 6 bar stools with IGST, ₹1,21,540, with its e-way bill.</summary>
    public static Invoice GoaInvoice(CompanyData data)
    {
        var invoice = Sent(Invoice("INV/26-27/0445", Goa, 1_21_540m, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Stool, 6, code: "IN:igst-18")),
            "30", new DateTime(2026, 12, 23));
        invoice.India!.DistanceKm = 450;
        invoice.India.VehicleNumber = "MH12CD7788";
        invoice.India.EwayBillNumber = "1412 1188 0412";
        return invoice;
    }

    /// <summary>INV/26-27/0451 to Ravi Menon on 26 December, 840 km away, with no e-way bill yet.</summary>
    public static Invoice RaviInvoice(CompanyData data)
    {
        var invoice = Sent(RaviMenon(data), "29", new DateTime(2026, 12, 26));
        invoice.India!.DistanceKm = 840;
        return invoice;
    }

    private static IReadOnlyList<EwayBillEntry> InDecember(CompanyData data) => EwayBills.InMonth(data, Rule, December, NoRate);

    private static JsonElement Bill(CompanyData data, Invoice invoice)
    {
        using var file = JsonDocument.Parse(EwayBillFile.Build(data, [invoice], NoRate));
        return file.RootElement.GetProperty("billLists")[0].Clone();
    }

    [Fact(DisplayName = "S12: December lists Kothari, Goa and Ravi Menon with their goods and GST, but not Café Mocha's ₹39,412 of goods")]
    public void InMonth_ListsDecember()
    {
        var entries = InDecember(December2026());

        Assert.Equal(new[] { "INV/26-27/0412", "INV/26-27/0445", "INV/26-27/0451" }, entries.Select(e => e.Invoice.InvoiceNumber));
        Assert.Equal(new[] { 1_51_040m, 1_21_540m, 1_34_992m }, entries.Select(e => e.GoodsValue));
        Assert.Equal(new[] { "Maharashtra", "Goa", "Karnataka" }, entries.Select(e => e.Destination.Name));
        Assert.All(entries, e => Assert.False(e.IsExport));
    }

    [Fact(DisplayName = "The window is for a GST-registered business with goods, not one selling only services or without GST registration")]
    public void SellsGoods_OnlyRegisteredWithGoods()
    {
        Assert.True(EwayBills.SellsGoods(Books()));
        Assert.False(EwayBills.SellsGoods(Books(registered: false)));

        var services = Books();
        services.Products.RemoveAll(p => p.ItemType != "Service");
        Assert.False(EwayBills.SellsGoods(services));
    }

    [Fact(DisplayName = "Drafts, cancelled invoices and other months stay out of the list")]
    public void InMonth_LeavesOutDraftsCancelledAndOtherMonths()
    {
        var data = December2026();
        data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0412").Status = InvoiceStatus.Draft;
        data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0445").Status = InvoiceStatus.Cancelled;
        data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0451").IssueDate = new DateTime(2026, 11, 30);

        Assert.Empty(InDecember(data));
    }

    [Fact(DisplayName = "Inside Maharashtra ₹90,000 of goods needs none under the state's ₹1 lakh, but the same goods to Goa do")]
    public void InMonth_UsesTheStateLimitInsideTheState()
    {
        var data = December2026();
        data.Invoices.Clear();
        var local = Sent(Invoice("INV/26-27/0450", Cafe, 90_000m, Line(data, Stool, 17, 4_500m)), "27", new DateTime(2026, 12, 24));
        var away = Sent(Invoice("INV/26-27/0452", Goa, 90_000m, Line(data, Stool, 17, 4_500m, "IN:igst-18")), "30", new DateTime(2026, 12, 24));
        data.Invoices.Add(local);
        data.Invoices.Add(away);

        Assert.Equal(new[] { "INV/26-27/0452" }, InDecember(data).Select(e => e.Invoice.InvoiceNumber));
    }

    [Fact(DisplayName = "CGST Rules 138(1) Explanation 2: a composition dealer's ₹45,000 bill of supply to Goa needs no e-way bill, since it charges no GST to count")]
    public void InMonth_BillOfSupplyCountsNoGst()
    {
        var data = Books("composition");
        var bill = Sent(Invoice("BOS/26-27/0001", Goa, 45_000m, Line(data, Stool, 10, 4_500m, "IN:composition")), "30", new DateTime(2026, 12, 24));
        bill.India!.Kind = IndiaDocumentKind.BillOfSupply;
        data.Invoices.Add(bill);

        Assert.Empty(InDecember(data));
        bill.India.EwayBillNumber = "1412 2233 4455";
        Assert.Equal(45_000m, Assert.Single(InDecember(data)).GoodsValue);
    }

    [Theory(DisplayName = "CGST Rules 138(1) Explanation 2: ₹10,000 of exempt or nil-rated goods stay out of the value, so ₹47,200 of stools to Goa with them needs no e-way bill")]
    [InlineData("IN:exempt")]
    [InlineData("IN:nil-rated")]
    [InlineData("IN:books-exempt")]
    public void InMonth_LeavesExemptGoodsOutOfTheValue(string code)
    {
        var data = Books();
        var catalogues = new LineItem { Description = "Printed furniture catalogues", Quantity = 100, UnitPrice = 100m, TaxCodeId = code, HsnCode = "4901", GstUnit = "NOS" };
        var invoice = Sent(Invoice("INV/26-27/0453", Goa, 57_200m, Line(data, Stool, 8, 5_000m, "IN:igst-18"), catalogues), "30", new DateTime(2026, 12, 24));
        data.Invoices.Add(invoice);

        Assert.Empty(InDecember(data));
        invoice.India!.EwayBillNumber = "1412 2233 4466";
        Assert.Equal(47_200m, Assert.Single(InDecember(data)).GoodsValue);
    }

    [Fact(DisplayName = "A ₹8,000 discount on the whole invoice comes off the goods: 11 stools to Goa are ₹41,500 and ₹7,470 IGST, under the limit, and so in the file")]
    public void WholeInvoiceDiscount_ComesOffTheGoods()
    {
        var data = Books();
        var invoice = Sent(Invoice("INV/26-27/0454", Goa, 48_970m, Line(data, Stool, 11, 4_500m, "IN:igst-18")), "30", new DateTime(2026, 12, 24));
        invoice.DiscountAmount = 8_000m;
        invoice.TaxAmount = 7_470m;
        data.Invoices.Add(invoice);

        Assert.Empty(InDecember(data));
        invoice.India!.EwayBillNumber = "1412 2233 4477";
        Assert.Equal(48_970m, Assert.Single(InDecember(data)).GoodsValue);

        var bill = Bill(data, invoice);
        Assert.Equal(41_500m, bill.GetProperty("totalValue").GetDecimal());
        Assert.Equal(7_470m, bill.GetProperty("igstValue").GetDecimal());
        Assert.Equal(0m, bill.GetProperty("OthValue").GetDecimal());
        Assert.Equal(48_970m, bill.GetProperty("totInvValue").GetDecimal());
        Assert.Equal(41_500m, bill.GetProperty("itemList")[0].GetProperty("taxableAmount").GetDecimal());
    }

    [Fact(DisplayName = "An invoice under the limit that already has an e-way bill number is still listed")]
    public void InMonth_ListsAnyInvoiceWithANumber()
    {
        var data = December2026();
        data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0438").India!.EwayBillNumber = "1412 2233 4455";

        Assert.Contains(InDecember(data), e => e.Invoice.InvoiceNumber == "INV/26-27/0438");
    }

    [Fact(DisplayName = "Goods to a ship-to address are listed under the state they travel to")]
    public void InMonth_DestinationIsTheShipToState()
    {
        var data = December2026();
        data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0412").India!.ShipTo =
            new Address { Street = "Site office, Plot 7", City = "Panaji", State = "GA", ZipCode = "403001", Country = "India" };

        Assert.Equal("Goa", InDecember(data)[0].Destination.Name);
    }

    [Fact(DisplayName = "S12 statuses on 15 January: valid till 9 and 26 December for the two made, and Ravi Menon's still needs one")]
    public void Status_Sample()
    {
        var entries = InDecember(December2026());

        var kothari = EwayBills.Status(entries[0].Invoice, entries[0].Invoice.India!.EwayBillNumber, Rule, Today);
        var goa = EwayBills.Status(entries[1].Invoice, entries[1].Invoice.India!.EwayBillNumber, Rule, Today);
        var ravi = EwayBills.Status(entries[2].Invoice, null, Rule, Today);

        Assert.Equal((EwayBillStatus.Valid, new DateTime(2026, 12, 9)), (kothari.Status, kothari.ValidUntil));
        Assert.Equal((EwayBillStatus.Valid, new DateTime(2026, 12, 26)), (goa.Status, goa.ValidUntil));
        Assert.Equal(EwayBillStatus.NeedsOne, ravi.Status);
    }

    [Fact(DisplayName = "An e-way bill is expired once its last day has passed with the goods delivered after it, and made with no distance known")]
    public void Status_ExpiredAndMade()
    {
        var data = December2026();
        var goa = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0445");

        goa.SupplyDate = new DateTime(2026, 12, 28);
        Assert.Equal(EwayBillStatus.Expired, EwayBills.Status(goa, "1412 1188 0412", Rule, Today).Status);
        Assert.Equal(EwayBillStatus.Valid, EwayBills.Status(goa, "1412 1188 0412", Rule, new DateTime(2026, 12, 26)).Status);

        goa.India!.DistanceKm = null;
        Assert.Equal(EwayBillStatus.Made, EwayBills.Status(goa, "1412 1188 0412", Rule, Today).Status);
    }

    [Fact(DisplayName = "Months: the current month first, then each earlier month with an invoice that needs an e-way bill")]
    public void Months_CurrentThenEarlier()
    {
        var data = December2026();
        var october = Sent(Invoice("INV/26-27/0300", Goa, 1_21_540m, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Stool, 6, code: "IN:igst-18")),
            "30", new DateTime(2026, 10, 2));
        data.Invoices.Add(october);

        Assert.Equal(new[] { new DateTime(2027, 1, 1), December, new DateTime(2026, 10, 1) }, EwayBills.Months(data, Rule, Today, NoRate));
    }

    [Fact(DisplayName = "Ravi Menon's bill in the upload file: URP to Karnataka, IGST on the goods only, the fitting as other value")]
    public void File_RaviMenon()
    {
        var data = December2026();
        var ravi = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0451");
        ravi.India!.VehicleNumber = "mh 12 ef 3344";

        using var file = JsonDocument.Parse(EwayBillFile.Build(data, [ravi], NoRate));
        Assert.Equal(EwayBillFile.Version, file.RootElement.GetProperty("version").GetString());
        var bill = file.RootElement.GetProperty("billLists")[0];

        Assert.Equal(Gstin, bill.GetProperty("userGstin").GetString());
        Assert.Equal("O", bill.GetProperty("supplyType").GetString());
        Assert.Equal(1, bill.GetProperty("subSupplyType").GetInt32());
        Assert.Equal("INV", bill.GetProperty("docType").GetString());
        Assert.Equal("INV/26-27/0451", bill.GetProperty("docNo").GetString());
        Assert.Equal("26/12/2026", bill.GetProperty("docDate").GetString());
        Assert.Equal(1, bill.GetProperty("transType").GetInt32());

        Assert.Equal(Gstin, bill.GetProperty("fromGstin").GetString());
        Assert.Equal("Deshmukh Home Furnishings", bill.GetProperty("fromTrdName").GetString());
        Assert.Equal("Shop 4, Prabhat Road, Erandwane", bill.GetProperty("fromAddr1").GetString());
        Assert.Equal("Pune", bill.GetProperty("fromPlace").GetString());
        Assert.Equal(411004, bill.GetProperty("fromPincode").GetInt32());
        Assert.Equal(27, bill.GetProperty("fromStateCode").GetInt32());
        Assert.Equal(27, bill.GetProperty("actualFromStateCode").GetInt32());

        Assert.Equal("URP", bill.GetProperty("toGstin").GetString());
        Assert.Equal("Ravi Menon", bill.GetProperty("toTrdName").GetString());
        Assert.Equal("No. 42, 8th Cross, Indiranagar", bill.GetProperty("toAddr1").GetString());
        Assert.Equal("Bengaluru", bill.GetProperty("toPlace").GetString());
        Assert.Equal(560038, bill.GetProperty("toPincode").GetInt32());
        Assert.Equal(29, bill.GetProperty("toStateCode").GetInt32());
        Assert.Equal(29, bill.GetProperty("actualToStateCode").GetInt32());

        Assert.Equal(1_14_400m, bill.GetProperty("totalValue").GetDecimal());
        Assert.Equal(0m, bill.GetProperty("cgstValue").GetDecimal());
        Assert.Equal(0m, bill.GetProperty("sgstValue").GetDecimal());
        Assert.Equal(20_592m, bill.GetProperty("igstValue").GetDecimal());
        Assert.Equal(0m, bill.GetProperty("cessValue").GetDecimal());
        Assert.Equal(0m, bill.GetProperty("TotNonAdvolVal").GetDecimal());
        Assert.Equal(6_608m, bill.GetProperty("OthValue").GetDecimal());
        Assert.Equal(1_41_600m, bill.GetProperty("totInvValue").GetDecimal());

        Assert.Equal(1, bill.GetProperty("transMode").GetInt32());
        Assert.Equal(840, bill.GetProperty("transDistance").GetInt32());
        Assert.Equal("MH12EF3344", bill.GetProperty("vehicleNo").GetString());
        Assert.Equal("R", bill.GetProperty("vehicleType").GetString());
        Assert.Equal("", bill.GetProperty("transporterId").GetString());
        Assert.Equal(9403, bill.GetProperty("mainHsnCode").GetInt32());

        var items = bill.GetProperty("itemList");
        Assert.Equal(2, items.GetArrayLength());
        var table = items[0];
        Assert.Equal(1, table.GetProperty("itemNo").GetInt32());
        Assert.Equal("Teak dining table, 6-seater", table.GetProperty("productName").GetString());
        Assert.Equal(9403, table.GetProperty("hsnCode").GetInt32());
        Assert.Equal(2m, table.GetProperty("quantity").GetDecimal());
        Assert.Equal("NOS", table.GetProperty("qtyUnit").GetString());
        Assert.Equal(76_000m, table.GetProperty("taxableAmount").GetDecimal());
        Assert.Equal(18m, table.GetProperty("igstRate").GetDecimal());
        Assert.Equal(0m, table.GetProperty("cgstRate").GetDecimal());
        Assert.Equal(38_400m, items[1].GetProperty("taxableAmount").GetDecimal());
        Assert.Equal(9401, items[1].GetProperty("hsnCode").GetInt32());
    }

    [Fact(DisplayName = "Kothari Developers inside Maharashtra: CGST and SGST at 9% each on ₹1,28,000 of chairs, the fitting as other value")]
    public void File_Kothari()
    {
        var data = December2026();
        var bill = Bill(data, data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0412"));

        Assert.Equal("27AAKFK3302L1ZA", bill.GetProperty("toGstin").GetString());
        Assert.Equal(27, bill.GetProperty("toStateCode").GetInt32());
        Assert.Equal(1_28_000m, bill.GetProperty("totalValue").GetDecimal());
        Assert.Equal(11_520m, bill.GetProperty("cgstValue").GetDecimal());
        Assert.Equal(11_520m, bill.GetProperty("sgstValue").GetDecimal());
        Assert.Equal(0m, bill.GetProperty("igstValue").GetDecimal());
        Assert.Equal(11_800m, bill.GetProperty("OthValue").GetDecimal());
        Assert.Equal(1_62_840m, bill.GetProperty("totInvValue").GetDecimal());
        var chair = bill.GetProperty("itemList")[0];
        Assert.Equal(9m, chair.GetProperty("cgstRate").GetDecimal());
        Assert.Equal(9m, chair.GetProperty("sgstRate").GetDecimal());
        Assert.Equal(0m, chair.GetProperty("igstRate").GetDecimal());
        Assert.Equal(12, bill.GetProperty("transDistance").GetInt32());
    }

    [Fact(DisplayName = "With no vehicle, the transporter's GSTIN goes in the file so they add the vehicle later")]
    public void File_TransporterInsteadOfVehicle()
    {
        var data = December2026();
        var ravi = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0451");
        ravi.India!.Transporter = "27aabcv1234f1z5";
        ravi.India.TransportDocument = "LR 4471";

        Assert.Equal(EwayBillProblem.None, EwayBillFile.ProblemWith(data, ravi));
        var bill = Bill(data, ravi);
        Assert.Equal("27AABCV1234F1Z5", bill.GetProperty("transporterId").GetString());
        Assert.Equal("", bill.GetProperty("vehicleNo").GetString());
        Assert.Equal("LR 4471", bill.GetProperty("transDocNo").GetString());
        Assert.Equal("26/12/2026", bill.GetProperty("transDocDate").GetString());
    }

    [Fact(DisplayName = "A transporter's name is printed as the name, not as their ID")]
    public void File_TransporterName()
    {
        var data = December2026();
        var ravi = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0451");
        ravi.India!.VehicleNumber = "MH12EF3344";
        ravi.India.Transporter = "Sai Roadlines";

        var bill = Bill(data, ravi);
        Assert.Equal("Sai Roadlines", bill.GetProperty("transporterName").GetString());
        Assert.Equal("", bill.GetProperty("transporterId").GetString());
    }

    [Fact(DisplayName = "Goods shipped to another address: bill to, ship to, with the ship-to PIN code and state")]
    public void File_ShipTo()
    {
        var data = December2026();
        var kothari = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0412");
        kothari.India!.ShipTo = new Address { Street = "Site office, Plot 7, Hinjewadi Phase 2", City = "Pune", State = "MH", ZipCode = "411057", Country = "India" };

        var bill = Bill(data, kothari);
        Assert.Equal(2, bill.GetProperty("transType").GetInt32());
        Assert.Equal("Kothari Developers LLP", bill.GetProperty("toTrdName").GetString());
        Assert.Equal("Site office, Plot 7, Hinjewadi Phase 2", bill.GetProperty("toAddr1").GetString());
        Assert.Equal(411057, bill.GetProperty("toPincode").GetInt32());
        Assert.Equal(27, bill.GetProperty("actualToStateCode").GetInt32());
    }

    [Fact(DisplayName = "A bill of supply goes in as BIL with no GST")]
    public void File_BillOfSupply()
    {
        var data = Books("composition");
        data.Customers.AddRange(December2026().Customers.Where(c => c.Id == Kothari));
        var invoice = KothariInvoice(data);
        invoice.India!.Kind = IndiaDocumentKind.BillOfSupply;
        foreach (var line in invoice.LineItems)
            line.TaxCodeId = "IN:composition";
        invoice.Total = 1_38_000m;

        var bill = Bill(data, invoice);
        Assert.Equal("BIL", bill.GetProperty("docType").GetString());
        Assert.Equal(0m, bill.GetProperty("cgstValue").GetDecimal());
        Assert.Equal(0m, bill.GetProperty("itemList")[0].GetProperty("cgstRate").GetDecimal());
        Assert.Equal(1_28_000m, bill.GetProperty("totalValue").GetDecimal());
        Assert.Equal(10_000m, bill.GetProperty("OthValue").GetDecimal());
    }

    [Fact(DisplayName = "Names and addresses keep only the characters the portal takes")]
    public void File_CleansText()
    {
        var data = December2026();
        var cafe = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0438");
        cafe.India!.VehicleNumber = "MH12AB4521";

        var bill = Bill(data, cafe);
        Assert.Equal("Cafe Mocha Hospitality LLP", bill.GetProperty("toTrdName").GetString());
    }

    [Fact(DisplayName = "What keeps an invoice out of the file: an export, a number already typed, a missing PIN code, HSN code or vehicle")]
    public void ProblemWith()
    {
        var data = December2026();
        var ravi = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0451");
        var kothari = data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0412");

        Assert.Equal(EwayBillProblem.NoVehicle, EwayBillFile.ProblemWith(data, ravi));
        Assert.Equal(EwayBillProblem.HasNumber, EwayBillFile.ProblemWith(data, kothari));

        ravi.India!.VehicleNumber = "MH12EF3344";
        Assert.Equal(EwayBillProblem.None, EwayBillFile.ProblemWith(data, ravi));

        ravi.LineItems[0].HsnCode = "";
        data.GetProduct(Table)!.India!.HsnCode = null;
        Assert.Equal(EwayBillProblem.NoHsn, EwayBillFile.ProblemWith(data, ravi));

        data.GetCustomer(Ravi)!.Address.ZipCode = "";
        Assert.Equal(EwayBillProblem.NoPartyPin, EwayBillFile.ProblemWith(data, ravi));

        data.Settings.Company.PostalCode = "4110";
        Assert.Equal(EwayBillProblem.NoCompanyPin, EwayBillFile.ProblemWith(data, ravi));

        ravi.India.PlaceOfSupply = GstStates.OtherCountryCode;
        Assert.Equal(EwayBillProblem.Export, EwayBillFile.ProblemWith(data, ravi));
    }
}
