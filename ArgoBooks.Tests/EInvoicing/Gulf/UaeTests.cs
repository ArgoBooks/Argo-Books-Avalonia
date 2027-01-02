using System.Net;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Gulf;

/// <summary>PINT AE files, the UAE's identifiers and dates, and how the A-Cube route reads each answer, with Marsa Byte's figures from the design.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class UaeTests : IDisposable
{
    private static readonly XNamespace Cac = Ubl.Cac;
    private static readonly XNamespace Cbc = Ubl.Cbc;

    private readonly GulfScope _scope = new();

    public UaeTests() => ACubeClient.ForgetTokens();

    public void Dispose()
    {
        ACubeClient.ForgetTokens();
        _scope.Dispose();
    }

    private static EInvoiceParty Party(string name, string trn, string licence, string line, string city, string emirate) => new()
    {
        Name = name, VatId = "AE" + trn, LegalRegistrationId = new EInvoiceId(licence), ElectronicAddress = new EInvoiceId(UaeFacts.Tin(trn)!, UaeFacts.Scheme),
        Address = new EInvoiceAddress { Line1 = line, City = city, Subdivision = emirate, CountryCode = "AE" }
    };

    private static EInvoiceLine Line(string id, string name, decimal quantity, decimal price) => new()
    {
        Id = id, Name = name, Quantity = quantity, UnitCode = "C62", NetPrice = price, VatCategory = EInvoiceVatCategories.Standard, VatRate = 5m
    };

    /// <summary>MB-2027-0014 to Al Dhafra: AED 11,090.00 of support, licences and a laptop, AED 554.50 of VAT, AED 11,644.50 in all.</summary>
    private static EInvoiceDocument Invoice(string currency = "AED")
    {
        var document = new EInvoiceDocument
        {
            Number = "MB-2027-0014", IssueDate = new DateOnly(2027, 1, 27), DueDate = new DateOnly(2027, 2, 26), TypeCode = EInvoiceTypeCodes.Invoice,
            Currency = currency,
            Seller = Party("Marsa Byte IT Services L.L.C", "100384726500003", "1184327", "Office 1407, Bay Square Building 11, Business Bay", "Dubai", "DU"),
            Buyer = Party("Al Dhafra Freight & Logistics L.L.C", "100217394800003", "CN-1049382", "Plot 14, Mussafah Industrial", "Abu Dhabi", "AZ"),
            PaymentInstructions = [new EInvoicePaymentInstruction { MeansCode = "30", CreditTransfers = [new EInvoiceCreditTransfer { AccountId = "AE070331234567890123456" }] }],
            Lines =
            [
                Line("1", "Managed IT support, January 2027", 1m, 6500.00m),
                Line("2", "Microsoft 365 Business Standard", 55m, 52.50m),
                Line("3", "Business laptop", 1m, 1702.50m)
            ]
        };
        if (currency != "AED")
            document.TaxCurrencyRate = 3.6725m;
        EInvoiceCalculator.Complete(document);
        return document;
    }

    /// <summary>MB-CN-2027-0001: two of MB-2027-0013's sixteen network points not installed, AED 700.00 less and AED 35.00 of VAT.</summary>
    private static EInvoiceDocument CreditNote()
    {
        var document = Invoice();
        document.Number = "MB-CN-2027-0001";
        document.TypeCode = EInvoiceTypeCodes.CreditNote;
        document.PrecedingInvoices = [new EInvoicePrecedingInvoice { Number = "MB-2027-0013", IssueDate = new DateOnly(2027, 1, 25) }];
        document.Lines = [Line("1", "Network point installation", 2m, 350.00m)];
        EInvoiceCalculator.Complete(document);
        return document;
    }

    private static PintAeFacts Facts(string flags = "00001000") => new()
    {
        Uuid = "b0c1e5f2-7a4d-4c39-8e21-5d9f0a6b3c47", Flags = flags, SellerIssuingAuthority = "Dubai Department of Economy and Tourism",
        BuyerRegistration = UaeRegistrationType.TradeLicence, BuyerIssuingAuthority = "Abu Dhabi Department of Economic Development", ItemTypes = ["S", "S", "G"]
    };

    [Theory]
    [InlineData("100384726500003", "1003847265", "0235:1003847265")]
    [InlineData("100217394800003", "1002173948", "0235:1002173948")]
    [InlineData("1002 1739", null, null)]
    public void Tin_IsTheTrnsFirstTenDigits_AndGivesThePeppolAddress(string trn, string? tin, string? participant)
    {
        Assert.Equal(tin, UaeFacts.Tin(trn));
        Assert.Equal(participant, UaeFacts.ParticipantId(trn));
    }

    [Fact]
    public void Dates_FollowTheBusinessesSize()
    {
        Assert.Equal((new DateTime(2027, 3, 31), new DateTime(2027, 7, 1)), UaeFacts.Dates(UaeBusinessSize.Under50Million));
        Assert.Equal((new DateTime(2026, 10, 30), new DateTime(2027, 1, 1)), UaeFacts.Dates(UaeBusinessSize.From50Million));
    }

    [Fact]
    public void Flags_ContinuousSupplyIsTheFifth() => Assert.Equal("00001000", UaeFacts.FlagText([5]));

    [Fact]
    public void Reporting_OnlyTheFtasOwnAddressesSkipTheBuyer()
    {
        Assert.True(UaeModule.IsReportedOnly(UaeFacts.NotOnSystem));
        Assert.True(UaeModule.IsReportedOnly(UaeFacts.ExportNotOnPeppol));
        Assert.Equal("0235:9900000098", UaeFacts.NotOnSystem);
        Assert.False(UaeModule.IsReportedOnly("0235:1002173948"));
    }

    [Theory]
    [InlineData(false, true, "380")]
    [InlineData(true, true, "381")]
    [InlineData(false, false, "480")]
    [InlineData(true, false, "81")]
    public void TypeCode_ABusinessWithoutVatIssuesCommercialDocuments(bool credit, bool sellerHasVat, string code) =>
        Assert.Equal(code, PintAeWriter.TypeCode(credit, sellerHasVat));

    [Fact]
    public void Invoice_CarriesPintAesIdentifiersFlagsAndAmounts()
    {
        var root = PintAeWriter.ToXml(Invoice(), Facts()).Root!;
        var names = root.Elements().Select(e => e.Name.LocalName).ToList();

        Assert.Equal("Invoice", root.Name.LocalName);
        Assert.Equal(UaeFacts.CustomizationId, root.Element(Cbc + "CustomizationID")!.Value);
        Assert.Equal(PintAeWriter.ProfileId, root.Element(Cbc + "ProfileID")!.Value);
        Assert.Equal("00001000", root.Element(Cbc + "ProfileExecutionID")!.Value);
        Assert.Equal(names.IndexOf("ProfileID") + 1, names.IndexOf("ProfileExecutionID"));
        Assert.Equal(names.IndexOf("ID") + 1, names.IndexOf("UUID"));
        Assert.Equal("b0c1e5f2-7a4d-4c39-8e21-5d9f0a6b3c47", root.Element(Cbc + "UUID")!.Value);
        Assert.Equal("380", root.Element(Cbc + "InvoiceTypeCode")!.Value);

        var seller = root.Element(Cac + "AccountingSupplierParty")!.Element(Cac + "Party")!;
        Assert.Equal("100384726500003", seller.Element(Cac + "PartyTaxScheme")!.Element(Cbc + "CompanyID")!.Value);
        var licence = seller.Element(Cac + "PartyLegalEntity")!.Element(Cbc + "CompanyID")!;
        Assert.Equal("1184327", licence.Value);
        Assert.Equal("TL", licence.Attribute("schemeAgencyID")!.Value);
        Assert.Equal("Dubai Department of Economy and Tourism", licence.Attribute("schemeAgencyName")!.Value);
        Assert.Null(licence.Attribute("schemeID"));
        var buyerAddress = root.Element(Cac + "AccountingCustomerParty")!.Descendants(Cbc + "EndpointID").Single();
        Assert.Equal("0235", buyerAddress.Attribute("schemeID")!.Value);
        Assert.Equal("1002173948", buyerAddress.Value);

        var lines = root.Elements(Cac + "InvoiceLine").ToList();
        Assert.Equal(new[] { "S", "S", "G" }, lines.Select(l => l.Descendants(Cbc + "CommodityCode").Single().Value));
        var laptop = lines[2].Element(Cac + "ItemPriceExtension")!;
        Assert.Equal("1787.63", laptop.Element(Cbc + "Amount")!.Value);
        Assert.Equal("85.13", laptop.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("AED", laptop.Element(Cbc + "Amount")!.Attribute("currencyID")!.Value);

        Assert.Equal("554.50", root.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        var totals = root.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal("11090.00", totals.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("11644.50", totals.Element(Cbc + "PayableAmount")!.Value);
        Assert.Null(root.Element(Cac + "TaxExchangeRate"));
        Assert.Null(root.Element(Cac + "BuyerCustomerParty"));
    }

    [Fact]
    public void Invoice_InAnotherCurrencyGivesItsVatAndTotalInAed()
    {
        var root = PintAeWriter.ToXml(Invoice("USD"), Facts()).Root!;

        var rate = root.Element(Cac + "TaxExchangeRate")!;
        Assert.Equal("USD", rate.Element(Cbc + "SourceCurrencyCode")!.Value);
        Assert.Equal("AED", rate.Element(Cbc + "TargetCurrencyCode")!.Value);
        Assert.Equal("3.6725", rate.Element(Cbc + "CalculationRate")!.Value);
        var total = root.Elements(Cac + "AdditionalDocumentReference").Single(e => e.Element(Cbc + "ID")!.Value == PintAeWriter.AedTotalCode);
        // USD 11,644.50 at 3.6725 is AED 42,764.43.
        Assert.Equal("42764.43", total.Element(Cbc + "DocumentDescription")!.Value);
    }

    [Fact]
    public void Invoice_InAFreeZoneNamesTheBeneficiary()
    {
        var root = PintAeWriter.ToXml(Invoice(), Facts("10000000")).Root!;

        var beneficiary = root.Element(Cac + "BuyerCustomerParty")!.Descendants(Cbc + "ID").Single();
        Assert.Equal("0235", beneficiary.Attribute("schemeID")!.Value);
        Assert.Equal("1002173948", beneficiary.Value);
    }

    [Fact]
    public void CreditNote_QuotesTheInvoice_AndGivesItsReasonCode()
    {
        var root = PintAeWriter.ToXml(CreditNote(), new PintAeFacts { Uuid = "c5e9", CreditReason = "DL8.61.1.A", ItemTypes = ["S"] }).Root!;

        Assert.Equal("CreditNote", root.Name.LocalName);
        Assert.Equal("381", root.Element(Cbc + "CreditNoteTypeCode")!.Value);
        var reason = root.Element(Cac + "DiscrepancyResponse")!;
        Assert.Equal("DL8.61.1.A", reason.Element(Cbc + "ResponseCode")!.Value);
        Assert.Equal("The supply was cancelled", reason.Element(Cbc + "Description")!.Value);
        Assert.Equal("MB-2027-0013", root.Element(Cac + "BillingReference")!.Descendants(Cbc + "ID").First().Value);
        Assert.Equal("35.00", root.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("735.00", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
    }

    private (UaeRoute Route, EInvoiceSubmission Submission, GulfHttp Http) Route()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United Arab Emirates";
        var settings = new UaeEInvoiceSettings { Enabled = true, AccountEmail = "argo@marsabyte.ae", Environment = EInvoiceEnvironment.Production };
        data.Settings.EInvoicing = new EInvoicingSettings { Uae = settings, Credentials = new EInvoiceCredentials { UaeProviderPassword = "sub-account-password-for-tests" } };
        var http = new GulfHttp();
        var route = new UaeRoute(new EInvoiceRouteContext
        {
            Company = data, Country = EInvoiceCountry.UnitedArabEmirates, Settings = settings, Credentials = data.Settings.EInvoicing.Credentials,
            Http = new HttpClient(http), Clock = _scope.Clock
        });
        var document = Invoice();
        var record = new EInvoiceRecord { Country = EInvoiceCountry.UnitedArabEmirates, Status = EInvoiceStatus.WaitingToSend, Environment = EInvoiceEnvironment.Production };
        var submission = new EInvoiceSubmission
        {
            Kind = EInvoiceDocumentKind.Invoice, DocumentId = "INV-AE-14", Record = record, Document = document,
            File = new EInvoiceFile { Content = PintAeWriter.Write(document, Facts()), FileName = "MB-2027-0014.xml", Format = EInvoiceFormat.PintAe }
        };
        return (route, submission, http);
    }

    [Fact]
    public async Task Send_SignsInPostsTheFile_AndFollowsTheDocumentAcubeMade()
    {
        var (route, submission, http) = Route();
        http.Answer(HttpStatusCode.OK, """{"token":"day-token"}""");
        http.Answer(HttpStatusCode.Created, """{"uuid":"7d3f0a62","status":"sending","recipientIdentifier":"0235:1002173948"}""");

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.Equal(UaeMessages.SentToProvider, result.HistoryText);
        Assert.Equal("7d3f0a62", submission.Record.Uae!.ProviderId);
        Assert.Equal("0235:1002173948", submission.Record.Uae.BuyerEndpoint);
        Assert.Equal(ACubeClient.LoginAddress, http.Calls[0].Url);
        Assert.Contains("\"environment\":\"production\"", http.Calls[0].Body, StringComparison.Ordinal);
        Assert.Equal("https://ae.api.acubeapi.com/invoices", http.Calls[1].Url);
        Assert.Equal("Bearer day-token", http.Calls[1].Request.Headers.Authorization!.ToString());
        Assert.Equal("application/xml", http.Calls[1].ContentType);
        Assert.Contains("MB-2027-0014", http.Calls[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Poll_DeliveredAcceptedAndReported_IsAccepted()
    {
        var (route, submission, http) = Route();
        submission.Record.Uae = new UaeTrack { ProviderId = "7d3f0a62", BuyerEndpoint = "0235:1002173948" };
        http.Answer(HttpStatusCode.OK, """{"token":"day-token"}""");
        http.Answer(HttpStatusCode.OK, """{"uuid":"7d3f0a62","status":"accepted","reportingStatus":"accepted"}""");

        var result = await route.PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal($"{UaeMessages.Delivered}. {UaeMessages.BuyerAccepted}. {UaeMessages.ReportAccepted}", result.HistoryText);
        Assert.Equal("https://ae.api.acubeapi.com/invoices/7d3f0a62", http.Calls[1].Url);
        var track = submission.Record.Uae;
        Assert.Equal(GulfTestKit.ScreensDay.UtcDateTime, track.DeliveredAt);
        Assert.Equal(GulfTestKit.ScreensDay.UtcDateTime, track.ReportedAt);
    }

    [Fact]
    public async Task Send_ARefusedFileIsRejectedWithAcubesWords()
    {
        var (route, submission, http) = Route();
        http.Answer(HttpStatusCode.OK, """{"token":"day-token"}""");
        http.Answer(HttpStatusCode.UnprocessableEntity, """{"violations":[{"propertyPath":"BTAE-02","message":"The transaction type flags are missing."}]}""");

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.NotEmpty(result.Problems);
        Assert.Null(submission.Record.Uae!.ProviderId);
    }

    [Fact]
    public async Task Send_WhenAcubeIsDownOrTheLoginIsRefused_WaitsToTryAgain()
    {
        var (route, submission, http) = Route();
        http.Answer(HttpStatusCode.OK, """{"token":"day-token"}""");
        http.Answer(HttpStatusCode.ServiceUnavailable);
        var busy = await route.SendAsync(submission, CancellationToken.None);

        http.Throw();
        var offline = await route.SendAsync(submission, CancellationToken.None);

        ACubeClient.ForgetTokens();
        http.Answer(HttpStatusCode.Unauthorized, """{"message":"Invalid credentials."}""");
        var refused = await route.SendAsync(submission, CancellationToken.None);

        Assert.All(new[] { busy, offline, refused }, r =>
        {
            Assert.Equal(EInvoiceStatus.WaitingToSend, r.Status);
            Assert.True(r.TryAgain);
        });
        Assert.Equal(UaeMessages.LoginRefused, refused.HistoryText);
        Assert.Null(submission.Record.Uae!.ProviderId);
    }

    [Fact]
    public async Task Send_ARefusalForADocumentAcubeAlreadyHas_FollowsTheOneItHas()
    {
        var (route, submission, http) = Route();
        http.Answer(HttpStatusCode.OK, """{"token":"day-token"}""");
        http.Answer(HttpStatusCode.UnprocessableEntity, """{"violations":[{"propertyPath":"invoiceNumber","message":"An invoice with this number already exists."}]}""");
        http.Answer(HttpStatusCode.OK, """{"member":[{"uuid":"a11b","invoiceNumber":"MB-2027-00140","status":"sent"},{"uuid":"7d3f0a62","invoiceNumber":"MB-2027-0014","status":"sending","recipientIdentifier":"0235:1002173948"}]}""");

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.Equal(UaeMessages.SentToProvider, result.HistoryText);
        Assert.Equal("7d3f0a62", submission.Record.Uae!.ProviderId);
        Assert.Equal("https://ae.api.acubeapi.com/invoices?direction=outgoing&invoiceNumber=MB-2027-0014", http.Calls[2].Url);
        Assert.Equal(HttpMethod.Get, http.Calls[2].Method);
    }

    [Fact]
    public void Deadline_CountsFourteenDaysFromTheSupply_WhenTheInvoiceHasOne()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United Arab Emirates";
        var invoice = new Core.Models.Transactions.Invoice { Id = "INV-AE-15", IssueDate = new DateTime(2027, 1, 27), SupplyDate = new DateTime(2027, 1, 18) };
        var supplied = new Core.EInvoicing.Issuing.EInvoiceIssue(data, EInvoiceCountry.UnitedArabEmirates, invoice, null, "MB-2027-0015", null);
        var undated = new Core.EInvoicing.Issuing.EInvoiceIssue(data, EInvoiceCountry.UnitedArabEmirates,
            new Core.Models.Transactions.Invoice { Id = "INV-AE-16", IssueDate = new DateTime(2027, 1, 27) }, null, "MB-2027-0016", null);

        Assert.Equal(new DateTime(2027, 1, 18), supplied.DeadlineFrom);
        Assert.Equal(new DateTime(2027, 1, 27), undated.DeadlineFrom);
    }

    [Fact]
    public void PintAe_AnExemptLineCarriesTheFtasReason_UnderPintAesRulesAlone()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United Arab Emirates";
        var invoice = new Core.Models.Transactions.Invoice
        {
            Id = "INV-AE-17", InvoiceNumber = "MB-2027-0017", IssueDate = new DateTime(2027, 1, 27), OriginalCurrency = "AED",
            LineItems = [new Core.Models.Common.LineItem { Description = "Flat 702, February rent", Quantity = 1, UnitPrice = 9000m, TaxCodeId = "AE:exempt-residential-rent" }]
        };
        var module = new UaeModule();

        var document = EInvoiceBuilder.FromInvoice(data, invoice);
        module.Prepare(data, document);

        Assert.Equal("DL8.46.2", Assert.Single(document.VatBreakdown).ExemptionReasonCode);
        Assert.Null(module.CoreProfile(data, document));
    }
}
