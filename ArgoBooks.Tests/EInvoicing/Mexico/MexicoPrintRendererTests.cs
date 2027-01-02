using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Printing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>A Mexican invoice's printed copy (representación impresa) before and after the SAT's stamp, and its credit notes and cancellations.</summary>
public class MexicoPrintRendererTests
{
    private const string Uuid = MexicoPrintStampTests.Uuid;

    private static readonly Lazy<SalesTaxRulesService> Rules = new(() => SalesTaxTestRules.Service("MX"));

    public static TheoryData<InvoiceTemplateType> Templates => new()
    {
        InvoiceTemplateType.Professional, InvoiceTemplateType.Modern, InvoiceTemplateType.Classic, InvoiceTemplateType.Elegant, InvoiceTemplateType.Ribbon
    };

    private static InvoiceTemplate Template(InvoiceTemplateType type = InvoiceTemplateType.Professional) => type switch
    {
        InvoiceTemplateType.Modern => InvoiceTemplateFactory.CreateModernTemplate(),
        InvoiceTemplateType.Classic => InvoiceTemplateFactory.CreateClassicTemplate(),
        InvoiceTemplateType.Elegant => InvoiceTemplateFactory.CreateElegantTemplate(),
        InvoiceTemplateType.Ribbon => InvoiceTemplateFactory.CreateRibbonTemplate(),
        _ => InvoiceTemplateFactory.CreateProfessionalTemplate()
    };

    private static InvoiceHtmlRenderer Renderer() => new(Rules.Value);

    private static RecordedTaxPart Iva(decimal taxable, decimal amount) =>
        new() { AgencyId = "mx-sat", PartId = "mx-iva", Name = "IVA", Percent = 16m, Taxable = taxable, Amount = amount };

    private static (CompanyData Data, Invoice Invoice) Company(Customer? customer = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Nopal Digital, S.A. de C.V.";
        data.Settings.Company.Address = "Av. Chapultepec 480, Guadalajara";
        data.Settings.Company.Country = "Mexico";
        data.Settings.Localization.Currency = "MXN";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "MX", AgencyId = "mx-sat", IsHome = true, Frequency = SalesTaxFrequency.Monthly, Number = "EKU9003173C9"
        });
        (data.Settings.EInvoicing ??= new EInvoicingSettings()).Mexico = new MexicoEInvoiceSettings
        {
            Enabled = true, RegimenFiscal = "601", PostalCode = "44100", LegalName = "NOPAL DIGITAL"
        };
        data.Customers.Add(customer ?? new Customer
        {
            Id = "CUS-1", Name = "Tequilera Los Altos, S.A. de C.V.", TaxNumber = "URE180429TM6",
            Address = new Address { Street = "Calle Hidalgo 12", City = "Tepatitlán", State = "Jalisco", ZipCode = "47600", Country = "Mexico" },
            EInvoicing = new CustomerEInvoiceDetails { MexicoRegimenFiscal = "601", MexicoPostalCode = "47600", MexicoUsoCfdi = "G03" }
        });
        var invoice = new Invoice
        {
            Id = "INV-41", InvoiceNumber = "A-0041", CustomerId = "CUS-1", OriginalCurrency = "MXN",
            IssueDate = new DateTime(2026, 12, 14), DueDate = new DateTime(2027, 1, 13),
            LineItems =
            [
                new LineItem { Description = "Desarrollo de software a la medida", Quantity = 40, UnitPrice = 950m, TaxCodeId = "MX:iva" },
                new LineItem { Description = "Licencia anual Nopal ERP", Quantity = 1, UnitPrice = 12000m, TaxCodeId = "MX:iva" }
            ],
            Subtotal = 50000m, TaxAmount = 8000m, TaxParts = [Iva(50000m, 8000m)], Total = 58000m, Balance = 58000m,
            EInvoiceDetails = new InvoiceEInvoiceDetails { MexicoUsoCfdi = "G03", MexicoMetodoPago = "PUE", MexicoFormaPago = "03" }
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    /// <summary>A CFDI Argo has sent to Facturapi, whose stamp hasn't come back yet.</summary>
    private static EInvoiceRecord Sent(EInvoiceStatus status = EInvoiceStatus.Sending, string request = """{"customer":"cus_1","use":"G03"}""") => new()
    {
        Country = EInvoiceCountry.Mexico,
        Format = EInvoiceFormat.Cfdi40,
        Route = EInvoiceRouteKind.Provider,
        Status = status,
        IssuedAt = new DateTime(2026, 12, 14, 17, 31, 40, DateTimeKind.Utc),
        File = System.Text.Encoding.UTF8.GetBytes(request),
        FileName = "A-0041.json"
    };

    private static EInvoiceRecord Stamped(byte[]? xml = null)
    {
        var record = Sent(EInvoiceStatus.Accepted);
        record.Ids = new EInvoiceIdentifiers
        {
            Uuid = Uuid, SatCertificateNumber = "00001000000712345678", FacturapiId = "fapi_67b2c4e19d0a8f3e5c71", QrUrl = MexicoPrintStampTests.VerificationUrl
        };
        record.Receipts.Add(new EInvoiceReceipt { Kind = CfdiStamp.ReceiptKind, FileName = "A-0041.xml", Content = xml ?? MexicoPrintStampTests.Fixture() });
        return record;
    }

    private static int QrCount(string html) => html.Split("data:image/png;base64,").Length - 1;

    private static void Shows(string html, string text) => Assert.Contains(WebUtility.HtmlEncode(text), html);

    private static void Hides(string html, string text) => Assert.DoesNotContain(WebUtility.HtmlEncode(text), html);

    private static string Value(EInvoicePrintout printout, string label) => Assert.Single(printout.Fields, f => f.Label == label).Value;

    [Fact]
    public void AMexicanCompanysPaper_NamesTheTaxIvaAndBothNumbersRfc_EvenWithoutACfdi()
    {
        var (data, invoice) = Company();

        var editor = Renderer().RenderInvoice(invoice, Template(), data, "MX$", editable: true);
        var copy = Renderer().RenderInvoice(invoice, Template(), data, "MX$");

        foreach (var html in new[] { editor, copy })
        {
            Shows(html, "RFC: EKU9003173C9");
            Shows(html, "RFC: URE180429TM6");
            Shows(html, "IVA %");
            Hides(html, "VAT number");
            Hides(html, "VAT %");
            Hides(html, "Servicio de Administración Tributaria");
        }
        Shows(copy, "IVA 16%");
        Assert.DoesNotContain("data-einvoice", copy);
    }

    [Fact]
    public void AnInvoiceBeforeItsStamp_IsMarkedNotStamped_AndShowsItsCfdiParticulars()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Sent();

        var html = Renderer().RenderInvoice(invoice, Template(), data, "MX$");

        Shows(html, EInvoicePrint.MexicanNotStamped);
        Shows(html, "601 · General de Ley Personas Morales");
        Shows(html, "44100");
        Shows(html, "47600");
        Shows(html, "G03 · Gastos en general");
        Shows(html, "PUE · Pago en una sola exhibición");
        Shows(html, "03 · Transferencia electrónica de fondos");
        Hides(html, EInvoicePrint.MexicanLegend);
        Hides(html, MexicoPrintStampTests.OriginalString);
        Assert.Equal(0, QrCount(html));

        var printout = EInvoicePrint.For(data, invoice)!;
        Assert.Equal([EInvoicePrint.MexicanNotStamped], printout.Notices);
        Assert.Equal("MXN", Value(printout, EInvoicePrint.MexicanCurrencyLabel));
        Assert.DoesNotContain(printout.Fields, f => f.Label is EInvoicePrint.MexicanCustomerRfcLabel or EInvoicePrint.MexicanExchangeRateLabel);
        Assert.Empty(printout.Texts);
        Assert.Empty(printout.Codes);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void AStampedInvoice_PrintsTheLegendStampSealsCadenaAndQrCode(InvoiceTemplateType type)
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();

        var html = Renderer().RenderInvoice(invoice, Template(type), data, "MX$");

        Shows(html, EInvoicePrint.MexicanLegend);
        Hides(html, EInvoicePrint.MexicanNotStamped);
        Shows(html, Uuid);
        Shows(html, "2026-12-14 11:31:40");
        Shows(html, "2026-12-14 11:32:08");
        Shows(html, "00001000000512345678");
        Shows(html, "00001000000712345678");
        Shows(html, MexicoPrintStampTests.Seal);
        Shows(html, MexicoPrintStampTests.SatSeal);
        Shows(html, MexicoPrintStampTests.OriginalString);
        Shows(html, "RFC: EKU9003173C9");
        Shows(html, "RFC: URE180429TM6");
        Assert.Equal(1, QrCount(html));
    }

    [Fact]
    public void AStampedInvoice_TakesItsParticularsFromTheStampedXml_AndItsQrCodeFromAnexo20()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();
        // The customer's details change after stamping, and the copy still shows what the CFDI says.
        data.Customers[0].EInvoicing!.MexicoRegimenFiscal = "626";
        invoice.EInvoiceDetails!.MexicoUsoCfdi = "I04";

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal([EInvoicePrint.MexicanLegend], printout.Notices);
        Assert.Equal(MexicoPrintStampTests.VerificationUrl, Assert.Single(printout.Codes).Payload);
        Assert.Equal("601 · General de Ley Personas Morales", Value(printout, EInvoicePrint.MexicanIssuerRegimeLabel));
        Assert.Equal("44100", Value(printout, EInvoicePrint.MexicanPlaceOfIssueLabel));
        Assert.Equal("601 · General de Ley Personas Morales", Value(printout, EInvoicePrint.MexicanCustomerRegimeLabel));
        Assert.Equal("47600", Value(printout, EInvoicePrint.MexicanCustomerPostalCodeLabel));
        Assert.Equal("G03 · Gastos en general", Value(printout, EInvoicePrint.MexicanUseLabel));
        Assert.Equal(Uuid, Value(printout, EInvoicePrint.MexicanFolioFiscalLabel));
        Assert.Equal("00001000000512345678", Value(printout, EInvoicePrint.MexicanIssuerCertificateLabel));
        Assert.Equal("00001000000712345678", Value(printout, EInvoicePrint.MexicanSatCertificateLabel));
        Assert.Equal([EInvoicePrint.MexicanIssuerSealLabel, EInvoicePrint.MexicanSatSealLabel, EInvoicePrint.MexicanOriginalStringLabel],
            printout.Texts.Select(t => t.Label));
        Assert.Equal([MexicoPrintStampTests.Seal, MexicoPrintStampTests.SatSeal, MexicoPrintStampTests.OriginalString],
            printout.Texts.Select(t => t.Value));
    }

    [Fact]
    public void AStampFromFacturapisTestMode_SaysItIsNoValidCfdi()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();
        invoice.EInvoice.Environment = EInvoiceEnvironment.Test;

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal([EInvoicePrint.MexicanTestStamp], printout.Notices);
        Assert.Single(printout.Codes);
    }

    [Fact]
    public void AnInvoiceInDollars_PrintsItsCurrencyAndExchangeRate_BeforeAndAfterItsStamp()
    {
        var (data, invoice) = Company();
        invoice.OriginalCurrency = "USD";
        invoice.EInvoice = Sent(request: """{"customer":"cus_1","currency":"USD","exchange":17.2345}""");

        var before = EInvoicePrint.For(data, invoice)!;
        invoice.EInvoice = Stamped(MexicoPrintStampTests.Fixture(("Moneda=\"MXN\"", "Moneda=\"USD\" TipoCambio=\"17.2345\"")));
        var after = EInvoicePrint.For(data, invoice)!;

        foreach (var printout in new[] { before, after })
        {
            Assert.Equal("USD", Value(printout, EInvoicePrint.MexicanCurrencyLabel));
            Assert.Equal("1 USD = 17.2345 MXN", Value(printout, EInvoicePrint.MexicanExchangeRateLabel));
        }
    }

    [Fact]
    public void ACfdiTheSatRefused_PrintsAsNotStamped()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Sent(EInvoiceStatus.Rejected);

        Assert.Equal([EInvoicePrint.MexicanNotStamped], EInvoicePrint.For(data, invoice)!.Notices);
    }

    [Fact]
    public void AnAcceptedRecordWhoseXmlIsMissing_PrintsItsFolioFiscalButNoStampSection()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();
        invoice.EInvoice.Receipts.Clear();

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Empty(printout.Notices);
        Assert.Equal(Uuid, Value(printout, EInvoicePrint.MexicanFolioFiscalLabel));
        Assert.Empty(printout.Texts);
        Assert.Empty(printout.Codes);
    }

    [Fact]
    public void ASaleToTheGeneralPublic_PrintsTheGenericRfcRegimeAndUse()
    {
        var (data, invoice) = Company(new Customer { Id = "CUS-1", Name = "Lucía Herrera Gómez" });
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { MexicoMetodoPago = "PUE", MexicoFormaPago = "01" };
        invoice.EInvoice = Sent();

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal(SatCatalogs.GeneralPublicRfc, Value(printout, EInvoicePrint.MexicanCustomerRfcLabel));
        Assert.Equal("616 · Sin obligaciones fiscales", Value(printout, EInvoicePrint.MexicanCustomerRegimeLabel));
        Assert.Equal("S01 · Sin efectos fiscales", Value(printout, EInvoicePrint.MexicanUseLabel));
        Assert.Equal("01 · Efectivo", Value(printout, EInvoicePrint.MexicanPaymentFormLabel));
    }

    private static CorrectionNote CreditNote(Invoice invoice, EInvoiceRecord record) => new()
    {
        Id = "NOTE-1", Number = "NC-0001", Kind = DocumentKind.CreditNote, Correction = CorrectionKind.CreditPart,
        Date = new DateTime(2026, 12, 20), InvoiceId = invoice.Id, CustomerId = invoice.CustomerId,
        Lines = [new CorrectionNoteLine { LineIndex = 1, Description = "Licencia anual Nopal ERP", Quantity = 1, Taxable = 3000m, TaxCodeId = "MX:iva" }],
        Taxable = 3000m, Tax = 480m, Total = 3480m, TaxParts = [Iva(3000m, 480m)],
        ReasonText = "Descuento por pronto pago", OriginalSystemId = Uuid, Status = CorrectionNoteStatus.Issued, EInvoice = record
    };

    [Fact]
    public void ACreditNote_PrintsTheCfdiItRelatesTo_BeforeAndAfterItsStamp()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();
        var note = CreditNote(invoice, Sent());

        var before = EInvoicePrint.ForNote(data, note, invoice)!;
        var html = Renderer().RenderCorrectionNote(note, invoice, Template(), data, "MX$");

        Assert.Equal([EInvoicePrint.MexicanNotStamped], before.Notices);
        Assert.Equal($"01 · Nota de crédito de los documentos relacionados: {Uuid}", Value(before, EInvoicePrint.MexicanRelatedLabel));
        Assert.DoesNotContain(before.Fields, f => f.Label is EInvoicePrint.MexicanUseLabel or EInvoicePrint.MexicanPaymentMethodLabel);
        Shows(html, $"01 · Nota de crédito de los documentos relacionados: {Uuid}");
        Shows(html, "RFC: URE180429TM6");
        Shows(html, EInvoicePrint.MexicanNotStamped);

        const string noteUuid = "9B1E7C44-2D6F-4A0B-8C3E-5F7A9D1B3C60";
        note.EInvoice = Stamped(MexicoPrintStampTests.Fixture(
            ("TipoDeComprobante=\"I\"", "TipoDeComprobante=\"E\""), ("UsoCFDI=\"G03\"", "UsoCFDI=\"G02\""), (Uuid, noteUuid),
            ("  <cfdi:Emisor", $"  <cfdi:CfdiRelacionados TipoRelacion=\"01\"><cfdi:CfdiRelacionado UUID=\"{Uuid}\"/></cfdi:CfdiRelacionados>\n  <cfdi:Emisor")));
        var after = EInvoicePrint.ForNote(data, note, invoice)!;

        Assert.Equal([EInvoicePrint.MexicanLegend], after.Notices);
        Assert.Equal($"01 · Nota de crédito de los documentos relacionados: {Uuid}", Value(after, EInvoicePrint.MexicanRelatedLabel));
        Assert.Equal("G02 · Devoluciones, descuentos o bonificaciones", Value(after, EInvoicePrint.MexicanUseLabel));
        Assert.Equal(noteUuid, Value(after, EInvoicePrint.MexicanFolioFiscalLabel));
        Assert.Single(after.Codes);
    }

    [Fact]
    public void ADebitNote_RelatesToItsInvoiceWithCode02()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();
        var note = CreditNote(invoice, Sent());
        note.Kind = DocumentKind.DebitNote;
        note.Correction = CorrectionKind.ChargeMore;

        Assert.Equal($"02 · Nota de débito de los documentos relacionados: {Uuid}", Value(EInvoicePrint.ForNote(data, note, invoice)!, EInvoicePrint.MexicanRelatedLabel));
    }

    [Fact]
    public void ACancellation_PrintsTheCfdiItCancelsAndTheMotive_WithoutAStampSection()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();
        var note = CreditNote(invoice, Sent());
        note.Correction = CorrectionKind.CancelInFull;
        note.SatMotive = "02";

        var printout = EInvoicePrint.ForNote(data, note, invoice)!;

        Assert.Empty(printout.Notices);
        Assert.Equal(Uuid, Value(printout, EInvoicePrint.MexicanCancelledLabel));
        Assert.Equal("02 · Comprobante emitido con errores sin relación", Value(printout, EInvoicePrint.MexicanMotiveLabel));
        Assert.Empty(printout.Codes);
    }

    [Fact]
    public void ThePlainTextEmail_CarriesTheLegendStampAndCadena()
    {
        var (data, invoice) = Company();
        invoice.EInvoice = Stamped();

        var text = Renderer().RenderPlainText(invoice, Template(), data, "MX$");

        Assert.Contains("RFC: EKU9003173C9", text);
        Assert.Contains("RFC: URE180429TM6", text);
        Assert.Contains("IVA 16%: MX$8,000.00", text);
        Assert.Contains(EInvoicePrint.MexicanLegend, text);
        Assert.Contains($"{EInvoicePrint.MexicanOriginalStringLabel}: {MexicoPrintStampTests.OriginalString}", text);
        Assert.Contains(MexicoPrintStampTests.VerificationUrl, text);
    }

    [Fact]
    public void AnotherCountrysCustomerOfAMexicanCompany_KeepsTheirOwnNumberName()
    {
        var (data, invoice) = Company(new Customer
        {
            Id = "CUS-1", Name = "Maple Works Ltd", TaxNumber = "123456789RT0001", Address = new Address { City = "Toronto", Country = "Canada" }
        });

        var html = Renderer().RenderInvoice(invoice, Template(), data, "MX$");

        Hides(html, "RFC: 123456789RT0001");
        Shows(html, "123456789RT0001");
    }
}
