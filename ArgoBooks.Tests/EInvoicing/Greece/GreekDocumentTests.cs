using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Greek;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Common;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Greece.GreeceTestKit;

namespace ArgoBooks.Tests.EInvoicing.Greece;

// Every expected value comes from Invopop's IAPR guide and GOBL's gr-mydata-v1 addon and examples, or from AADE's myDATA v2.0.2 XSDs and code lists.
public sealed class GreekDocumentTests
{
    private static readonly XNamespace Inv = MyDataNames.Invoice;

    private static (JsonObject Gobl, GreekInvoice Greek) Write(Core.Data.CompanyData data, Core.Models.Transactions.Invoice invoice)
    {
        var document = Prepared(data, invoice);
        var greek = GreekInvoice.From(data, document);
        return (Gobl(GoblWriter.Write(document, greek, "0190a15e-c559-7000-837c-822e43253969")), greek);
    }

    [Fact]
    public void ABusinessInvoice_IsGoblInTheElRegimeWithTheMyDataAddon()
    {
        var data = Company();
        var (gobl, _) = Write(data, Invoice(data));

        Assert.Equal("https://gobl.org/draft-0/bill/invoice", (string?)gobl["$schema"]);
        Assert.Equal("EL", (string?)gobl["$regime"]);
        Assert.Equal("gr-mydata-v1", (string?)gobl["$addons"]![0]);
        Assert.Equal("goods", (string?)gobl["$tags"]![0]);
        Assert.Equal("standard", (string?)gobl["type"]);
        Assert.Equal(("INV", "0042"), ((string?)gobl["series"], (string?)gobl["code"]));
        Assert.Equal("2027-03-10", (string?)gobl["issue_date"]);
        Assert.Equal("1.1", (string?)gobl["tax"]!["ext"]!["gr-mydata-invoice-type"]);
        Assert.Equal(("EL", SellerAfm), ((string?)gobl["supplier"]!["tax_id"]!["country"], (string?)gobl["supplier"]!["tax_id"]!["code"]));
        Assert.Equal(BuyerAfm, (string?)gobl["customer"]!["tax_id"]!["code"]);
        Assert.Equal(("Αθήνα", "10671"), ((string?)gobl["customer"]!["addresses"]![0]!["locality"], (string?)gobl["customer"]!["addresses"]![0]!["code"]));

        var lines = gobl["lines"]!.AsArray();
        Assert.Equal(2, lines.Count);
        Assert.Equal(("category1_1", "E3_561_001"), ((string?)lines[0]!["item"]!["ext"]!["gr-mydata-income-cat"], (string?)lines[0]!["item"]!["ext"]!["gr-mydata-income-type"]));
        Assert.Equal(("13%", "2"), ((string?)lines[0]!["taxes"]![0]!["percent"], (string?)lines[0]!["taxes"]![0]!["ext"]!["gr-mydata-vat-rate"]));
        Assert.Equal(("24%", "1"), ((string?)lines[1]!["taxes"]![0]!["percent"], (string?)lines[1]!["taxes"]![0]!["ext"]!["gr-mydata-vat-rate"]));
        Assert.Equal(("credit-transfer", "1"), ((string?)gobl["payment"]!["instructions"]!["key"], (string?)gobl["payment"]!["instructions"]!["ext"]!["gr-mydata-payment-means"]));
        Assert.Null(gobl["discounts"]);
    }

    [Fact]
    public void ServiceProducts_MakeAServicesInvoice()
    {
        var data = Company();
        var (gobl, greek) = Write(data, Invoice(data, productId: "PRD-2"));

        Assert.Equal("2.1", greek.InvoiceType);
        Assert.Equal("services", (string?)gobl["$tags"]![0]);
        Assert.All(greek.Lines, l => Assert.Equal(("category1_3", "E3_561_001"), (l.IncomeCategory, l.IncomeType)));
    }

    [Theory]
    [InlineData("Germany", "1.2", "E3_561_005")]
    [InlineData("United States", "1.3", "E3_561_006")]
    public void ACustomerAbroad_TakesTheTypeAndIncomeTypeForWhereTheyAre(string country, string type, string incomeType)
    {
        var data = Company();
        data.Customers[0].Address.Country = country;
        data.Customers[0].TaxNumber = "123456789";

        var (gobl, greek) = Write(data, Invoice(data));

        Assert.Equal(type, greek.InvoiceType);
        Assert.Contains("export", gobl["$tags"]!.AsArray().Select(t => (string?)t));
        Assert.All(greek.Lines, l => Assert.Equal(incomeType, l.IncomeType));
    }

    [Fact]
    public void AConsumer_GetsARetailReceiptWithoutACustomer()
    {
        var data = Company();
        data.Customers[0].CompanyName = null;
        data.Customers[0].TaxNumber = null;
        var (gobl, greek) = Write(data, Invoice(data));

        Assert.Equal("11.1", greek.InvoiceType);
        Assert.Null(gobl["customer"]);
        Assert.Equal(["goods", "simplified"], gobl["$tags"]!.AsArray().Select(t => t!.GetValue<string>()).ToArray());
        Assert.All(greek.Lines, l => Assert.Equal("E3_561_003", l.IncomeType));
    }

    [Fact]
    public void TheDiscountGoesOnTheLines_AndShippingIsALineOfItsOwn()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.DiscountAmount = 9m;
        invoice.ShippingAmount = 5m;
        var document = Prepared(data, invoice);
        var greek = GreekInvoice.From(data, document);

        var shipping = document.AllowancesCharges.Count(a => a.IsCharge);
        Assert.Equal(2 + shipping, greek.Lines.Count);
        Assert.All(greek.Lines.Skip(2), l => Assert.True(l.IsCharge));
        Assert.Equal(5m, greek.Lines.Skip(2).Sum(l => l.Net));
        Assert.Equal(document.Totals.TaxExclusive, greek.TotalNet);
        Assert.Equal(document.Totals.TaxTotal, greek.TotalVat);
        Assert.Equal(9m, greek.Lines.Sum(l => l.Discount));
        var gobl = Gobl(GoblWriter.Write(document, greek, "0190a15e-c559-7000-837c-822e43253969"));
        Assert.Null(gobl["discounts"]);
        Assert.Equal(2 + shipping, gobl["lines"]!.AsArray().Count);
    }

    [Fact]
    public void TheInvoicesDoc_MatchesAadesSchema()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.ShippingAmount = 5m;
        var document = Prepared(data, invoice);
        var greek = GreekInvoice.From(data, document);

        var xml = MyDataWriter.Bytes(MyDataWriter.InvoicesDoc(document, greek));

        AssertValid(xml);
        var root = XDocument.Load(new MemoryStream(xml)).Root!;
        Assert.Equal(SellerAfm, root.Descendants(Inv + "issuer").Single().Element(Inv + "vatNumber")!.Value);
        Assert.Null(root.Descendants(Inv + "counterpart").Single().Element(Inv + "name"));
        Assert.Equal("1.1", root.Descendants(Inv + "invoiceType").Single().Value);
        Assert.Equal(greek.TotalGross.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), root.Descendants(Inv + "totalGrossValue").Single().Value);
        Assert.Equal("1", root.Descendants(Inv + "paymentMethodDetails").Single().Element(Inv + "type")!.Value);
    }

    [Fact]
    public void Classifications_AndARejection_MatchAadesSchemas()
    {
        var data = Company();
        var greek = GreekInvoice.From(data, Prepared(data, Invoice(data)));

        AssertValid(MyDataWriter.Bytes(MyDataWriter.IncomeClassifications(Mark, greek)));
        AssertValid(MyDataWriter.Bytes(MyDataWriter.ExpensesClassifications(Mark, [new MyDataRow(1, 100m, 24m, 1, null), new MyDataRow(2, 50m, 0m, 7, 14)],
            "category2_1", "E3_102_001")));
        AssertValid(MyDataWriter.Bytes(MyDataWriter.Reject(Mark)));
    }

    [Fact]
    public void AnInvoicesDoc_ReadsBackIntoTheSharedModel()
    {
        var data = Company();
        var document = Prepared(data, Invoice(data));
        var xml = MyDataWriter.Bytes(MyDataWriter.InvoicesDoc(document, GreekInvoice.From(data, document)));
        var reader = new MyDataReader();

        Assert.True(reader.CanRead(xml, "x.xml"));
        var read = reader.Read(xml);

        Assert.Equal("INV-0042", read.Number);
        Assert.Equal(new DateOnly(2027, 3, 10), read.IssueDate);
        Assert.Equal("EL" + SellerAfm, read.Seller.VatId);
        Assert.Equal(document.Totals.TaxInclusive, read.Totals.Payable);
        Assert.Equal([13m, 24m], read.Lines.Select(l => l.VatRate ?? 0m).ToArray());
        Assert.Equal(EInvoiceSourceFormat.MyData, read.Source!.Format);
        Assert.Contains(EInvoiceModules.Readers, r => r is MyDataReader);
    }

    [Fact]
    public void ARequestDocsAnswer_GivesEachInvoiceOnItsOwn()
    {
        var (invoices, next) = MyDataReader.Requested(File.ReadAllBytes(Fixture("MyData", "request-doc-response.xml")));

        Assert.Null(next);
        Assert.Equal(["400009898954545", "800000165789544"], invoices.Select(i => i.Mark ?? "").ToArray());
        var read = new MyDataReader().Read(invoices[0].File);
        Assert.Equal("400009898954545", read.Country.Greece!.Mark);
        Assert.Equal("EL888888888", read.Seller.VatId);
        Assert.Equal(6000m, read.Totals.Payable);
        Assert.Equal("A-101", read.Number);

        var (_, token) = MyDataReader.Requested(File.ReadAllBytes(Fixture("MyData", "requested-doc-with-continuation-token.xml")));
        Assert.Equal(("78A4SD5FG5GH55W5DFV5HJN5", "AS25AS45F45GD55"), token);
    }

    [Fact]
    public void AResponseDoc_GivesItsMarksAndErrors()
    {
        var ok = Assert.Single(MyDataReader.Responses(File.ReadAllBytes(Fixture("MyData", "send-invoices-single-response.xml"))));
        Assert.True(ok.Ok);
        Assert.Equal("480301204040191", ok.Mark);

        var errors = MyDataReader.Responses(File.ReadAllBytes(Fixture("MyData", "response-doc-with-errors.xml")));
        Assert.Equal(["402", "407"], errors[0].Errors.Select(e => e.Code).ToArray());
        Assert.Equal(GreekMessages.WrongPayment, GreekMessages.Problem("402", errors[0].Errors[0].Message).Meaning);
    }

    [Theory]
    [InlineData("177472438", true)]
    [InlineData("EL 841442160", true)]
    [InlineData("094019245", true)]
    [InlineData("094019246", false)]
    [InlineData("12345678", false)]
    [InlineData("000000000", false)]
    public void TheAfm_HasACheckDigit(string value, bool valid) => Assert.Equal(valid, GreekTaxNumber.IsValid(value));

    [Theory]
    [InlineData("INV-0042", "INV", "0042")]
    [InlineData("A/2027/15", "A/2027", "15")]
    [InlineData("1007", "0", "1007")]
    public void TheNumber_SplitsIntoSeriesAndAa(string number, string series, string aa) =>
        Assert.Equal((series, aa), GreekInvoice.SplitNumber(number, null));

    [Fact]
    public void Checks_AskForTheCustomersTaxNumberAndAddress()
    {
        var data = Company();
        data.Customers[0].TaxNumber = "123";
        data.Customers[0].Address.ZipCode = string.Empty;
        var problems = new GreeceModule().Check(data, Prepared(data, Invoice(data)));

        Assert.Contains(problems, p => p.Code == "ARGO-GR-CUSTOMER-TAX" && p.Meaning == GreeceModule.CustomerTaxInvalid);
        Assert.Contains(problems, p => p.Code == "ARGO-GR-CUSTOMER-ADDRESS");
    }

    [Fact]
    public void Checks_AskForTheInvopopKeyAndWorkflowWhenSending()
    {
        var data = Company(keys: false);
        var problems = new GreeceModule().Check(data, Prepared(data, Invoice(data)));
        Assert.Contains(problems, p => p.Code == "ARGO-GR-INVOPOP-KEY");

        data.Settings.EInvoicing!.Credentials.InvopopApiKey = ApiKey;
        Assert.Contains(new GreeceModule().Check(data, Prepared(data, Invoice(data))), p => p.Code == "ARGO-GR-WORKFLOW");

        var saving = Company(keys: false, route: Core.EInvoicing.Settings.EInvoiceRouteChoice.FileExport);
        Assert.DoesNotContain(new GreeceModule().Check(saving, Prepared(saving, Invoice(saving))), p => p.Code is "ARGO-GR-INVOPOP-KEY" or "ARGO-GR-WORKFLOW");
    }

    [Fact]
    public void Checks_RefuseAnInvalidSellerAfm()
    {
        var data = Company();
        data.Settings.Company.SalesTaxRegistrations[0].Number = "EL177472439";
        Assert.Contains(new GreeceModule().Check(data, Prepared(data, Invoice(data))), p => p.Code == "ARGO-GR-AFM");
    }

    [Fact]
    public void TheBranchAndDefaultClassification_ComeFromTheSettings()
    {
        var data = Company();
        var settings = data.Settings.EInvoicing!.Greece!;
        settings.Branch = 3;
        settings.IncomeCategory = "category1_2";
        settings.IncomeType = "E3_561_002";
        var (gobl, greek) = Write(data, Invoice(data));

        Assert.Equal("3", (string?)gobl["supplier"]!["ext"]!["gr-mydata-branch"]);
        Assert.All(greek.Lines, l => Assert.Equal(("category1_2", "E3_561_002"), (l.IncomeCategory, l.IncomeType)));
    }

    [Fact]
    public void AnExemptLineWithoutItsReason_IsCaught()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.LineItems[1].TaxCodeId = "GR:exempt";
        var document = Prepared(data, invoice);
        var greek = GreekInvoice.From(data, document);

        var line = greek.Lines[1];
        Assert.Equal(7, line.VatCategory);
        if (line.Exemption == null)
            Assert.Contains(new GreeceModule().Check(data, document), p => p.Code == "ARGO-GR-EXEMPTION");
        else
            Assert.Equal(line.Exemption.ToString(), (string?)Gobl(GoblWriter.Write(document, greek, "0190a15e-c559-7000-837c-822e43253969"))["lines"]![1]!["taxes"]![0]!["ext"]!["gr-mydata-exemption"]);
    }

    [Fact]
    public void TheMyDataXml_SavedAsAFile_IsTheFileRoute()
    {
        var data = Company(route: Core.EInvoicing.Settings.EInvoiceRouteChoice.FileExport);
        var document = Prepared(data, Invoice(data));
        var module = new GreeceModule();

        Assert.Equal(EInvoiceFormat.MyData, module.FormatFor(data, document));
        var file = module.Write(data, document, new EInvoiceRecord { Country = EInvoiceCountry.Greece });
        Assert.Equal("INV-0042.xml", file.FileName);
        AssertValid(file.Content);
        Assert.Null(module.CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Greece)));
    }

    [Fact]
    public void TheGoblFile_IsWrittenWithANewSiloEntryEachTime()
    {
        var data = Company();
        var document = Prepared(data, Invoice(data));
        var module = new GreeceModule();
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Greece, Ids = { InvopopJobId = "old" } };

        var file = module.Write(data, document, record);

        Assert.Equal(EInvoiceFormat.Gobl, file.Format);
        Assert.Equal("application/json", file.MediaType);
        Assert.Equal(record.Ids.InvopopId, (string?)Gobl(file.Content)["uuid"]);
        Assert.Equal(7, Guid.Parse(record.Ids.InvopopId!).Version);
        Assert.Null(record.Ids.InvopopJobId);
        Assert.Contains("\"$regime\": \"EL\"", Encoding.UTF8.GetString(file.Content));
    }

    [Fact]
    public void LineTaxCodes_GiveTheirMyDataCategory()
    {
        var data = Company();
        var document = Prepared(data, Invoice(data));
        Assert.Equal([2, 1], GreekInvoice.From(data, document).Lines.Select(l => l.VatCategory).ToArray());
        Assert.Equal(EInvoiceVatCategories.Standard, document.Lines[0].VatCategory);
        Assert.False(document.Lines[0].IsService);
    }
}
