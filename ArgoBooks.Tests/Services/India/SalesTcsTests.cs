using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>T3's sale: the sample shop sells wood offcuts as scrap to Shivneri Scrap Traders, a firm in Pune.</summary>
internal static class TcsSampleBooks
{
    public const string Scrap = "PRD-SCRAP";
    public const string Car = "PRD-CAR";
    public const string Shivneri = "CUS-SHIVNERI";
    public const string ShivneriGstin = "27AAKFS2210G1ZG";
    public const string ShivneriPan = "AAKFS2210G";
    public static readonly DateTime SaleDate = new(2026, 12, 20);

    /// <summary>The sample books with TCS turned on, the TDS details the statements need, the scrap product and Shivneri.</summary>
    public static CompanyData Books(string? customerGstin = ShivneriGstin, string? customerPan = null, GstStatus status = GstStatus.Registered)
    {
        var data = IndiaSampleBooks.Books();
        var company = data.Settings.Company;
        company.Email = "deshmukhhome@gmail.com";
        company.Phone = "+91 98220 41876";
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.India!.Tan = "PNED12345F";
        company.India.SellsTcsGoods = true;
        company.SalesTaxRegistrations[0].India!.LegalName = "Anil Deshmukh";
        data.Products.Add(new Product
        {
            Id = Scrap, Name = "Wood offcuts (scrap)", UnitPrice = 30m, ItemType = "Product",
            India = new ProductIndia { HsnCode = "4401", GstUnit = "KGS", GstRate = 5m, Tcs = TcsGoods.Scrap }
        });
        data.Products.Add(new Product
        {
            Id = Car, Name = "Delivery van", UnitPrice = 9_00_000m, ItemType = "Product",
            India = new ProductIndia { HsnCode = "8704", GstUnit = "NOS", GstRate = 18m, Tcs = TcsGoods.MotorVehicle }
        });
        data.Customers.Add(new Customer
        {
            Id = Shivneri, Name = "Shivneri Scrap Traders", TaxNumber = customerGstin,
            India = new CustomerIndia { GstStatus = status, Pan = customerPan },
            Address = new Address { Street = "Plot 12, Bhosari MIDC", City = "Pune", State = "MH", ZipCode = "411026", Country = "India" }
        });
        data.InvalidateLookupCaches();
        return data;
    }

    /// <summary>1,600 kg of offcuts at ₹30: ₹48,000 taxable with CGST and SGST of ₹1,200 each.</summary>
    public static LineItem ScrapLine(CompanyData data) => IndiaSampleBooks.Line(data, Scrap, 1_600m, code: "IN:cgst-sgst-5");

    /// <summary>The sale as the editor saves it: its TCS worked out, and in the total.</summary>
    public static Invoice Sale(CompanyData data, string number = "INV/26-27/0466", DateTime? date = null)
    {
        var invoice = IndiaSampleBooks.Invoice(number, Shivneri, 50_400m, ScrapLine(data));
        invoice.IssueDate = date ?? SaleDate;
        invoice.Status = InvoiceStatus.Sent;
        invoice.TaxAmount = 2_400m;
        invoice.India = new InvoiceIndia { Kind = IndiaDocumentKind.TaxInvoice, PlaceOfSupply = "27" };
        SalesTcs.Apply(data, invoice);
        invoice.Balance = invoice.Total;
        return invoice;
    }
}

/// <summary>T3: the TCS a sale collects, on the sale including GST, from the product's TCS kind and the buyer's PAN.</summary>
public class SalesTcsTests
{
    private static List<InvoiceTcs> Rows(CompanyData data, params LineItem[] lines)
    {
        var invoice = IndiaSampleBooks.Invoice("X", TcsSampleBooks.Shivneri, 0m, lines);
        return SalesTcs.Rows(invoice.LineItems, SalesTcs.Marks(data, invoice, IndiaDocumentKind.TaxInvoice), false);
    }

    [Fact(DisplayName = "T3: scrap sold to a firm with a PAN collects 2% of ₹50,400, ₹1,008, under code 1073")]
    public void Scrap_CollectsTwoPercentOfTheSaleWithItsGst()
    {
        var data = TcsSampleBooks.Books();

        var tcs = Assert.Single(Rows(data, TcsSampleBooks.ScrapLine(data)));

        Assert.Equal(TcsGoods.Scrap, tcs.Goods);
        Assert.Equal("1073", tcs.Code);
        Assert.Equal(50_400m, tcs.Base);
        Assert.Equal(2m, tcs.Rate);
        Assert.Equal(1_008m, tcs.Tcs);
        Assert.False(tcs.NoPan);
    }

    [Fact(DisplayName = "T3: the saved sale totals ₹51,408 with the TCS")]
    public void Sale_AddsTheTcsToTheTotal()
    {
        var data = TcsSampleBooks.Books();

        var invoice = TcsSampleBooks.Sale(data);

        Assert.Equal(51_408m, invoice.Total);
        Assert.Equal(1_008m, invoice.India!.TcsTotal);
        Assert.Equal(1_008m, SalesTcs.On(invoice));
    }

    [Fact]
    public void BuyerWithoutAPan_PaysFivePercent()
    {
        var data = TcsSampleBooks.Books(customerGstin: null, status: GstStatus.Unregistered);

        var tcs = Assert.Single(Rows(data, TcsSampleBooks.ScrapLine(data)));

        Assert.Equal(5m, tcs.Rate);
        Assert.Equal(2_520m, tcs.Tcs);
        Assert.True(tcs.NoPan);
    }

    [Fact]
    public void UnregisteredBuyer_WithAPanOnTheirRecord_PaysTheUsualRate()
    {
        var data = TcsSampleBooks.Books(customerGstin: null, customerPan: TcsSampleBooks.ShivneriPan, status: GstStatus.Unregistered);

        Assert.Equal(TcsSampleBooks.ShivneriPan, SalesTcs.PanOf(data.GetCustomer(TcsSampleBooks.Shivneri)));
        Assert.Equal(1_008m, Assert.Single(Rows(data, TcsSampleBooks.ScrapLine(data))).Tcs);
    }

    [Fact]
    public void BuyerOutsideIndia_WithoutAPan_IsSparedTheHigherRate()
    {
        var data = TcsSampleBooks.Books(customerGstin: null, status: GstStatus.Overseas);

        var tcs = Assert.Single(Rows(data, TcsSampleBooks.ScrapLine(data)));

        Assert.Equal(2m, tcs.Rate);
        Assert.False(tcs.NoPan);
    }

    [Fact]
    public void MotorVehicle_TakesOnePercent_OnlyAboveTenLakhs()
    {
        var data = TcsSampleBooks.Books();

        var over = Assert.Single(Rows(data, IndiaSampleBooks.Line(data, TcsSampleBooks.Car, 1)));
        Assert.Equal("1075", over.Code);
        Assert.Equal(10_62_000m, over.Base);
        Assert.Equal(10_620m, over.Tcs);

        Assert.Empty(Rows(data, IndiaSampleBooks.Line(data, TcsSampleBooks.Car, 1, 8_00_000m)));
        Assert.Empty(Rows(data, IndiaSampleBooks.Line(data, TcsSampleBooks.Car, 2, 4_50_000m)));
    }

    [Fact]
    public void LinesWithoutTcsGoods_CollectNothing()
    {
        var data = TcsSampleBooks.Books();

        Assert.Empty(Rows(data, IndiaSampleBooks.Line(data, IndiaSampleBooks.Table, 2)));
    }

    [Theory]
    [InlineData(null, 2_40_00_000, true)]
    [InlineData(CompanyInfo.SoleProprietorship, 80_00_000, false)]
    [InlineData(CompanyInfo.HinduUndividedFamily, 1_20_00_000, true)]
    [InlineData(CompanyInfo.Partnership, 0, true)]
    [InlineData(CompanyInfo.Corporation, 0, true)]
    [InlineData(CompanyInfo.CoOperative, 0, true)]
    [InlineData(CompanyInfo.Trust, 5_00_00_000, false)]
    public void OnlyASellerUnderSection402_Collects(string? businessType, int turnover, bool collects)
    {
        var data = TcsSampleBooks.Books();
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Company.India!.TurnoverLastYear = turnover;

        Assert.Equal(collects, SalesTcs.Collects(data));
        Assert.Equal(collects, Rows(data, TcsSampleBooks.ScrapLine(data)).Count == 1);
    }

    [Fact]
    public void CompanyThatDoesntSellTcsGoods_CollectsNothing()
    {
        var data = TcsSampleBooks.Books();
        data.Settings.Company.India!.SellsTcsGoods = false;

        Assert.Empty(Rows(data, TcsSampleBooks.ScrapLine(data)));
    }

    [Fact]
    public void SaleInAnotherCurrency_OrANote_CollectsNothing()
    {
        var data = TcsSampleBooks.Books();
        var lines = new List<(LineItem, Product?)> { (TcsSampleBooks.ScrapLine(data), data.GetProduct(TcsSampleBooks.Scrap)) };
        var customer = data.GetCustomer(TcsSampleBooks.Shivneri);

        Assert.All(SalesTcs.Marks(data, customer, lines, "USD", IndiaDocumentKind.TaxInvoice), Assert.Null);
        Assert.All(SalesTcs.Marks(data, customer, lines, "INR", IndiaDocumentKind.CreditNote), Assert.Null);
        Assert.NotNull(SalesTcs.Marks(data, customer, lines, "INR", IndiaDocumentKind.BillOfSupply)[0]);
    }

    [Fact]
    public void Apply_WorksACopyOut_FromItsLines()
    {
        var data = TcsSampleBooks.Books();
        var invoice = IndiaSampleBooks.Invoice("REC-1", TcsSampleBooks.Shivneri, 50_400m, TcsSampleBooks.ScrapLine(data));

        SalesTcs.Apply(data, invoice);
        SalesTcs.Apply(data, invoice);

        Assert.Equal(51_408m, invoice.Total);
        Assert.Equal(IndiaDocumentKind.TaxInvoice, invoice.India!.Kind);
    }

    [Fact]
    public void Apply_DropsTcs_WhenTheCompanyNoLongerCollects()
    {
        var data = TcsSampleBooks.Books();
        var invoice = TcsSampleBooks.Sale(data);
        data.Settings.Company.India!.SellsTcsGoods = false;

        SalesTcs.Apply(data, invoice);

        Assert.Equal(50_400m, invoice.Total);
        Assert.Null(invoice.India!.Tcs);
    }

    [Fact(DisplayName = "T3: the sale's revenue is ₹50,400; the ₹1,008 TCS is the government's")]
    public void Revenue_LeavesTheTcsOut()
    {
        var data = TcsSampleBooks.Books();
        var invoice = TcsSampleBooks.Sale(data);
        data.Invoices.Add(invoice);

        InvoiceSendService.CreateRevenueFromInvoice(invoice, data);

        Assert.Equal(50_400m, data.Revenues.Single(r => r.InvoiceId == invoice.Id).Total);
    }

    [Fact(DisplayName = "T3: the paper prints TCS 2% (scrap) after the GST rows and a total of ₹51,408")]
    public void Paper_PrintsTheTcsRow()
    {
        var data = TcsSampleBooks.Books();
        var invoice = TcsSampleBooks.Sale(data);

        var html = System.Net.WebUtility.HtmlDecode(new InvoiceHtmlRenderer(SalesTaxTestRules.Service("IN"), DefaultTranslationProvider.Instance, (_, _, _) => null)
            .RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "₹", false));

        var sgst = html.IndexOf("SGST 2.5%", StringComparison.Ordinal);
        var tcs = html.IndexOf("TCS 2% (scrap)", StringComparison.Ordinal);
        Assert.True(sgst > 0 && tcs > sgst);
        Assert.Contains("1,008.00", html);
        Assert.Contains("₹51,408.00", html);
        Assert.DoesNotContain("Round off", html);
        Assert.Contains("Rupees Fifty-One Thousand Four Hundred and Eight Only", html);
    }

    [Fact]
    public void EditorPaper_MarksTheTcsLine_AndKeepsAHiddenRowForIt()
    {
        var data = TcsSampleBooks.Books();
        var invoice = IndiaSampleBooks.Invoice("X", TcsSampleBooks.Shivneri, 1_14_460m, IndiaSampleBooks.Line(data, TcsSampleBooks.Car, 1, 8_00_000m),
            TcsSampleBooks.ScrapLine(data));
        invoice.India = new InvoiceIndia { Kind = IndiaDocumentKind.TaxInvoice };

        var html = new InvoiceHtmlRenderer(SalesTaxTestRules.Service("IN"), DefaultTranslationProvider.Instance, (_, _, _) => null)
            .RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "₹", true);

        Assert.Contains("data-tcs=\"tcs-MotorVehicle\" data-tcs-rate=\"1\" data-tcs-gst=\"1\" data-tcs-above=\"1000000\"", html);
        Assert.Contains("data-tcs=\"tcs-Scrap\" data-tcs-rate=\"2\"", html);
        Assert.Contains("data-india-row=\"tcs-MotorVehicle\" style=\"display: none;\"", html);
    }
}
