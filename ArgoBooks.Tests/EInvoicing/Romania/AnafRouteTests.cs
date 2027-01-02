using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Romania.RomaniaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Romania;

/// <summary>Both of Romania's routes through the outbox, incoming invoices, the CUI lookup and adding ANAF's answer by hand, against ANAF's documented answers.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class AnafRouteTests : IDisposable
{
    private const string Index = "5001120362";
    private const string DownloadId = "3001474424";
    private readonly EInvoicingScope _scope = new();
    private readonly bool _certificateRelease = EInvoicingRelease.RomaniaCertificate;
    private readonly FakeAnaf _anaf = new();
    private readonly FakeCertificates _certificates = new(Certificate());

    public AnafRouteTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Romania, true);
        EInvoiceModules.Override(EInvoiceCountry.Romania, new RomaniaModule(_certificates, (_, context) => context.Http));
    }

    public void Dispose()
    {
        EInvoicingRelease.RomaniaCertificate = _certificateRelease;
        EInvoiceModules.Override(EInvoiceCountry.Romania, null);
        _scope.Dispose();
    }

    private EInvoiceOutboxService Outbox() => new(_scope.Clock, _anaf.Client());

    private CompanyData Live()
    {
        EInvoicingRelease.RomaniaCertificate = true;
        return Company(EInvoiceRouteChoice.Live, _certificates.Certificate.Thumbprint);
    }

    private static Invoice Issued(CompanyData data)
    {
        var invoice = Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        return invoice;
    }

    private static string Query(Uri url, string name) =>
        url.Query.TrimStart('?').Split('&').Select(p => p.Split('=')).Where(p => p[0] == name).Select(p => Uri.UnescapeDataString(p[1])).SingleOrDefault() ?? string.Empty;

    [Fact]
    public async Task TheFileRoute_ChecksTheFileWithAnafsValidator_ThenLeavesItToUploadInSpv()
    {
        _anaf.Answer("validare", ValidatorOk);
        var data = Company();
        var invoice = Issued(data);

        await Outbox().RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.Exported, record.Status);
        Assert.Equal(AnafFileRoute.Validated, record.History.Last().Text);
        Assert.Null(record.SentAt);
        Assert.Empty(data.EInvoiceOutbox!);
        var call = Assert.Single(_anaf.Requests);
        Assert.Equal("https://webservicesp.anaf.ro/prod/FCTEL/rest/validare/FACT1", call.Url.ToString());
        Assert.Equal("text/plain", call.MediaType);
        Assert.Equal(record.File, call.Body);
        Assert.True(EInvoiceDeadlines.WarningDue(record, record.Deadline!.Value));
    }

    [Fact]
    public async Task TheFileRoute_StopsAFileTheValidatorRefuses_AndReopensTheInvoice()
    {
        _anaf.Answer("validare", ValidatorNok("E: validari globale  eroare: [BR-RO-010] Numarul facturii (BT-1) trebuie sa contina cel putin un caracter numeric"));
        var data = Company();
        var invoice = Issued(data);

        var pass = await Outbox().RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        Assert.Equal("BR-RO-010", Assert.Single(record.Problems).Code);
        Assert.Single(pass.Rejections);
        Assert.True(EInvoiceLock.ReopensForEditing(invoice));
    }

    [Fact]
    public async Task TheFileRoute_TriesTheValidatorAgain_WhenAnafCantBeReached()
    {
        _anaf.Fail("validare", new HttpRequestException("No route to host"));
        var data = Company();
        var invoice = Issued(data);

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Assert.Equal(AnafFileRoute.ValidatorUnreachable, invoice.EInvoice.History.Last().Text);
        Assert.Equal(1, Assert.Single(data.EInvoiceOutbox!).Attempts);
    }

    [Fact]
    public async Task AFileUploadedByHand_TakesItsUploadIndex_ThenAnafsSignedZip()
    {
        _anaf.Answer("validare", ValidatorOk);
        var data = Company();
        var invoice = Issued(data);
        await Outbox().RunAsync(data);
        var record = invoice.EInvoice!;
        var now = _scope.Clock.GetUtcNow().UtcDateTime;

        Assert.False(RomaniaUploads.RecordUploadIndex(record, "50011a", now));
        Assert.True(RomaniaUploads.RecordUploadIndex(record, " " + Index + " ", now));
        Assert.Equal((EInvoiceStatus.Sending, Index), (record.Status, record.Ids.AnafUploadIndex));
        Assert.False(EInvoiceDeadlines.WarningDue(record, record.Deadline!.Value));

        Assert.Equal(AnafAnswerAdded.NotAnAnswer, RomaniaUploads.AddAnswer(record, Encoding.UTF8.GetBytes("not a zip"), "x.zip", now, IssueDay));
        Assert.Equal(AnafAnswerAdded.OtherUpload, RomaniaUploads.AddAnswer(record, SignedZip("5001999999", record.File!), "1.zip", now, IssueDay));
        Assert.Equal(AnafAnswerAdded.Accepted, RomaniaUploads.AddAnswer(record, SignedZip(Index, record.File!), DownloadId + ".zip", now, IssueDay));

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal(DownloadId, record.Ids.AnafDownloadId);
        var receipt = Assert.Single(record.Receipts);
        Assert.Equal(("ZIP", DownloadId + ".zip"), (receipt.Kind, receipt.FileName));
        Assert.Equal(EInvoiceRouteKind.FileExport, record.Route);
    }

    [Fact]
    public async Task AnErrorZipFromSpv_RejectsTheInvoiceWithWhatToFix()
    {
        _anaf.Answer("validare", ValidatorOk);
        var data = Company();
        var invoice = Issued(data);
        await Outbox().RunAsync(data);
        var record = invoice.EInvoice!;
        var now = _scope.Clock.GetUtcNow().UtcDateTime;

        var added = RomaniaUploads.AddAnswer(record, ErrorZip(Index, "E: validari globale  eroare: [BR-RO-120] Cumparatorul nu are cod de identificare"), DownloadId + ".zip", now, IssueDay);

        Assert.Equal(AnafAnswerAdded.Rejected, added);
        Assert.Equal((EInvoiceStatus.Rejected, Index), (record.Status, record.Ids.AnafUploadIndex));
        Assert.Equal("BR-RO-120", Assert.Single(record.Problems).Code);
        Assert.Equal(EInvoiceDeadlines.ToResend(EInvoiceCountry.Romania, now, IssueDay), record.Deadline);
    }

    [Fact]
    public async Task TheLiveRoute_UploadsWithTheCertificate_PollsAndKeepsAnafsSignedZip()
    {
        var data = Live();
        var invoice = Issued(data);
        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceRouteKind.Direct, EInvoiceStatus.WaitingToSend), (record.Route, record.Status));
        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadOk(Index));

        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, Index), (record.Status, record.Ids.AnafUploadIndex));
        var upload = _anaf.Calls("upload").Single();
        Assert.Equal("webserviceapl.anaf.ro", upload.Url.Host);
        Assert.StartsWith("/prod/FCTEL/rest/upload", upload.Url.AbsolutePath);
        Assert.Equal(("UBL", Cui, ""), (Query(upload.Url, "standard"), Query(upload.Url, "cif"), Query(upload.Url, "extern")));
        Assert.Equal(record.File, upload.Body);
        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal(EInvoiceOutboxAction.Poll, item.Action);

        _anaf.Answer("stareMesaj", State(AnafState.Processing));
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Outbox().RunAsync(data);
        Assert.Equal(EInvoiceStatus.Sending, record.Status);
        Assert.Equal(_scope.Clock.GetUtcNow().UtcDateTime.AddMinutes(1), item.NextAttemptAt);

        var signed = SignedZip(Index, record.File!);
        _anaf.Answer("stareMesaj", State(AnafState.Accepted, DownloadId)).Answer("descarcare", signed);
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal(DownloadId, record.Ids.AnafDownloadId);
        Assert.Equal(signed, Assert.Single(record.Receipts).Content);
        Assert.Equal(AnafRoute.AcceptedSigned, record.History.Last().Text);
        Assert.Equal(Index, Query(_anaf.Calls("stareMesaj").Last().Url, "id_incarcare"));
        Assert.Equal(DownloadId, Query(_anaf.Calls("descarcare").Single().Url, "id"));
        Assert.Empty(data.EInvoiceOutbox!);
        Assert.All(_anaf.Requests, r => Assert.True(r.Url.Host is "webserviceapl.anaf.ro" or "webservicesp.anaf.ro"));
    }

    [Fact]
    public async Task TheLiveRoute_ReadsAnafsErrorFile_WhenItRejectsTheInvoice()
    {
        var data = Live();
        var invoice = Issued(data);
        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadOk(Index));
        await Outbox().RunAsync(data);
        var errors = ErrorZip(Index, "E: validari globale  eroare: [BR-RO-110] Codul subdiviziunii tarii este invalid");
        _anaf.Answer("stareMesaj", State(AnafState.Rejected, DownloadId)).Answer("descarcare", errors);
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));

        await Outbox().RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        var problem = Assert.Single(record.Problems);
        Assert.Equal(("BR-RO-110", EInvoiceProblemSource.TaxSystem), (problem.Code, problem.Source));
        Assert.Equal(errors, Assert.Single(record.Receipts).Content);
        Assert.Equal(DownloadId, record.Ids.AnafDownloadId);
    }

    [Fact]
    public async Task TheLiveRoute_RejectsAFileAnafCouldntTake()
    {
        var data = Live();
        var invoice = Issued(data);
        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadOk(Index));
        await Outbox().RunAsync(data);
        _anaf.Answer("stareMesaj", State(AnafState.Unreadable));
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Rejected, invoice.EInvoice!.Status);
        Assert.Equal(AnafMessages.UnreadableMeaning, Assert.Single(invoice.EInvoice.Problems).Meaning);
    }

    [Fact]
    public async Task AFileTheValidatorRefuses_IsNeverUploaded()
    {
        var data = Live();
        var invoice = Issued(data);
        _anaf.Answer("validare", ValidatorNok("E: validari globale  eroare: [BR-RO-080] Adresa cumparatorului lipseste"));

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Rejected, invoice.EInvoice!.Status);
        Assert.Equal(AnafRoute.ValidatorFound, invoice.EInvoice.History.Last().Text);
        Assert.Empty(_anaf.Calls("upload"));
    }

    [Fact]
    public async Task AnUnreachableValidator_DoesntHoldTheUploadBack()
    {
        var data = Live();
        var invoice = Issued(data);
        _anaf.Fail("validare", new HttpRequestException("timeout")).Answer("upload", UploadOk(Index));

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Sending, invoice.EInvoice!.Status);
    }

    [Fact]
    public async Task AConsumerInvoice_GoesToUploadB2c()
    {
        var data = Live();
        MakeConsumer(data);
        Issued(data);
        _anaf.Answer("validare", ValidatorOk).Answer("uploadb2c", UploadOk(Index));

        await Outbox().RunAsync(data);

        Assert.Single(_anaf.Calls("uploadb2c"));
        Assert.Empty(_anaf.Calls("upload"));
    }

    [Fact]
    public async Task ACustomerAbroad_IsMarkedExtern()
    {
        var data = Live();
        var customer = data.Customers.Single();
        customer.TaxNumber = "DE123456789";
        customer.Address = new Core.Models.Common.Address { Street = "Hauptstraße 1", City = "Berlin", ZipCode = "10115", Country = "Germany" };
        var invoice = Invoice(data);
        foreach (var line in invoice.LineItems)
            line.TaxCodeId = "RO:reverse-charge-sale";
        invoice.TaxAmount = 0;
        invoice.Total = invoice.Subtotal;
        EInvoicingKit.Issue(data, invoice);
        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadOk(Index));

        await Outbox().RunAsync(data);

        Assert.Equal("DA", Query(_anaf.Calls("upload").Single().Url, "extern"));
    }

    [Fact]
    public async Task ACreditNote_GoesAsCn_AndIsCheckedAsOne()
    {
        var data = Live();
        var invoice = Issued(data);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        data.EInvoiceOutbox!.Clear();
        var note = EInvoiceCorrections.Start(data, invoice, Core.Models.Invoices.CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;
        EInvoiceCorrections.Issue(data, invoice, note);
        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadOk(Index));

        await Outbox().RunAsync(data);

        Assert.EndsWith("/validare/FCN", _anaf.Calls("validare").Single().Url.AbsolutePath);
        Assert.Equal("CN", Query(_anaf.Calls("upload").Single().Url, "standard"));
        Assert.Equal(EInvoiceStatus.Sending, note.EInvoice!.Status);
    }

    [Fact]
    public async Task AnUnpluggedToken_WaitsWithoutCallingAnaf()
    {
        var data = Live();
        var invoice = Issued(data);
        _certificates.PluggedIn = false;

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Assert.Equal(AnafRoute.CertificateMissing, invoice.EInvoice.History.Last().Text);
        Assert.Empty(_anaf.Requests);
    }

    [Fact]
    public async Task NoSpvRights_WaitsAndSaysSo_InsteadOfRejectingTheInvoice()
    {
        var data = Live();
        var invoice = Issued(data);
        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadError("Nu aveti drept in SPV pentru CIF=" + Cui));

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Assert.Equal(AnafMessages.RightsLine, invoice.EInvoice.History.Last().Text);
        Assert.Empty(invoice.EInvoice.Problems);
    }

    [Fact]
    public async Task AFileAnafRefusesOnUpload_IsRejected()
    {
        var data = Live();
        var invoice = Issued(data);
        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadError("Marime fisier transmis mai mare de 10 MB."));

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Rejected, invoice.EInvoice!.Status);
        Assert.Equal("ANAF-SIZE", Assert.Single(invoice.EInvoice.Problems).Code);
    }

    [Fact]
    public async Task TooManyCalls_WaitsForAnafToCatchUp()
    {
        var data = Live();
        var invoice = Issued(data);
        _anaf.Answer("validare", ValidatorOk).Answer("upload", "", HttpStatusCode.TooManyRequests);

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Assert.Equal(AnafRoute.Busy, invoice.EInvoice.History.Last().Text);
    }

    [Fact]
    public async Task OnLinux_TheLiveChoiceFallsBackToTheValidatorAndSpv()
    {
        var data = Live();
        _certificates.IsSupported = false;
        var invoice = Issued(data);
        _anaf.Answer("validare", ValidatorOk);

        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Exported, invoice.EInvoice!.Status);
        Assert.Empty(_anaf.Calls("upload"));
    }

    [Fact]
    public async Task TestingTheConnection_ListsMessagesWithTheCertificate()
    {
        var data = Live();
        _anaf.Answer("listaMesajeFactura", NoMessages());

        var result = await EInvoiceModules.For(EInvoiceCountry.Romania)!.CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Romania, _anaf.Client(), _scope.Clock))!
            .TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal((AnafRoute.Connected, EInvoiceEnvironment.Production), (result.Summary, result.Environment));
        Assert.Equal(_certificates.Certificate.NotAfter.ToUniversalTime(), result.ValidUntil);
        var call = Assert.Single(_anaf.Requests);
        Assert.Equal(("1", Cui), (Query(call.Url, "zile"), Query(call.Url, "cif")));
    }

    [Fact]
    public async Task TestingTheConnection_SaysWhenTheCertificateHasNoSpvRights()
    {
        var data = Live();
        _anaf.Answer("listaMesajeFactura", """{"eroare":"Nu aveti drept in SPV pentru CIF=12345678","titlu":"Lista Mesaje"}""");

        var result = await EInvoiceModules.For(EInvoiceCountry.Romania)!.CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Romania, _anaf.Client(), _scope.Clock))!
            .TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(AnafMessages.RightsMeaning, result.Summary);
    }

    [Fact]
    public async Task IncomingInvoices_AreListedDownloadedAndReadFromTheirSignedZips()
    {
        var supplierFile = SupplierInvoice();
        var data = Live();
        data.Settings.EInvoicing!.Romania!.FetchIncoming = true;
        _anaf.Answer("listaMesajeFactura", Messages(("3001474424", AnafMessage.ReceivedInvoice, "5001120366"), ("3001474425", "ERORI FACTURA", "5001120367")))
            .Answer("descarcare", SignedZip("5001120366", supplierFile));

        var pass = await Outbox().RunAsync(data, fetchNow: true);

        var incoming = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal(1, pass.IncomingAdded);
        Assert.Equal((EInvoiceCountry.Romania, "3001474424", "Carpați Soft SRL"), (incoming.Country, incoming.SystemId, incoming.SupplierName));
        Assert.Equal(("RO" + Cui, 1573m, "RON"), (incoming.SupplierTaxId, incoming.Total, incoming.Currency));
        Assert.Equal(IncomingEInvoiceStatus.New, incoming.Status);
        Assert.Equal("P", Query(_anaf.Calls("listaMesajeFactura").Single().Url, "filtru"));
        Assert.Equal(new DateTime(2027, 3, 10, 11, 35, 0, DateTimeKind.Utc), incoming.ReceivedAt);
        Assert.Equal("Carpați Soft SRL", EInvoiceModules.TryRead(incoming.File, incoming.FileName)!.Seller.Name);

        _anaf.Answer("listaMesajeFactura", Messages(("3001474424", AnafMessage.ReceivedInvoice, "5001120366")));
        _scope.Clock.Advance(TimeSpan.FromHours(2));
        await Outbox().RunAsync(data, fetchNow: true);

        Assert.Single(data.IncomingEInvoices!);
        Assert.Single(_anaf.Calls("descarcare"));
    }

    [Fact]
    public async Task NoIncomingMessages_IsAnEmptyFetch()
    {
        var data = Live();
        data.Settings.EInvoicing!.Romania!.FetchIncoming = true;
        _anaf.Answer("listaMesajeFactura", NoMessages(31));

        await Outbox().RunAsync(data, fetchNow: true);

        Assert.Empty(data.IncomingEInvoices ?? []);
        Assert.Equal(_scope.Clock.GetUtcNow().UtcDateTime, data.Settings.EInvoicing.Romania.LastFetchedAt);
        Assert.Equal("31", Query(_anaf.Calls("listaMesajeFactura").Single().Url, "zile"));
    }

    [Fact]
    public async Task AFailedFetch_DoesntMoveTheLastFetchOn()
    {
        var data = Live();
        data.Settings.EInvoicing!.Romania!.FetchIncoming = true;
        _anaf.Answer("listaMesajeFactura", """{"eroare":"Nu aveti drept in SPV pentru CIF=12345678","titlu":"Lista Mesaje"}""");

        await Outbox().RunAsync(data, fetchNow: true);

        Assert.Null(data.Settings.EInvoicing.Romania.LastFetchedAt);
    }

    [Fact]
    public async Task TheCuiLookup_FillsACustomerFromAnafsRegister()
    {
        var data = Company();
        _anaf.Answer("tva", LookupFound());
        var lookup = (IEInvoiceCustomerLookup)EInvoiceModules.For(EInvoiceCountry.Romania)!;

        var found = await lookup.LookUpCustomerAsync(EInvoiceRouteContext.For(data, EInvoiceCountry.Romania, _anaf.Client(), _scope.Clock), "RO 87654321", CancellationToken.None);

        Assert.NotNull(found);
        Assert.Equal(("DACIA DISTRIBUTIE SRL", "RO87654321", "RO87654321", true), (found.Name, found.TaxNumber, found.VatNumber, found.VatRegistered));
        Assert.Equal(("Str. Observatorului 34", "Mun. Cluj-Napoca", "400500", "RO-CJ", "RO"), (found.Street, found.City, found.PostalCode, found.Subdivision, found.CountryCode));
        var call = Assert.Single(_anaf.Requests);
        Assert.Equal("https://webservicesp.anaf.ro/api/PlatitorTvaRest/v9/tva", call.Url.ToString());
        using var body = JsonDocument.Parse(call.Body);
        Assert.Equal(87654321, body.RootElement[0].GetProperty("cui").GetInt64());
        Assert.Equal("2027-03-10", body.RootElement[0].GetProperty("data").GetString());
    }

    [Fact]
    public async Task TheCuiLookup_ReturnsNothingForAnUnknownCode()
    {
        _anaf.Answer("tva", LookupNotFound("11111111"));
        var lookup = (IEInvoiceCustomerLookup)EInvoiceModules.For(EInvoiceCountry.Romania)!;
        var context = EInvoiceRouteContext.For(Company(), EInvoiceCountry.Romania, _anaf.Client(), _scope.Clock);

        Assert.Null(await lookup.LookUpCustomerAsync(context, "11111111", CancellationToken.None));
        Assert.Null(await lookup.LookUpCustomerAsync(context, "not a code", CancellationToken.None));
        Assert.Single(_anaf.Requests);
    }

    [Fact]
    public async Task TheCuiLookup_KeepsTheRoPrefixOffForACompanyNotRegisteredForVat()
    {
        _anaf.Answer("tva", LookupFound(vatPayer: false));
        var lookup = (IEInvoiceCustomerLookup)EInvoiceModules.For(EInvoiceCountry.Romania)!;

        var found = await lookup.LookUpCustomerAsync(EInvoiceRouteContext.For(Company(), EInvoiceCountry.Romania, _anaf.Client(), _scope.Clock), "87654321", CancellationToken.None);

        Assert.Equal(("87654321", (string?)null, (bool?)false), (found!.TaxNumber, found.VatNumber, found.VatRegistered));
    }

    // An invoice this company's own module writes, standing in for a supplier's file inside ANAF's ZIP.
    private static byte[] SupplierInvoice()
    {
        var supplier = Company();
        var invoice = Invoice(supplier, "SUP-1");
        EInvoicingKit.Issue(supplier, invoice);
        return invoice.EInvoice!.File!;
    }
}
