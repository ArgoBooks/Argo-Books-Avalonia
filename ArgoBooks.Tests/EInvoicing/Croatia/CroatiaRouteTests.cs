using System.Text;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Croatian;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Croatia.CroatiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Croatia;

public sealed class CroatiaRouteTests
{
    private readonly FakeCroatia _fake = new();

    private static (EInvoiceSubmission Submission, EInvoiceRecord Record) Consumer(Core.Data.CompanyData data)
    {
        var document = Document(consumer: true);
        var record = Record();
        var file = new CroatiaModule().Write(data, document, record);
        return (new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = "INV-1", Record = record, Document = document, File = file }, record);
    }

    private static (EInvoiceSubmission Submission, EInvoiceRecord Record) Business(Core.Data.CompanyData data)
    {
        var document = Document(consumer: false);
        new CroatiaModule().Prepare(data, document);
        var record = Record();
        var file = new CroatiaModule().Write(data, document, record);
        return (new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = "INV-1", Record = record, Document = document, File = file }, record);
    }

    [Fact]
    public async Task ConsumerInvoice_GetsItsJir_AndTheQrCodeMovesToIt()
    {
        var data = Company();
        var (submission, record) = Consumer(data);

        var result = await new CroatiaRoute(Context(data, _fake)).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(FakeCroatia.Jir, result.Ids!.Jir);
        Assert.Equal($"https://porezna.gov.hr/rn?jir={FakeCroatia.Jir}&datv=20270310_1015&izn=12500", result.Ids.QrUrl);
        Assert.Equal(CroatiaRoute.JirReceived, result.HistoryText);
        var call = Assert.Single(_fake.To("racuni"));
        Assert.Equal("https://cistest.apis-it.hr:8449/FiskalizacijaServiceTest", call.Url);
        Assert.Contains($"<tns:ZastKod>{record.Ids.Zki}</tns:ZastKod>", call.Body);
        Assert.Contains("<tns:NakDost>false</tns:NakDost>", call.Body);
        Assert.Contains("SignatureValue", call.Body);
    }

    [Fact]
    public async Task CertificateError_IsShownAsTheTaxSystemsRejection()
    {
        _fake.On("racuni", FakeCroatia.RacunCertificateError);
        var data = Company();

        var result = await new CroatiaRoute(Context(data, _fake)).SendAsync(Consumer(data).Submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(("s002", EInvoiceProblemSource.TaxSystem), (problem.Code, problem.Source));
    }

    [Fact]
    public async Task SystemErrorOrOutage_IsTriedAgain()
    {
        var data = Company();
        _fake.On("racuni", FakeCroatia.RacunSystemError);
        var busy = await new CroatiaRoute(Context(data, _fake)).SendAsync(Consumer(data).Submission, CancellationToken.None);
        _fake.Fail("racuni");
        var down = await new CroatiaRoute(Context(data, _fake)).SendAsync(Consumer(data).Submission, CancellationToken.None);

        Assert.True(busy.TryAgain);
        Assert.True(down.TryAgain);
    }

    [Fact]
    public async Task InvoiceSentAfterAnOutage_IsMarkedAsLateDelivery()
    {
        var data = Company();
        var (submission, record) = Consumer(data);
        record.Offline = true;

        var result = await new CroatiaRoute(Context(data, _fake)).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Contains("<tns:NakDost>true</tns:NakDost>", Assert.Single(_fake.To("racuni")).Body);
    }

    [Fact]
    public async Task ERacun_GoesThroughFina_ThenIsFiscalised()
    {
        var data = Company();
        var (submission, record) = Business(data);

        var result = await new CroatiaRoute(Context(data, _fake)).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.Equal("81234", record.Ids.FinaElectronicId);
        var sent = Assert.Single(_fake.To("SendB2BOutgoingInvoice"));
        Assert.Equal("https://fina.test/eracun/SendB2BOutgoingInvoicePKIWebService", sent.Url);
        Assert.Contains("BinarySecurityToken", sent.Body);
        Assert.Equal("9934:98765432106", Value(sent.Body, "BuyerID"));
        var fiscalised = Assert.Single(_fake.To("8509"));
        Assert.Equal("https://cistest.apis-it.hr:8509/FiskalizacijaServiceEprod", fiscalised.Url);
        Assert.Contains("vrstaERacuna>I<", fiscalised.Body);
        Assert.Contains(record.Receipts, r => r.Kind == CroatiaRoute.FiscalReceipt);
    }

    [Fact]
    public async Task CisOutageAfterFina_RetriesOnlyTheFiscalisation()
    {
        var data = Company();
        var (submission, record) = Business(data);
        _fake.Fail("8509");
        var route = new CroatiaRoute(Context(data, _fake));

        var first = await route.SendAsync(submission, CancellationToken.None);
        _fake.On("8509", FakeCroatia.FiskOk("EvidentirajERacunOdgovor"));
        var second = await route.SendAsync(submission, CancellationToken.None);

        Assert.True(first.TryAgain);
        Assert.Equal(EInvoiceStatus.Sending, second.Status);
        Assert.Single(_fake.To("SendB2BOutgoingInvoice"));
        Assert.Equal(2, _fake.To("8509").Count());
        Assert.Equal("81234", record.Ids.FinaElectronicId);
    }

    [Fact]
    public async Task AlreadyRecordedERacun_CountsAsFiscalised()
    {
        _fake.On("8509", FakeCroatia.FiskError("EvidentirajERacunOdgovor", "S008", "eRačun je već fiskaliziran."));
        var data = Company();

        var result = await new CroatiaRoute(Context(data, _fake)).SendAsync(Business(data).Submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
    }

    [Fact]
    public async Task FinaRefusingTheInvoice_StopsIt_WithFinasError()
    {
        _fake.On("SendB2BOutgoingInvoice", FakeCroatia.FinaAck("SendB2BOutgoingInvoiceAckMsg", "http://fina.hr/eracun/b2b/pki/SendB2BOutgoingInvoice/v0.1",
            "<a:B2BOutgoingInvoiceEnvelope><a:B2BOutgoingInvoiceProcessing><a:IncorrectB2BOutgoingInvoice><a:SupplierInvoiceID>214/ZG1/1</a:SupplierInvoiceID><a:ErrorCode>HR-BR-25</a:ErrorCode><a:ErrorMessage>Nedostaje KPD</a:ErrorMessage></a:IncorrectB2BOutgoingInvoice></a:B2BOutgoingInvoiceProcessing></a:B2BOutgoingInvoiceEnvelope>"));
        var data = Company();

        var result = await new CroatiaRoute(Context(data, _fake)).SendAsync(Business(data).Submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal("FINA-HR-BR-25", Assert.Single(result.Problems).Code);
        Assert.Empty(_fake.To("8509"));
    }

    [Theory]
    [InlineData("RECEIVING_CONFIRMED", EInvoiceStatus.Accepted)]
    [InlineData("PAYMENT_RECEIVED", EInvoiceStatus.Accepted)]
    [InlineData("REJECTED", EInvoiceStatus.RejectedByCustomer)]
    [InlineData("RECEIVED", EInvoiceStatus.Sending)]
    public async Task Status_ReadsFinasDocumentStatus(string finaStatus, EInvoiceStatus expected)
    {
        _fake.On("GetB2BOutgoingInvoiceStatus", FakeCroatia.FinaStatus(finaStatus, finaStatus == "REJECTED" ? "Pogrešan iznos" : null));
        var data = Company();
        var (submission, record) = Business(data);
        record.Ids.FinaElectronicId = "81234";

        var result = await new CroatiaRoute(Context(data, _fake, new Services.EInvoicing.ManualClock(new DateTimeOffset(2027, 3, 11, 9, 0, 0, TimeSpan.Zero))))
            .PollAsync(submission, CancellationToken.None);

        Assert.Equal(expected, result.Status);
        if (expected == EInvoiceStatus.RejectedByCustomer)
            Assert.Equal("Pogrešan iznos", Assert.Single(result.Problems).SystemText);
    }

    [Fact]
    public async Task IncomingERacun_IsFetched_RecordedAsReceived_AndConfirmed()
    {
        var supplier = Document(consumer: false);
        supplier.Seller = new EInvoiceParty { Name = "Dobavljač d.o.o.", VatId = "HR" + BuyerOib, Address = new EInvoiceAddress { CountryCode = "HR" } };
        supplier.Buyer = new EInvoiceParty { Name = "Test d.o.o.", VatId = "HR" + SellerOib, Address = new EInvoiceAddress { CountryCode = "HR" } };
        supplier.Number = "77-1-1";
        var ubl = Core.EInvoicing.Syntax.UblWriter.Write(supplier, Core.EInvoicing.Checks.EInvoiceProfile.HrCius);
        _fake.On("GetB2BIncomingInvoiceList", FakeCroatia.FinaList(555));
        _fake.On("GetB2BIncomingInvoice", FakeCroatia.FinaIncoming(555, ubl));
        var data = Company();
        ((CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Croatia!).SendReports = false;

        var incoming = await new CroatiaRoute(Context(data, _fake)).FetchIncomingAsync(DateTime.UtcNow.AddDays(-1), CancellationToken.None);

        var item = Assert.Single(incoming);
        Assert.Equal(("555", "77-1-1", BuyerOib, 125m), (item.SystemId, item.Number, item.SupplierTaxId, item.Total));
        Assert.Equal(IncomingEInvoiceStatus.New, item.Status);
        Assert.Contains("vrstaERacuna>U<", Assert.Single(_fake.To("8509")).Body);
        Assert.Contains("RECEIVING_CONFIRMED", Assert.Single(_fake.To("ChangeB2BIncomingInvoiceStatus")).Body);
    }

    [Fact]
    public async Task IncomingThatCantBeRecordedYet_StaysWithFinaForNextTime()
    {
        var ubl = Core.EInvoicing.Syntax.UblWriter.Write(Document(consumer: false), Core.EInvoicing.Checks.EInvoiceProfile.HrCius);
        _fake.On("GetB2BIncomingInvoiceList", FakeCroatia.FinaList(555));
        _fake.On("GetB2BIncomingInvoice", FakeCroatia.FinaIncoming(555, ubl));
        _fake.Fail("8509");
        var data = Company();
        ((CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Croatia!).SendReports = false;

        var incoming = await new CroatiaRoute(Context(data, _fake)).FetchIncomingAsync(DateTime.UtcNow.AddDays(-1), CancellationToken.None);

        Assert.Empty(incoming);
        Assert.Empty(_fake.To("ChangeB2BIncomingInvoiceStatus"));
    }

    [Fact]
    public async Task Rejecting_TellsTheTaxAdministration_ThenFina()
    {
        _fake.On("8509", FakeCroatia.FiskError("EvidentirajOdbijanjeOdgovor", "S010", "Već postoji zabilježen status odbijanja eRačuna s istim identifikatorom."));
        var data = Company();
        var item = new IncomingEInvoice { Country = EInvoiceCountry.Croatia, SystemId = "555", Number = "77-1-1", SupplierTaxId = BuyerOib, IssueDate = new DateTime(2027, 3, 8), ReceivedAt = DateTime.UtcNow };

        var result = await new CroatiaRoute(Context(data, _fake)).RejectIncomingAsync(item, "Pogrešna količina", CancellationToken.None);

        Assert.True(result.Ok);
        var report = Assert.Single(_fake.To("8509")).Body;
        Assert.Contains("EvidentirajOdbijanjeZahtjev", report);
        Assert.Contains("razlogOdbijanja>Pogrešna količina<", report);
        Assert.Contains("REJECTED", Assert.Single(_fake.To("ChangeB2BIncomingInvoiceStatus")).Body);
    }

    [Fact]
    public async Task MonthlyReport_SendsLastMonthsPaymentsOfERacuns_Once()
    {
        _fake.On("8509", FakeCroatia.FiskOk("EvidentirajNaplatuOdgovor"));
        var data = Company();
        ((CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Croatia!).FinaAddress = null;
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", InvoiceNumber = "214/ZG1/1", CustomerId = "CUS-1", IssueDate = new DateTime(2027, 2, 3),
            EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Croatia, Format = EInvoiceFormat.UblHrCius, Ids = new EInvoiceIdentifiers { FinaElectronicId = "81234" } }
        });
        data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-1", Date = new DateTime(2027, 2, 20), Amount = 125m, PaymentMethod = PaymentMethod.BankTransfer });
        var clock = new Services.EInvoicing.ManualClock(new DateTimeOffset(2027, 3, 2, 9, 0, 0, TimeSpan.Zero));
        var route = new CroatiaRoute(Context(data, _fake, clock));

        await route.FetchIncomingAsync(DateTime.UtcNow, CancellationToken.None);
        await route.FetchIncomingAsync(DateTime.UtcNow, CancellationToken.None);

        var report = Assert.Single(_fake.To("8509")).Body;
        Assert.Contains("<eizv:brojDokumenta>214/ZG1/1</eizv:brojDokumenta>", report);
        Assert.Contains("<eizv:oibPorezniBrojPrimatelja>98765432106</eizv:oibPorezniBrojPrimatelja>", report);
        Assert.Contains("<eizv:datumNaplate>2027-02-20</eizv:datumNaplate><eizv:naplaceniIznos>125.00</eizv:naplaceniIznos><eizv:nacinPlacanja>T</eizv:nacinPlacanja>", report);
        Assert.Equal("2027-02", ((CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Croatia!).LastReportMonth);
    }

    [Fact]
    public async Task TestConnection_ChecksTheCertificateAndBothServices()
    {
        var data = Company();

        var result = await new CroatiaRoute(Context(data, _fake)).TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(CroatiaRoute.ConnectedTest, result.Summary);
        Assert.Single(_fake.To("echo"));
        Assert.Single(_fake.To("Echo"));
    }

    [Fact]
    public async Task TestConnection_RefusesAFiscalCertificateIssuedToSomeoneElse()
    {
        var data = Company();
        data.Settings.EInvoicing!.Credentials.FiscalCertificate = Certificate(BuyerOib);

        var result = await new CroatiaRoute(Context(data, _fake)).TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(CroatiaRoute.NotYourCertificate, result.Summary);
        Assert.Empty(_fake.Calls);
    }

    [Fact]
    public void ConsumerFile_HoldsTheRacunWrittenAtIssue()
    {
        var data = Company();
        var (submission, _) = Consumer(data);

        var text = Encoding.UTF8.GetString(submission.File.Content);

        Assert.StartsWith("<tns:Racun", text);
        Assert.Contains("<tns:BrOznRac>214</tns:BrOznRac><tns:OznPosPr>ZG1</tns:OznPosPr><tns:OznNapUr>1</tns:OznNapUr>", text);
        Assert.Contains("<tns:DatVrijeme>10.03.2027T10:15:30</tns:DatVrijeme>", text);
    }
}

[Collection(Services.EInvoicing.EInvoicingStaticsCollection.Name)]
public sealed class CroatiaIssueTests : IDisposable
{
    private readonly Services.EInvoicing.EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task NoCisAnswerBeforePrinting_IssuesWithTheZkiOnly_AndAFiveWorkingDayLimit()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Croatia, true);
        var data = Company();
        data.Customers.Add(new Core.Models.Entities.Customer { Id = "CUS-2", Name = "Ivan Kupac" });
        var invoice = Services.EInvoicing.EInvoicingKit.Invoice(data, new DateTime(2027, 3, 12));
        invoice.CustomerId = "CUS-2";

        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        Assert.True(issue.NeedsAnswerBeforePrinting);
        await issue.SendBeforePrintingAsync(TimeSpan.FromMilliseconds(50), new HttpClient(new SlowHandler()));
        issue.Complete();

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.WaitingToSend, true, EInvoiceFormat.CisRacun), (record.Status, record.Offline, record.Format));
        Assert.Matches("^[0-9a-f]{32}$", record.Ids.Zki);
        Assert.Null(record.Ids.Jir);
        Assert.Contains("zki=" + record.Ids.Zki, record.Ids.QrUrl);
        Assert.Equal(new DateTime(2027, 3, 19).AddDays(1).AddTicks(-1), record.Deadline);
        Assert.False(issue.KeepsNumber);
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage();
        }
    }
}
