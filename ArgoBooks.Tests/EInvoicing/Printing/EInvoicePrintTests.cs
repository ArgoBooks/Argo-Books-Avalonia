using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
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

namespace ArgoBooks.Tests.EInvoicing.Printing;

/// <summary>What the customer's printed, PDF, portal and email copies carry in each e-invoicing country, and that every other country's copy is unchanged.</summary>
public class EInvoicePrintTests
{
    private const string KsefNumber = "5252870341-20261214-8F3A6C1D2E94-5B";
    private const string QrOne = "https://qr-test.ksef.mf.gov.pl/invoice/5252870341/14-12-2026/UtQp9Gpc51y-u3xApZjIjgkpZ01js-J8KflSPW8WzIE";
    private const string QrTwo = "https://qr-test.ksef.mf.gov.pl/certificate/Nip/5252870341/5252870341/01F20A5D352AE590/UtQp9Gpc51y-u3xApZjIjgkpZ01js-J8KflSPW8WzIE/c2lnbmF0dXJl";

    private static readonly Lazy<SalesTaxRulesService> CanadaRules = new(() => SalesTaxTestRules.Service("CA"));

    public static TheoryData<InvoiceTemplateType> Templates => new()
    {
        InvoiceTemplateType.Professional, InvoiceTemplateType.Modern, InvoiceTemplateType.Classic, InvoiceTemplateType.Elegant, InvoiceTemplateType.Ribbon
    };

    private static InvoiceTemplate Template(InvoiceTemplateType type) => type switch
    {
        InvoiceTemplateType.Modern => InvoiceTemplateFactory.CreateModernTemplate(),
        InvoiceTemplateType.Classic => InvoiceTemplateFactory.CreateClassicTemplate(),
        InvoiceTemplateType.Elegant => InvoiceTemplateFactory.CreateElegantTemplate(),
        InvoiceTemplateType.Ribbon => InvoiceTemplateFactory.CreateRibbonTemplate(),
        _ => InvoiceTemplateFactory.CreateProfessionalTemplate()
    };

    private static (CompanyData Data, Invoice Invoice) Company(string country, Customer? customer = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Drukarnia Wisła";
        data.Settings.Company.Address = "ul. Długa 1";
        data.Settings.Company.Country = country;
        data.Customers.Add(customer ?? new Customer { Id = "CUS-1", Name = "Hurtownia Papieru", TaxNumber = "7962904151" });
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "FV/2026/12/014", CustomerId = "CUS-1",
            IssueDate = new DateTime(2026, 12, 14), DueDate = new DateTime(2026, 12, 28), OriginalCurrency = "EUR",
            LineItems = [new LineItem { Description = "Ulotki A5", Quantity = 2, UnitPrice = 50m }],
            Subtotal = 100m, TaxRate = 23m, TaxAmount = 23m, Total = 123m, Balance = 123m
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    private static EInvoiceRecord Record(EInvoiceCountry country, EInvoiceStatus status = EInvoiceStatus.Accepted) => new()
    {
        Country = country,
        Status = status,
        IssuedAt = new DateTime(2026, 12, 14, 9, 41, 0, DateTimeKind.Utc)
    };

    private static string Render(CompanyData data, Invoice invoice, InvoiceTemplateType type = InvoiceTemplateType.Professional) =>
        new InvoiceHtmlRenderer().RenderInvoice(invoice, Template(type), data, "€");

    private static int QrCount(string html) => html.Split("data:image/png;base64,").Length - 1;

    [Theory]
    [MemberData(nameof(Templates))]
    public void APolishInvoice_PrintsQrCodeOne_UnderItsKsefNumber(InvoiceTemplateType type)
    {
        var (data, invoice) = Company("Poland");
        invoice.EInvoice = Record(EInvoiceCountry.Poland);
        invoice.EInvoice.Ids.KsefNumber = KsefNumber;
        invoice.EInvoice.Ids.QrUrl = QrOne;

        var html = Render(data, invoice, type);

        Assert.Contains("data-einvoice=\"1\"", html);
        Assert.Equal(1, QrCount(html));
        Assert.Contains($">{KsefNumber}</div>", html);
        Assert.DoesNotContain("EInvoiceMarks", html);
    }

    [Fact]
    public void AnOfflinePolishInvoice_PrintsOffline_AndQrCodeTwoUnderCertyfikat()
    {
        var (data, invoice) = Company("Poland");
        invoice.EInvoice = Record(EInvoiceCountry.Poland, EInvoiceStatus.WaitingToSend);
        invoice.EInvoice.Offline = true;
        invoice.EInvoice.Ids.QrUrl = QrOne;
        invoice.EInvoice.Ids.QrUrl2 = QrTwo;

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal([(QrOne, "OFFLINE"), (QrTwo, "CERTYFIKAT")], printout.Codes.Select(c => (c.Payload, c.Caption!)));
        Assert.Equal(2, QrCount(Render(data, invoice)));
    }

    [Fact]
    public void AnOfflinePolishInvoice_KeepsQrCodeTwo_OnceKsefNumbersIt()
    {
        var (data, invoice) = Company("Poland");
        invoice.EInvoice = Record(EInvoiceCountry.Poland);
        invoice.EInvoice.Offline = true;
        invoice.EInvoice.Ids.KsefNumber = KsefNumber;
        invoice.EInvoice.Ids.QrUrl = QrOne;
        invoice.EInvoice.Ids.QrUrl2 = QrTwo;

        Assert.Equal([KsefNumber, "CERTYFIKAT"], EInvoicePrint.For(data, invoice)!.Codes.Select(c => c.Caption!));
    }

    [Fact]
    public void AnOnlinePolishInvoice_WaitingForItsNumber_PrintsOfflineUnderQrCodeOne()
    {
        var (data, invoice) = Company("Poland");
        invoice.EInvoice = Record(EInvoiceCountry.Poland, EInvoiceStatus.Sending);
        invoice.EInvoice.Ids.QrUrl = QrOne;

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal("OFFLINE", Assert.Single(printout.Codes).Caption);
    }

    [Theory]
    [InlineData(EInvoiceStatus.Rejected)]
    [InlineData(EInvoiceStatus.NotNeeded)]
    public void AnInvoiceTheTaxSystemDidNotTake_PrintsNoMarks(EInvoiceStatus status)
    {
        var (data, invoice) = Company("Poland");
        var plain = Render(data, invoice);
        invoice.EInvoice = Record(EInvoiceCountry.Poland, status);
        invoice.EInvoice.Ids.QrUrl = QrOne;

        Assert.Equal(plain, Render(data, invoice));
    }

    [Fact]
    public void ThePlainTextEmail_GivesEachQrCodeAsItsAddress()
    {
        var (data, invoice) = Company("Poland");
        invoice.EInvoice = Record(EInvoiceCountry.Poland);
        invoice.EInvoice.Ids.KsefNumber = KsefNumber;
        invoice.EInvoice.Ids.QrUrl = QrOne;

        var text = new InvoiceHtmlRenderer().RenderPlainText(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€");

        Assert.Contains($"QR code ({KsefNumber}): {QrOne}", text);
    }

    [Fact]
    public void TheEditor_PrintsNoMarks()
    {
        var (data, invoice) = Company("Poland");
        invoice.EInvoice = Record(EInvoiceCountry.Poland);
        invoice.EInvoice.Ids.QrUrl = QrOne;

        var html = new InvoiceHtmlRenderer().RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€", editable: true);

        Assert.DoesNotContain("data-einvoice", html);
    }

    private static Invoice Greek(CompanyData data, Invoice invoice)
    {
        invoice.EInvoice = Record(EInvoiceCountry.Greece);
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { IssueTime = new TimeOnly(11, 5) };
        var ids = invoice.EInvoice.Ids;
        ids.Mark = "400001951234567";
        ids.Uid = "A1B2C3D4E5F60718293A4B5C6D7E8F9012345678";
        ids.AuthenticationCode = "0F1E2D3C4B5A69788796A5B4C3D2E1F00F1E2D3C";
        ids.QrUrl = "https://provider.example.gr/view?mark=400001951234567";
        ids.ProviderName = "Example Provider AE";
        ids.ProviderWebsite = "provider.example.gr";
        ids.ProviderLicence = "ΥΠΑΗΕΣ 2025/0001";
        return invoice;
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void AGreekInvoice_PrintsTheProviderTimeMarkUidAuthenticationCodeAndQr(InvoiceTemplateType type)
    {
        var (data, invoice) = Company("Greece");
        Greek(data, invoice);

        var printout = EInvoicePrint.For(data, invoice)!;
        var html = Render(data, invoice, type);

        Assert.Empty(printout.Notices);
        Assert.Equal(
            [("Issue time", "11:05"), ("MARK", "400001951234567"), ("UID", "A1B2C3D4E5F60718293A4B5C6D7E8F9012345678"),
             ("Authentication code", "0F1E2D3C4B5A69788796A5B4C3D2E1F00F1E2D3C"), ("Provider", "Example Provider AE, provider.example.gr"),
             ("Provider licence", "ΥΠΑΗΕΣ 2025/0001")],
            printout.Fields.Select(f => (f.Label, f.Value)));
        Assert.Equal(1, QrCount(html));
        Assert.Contains("400001951234567", html);
    }

    [Fact]
    public void AGreekInvoice_IssuedWithoutItsProvider_PrintsFailureOne_AndNoAnnexBData()
    {
        var (data, invoice) = Company("Greece");
        Greek(data, invoice);
        var ids = invoice.EInvoice!.Ids;
        invoice.EInvoice.Offline = true;
        invoice.EInvoice.Status = EInvoiceStatus.WaitingToSend;
        ids.Mark = ids.Uid = ids.AuthenticationCode = null;

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal([EInvoicePrint.GreekFailure1], printout.Notices);
        Assert.DoesNotContain(printout.Fields, f => f.Label is "MARK" or "UID" or "Authentication code");
        Assert.Single(printout.Codes);
    }

    [Fact]
    public void AGreekInvoice_TheProviderCouldNotSend_PrintsFailureTwo_WithoutMarkOrAuthenticationCode()
    {
        var (data, invoice) = Company("Greece");
        Greek(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Sending;
        invoice.EInvoice.Ids.Mark = null;

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal([EInvoicePrint.GreekFailure2], printout.Notices);
        Assert.Contains(printout.Fields, f => f.Label == "UID");
        Assert.DoesNotContain(printout.Fields, f => f.Label is "MARK" or "Authentication code");
        Assert.Contains("Transmission Failure_2", Render(data, invoice));
    }

    private static (CompanyData Data, Invoice Invoice) CroatianReceipt(string? jir)
    {
        var (data, invoice) = Company("Croatia", new Customer { Id = "CUS-1", Name = "Kupac" });
        (data.Settings.EInvoicing ??= new EInvoicingSettings()).Croatia = new CroatiaEInvoiceSettings
        {
            Operators = [new CroatiaOperator { Name = "Ana Horvat", Oib = "38429170652" }]
        };
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { CroatiaPaymentMethod = "K", CroatiaOperatorOib = "38429170652", IssueTime = new TimeOnly(8, 47, 12) };
        invoice.EInvoice = Record(EInvoiceCountry.Croatia);
        invoice.EInvoice.Format = EInvoiceFormat.CisRacun;
        invoice.EInvoice.Ids.Jir = jir;
        invoice.EInvoice.Ids.Zki = "a4c19e7f3b0d2c58e6f1a9b7d3c2e510";
        invoice.EInvoice.Ids.QrUrl = "https://porezna.gov.hr/rn?zki=a4c19e7f3b0d2c58e6f1a9b7d3c2e510&datv=20261215_0847&izn=1660";
        return (data, invoice);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void ACroatianReceipt_PrintsTimeOperatorPaymentJirZkiAndQr(InvoiceTemplateType type)
    {
        var (data, invoice) = CroatianReceipt("3f6e1c2a-7b4d-4e9a-a1c5-92d0b7e8f143");

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.Equal(
            [("Time of issue", "08:47"), ("Operator", "Ana Horvat"), ("Payment method", "Kartica"),
             ("JIR", "3f6e1c2a-7b4d-4e9a-a1c5-92d0b7e8f143"), ("ZKI", "a4c19e7f3b0d2c58e6f1a9b7d3c2e510")],
            printout.Fields.Select(f => (f.Label, f.Value)));
        Assert.Equal(1, QrCount(Render(data, invoice, type)));
    }

    [Fact]
    public void ACroatianReceipt_IssuedWhileTheTaxAdministrationWasDown_PrintsZkiWithoutJir()
    {
        var (data, invoice) = CroatianReceipt(null);

        var printout = EInvoicePrint.For(data, invoice)!;

        Assert.DoesNotContain(printout.Fields, f => f.Label == "JIR");
        Assert.Contains(printout.Fields, f => f.Label == "ZKI");
    }

    [Fact]
    public void ACroatianEInvoiceToABusiness_PrintsNoFiscalisationMarks()
    {
        var (data, invoice) = CroatianReceipt(null);
        invoice.EInvoice!.Format = EInvoiceFormat.UblHrCius;

        Assert.Null(EInvoicePrint.For(data, invoice));
    }

    [Theory]
    [InlineData("G", "Novčanice")]
    [InlineData("K", "Kartica")]
    [InlineData("T", "Transakcijski račun")]
    [InlineData("O", "Ostalo")]
    public void CroatianPaymentMarks_PrintInTheActsWords(string mark, string words) =>
        Assert.Equal(words, EInvoicePrint.CroatianPayment(mark));

    private static (CompanyData Data, Quote Quote) CroatianQuote(string? iban)
    {
        var (data, _) = Company("Croatia");
        data.Settings.Company.EInvoicing = new CompanyEInvoiceIdentity { Iban = iban };
        var quote = new Quote
        {
            Id = "QUO-1", QuoteNumber = "P-1", CustomerId = "CUS-1", IssueDate = new DateTime(2026, 12, 1), ValidUntil = new DateTime(2026, 12, 31),
            LineItems = [new LineItem { Description = "Torta", Quantity = 1, UnitPrice = 40m }], Subtotal = 40m, Total = 40m
        };
        return (data, quote);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void ACroatianQuoteWithPaymentDetails_SaysItIsNotAFiscalisedInvoice(InvoiceTemplateType type)
    {
        var (data, quote) = CroatianQuote("HR1210010051863000160");

        var html = new InvoiceHtmlRenderer().RenderQuote(quote, Template(type), data, "€");
        var text = new InvoiceHtmlRenderer().RenderPlainText(quote.ToRenderableInvoice(), Template(type), data, "€", DocumentLabels.ForQuote(null));

        Assert.Contains(EInvoicePrint.CroatianQuoteNotice, html);
        Assert.Contains(EInvoicePrint.CroatianQuoteNotice, text);
    }

    [Fact]
    public void ACroatianQuoteWithoutPaymentDetails_PrintsAsBefore()
    {
        var (data, quote) = CroatianQuote(null);

        Assert.DoesNotContain("data-einvoice", new InvoiceHtmlRenderer().RenderQuote(quote, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));
    }

    [Fact]
    public void ACroatianInvoice_NeverPrintsTheQuoteNotice()
    {
        var (data, invoice) = Company("Croatia");
        data.Settings.Company.EInvoicing = new CompanyEInvoiceIdentity { Iban = "HR1210010051863000160" };

        Assert.DoesNotContain(EInvoicePrint.CroatianQuoteNotice, Render(data, invoice));
    }

    private static string? ItalianNotice(Customer customer, EInvoiceStatus status = EInvoiceStatus.Accepted)
    {
        var (data, invoice) = Company("Italy", customer);
        invoice.EInvoice = Record(EInvoiceCountry.Italy, status);
        invoice.EInvoice.Ids.SdiIdentifier = "12345678";
        return EInvoicePrint.For(data, invoice)?.Notices.Single();
    }

    [Fact]
    public void AnItalianConsumer_IsToldTheOriginalWaitsInTheirReservedArea() =>
        Assert.Equal(EInvoicePrint.ItalianReservedArea, ItalianNotice(new Customer { Id = "CUS-1", Name = "Mario Rossi" }));

    [Fact]
    public void AnItalianBusinessWithACode_GetsACourtesyCopy() =>
        Assert.Equal(EInvoicePrint.ItalianCourtesyCopy, ItalianNotice(new Customer
        {
            Id = "CUS-1", Name = "Rossi Srl", TaxNumber = "IT01234567890", EInvoicing = new CustomerEInvoiceDetails { CodiceDestinatario = "M5UXCR1" }
        }));

    [Fact]
    public void AnItalianBusinessWithAPec_GetsACourtesyCopy() =>
        Assert.Equal(EInvoicePrint.ItalianCourtesyCopy, ItalianNotice(new Customer
        {
            Id = "CUS-1", Name = "Rossi Srl", TaxNumber = "IT01234567890", EInvoicing = new CustomerEInvoiceDetails { Pec = "rossi@pec.example.it" }
        }));

    [Fact]
    public void AnItalianBusinessWithNoCodeOrPec_IsToldTheOriginalWaitsInTheReservedArea() =>
        Assert.Equal(EInvoicePrint.ItalianReservedArea, ItalianNotice(new Customer { Id = "CUS-1", Name = "Rossi Srl", TaxNumber = "IT01234567890" }));

    [Fact]
    public void AnItalianInvoiceSdiCouldNotDeliver_SaysTheOriginalWaitsInTheReservedArea() =>
        Assert.Equal(EInvoicePrint.ItalianReservedArea, ItalianNotice(new Customer
        {
            Id = "CUS-1", Name = "Rossi Srl", TaxNumber = "IT01234567890", EInvoicing = new CustomerEInvoiceDetails { CodiceDestinatario = "M5UXCR1" }
        }, EInvoiceStatus.AcceptedNotDelivered));

    [Fact]
    public void AnItalianInvoiceToACustomerAbroad_PrintsNoNote() =>
        Assert.Null(ItalianNotice(new Customer
        {
            Id = "CUS-1", Name = "Dupont SARL", TaxNumber = "FR12345678901", Address = new Address { City = "Paris", Country = "France" }
        }));

    [Theory]
    [InlineData("Hungary", EInvoiceCountry.Hungary)]
    [InlineData("Romania", EInvoiceCountry.Romania)]
    [InlineData("Slovakia", EInvoiceCountry.Slovakia)]
    public void HungaryRomaniaAndSlovakia_PrintAsBefore(string country, EInvoiceCountry eInvoiceCountry)
    {
        var (data, invoice) = Company(country);
        var plain = Render(data, invoice);
        invoice.EInvoice = Record(eInvoiceCountry);
        invoice.EInvoice.Ids.NavTransactionId = "4ND0M1D";
        invoice.EInvoice.Ids.AnafUploadIndex = "5001234567";
        invoice.EInvoice.Ids.B2BrouterId = "b2b-1";
        invoice.EInvoice.Ids.QrUrl = QrOne;

        Assert.Equal(plain, Render(data, invoice));
    }

    private static CorrectionNote Note(Invoice invoice, EInvoiceCountry country, string? originalId)
    {
        var note = new CorrectionNote
        {
            Id = "KOR/2026/001", Number = "KOR/2026/001", Kind = DocumentKind.CreditNote, Correction = CorrectionKind.CreditPart,
            Date = new DateTime(2026, 12, 20), InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Status = CorrectionNoteStatus.Issued,
            Lines = [new CorrectionNoteLine { LineIndex = 0, Description = "Ulotki A5", Quantity = 1, Taxable = 50m }],
            Taxable = 50m, Tax = 11.5m, Total = 61.5m, ReasonText = "Returned 1 box", OriginalSystemId = originalId,
            EInvoice = Record(country)
        };
        return note;
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void APolishCorrectiveInvoice_CitesTheInvoiceAndItsKsefNumber_AndPrintsItsOwnQrCode(InvoiceTemplateType type)
    {
        var (data, invoice) = Company("Poland");
        var note = Note(invoice, EInvoiceCountry.Poland, KsefNumber);
        note.EInvoice!.Ids.KsefNumber = "5252870341-20261220-0A1B2C3D4E5F-11";
        note.EInvoice.Ids.QrUrl = QrOne;

        var html = new InvoiceHtmlRenderer().RenderCorrectionNote(note, invoice, Template(type), data, "€");

        Assert.Contains("Corrective invoice (KOR)", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("KOR/2026/001", html);
        Assert.Contains("Corrects invoice", html);
        Assert.Contains("FV/2026/12/014, December 14, 2026", html);
        Assert.Contains("KSeF number of the corrected invoice", html);
        Assert.Contains(KsefNumber, html);
        Assert.Contains(">5252870341-20261220-0A1B2C3D4E5F-11</div>", html);
        Assert.Contains("Returned 1 box", html);
        Assert.Contains("Ulotki A5", html);
        Assert.Contains("61.50", html);
        Assert.Equal(1, QrCount(html));
    }

    [Fact]
    public void AHungarianModification_CitesTheInvoiceItChanges_WithNoQrCode()
    {
        var (data, invoice) = Company("Hungary");
        var note = Note(invoice, EInvoiceCountry.Hungary, "NAVTX1");

        var printout = EInvoicePrint.ForNote(data, note, invoice)!;

        Assert.Equal(["Corrects invoice", "NAV reference of the corrected invoice", "Reason"], printout.Fields.Select(f => f.Label));
        Assert.Empty(printout.Codes);
    }

    [Fact]
    public void ACorrectiveDocumentTheTaxSystemRefused_PrintsNoMarks()
    {
        var (data, invoice) = Company("Poland");
        var note = Note(invoice, EInvoiceCountry.Poland, KsefNumber);
        note.EInvoice!.Status = EInvoiceStatus.Rejected;

        Assert.Null(EInvoicePrint.ForNote(data, note, invoice));
    }

    private static (CompanyData Data, Invoice Invoice) Canadian()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Maple Works";
        data.Settings.Company.Address = "1 Rue Principale";
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "QC";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-rq", IsHome = true, Frequency = SalesTaxFrequency.Quarterly, Number = "1234567890TQ0001"
        });
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Client Inc.", TaxNumber = "123456789RT0001", Address = new Address { City = "Montréal", Country = "Canada" } });
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", IssueDate = new DateTime(2026, 6, 1), DueDate = new DateTime(2026, 7, 1),
            OriginalCurrency = "CAD",
            LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = 100m, TaxCodeId = "CA:gst-qst" }],
            Subtotal = 100m, TaxAmount = 14.98m, Total = 114.98m, Balance = 114.98m,
            TaxParts =
            [
                new RecordedTaxPart { AgencyId = "x", PartId = "ca-gst", Name = "GST", Percent = 5m, Taxable = 100m, Amount = 5m },
                new RecordedTaxPart { AgencyId = "x", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 100m, Amount = 9.98m }
            ]
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    private static (CompanyData Data, Invoice Invoice) American()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Lone Star Supply";
        data.Settings.Company.Address = "100 Main St";
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = "TX";
        data.Settings.Company.EInvoicing = new CompanyEInvoiceIdentity { Iban = "US-not-an-iban" };
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Buyer LLC", Address = new Address { City = "Austin", State = "TX", Country = "United States" } });
        var invoice = new Invoice
        {
            Id = "INV-2", InvoiceNumber = "INV-2", CustomerId = "CUS-1", IssueDate = new DateTime(2026, 6, 1), DueDate = new DateTime(2026, 7, 1),
            OriginalCurrency = "USD",
            LineItems = [new LineItem { Description = "Widgets", Quantity = 4, UnitPrice = 25m }],
            Subtotal = 100m, TaxRate = 8.25m, TaxAmount = 8.25m, Total = 108.25m, Balance = 108.25m, Notes = "Thanks for your business."
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    // Every record a document can carry, planted on a company with no e-invoicing, which must print exactly as it did.
    private static IEnumerable<EInvoiceRecord> Planted() => EInvoiceCountries.All.Select(country =>
    {
        var record = Record(country);
        record.Format = EInvoiceFormat.CisRacun;
        record.Offline = true;
        var ids = record.Ids;
        ids.KsefNumber = KsefNumber;
        ids.QrUrl = QrOne;
        ids.QrUrl2 = QrTwo;
        ids.Mark = "400001951234567";
        ids.Uid = "UID";
        ids.AuthenticationCode = "AUTH";
        ids.Jir = "JIR";
        ids.Zki = "ZKI";
        ids.SdiIdentifier = "SDI";
        return record;
    });

    public static TheoryData<string, InvoiceTemplateType> UnchangedCountries()
    {
        var data = new TheoryData<string, InvoiceTemplateType>();
        foreach (var country in new[] { "Canada", "United States" })
            foreach (var type in Enum.GetValues<InvoiceTemplateType>())
                data.Add(country, type);
        return data;
    }

    [Theory]
    [MemberData(nameof(UnchangedCountries))]
    public void CanadianAndAmericanInvoices_PrintExactlyAsBefore_WhateverRecordTheyHold(string country, InvoiceTemplateType type)
    {
        var (data, invoice) = country == "Canada" ? Canadian() : American();
        var renderer = new InvoiceHtmlRenderer(CanadaRules.Value);
        var template = Template(type);
        var html = renderer.RenderInvoice(invoice, template, data, "$");
        var text = renderer.RenderPlainText(invoice, template, data, "$");

        Assert.DoesNotContain("data-einvoice", html);
        Assert.DoesNotContain("EInvoiceMarks", html);
        foreach (var record in Planted())
        {
            invoice.EInvoice = record;
            Assert.Equal(html, renderer.RenderInvoice(invoice, template, data, "$"));
            Assert.Equal(text, renderer.RenderPlainText(invoice, template, data, "$"));
            Assert.Null(EInvoicePrint.For(data, invoice));
        }
    }

    [Theory]
    [MemberData(nameof(UnchangedCountries))]
    public void CanadianAndAmericanQuotes_PrintWithoutAnyNotice(string country, InvoiceTemplateType type)
    {
        var (data, invoice) = country == "Canada" ? Canadian() : American();
        var quote = new Quote
        {
            Id = "QUO-1", QuoteNumber = "Q-1", CustomerId = invoice.CustomerId, IssueDate = invoice.IssueDate, ValidUntil = invoice.DueDate,
            LineItems = invoice.LineItems, Subtotal = invoice.Subtotal, TaxRate = invoice.TaxRate, TaxAmount = invoice.TaxAmount,
            TaxParts = invoice.TaxParts, Total = invoice.Total
        };

        var html = new InvoiceHtmlRenderer(CanadaRules.Value).RenderQuote(quote, Template(type), data, "$");

        Assert.DoesNotContain("data-einvoice", html);
        Assert.DoesNotContain(EInvoicePrint.CroatianQuoteNotice, html);
        Assert.Null(EInvoicePrint.ForQuote(data));
    }
}
