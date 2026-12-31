using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.MexicoStampKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

// The expected bodies follow Facturapi's create-invoice reference and the SAT's Anexo 20 for CFDI 4.0.
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class MexicoStampPayloadTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public MexicoStampPayloadTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        _scope.Clock.Now = Now;
    }

    public void Dispose() => _scope.Dispose();

    private static JsonObject Write(Core.Data.CompanyData data, EInvoiceDocument document, int fileCount = 1, IReadOnlyList<CfdiRelation>? related = null)
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Mexico, IssuedAt = Now.UtcDateTime, FileCount = fileCount };
        var file = CfdiPayload.Write(data, document, record, related ?? []);
        Assert.Equal("application/json", file.MediaType);
        Assert.Equal(EInvoiceFormat.Cfdi40, file.Format);
        Assert.Equal(document.Number + ".json", file.FileName);
        return JsonNode.Parse(file.Content)!.AsObject();
    }

    [Fact]
    public void PaidInOne_GivesTheCustomerItemsPaymentAndNumbering()
    {
        var data = Company();
        var body = Write(data, Document(data, PaidInOne(data)));

        Assert.Equal("I", (string?)body["type"]);
        var customer = body["customer"]!.AsObject();
        Assert.Equal("TEQUILERA LOS ALTOS", (string?)customer["legal_name"]);
        Assert.Equal("TLA150820QH3", (string?)customer["tax_id"]);
        Assert.Equal("601", (string?)customer["tax_system"]);
        Assert.Equal("47180", (string?)customer["address"]!["zip"]);
        Assert.Equal("cuentasporpagar@tequileralosaltos.mx", (string?)customer["email"]);

        var items = body["items"]!.AsArray();
        Assert.Equal(2, items.Count);
        var software = items[0]!["product"]!;
        Assert.Equal(40m, (decimal)items[0]!["quantity"]!);
        Assert.Null(items[0]!["discount"]);
        Assert.Equal("Desarrollo de software a la medida", (string?)software["description"]);
        Assert.Equal("81111500", (string?)software["product_key"]);
        Assert.Equal(950m, (decimal)software["price"]!);
        Assert.False((bool)software["tax_included"]!);
        Assert.Equal("02", (string?)software["taxability"]);
        Assert.Equal("HUR", (string?)software["unit_key"]);
        Assert.Equal("Hora", (string?)software["unit_name"]);
        Assert.Equal(SoftwareId, (string?)software["sku"]);
        var tax = software["taxes"]!.AsArray().Single()!;
        Assert.Equal(("IVA", "Tasa", 0.16m), ((string?)tax["type"], (string?)tax["factor"], (decimal)tax["rate"]!));
        Assert.Equal(("81112501", "E48"), ((string?)items[1]!["product"]!["product_key"], (string?)items[1]!["product"]!["unit_key"]));

        Assert.Equal("03", (string?)body["payment_form"]);
        Assert.Equal("PUE", (string?)body["payment_method"]);
        Assert.Equal("G03", (string?)body["use"]);
        Assert.Equal("MXN", (string?)body["currency"]);
        Assert.Null(body["exchange"]);
        Assert.Equal("44160", (string?)body["address"]!["zip"]);
        Assert.Equal("A", (string?)body["series"]);
        Assert.Equal(41, (long)body["folio_number"]!);
        Assert.Equal("A-0041", (string?)body["external_id"]);
        Assert.Equal("argo-A-0041-1", (string?)body["idempotency_key"]);
        Assert.StartsWith("2027-03-10T", (string?)body["date"]);
        Assert.Null(body["global"]);
        Assert.Null(body["related_documents"]);
    }

    [Fact]
    public void PaidLater_TakesPpdAndFormaDePago99()
    {
        var data = Company();
        var body = Write(data, Document(data, PaidLater(data)));

        Assert.Equal(("PPD", "99", "I04"), ((string?)body["payment_method"], (string?)body["payment_form"], (string?)body["use"]));
        Assert.Equal("MUEBLES FINOS DE TLAQUEPAQUE", (string?)body["customer"]!["legal_name"]);
        Assert.Equal(("43211503", "H87", "Pieza"), ((string?)body["items"]![0]!["product"]!["product_key"], (string?)body["items"]![0]!["product"]!["unit_key"],
            (string?)body["items"]![0]!["product"]!["unit_name"]));
        Assert.Equal(42, (long)body["folio_number"]!);
    }

    [Fact]
    public void AUnitKeyOnlyTheSatHas_ReachesTheCfdiWithItsName()
    {
        var data = Company();
        data.Products.Single(p => p.Id == LaptopId).UnitCode = "18";
        var body = Write(data, Document(data, PaidLater(data)));

        var laptop = body["items"]![0]!["product"]!;
        Assert.Equal(("18", "Tambor de cincuenta y cinco galones (EUA)"), ((string?)laptop["unit_key"], (string?)laptop["unit_name"]));
    }

    [Fact]
    public void PaidLater_WithoutAForm_SendsPorDefinir()
    {
        var data = Company();
        var invoice = PaidLater(data);
        invoice.EInvoiceDetails!.MexicoFormaPago = null;
        Assert.Equal("99", (string?)Write(data, Document(data, invoice))["payment_form"]);
    }

    [Fact]
    public void AFileWrittenAgain_GetsANewIdempotencyKey()
    {
        var data = Company();
        var document = Document(data, PaidInOne(data));
        Assert.Equal("argo-A-0041-2", (string?)Write(data, document, fileCount: 2)["idempotency_key"]);
    }

    [Fact]
    public void ACustomerWithoutAnRfc_IsTheGeneralPublic()
    {
        var data = Company();
        data.Customers.Add(new Customer { Id = "CUS-MOSTRADOR", Name = "Mostrador", Address = new Address { Country = "Mexico" } });
        var invoice = Add(data, Invoice("A-0050", "CUS-MOSTRADOR", "G03", "PUE", "01", (SoftwareId, "Desarrollo de software a la medida", 1m, 950m)));

        var body = Write(data, Document(data, invoice));

        var customer = body["customer"]!.AsObject();
        Assert.Equal(("MOSTRADOR", "XAXX010101000", "616", "44160"),
            ((string?)customer["legal_name"], (string?)customer["tax_id"], (string?)customer["tax_system"], (string?)customer["address"]!["zip"]));
        Assert.Equal("S01", (string?)body["use"]);
        Assert.Null(body["global"]);
    }

    [Fact]
    public void TheGeneralPublicByName_CarriesTheGlobalPeriod()
    {
        var data = Company();
        data.Customers.Add(new Customer { Id = "CUS-PG", Name = "PUBLICO EN GENERAL", TaxNumber = "XAXX010101000", Address = new Address { Country = "Mexico" } });
        var invoice = Add(data, Invoice("A-0051", "CUS-PG", null, "PUE", "01", (SoftwareId, "Desarrollo de software a la medida", 1m, 950m)));

        var body = Write(data, Document(data, invoice));

        var global = body["global"]!;
        Assert.Equal(("day", "03", 2027), ((string?)global["periodicity"], (string?)global["months"], (int)global["year"]!));
        Assert.Equal("S01", (string?)body["use"]);
    }

    [Fact]
    public void AForeignCurrencyInvoice_CarriesTheExchangeRate()
    {
        var data = Company();
        var invoice = Add(data, Invoice("A-0052", LuciaId, "G03", "PUE", "03", (SoftwareId, "Desarrollo de software a la medida", 10m, 55m)));
        invoice.OriginalCurrency = "USD";

        var body = Write(data, Document(data, invoice, rate: 17.2531m));

        Assert.Equal("USD", (string?)body["currency"]);
        Assert.Equal(17.2531m, (decimal)body["exchange"]!);
        Assert.Equal(("LUCÍA HERRERA GÓMEZ", "626"), ((string?)body["customer"]!["legal_name"], (string?)body["customer"]!["tax_system"]));
    }

    [Fact]
    public void ACustomerAbroad_GetsTheirOwnTaxIdAndCountry()
    {
        var data = Company();
        data.Customers.Add(new Customer
        {
            Id = "CUS-US", Name = "Desert Bloom Imports LLC", TaxNumber = "84-1234567",
            Address = new Address { City = "Tucson", State = "AZ", ZipCode = "85701", Country = "United States" }
        });
        var invoice = Add(data, Invoice("A-0053", "CUS-US", "G03", "PUE", "03", (SoftwareId, "Desarrollo de software a la medida", 1m, 950m)));

        var body = Write(data, Document(data, invoice));

        var customer = body["customer"]!.AsObject();
        Assert.Equal("84-1234567", (string?)customer["tax_id"]);
        Assert.Equal("USA", (string?)customer["address"]!["country"]);
        Assert.Null(customer["tax_system"]);
        Assert.Equal("S01", (string?)body["use"]);
    }

    [Fact]
    public void ALineWithoutAProduct_TakesTheKeyForWhatTheCatalogueLacks()
    {
        var data = Company();
        var invoice = Add(data, Invoice("A-0054", TequileraId, "G03", "PUE", "03", (null, "Soporte técnico", 2m, 500m)));

        var product = Write(data, Document(data, invoice))["items"]![0]!["product"]!;

        Assert.Equal(CfdiPayload.NotInCatalogue, (string?)product["product_key"]);
        Assert.Equal("Soporte técnico", (string?)product["description"]);
    }

    [Fact]
    public void ACreditNote_IsAnEgresoRelatedToItsInvoice()
    {
        var data = Company();
        var invoice = PaidInOne(data);
        data.CorrectionNotes = [new CorrectionNote { Id = "NC-1", Number = "NC-0001", Kind = DocumentKind.CreditNote, InvoiceId = invoice.Id, CustomerId = TequileraId, Correction = CorrectionKind.CreditPart }];
        List<LineItem> after = [invoice.LineItems[0].Clone(), invoice.LineItems[1].Clone()];
        after[0].Quantity = 35m;
        var document = EInvoiceBuilder.FromCorrection(data, invoice, after, EInvoiceTypeCodes.CreditNote, "NC-0001", IssueDay, "Descuento por horas no trabajadas", Uuid, Options());

        var body = Write(data, document, related: [new CfdiRelation("01", [Uuid])]);

        Assert.Equal("E", (string?)body["type"]);
        Assert.Equal(("PUE", "03", "G02"), ((string?)body["payment_method"], (string?)body["payment_form"], (string?)body["use"]));
        Assert.Equal(("NC", 1L), ((string?)body["series"], (long)body["folio_number"]!));
        Assert.Equal("NC-1", (string?)body["external_id"]);
        var item = body["items"]!.AsArray().Single()!;
        Assert.Equal(5m, (decimal)item["quantity"]!);
        Assert.Equal("81111500", (string?)item["product"]!["product_key"]);
        var related = body["related_documents"]!.AsArray().Single()!;
        Assert.Equal("01", (string?)related["relationship"]);
        Assert.Equal(Uuid, (string?)related["documents"]![0]);
    }

    [Fact]
    public void ACreditNoteForAnUnpaidInvoice_IsPardoned()
    {
        var data = Company();
        var invoice = PaidLater(data);
        data.CorrectionNotes = [new CorrectionNote { Id = "NC-2", Number = "NC-0002", Kind = DocumentKind.CreditNote, InvoiceId = invoice.Id, CustomerId = MueblesId, Correction = CorrectionKind.CreditPart }];
        List<LineItem> after = [invoice.LineItems[0].Clone()];
        after[0].Quantity = 4m;
        var document = EInvoiceBuilder.FromCorrection(data, invoice, after, EInvoiceTypeCodes.CreditNote, "NC-0002", IssueDay, "Devolución", Uuid, Options());

        var body = Write(data, document);

        Assert.Equal(("PUE", CfdiPayload.Pardoned), ((string?)body["payment_method"], (string?)body["payment_form"]));
    }

    [Theory]
    [InlineData("A-0045", "A", 45L)]
    [InlineData("FAC/2027/118", "FAC/2027", 118L)]
    [InlineData("12", null, 12L)]
    [InlineData("SIN-NUMERO", null, null)]
    public void Numbering_SplitsSeriesAndFolio(string number, string? series, long? folio) =>
        Assert.Equal((series, folio), CfdiPayload.Numbering(number));

    [Theory]
    [InlineData("Tequilera Los Altos, S.A. de C.V.", "TEQUILERA LOS ALTOS")]
    [InlineData("Muebles Finos de Tlaquepaque, S. de R.L. de C.V.", "MUEBLES FINOS DE TLAQUEPAQUE")]
    [InlineData("Consultores del Bajío SC", "CONSULTORES DEL BAJÍO SC")]
    [InlineData("Lucía Herrera Gómez", "LUCÍA HERRERA GÓMEZ")]
    public void LegalName_DropsTheCompanyType(string name, string legal) => Assert.Equal(legal, CfdiPayload.LegalName(name));

    [Fact]
    public void TheFileIsUtf8JsonWithoutEscapedAccents()
    {
        var data = Company();
        var body = Encoding.UTF8.GetString(CfdiPayload.Write(data, Document(data, Add(data, Invoice("A-0055", LuciaId, "G03", "PUE", "03",
            (SoftwareId, "Desarrollo de software a la medida", 1m, 950m)))), new EInvoiceRecord { IssuedAt = Now.UtcDateTime }, []).Content);
        Assert.Contains("LUCÍA HERRERA GÓMEZ", body);
    }
}
