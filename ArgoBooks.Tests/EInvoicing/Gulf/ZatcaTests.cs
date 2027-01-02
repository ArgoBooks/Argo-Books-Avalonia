using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Pkcs;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Gulf.GulfTestKit;

namespace ArgoBooks.Tests.EInvoicing.Gulf;

/// <summary>ZATCA's QR code, hash, stamp and XML, the unit's certificate request, and what the module and route do with each answer.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ZatcaTests : IDisposable
{
    private static readonly XNamespace Cac = ZatcaXml.Cac;
    private static readonly XNamespace Cbc = ZatcaXml.Cbc;

    private readonly GulfScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static ZatcaChainFacts Facts(bool simplified, long counter = 34, string? previous = null) => new()
    {
        Uuid = "3cf5ee18-ee25-44ea-a444-2c37ba7f28be",
        Counter = counter,
        PreviousHash = previous ?? ZatcaFacts.FirstPreviousHash,
        Simplified = simplified,
        IssuedAt = new DateTime(2027, 1, 24, 10, 15, 0)
    };

    private (string Xml, ZatcaSigned Signed, ZatcaCertificate Certificate) SignSample(CompanyData data, ZatcaCheckDocument kind)
    {
        var document = ZatcaSamples.Build(data, kind, _scope.Clock);
        var simplified = ZatcaSamples.IsSimplified(kind);
        var xml = ZatcaXml.Write(document, Facts(simplified));
        var certificate = ZatcaKeys.Read(Unit(data).Certificate!);
        var qr = new ZatcaQrFacts(ZatcaXml.SellerName(document), ShopVat, new DateTime(2027, 1, 24, 7, 15, 0, DateTimeKind.Utc),
            document.Totals.TaxInclusive, document.Totals.TaxTotal);
        var signed = ZatcaStamp.Sign(xml, Credentials(data).ZatcaPrivateKey!, certificate, qr, _scope.Clock.GetUtcNow().UtcDateTime, simplified);
        return (xml, signed, certificate);
    }

    [Fact]
    public void Qr_ReadsBackTheSellerVatNumberTimeTotalAndVat()
    {
        // NSM-2027-0046 to Al Murooj: SAR 8,993.00 with SAR 1,173.00 of VAT, cleared on 24 January at 10:15 Riyadh time.
        var payload = ZatcaQr.Payload(ShopNameArabic, ShopVat, new DateTime(2027, 1, 24, 7, 15, 0, DateTimeKind.Utc), 8993.00m, 1173.00m,
            "hash", [1, 2, 3], [4, 5, 6], null);

        var fields = ZatcaQr.Read(payload);

        Assert.Equal(ShopNameArabic, fields[1]);
        Assert.Equal(ShopVat, fields[2]);
        Assert.Equal("2027-01-24T07:15:00Z", fields[3]);
        Assert.Equal("8993.00", fields[4]);
        Assert.Equal("1173.00", fields[5]);
        Assert.Equal("hash", fields[6]);
        var bytes = Convert.FromBase64String(payload);
        Assert.Equal(1, bytes[0]);
        Assert.Equal(Encoding.UTF8.GetByteCount(ShopNameArabic), bytes[1]);
    }

    [Fact]
    public void Qr_RefusesAFieldLongerThanOneByteCanCount() =>
        Assert.Throws<ArgumentException>(() => ZatcaQr.Payload(new string('a', 256), ShopVat, DateTime.UtcNow, 1m, 0m, "h", [], [], null));

    [Fact]
    public void Stamp_SignedInvoiceVerifies_AndAnEditedOneDoesNot()
    {
        var data = Riyadh();
        var (xml, signed, _) = SignSample(data, ZatcaCheckDocument.StandardInvoice);
        var publicKey = ZatcaKeys.PublicKeyInfo(Credentials(data).ZatcaPrivateKey!);

        Assert.Equal(ZatcaStamp.Hash(xml), signed.Hash);
        Assert.Equal(signed.Hash, ZatcaStamp.Hash(signed.Xml));
        Assert.True(ZatcaStamp.Verify(signed.Xml, publicKey));
        Assert.False(ZatcaStamp.Verify(signed.Xml.Replace("Compliance check item", "Compliance check items", StringComparison.Ordinal), publicKey));
        Assert.DoesNotContain(ZatcaXml.QrMarker, signed.Xml, StringComparison.Ordinal);
        Assert.Equal(signed.Qr, ZatcaRoute.Qr(Encoding.UTF8.GetBytes(signed.Xml)));
    }

    [Fact]
    public void Stamp_NamesTheCertificate_AndOnlyASimplifiedInvoiceCarriesZatcasSignatureInItsQr()
    {
        var data = Riyadh();
        var (_, standard, certificate) = SignSample(data, ZatcaCheckDocument.StandardInvoice);
        var (_, simplified, _) = SignSample(data, ZatcaCheckDocument.SimplifiedInvoice);

        var root = XDocument.Parse(standard.Xml).Root!;
        Assert.Equal("UBLExtensions", root.Elements().First().Name.LocalName);
        XNamespace ds = "http://www.w3.org/2000/09/xmldsig#";
        Assert.Equal(certificate.Base64, root.Descendants(ds + "X509Certificate").Single().Value);
        Assert.Equal(certificate.SerialNumber, root.Descendants(ds + "X509SerialNumber").Single().Value);
        Assert.Equal(ZatcaStamp.CertificateHash(certificate.Base64), root.Descendants(ds + "DigestValue").ElementAt(2).Value);

        Assert.True(Convert.FromBase64String(simplified.Qr).Length > Convert.FromBase64String(standard.Qr).Length);
        Assert.True(simplified.Qr.Length <= ZatcaQr.MaxLength);
    }

    [Fact]
    public void Xml_CarriesTheChain_TheSubtypeAndSaudiTime()
    {
        var data = Riyadh();
        var document = ZatcaSamples.Build(data, ZatcaCheckDocument.StandardInvoice, _scope.Clock);
        var root = XDocument.Parse(ZatcaXml.Write(document, Facts(simplified: false, counter: 34, previous: "previous-hash"))).Root!;

        Assert.Equal("reporting:1.0", root.Element(Cbc + "ProfileID")!.Value);
        Assert.Equal("2027-01-24", root.Element(Cbc + "IssueDate")!.Value);
        Assert.Equal("10:15:00", root.Element(Cbc + "IssueTime")!.Value);
        var type = root.Element(Cbc + "InvoiceTypeCode")!;
        Assert.Equal("388", type.Value);
        Assert.Equal("0100000", type.Attribute("name")!.Value);
        Assert.Equal("SAR", root.Element(Cbc + "TaxCurrencyCode")!.Value);
        var references = root.Elements(Cac + "AdditionalDocumentReference").ToDictionary(e => e.Element(Cbc + "ID")!.Value);
        Assert.Equal("34", references["ICV"].Element(Cbc + "UUID")!.Value);
        Assert.Equal("previous-hash", references["PIH"].Descendants(Cbc + "EmbeddedDocumentBinaryObject").Single().Value);
        Assert.Equal("CRN", root.Element(Cac + "AccountingSupplierParty")!.Descendants(Cbc + "ID").First().Attribute("schemeID")!.Value);
        // One line of SAR 100.00 at 15%: SAR 15.00 of VAT, given a second time in SAR.
        Assert.Equal(new[] { "15.00", "15.00" }, root.Elements(Cac + "TaxTotal").Select(t => t.Element(Cbc + "TaxAmount")!.Value));
        Assert.Equal("115.00", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);

        var simplified = XDocument.Parse(ZatcaXml.Write(ZatcaSamples.Build(data, ZatcaCheckDocument.SimplifiedInvoice, _scope.Clock), Facts(simplified: true))).Root!;
        Assert.Equal("0200000", simplified.Element(Cbc + "InvoiceTypeCode")!.Attribute("name")!.Value);
    }

    [Fact]
    public void CreditNote_Is381_QuotesTheInvoice_AndGivesZatcasReason()
    {
        var data = Riyadh();
        var document = ZatcaSamples.Build(data, ZatcaCheckDocument.StandardCreditNote, _scope.Clock);
        var facts = new ZatcaChainFacts
        {
            Uuid = "6f0b1d58-0f7c-4a0e-9d1c-2f1f6f3e9a11", Counter = 36, PreviousHash = "h", Simplified = false,
            IssuedAt = new DateTime(2027, 1, 26, 10, 30, 0), Reason = document.CorrectionReason
        };
        var root = XDocument.Parse(ZatcaXml.Write(document, facts)).Root!;

        Assert.Equal("381", root.Element(Cbc + "InvoiceTypeCode")!.Value);
        Assert.Equal("ARGO-CHECK-1", root.Element(Cac + "BillingReference")!.Descendants(Cbc + "ID").Single().Value);
        Assert.Equal(ZatcaFacts.Reason("returned")!.English, root.Element(Cac + "PaymentMeans")!.Element(Cbc + "InstructionNote")!.Value);
    }

    [Theory]
    [InlineData(EInvoiceEnvironment.Production, "ZATCA-Code-Signing")]
    [InlineData(EInvoiceEnvironment.Test, "PREZATCA-Code-Signing")]
    public void CertificateRequest_IsSignedByTheUnitsKey_AndNamesZatcasTemplate(EInvoiceEnvironment environment, string template)
    {
        var key = ZatcaKeys.NewPrivateKey();
        var pem = ZatcaKeys.CertificateRequest(key, new ZatcaRequestDetails(UnitName, "1-Argo Books|2-2.0.28|3-6f1c2a94", ShopVat, "Al Sahafah showroom",
            ShopName, "1100", "7421 Anas Ibn Malik Road, Riyadh", "Perfume and incense retail", environment));

        Assert.StartsWith("-----BEGIN CERTIFICATE REQUEST-----\n", pem, StringComparison.Ordinal);
        var body = string.Concat(pem.Split('\n').Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal)));
        var request = new Pkcs10CertificationRequest(Convert.FromBase64String(body));
        Assert.True(request.Verify());
        var subject = request.GetCertificationRequestInfo().Subject.ToString();
        Assert.Contains("CN=" + UnitName, subject, StringComparison.Ordinal);
        Assert.Contains("C=SA", subject, StringComparison.Ordinal);
        var extension = request.GetRequestedExtensions().GetExtension(new DerObjectIdentifier("1.3.6.1.4.1.311.20.2"));
        Assert.Equal(template, DerPrintableString.GetInstance(Asn1Object.FromByteArray(extension.Value.GetOctets())).GetString());
        Assert.Equal(ZatcaKeys.PublicKeyInfo(key), request.GetCertificationRequestInfo().SubjectPublicKeyInfo.GetEncoded());
    }

    [Theory]
    [InlineData("310482765900003", true)]
    [InlineData("310482765900004", false)]
    [InlineData("210482765900003", false)]
    [InlineData("31048276590003", false)]
    public void VatNumber_IsFifteenDigitsStartingAndEndingInThree(string number, bool valid) =>
        Assert.Equal(valid, SaudiModule.IsVatNumber(number));

    [Fact]
    public void Check_ATaxInvoiceToABuyerWithoutABuildingNumberFailsBrKsa63()
    {
        var data = Riyadh();
        var document = ZatcaSamples.Build(data, ZatcaCheckDocument.StandardInvoice, _scope.Clock);
        Assert.DoesNotContain(new SaudiModule().Check(data, document), p => p.Code == "BR-KSA-63");

        document.Country.Gulf!.Buyer.BuildingNumber = null;

        Assert.Contains(new SaudiModule().Check(data, document), p => p.Code == "BR-KSA-63");
    }

    [Fact]
    public void Check_AUnitNotConnectedCannotSign()
    {
        var data = Riyadh(connected: false);
        var document = ZatcaSamples.Build(data, ZatcaCheckDocument.SimplifiedInvoice, _scope.Clock);

        Assert.Contains(new SaudiModule().Check(data, document), p => p.Code == "ARGO-SA-UNIT");
    }

    [Fact]
    public void ZeroRatedExemptAndOutOfScopeLines_CarryZatcasReasons_UnderZatcasRulesAlone()
    {
        var data = Riyadh();
        var invoice = new Invoice
        {
            Id = "INV-SA-60", InvoiceNumber = "NSM-2027-0060", IssueDate = new DateTime(2027, 1, 26), OriginalCurrency = "SAR",
            LineItems =
            [
                new LineItem { Description = "Blood glucose meter", Quantity = 1, UnitPrice = 100m, TaxCodeId = "SA:zero" },
                new LineItem { Description = "Flat lease, February", Quantity = 1, UnitPrice = 300m, TaxCodeId = "SA:exempt-residential-rent" },
                new LineItem { Description = "Customs duty paid for the buyer", Quantity = 1, UnitPrice = 50m, TaxCodeId = "SA:none" }
            ]
        };
        var module = new SaudiModule();

        var document = EInvoiceBuilder.FromInvoice(data, invoice);
        module.Prepare(data, document);

        var codes = ZatcaXml.Breakdown(document).ToDictionary(r => r.Category, r => r.Code);
        Assert.Equal("VATEX-SA-35", codes["Z"]);
        Assert.Equal("VATEX-SA-30", codes["E"]);
        Assert.Equal("VATEX-SA-OOS", codes["O"]);
        Assert.DoesNotContain(module.Check(data, document), p => p.Code == "BR-KSA-69");
        Assert.Null(module.CoreProfile(data, document));
    }

    [Fact]
    public void RejectedTaxInvoice_GoesAgainWithTheSameNumber_ANewCounterAndTodaysDate()
    {
        var data = Riyadh();
        var unit = Unit(data);
        unit.Counter = 36;
        unit.LastHash = "hash-of-counter-36";
        var invoice = new Invoice
        {
            Id = "INV-SA-48", InvoiceNumber = "NSM-2027-0048",
            EInvoice = new EInvoiceRecord
            {
                Country = EInvoiceCountry.SaudiArabia, Status = EInvoiceStatus.Rejected,
                Zatca = new ZatcaTrack { Flow = ZatcaFlow.Clearance, Counter = 35, Hash = "hash-of-counter-35" }
            }
        };
        data.Invoices.Add(invoice);
        var document = ZatcaSamples.Build(data, ZatcaCheckDocument.StandardInvoice, _scope.Clock);
        document.Number = "NSM-2027-0048";
        document.IssueDate = new DateOnly(2027, 1, 25);
        var record = new EInvoiceRecord { Country = EInvoiceCountry.SaudiArabia, Status = EInvoiceStatus.WaitingToSend };

        var file = new SaudiModule().Write(data, document, record);

        var track = record.Zatca!;
        Assert.Equal(37, track.Counter);
        Assert.Equal(35, track.ReplacesCounter);
        Assert.Equal("hash-of-counter-36", track.PreviousHash);
        Assert.Equal(ZatcaFlow.Clearance, track.Flow);
        Assert.Equal(new DateTime(2027, 1, 26, 10, 42, 0), track.IssuedAt);
        Assert.Null(track.ReportBy);
        var xml = Encoding.UTF8.GetString(file.Content);
        var root = XDocument.Parse(xml).Root!;
        Assert.Equal("NSM-2027-0048", root.Element(Cbc + "ID")!.Value);
        Assert.Equal("2027-01-26", root.Element(Cbc + "IssueDate")!.Value);
        Assert.Equal(record.Ids.Uuid, root.Element(Cbc + "UUID")!.Value);
        Assert.True(ZatcaStamp.Verify(xml, ZatcaKeys.PublicKeyInfo(Credentials(data).ZatcaPrivateKey!)));
        Assert.Equal($"{ShopVat}_20270126T104200_NSM-2027-0048.xml", file.FileName);

        new SaudiModule().Issued(data, invoice, null, record);

        Assert.Equal(37, unit.Counter);
        Assert.Equal(track.Hash, unit.LastHash);
    }

    [Fact]
    public void SimplifiedInvoice_IsDueAtZatcaWithin24Hours()
    {
        var data = Riyadh();
        var document = ZatcaSamples.Build(data, ZatcaCheckDocument.SimplifiedInvoice, _scope.Clock);
        var record = new EInvoiceRecord { Country = EInvoiceCountry.SaudiArabia, Status = EInvoiceStatus.WaitingToSend };

        new SaudiModule().Write(data, document, record);

        Assert.Equal(ZatcaFlow.Reporting, record.Zatca!.Flow);
        Assert.Equal(new DateTime(2027, 1, 27, 7, 42, 0, DateTimeKind.Utc), record.Zatca.ReportBy);
        Assert.Equal(34, record.Zatca.Counter);
        Assert.Equal(ZatcaFacts.FirstPreviousHash, record.Zatca.PreviousHash);
    }

    private (EInvoiceSubmission Submission, EInvoiceRecord Record, GulfHttp Http, ZatcaRoute Route) Send(ZatcaCheckDocument kind)
    {
        var data = Riyadh();
        var document = ZatcaSamples.Build(data, kind, _scope.Clock);
        var record = new EInvoiceRecord { Country = EInvoiceCountry.SaudiArabia, Status = EInvoiceStatus.WaitingToSend };
        var file = new SaudiModule().Write(data, document, record);
        var http = new GulfHttp();
        var route = new ZatcaRoute(new EInvoiceRouteContext
        {
            Company = data, Country = EInvoiceCountry.SaudiArabia, Settings = Unit(data), Credentials = Credentials(data),
            Http = new HttpClient(http), Clock = _scope.Clock
        });
        var submission = new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = "INV-SA-46", Record = record, Document = document, File = file };
        return (submission, record, http, route);
    }

    [Fact]
    public async Task Clearance_KeepsZatcasClearedXmlAndItsQr()
    {
        var (submission, record, http, route) = Send(ZatcaCheckDocument.StandardInvoice);
        const string cleared = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cac:AdditionalDocumentReference><cbc:ID>QR</cbc:ID><cac:Attachment><cbc:EmbeddedDocumentBinaryObject mimeCode=\"text/plain\">QR-FROM-ZATCA</cbc:EmbeddedDocumentBinaryObject></cac:Attachment></cac:AdditionalDocumentReference></Invoice>";
        http.Answer(HttpStatusCode.OK, JsonSerializer.Serialize(new
        {
            validationResults = new { status = "PASS", infoMessages = Array.Empty<object>(), warningMessages = Array.Empty<object>(), errorMessages = Array.Empty<object>() },
            clearanceStatus = "CLEARED",
            clearedInvoice = Convert.ToBase64String(Encoding.UTF8.GetBytes(cleared))
        }));

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(ZatcaRoute.Cleared, result.HistoryText);
        Assert.Equal("QR-FROM-ZATCA", result.Ids!.QrUrl);
        var receipt = Assert.Single(result.Receipts);
        Assert.Equal(ZatcaRoute.ClearedKind, receipt.Kind);
        var call = Assert.Single(http.Calls);
        Assert.EndsWith("/invoices/clearance/single", call.Url, StringComparison.Ordinal);
        Assert.Equal("1", call.Request.Headers.GetValues("Clearance-Status").Single());
        using var body = JsonDocument.Parse(call.Body);
        Assert.Equal(record.Zatca!.Hash, body.RootElement.GetProperty("invoiceHash").GetString());
        Assert.Equal(record.Ids.Uuid, body.RootElement.GetProperty("uuid").GetString());
        Assert.Equal(submission.File.Content, Convert.FromBase64String(body.RootElement.GetProperty("invoice").GetString()!));
    }

    [Fact]
    public async Task Reporting_SendsASimplifiedInvoiceWithClearanceStatusZero_AndKeepsItsWarnings()
    {
        var (submission, _, http, route) = Send(ZatcaCheckDocument.SimplifiedInvoice);
        http.Answer(HttpStatusCode.Accepted, """{"reportingStatus":"REPORTED","validationResults":{"status":"WARNING","warningMessages":[{"code":"BR-KSA-98","message":"A simplified invoice should be reported within 24 hours."}]}}""");

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(ZatcaRoute.Reported, result.HistoryText);
        var call = Assert.Single(http.Calls);
        Assert.EndsWith("/invoices/reporting/single", call.Url, StringComparison.Ordinal);
        Assert.Equal("0", call.Request.Headers.GetValues("Clearance-Status").Single());
        Assert.Equal("BR-KSA-98", Assert.Single(submission.Record.Zatca!.Warnings).Code);
    }

    [Fact]
    public async Task Rejection_GivesZatcasRuleAndWords()
    {
        var (submission, _, http, route) = Send(ZatcaCheckDocument.StandardInvoice);
        http.Answer(HttpStatusCode.BadRequest, """{"clearanceStatus":"NOT_CLEARED","validationResults":{"status":"ERROR","errorMessages":[{"type":"ERROR","code":"BR-KSA-63","category":"KSA","message":"If the buyer country code is SA, the buyer address must contain the building number.","status":"ERROR"}]}}""");

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(ZatcaRoute.RejectedClearance, result.HistoryText);
        var problem = Assert.Single(result.Problems);
        Assert.Equal("BR-KSA-63", problem.Code);
        Assert.Contains("building number", problem.SystemText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClearanceSwitchedOff_SendsTheTaxInvoiceThroughReporting()
    {
        var (submission, _, http, route) = Send(ZatcaCheckDocument.StandardInvoice);
        http.Answer((HttpStatusCode)303);
        http.Answer(HttpStatusCode.OK, """{"reportingStatus":"REPORTED"}""");

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(ZatcaRoute.ReportedWithClearanceOff, result.HistoryText);
        Assert.Equal(2, http.Calls.Count);
        Assert.EndsWith("/invoices/reporting/single", http.Calls[1].Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ZatcaUnavailable_WaitsToTryAgain_AndLogsTheAttempt()
    {
        var (submission, record, http, route) = Send(ZatcaCheckDocument.StandardInvoice);
        http.Answer(HttpStatusCode.ServiceUnavailable);
        http.Throw();

        var busy = await route.SendAsync(submission, CancellationToken.None);
        var offline = await route.SendAsync(submission, CancellationToken.None);

        Assert.True(busy.TryAgain);
        Assert.Equal(EInvoiceStatus.WaitingToSend, busy.Status);
        Assert.True(offline.TryAgain);
        Assert.Equal(2, record.Zatca!.FailedAttempts.Count);
    }

    [Fact]
    public async Task RefusedCertificate_WaitsForARenewal()
    {
        var (submission, _, http, route) = Send(ZatcaCheckDocument.StandardInvoice);
        http.Answer(HttpStatusCode.Unauthorized);

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.WaitingToSend, result.Status);
        Assert.Equal(ZatcaRoute.CertificateRefused, result.HistoryText);
    }

    private const string ClearedXml = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cac:AdditionalDocumentReference><cbc:ID>QR</cbc:ID><cac:Attachment><cbc:EmbeddedDocumentBinaryObject mimeCode=\"text/plain\">QR-FROM-ZATCA</cbc:EmbeddedDocumentBinaryObject></cac:Attachment></cac:AdditionalDocumentReference></Invoice>";

    private static string AlreadyCleared() => JsonSerializer.Serialize(new
    {
        validationResults = new { status = "WARNING", warningMessages = new[] { new { code = "Invoice-Hash-Previously-Submitted", message = "The invoice hash was submitted before." } } },
        clearanceStatus = "CLEARED",
        clearedInvoice = Convert.ToBase64String(Encoding.UTF8.GetBytes(ClearedXml))
    });

    [Fact]
    public async Task DuplicateAnswer_AfterATryWhoseAnswerWasLost_CountsAsCleared()
    {
        var (submission, _, http, route) = Send(ZatcaCheckDocument.StandardInvoice);
        http.Throw();
        http.Answer((HttpStatusCode)208, AlreadyCleared());

        var lost = await route.SendAsync(submission, CancellationToken.None);
        var again = await route.SendAsync(submission, CancellationToken.None);

        Assert.True(lost.TryAgain);
        Assert.Equal(EInvoiceStatus.Accepted, again.Status);
        Assert.Equal(ZatcaRoute.Cleared, again.HistoryText);
        Assert.Equal("QR-FROM-ZATCA", again.Ids!.QrUrl);
    }

    [Fact]
    public async Task DuplicateAnswer_OnAFirstTry_IsARejection()
    {
        var (submission, _, http, route) = Send(ZatcaCheckDocument.StandardInvoice);
        http.Answer((HttpStatusCode)208, AlreadyCleared());

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
    }

    [Fact]
    public async Task DuplicateReport_AfterZatcaWasBusy_CountsAsReported()
    {
        var (submission, _, http, route) = Send(ZatcaCheckDocument.SimplifiedInvoice);
        http.Answer(HttpStatusCode.ServiceUnavailable);
        http.Answer(HttpStatusCode.Conflict, """{"reportingStatus":"NOT_REPORTED","validationResults":{"status":"ERROR","errorMessages":[{"code":"Invoice-Hash-Already-Reported","message":"The invoice was reported before."}]}}""");

        var busy = await route.SendAsync(submission, CancellationToken.None);
        var again = await route.SendAsync(submission, CancellationToken.None);

        Assert.True(busy.TryAgain);
        Assert.Equal(EInvoiceStatus.Accepted, again.Status);
        Assert.Equal(ZatcaRoute.Reported, again.HistoryText);
    }

    [Fact]
    public async Task DuplicateReport_ForADocumentIssuedOffline_CountsAsReported()
    {
        var (submission, record, http, route) = Send(ZatcaCheckDocument.SimplifiedInvoice);
        record.Offline = true;
        http.Answer(HttpStatusCode.Conflict, """{"reportingStatus":"NOT_REPORTED"}""");

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
    }

    [Fact]
    public async Task FreshOnboarding_StartsTheChainAtZero_WhileARenewalKeepsIt()
    {
        var data = Riyadh();
        var unit = Unit(data);
        unit.Counter = 57;
        unit.LastHash = "hash-of-counter-57";
        var csid = JsonSerializer.Serialize(new
        {
            requestID = 1234567890123L, dispositionMessage = "ISSUED", secret = "new-unit-secret",
            binarySecurityToken = ZatcaApi.TokenOf(Certificate(Credentials(data).ZatcaPrivateKey!))
        });
        var http = new GulfHttp();
        http.Answer(HttpStatusCode.OK, csid);
        foreach (var _ in ZatcaFacts.ChecksFor(unit.InvoiceTypes))
            http.Answer(HttpStatusCode.OK, """{"validationResults":{"status":"PASS"},"clearanceStatus":"CLEARED","reportingStatus":"REPORTED"}""");
        http.Answer(HttpStatusCode.OK, csid);

        var fresh = await ZatcaOnboarding.RunAsync(data, "123456", EInvoiceEnvironment.Production, renew: false, new HttpClient(http),
            new ZatcaOnboardingProgress(), _scope.Clock, CancellationToken.None);

        Assert.True(fresh.Ok, fresh.Detail);
        Assert.Equal(0, unit.Counter);
        Assert.Equal(ZatcaFacts.FirstPreviousHash, unit.LastHash);

        unit.Counter = 12;
        unit.LastHash = "hash-of-counter-12";
        var renewed = await ZatcaOnboarding.RunAsync(data, "654321", EInvoiceEnvironment.Production, renew: true, new HttpClient(http),
            new ZatcaOnboardingProgress(), _scope.Clock, CancellationToken.None);

        Assert.True(renewed.Ok, renewed.Detail);
        Assert.Equal(HttpMethod.Patch, http.Calls[^1].Method);
        Assert.Equal(12, unit.Counter);
        Assert.Equal("hash-of-counter-12", unit.LastHash);
    }
}
