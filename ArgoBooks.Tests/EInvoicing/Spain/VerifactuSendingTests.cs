using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Spain.SpainTestKit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>Records going to the AEAT through the outbox and a stand-in for its service, with each kind of answer the AEAT documents.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class VerifactuSendingTests : IDisposable
{
    private const string CensusText = "El NIF del bloque Destinatarios no está identificado en el censo de la AEAT.";
    private readonly SpainScope _scope = new();
    private readonly FakeAeat _aeat = new();

    public void Dispose() => _scope.Dispose();

    private Task<EInvoiceOutboxPass> Run(Core.Data.CompanyData data) => new EInvoiceOutboxService(_scope.Clock, new HttpClient(_aeat)).RunAsync(data);

    private DateTime Now => _scope.Clock.GetUtcNow().UtcDateTime;

    private void Later(int minutes = 2) => _scope.Clock.Advance(TimeSpan.FromMinutes(minutes));

    [Fact]
    public async Task WaitingRecords_GoInOneBatch_AndEachKeepsTheAeatsReceipt()
    {
        var data = Company();
        var first = Coffee(data, "INV-1");
        var second = Coffee(data, "INV-2", customer: Tostada);
        Issue(data, first);
        Issue(data, second);

        var pass = await Run(data);

        var call = Assert.Single(_aeat.Calls);
        Assert.Equal(VerifactuClient.TestAddress, call.Url);
        Assert.Equal(["F2027-0001", "F2027-0002"], call.Records.Select(r => Value(r, "NumSerieFactura")));
        Assert.False(call.Incident);
        Assert.Equal(2, pass.Accepted);
        foreach (var invoice in new[] { first, second })
        {
            var record = invoice.EInvoice!;
            Assert.Equal((EInvoiceStatus.Accepted, FakeAeat.Csv, VerifactuRoute.AcceptedText), (record.Status, record.Ids.Csv, record.History.Last().Text));
            var receipt = Assert.Single(record.Receipts);
            Assert.Equal((VerifactuRoute.ReceiptKind, "respuesta-aeat.xml", FakeAeat.Csv), (receipt.Kind, receipt.FileName, receipt.Summary));
            Assert.True(EInvoiceLock.IsLocked(invoice));
        }
        Assert.All(data.Verifactu!, l => Assert.Equal((VerifactuLinkStatus.Accepted, FakeAeat.Csv), (l.Status, l.Csv)));
        Assert.Equal(Now.AddSeconds(60), data.Settings.EInvoicing!.Spain!.NextSendAt);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task TheNextBatch_WaitsForThePauseTheAeatAskedFor()
    {
        var data = Company();
        Issue(data, Coffee(data, "INV-1"));
        _aeat.WaitSeconds = 180;
        await Run(data);
        var third = Coffee(data, "INV-2");
        Issue(data, third);

        await Run(data);

        Assert.Single(_aeat.Calls);
        Assert.Equal((EInvoiceStatus.WaitingToSend, VerifactuRoute.Pausing), (third.EInvoice!.Status, third.EInvoice.History.Last().Text));

        Later(6);
        await Run(data);

        Assert.Equal(2, _aeat.Calls.Count);
        Assert.Equal(EInvoiceStatus.Accepted, third.EInvoice.Status);
    }

    [Fact]
    public async Task WhenTheAeatDoesNotAnswer_TheRecordWaits_AndGoesAgainMarkedAsAnIncident()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _aeat.Overrides.Enqueue(() => throw new HttpRequestException("Connection refused"));

        await Run(data);

        var link = data.Verifactu!.Single();
        Assert.Equal((EInvoiceStatus.WaitingToSend, 1, VerifactuLinkStatus.Waiting), (invoice.EInvoice!.Status, link.Attempts, link.Status));
        Assert.NotNull(link.SentAt);

        Later();
        await Run(data);

        Assert.Equal(2, _aeat.Calls.Count);
        Assert.True(_aeat.Calls[1].Incident);
        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice.Status);
    }

    [Fact]
    public async Task AFaultOnTheAeatsSide_IsTriedAgain()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _aeat.Overrides.Enqueue(() => FakeAeat.Fault(true, "Codigo[3500].Error técnico de base de datos"));

        await Run(data);

        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Later();
        await Run(data);
        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice.Status);
    }

    [Fact]
    public async Task AFaultInTheBusinesssDetails_RejectsTheBatch_SayingWhatToFix()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _aeat.Overrides.Enqueue(() => FakeAeat.Fault(false, "Codigo[4104].El NIF del titular en la cabecera no está identificado. NIF:B82417692. NOMBRE_RAZON:TOSTADORES DEL RASTRO SL"));

        var pass = await Run(data);

        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        var problem = Assert.Single(record.Problems);
        Assert.Equal(("AEAT 4104", VerifactuMessages.OwnNifUnknown), (problem.Code, problem.Meaning));
        Assert.Equal((VerifactuLinkStatus.Rejected, "4104"), (data.Verifactu!.Single().Status, data.Verifactu!.Single().ErrorCode));
        Assert.Single(pass.Rejections);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task AcceptedWithErrors_KeepsTheInvoice_AndACorrectedRecordFollows()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _aeat.States["F2027-0001"] = ("AceptadoConErrores", "2001", CensusText, null);

        await Run(data);

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Accepted, VerifactuRoute.AcceptedWithErrorsText), (record.Status, record.History.Last().Text));
        var problem = Assert.Single(record.Problems);
        Assert.Equal(("AEAT 2001", VerifactuMessages.CustomerNotInCensus, CensusText), (problem.Code, problem.Meaning, problem.SystemText));
        Assert.Equal(VerifactuLinkStatus.AcceptedWithErrors, data.Verifactu!.Single().Status);

        _aeat.States.Clear();
        Later();
        var correction = VerifactuActions.SendCorrected(data, invoice, null, Now);

        Assert.Empty(correction.Problems);
        var corrected = data.Verifactu![1];
        Assert.Equal((true, (string?)null, "F2027-0001", data.Verifactu[0].Huella), (corrected.Subsanacion, corrected.RechazoPrevio, corrected.Number, corrected.PreviousHuella));
        Assert.Equal((EInvoiceStatus.WaitingToSend, corrected.Huella), (record.Status, record.Ids.Huella));
        Assert.Empty(record.Problems);

        Later();
        await Run(data);

        var sent = _aeat.Calls.Last().Records.Single();
        Assert.Equal(("S", (string?)null), (Value(sent, "Subsanacion"), Value(sent, "RechazoPrevio")));
        Assert.Equal((EInvoiceStatus.Accepted, VerifactuLinkStatus.Accepted), (record.Status, corrected.Status));
        Assert.Empty(record.Problems);
    }

    [Fact]
    public void ACorrectedRecord_CanBeTakenBack_UntilItIsSent()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        var link = data.Verifactu!.Single();
        link.Status = VerifactuLinkStatus.AcceptedWithErrors;
        link.SentAt = Now;
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        data.EInvoiceOutbox!.Clear();
        var huella = invoice.EInvoice.Ids.Huella;
        var history = invoice.EInvoice.History.Count;

        var correction = VerifactuActions.SendCorrected(data, invoice, null, Now);
        correction.Undo!();

        Assert.Same(link, data.Verifactu!.Single());
        Assert.Equal((EInvoiceStatus.Accepted, huella, history), (invoice.EInvoice.Status, invoice.EInvoice.Ids.Huella, invoice.EInvoice.History.Count));
        Assert.Empty(data.EInvoiceOutbox!);
        Assert.Equal(link.Huella, data.Settings.EInvoicing!.Spain!.LastHuella);
    }

    [Fact]
    public async Task ARejectedRecord_GoesAgainUnderTheSameNumber_MarkedAsNeverHeldByTheAeat()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _aeat.States["F2027-0001"] = ("Incorrecto", "1100", "Valor o tipo incorrecto del campo: TipoImpositivo", null);

        await Run(data);

        Assert.Equal(EInvoiceStatus.Rejected, invoice.EInvoice!.Status);
        _aeat.States.Clear();
        Later();

        var issue = EInvoiceIssuer.Resubmit(data, invoice)!;

        Assert.False(issue.Stopped);
        var again = data.Verifactu![1];
        Assert.Equal(("F2027-0001", true, "X", data.Verifactu[0].Huella), (again.Number, again.Subsanacion, again.RechazoPrevio, again.PreviousHuella));
        Later();
        await Run(data);
        var sent = _aeat.Calls.Last().Records.Single();
        Assert.Equal(("S", "X"), (Value(sent, "Subsanacion"), Value(sent, "RechazoPrevio")));
        Assert.Equal((EInvoiceStatus.Accepted, FakeAeat.Csv), (invoice.EInvoice.Status, invoice.EInvoice.Ids.Csv));
    }

    [Fact]
    public async Task ADuplicateTheAeatAlreadyAccepted_CountsAsAccepted()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _aeat.States["F2027-0001"] = ("Incorrecto", "3000", "Registro de facturación duplicado.", "Correcta");

        await Run(data);

        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice!.Status);
        Assert.Empty(invoice.EInvoice.Problems);
    }

    [Fact]
    public async Task Cancelling_SendsACancellationRecordChainedAfterTheInvoices()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        await Run(data);
        Later();

        EInvoiceLock.Withdraw(data, invoice, Now);

        var cancellation = invoice.Spain!.Cancellation!;
        var link = data.Verifactu![1];
        Assert.Equal((VerifactuLinkKind.Anulacion, false, (string?)null, data.Verifactu[0].Huella), (link.Kind, link.SinRegistroPrevio, link.RechazoPrevio, link.PreviousHuella));
        Assert.Equal((true, EInvoiceStatus.WaitingToSend, link.Huella), (cancellation.Ids.Cancellation, cancellation.Status, cancellation.Ids.Huella));
        Assert.Equal("F2027-0001-anulacion.xml", cancellation.FileName);

        await Run(data);

        var sent = _aeat.Calls.Last().Records.Single();
        Assert.Equal(("RegistroAnulacion", "F2027-0001"), (sent.Name.LocalName, Value(sent, "NumSerieFacturaAnulada")));
        Assert.Empty(VerifactuSchemas.Validate(sent));
        Assert.Equal((EInvoiceStatus.Accepted, FakeAeat.Csv), (cancellation.Status, cancellation.Ids.Csv));
        Assert.Equal(VerifactuRoute.CancellationAccepted, invoice.EInvoice!.History.Last().Text);
        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice.Status);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task CancellingAnInvoiceTheAeatRefused_SaysThereIsNoEarlierRecord()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _aeat.States["F2027-0001"] = ("Incorrecto", "1100", "Valor o tipo incorrecto del campo", null);
        await Run(data);
        Later();

        EInvoiceLock.Withdraw(data, invoice, Now);
        await Run(data);

        var sent = _aeat.Calls.Last().Records.Single();
        Assert.Equal(("S", "S"), (Value(sent, "SinRegistroPrevio"), Value(sent, "RechazoPrevio")));
        Assert.Equal(EInvoiceStatus.Accepted, invoice.Spain!.Cancellation!.Status);
    }

    [Fact]
    public async Task ACancellationTheAeatHasNoRecordFor_GoesAgainSayingSo()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        await Run(data);
        _aeat.States["F2027-0001/A"] = ("Incorrecto", "3002", "No existe el registro de facturación.", null);
        Later();

        EInvoiceLock.Withdraw(data, invoice, Now);
        await Run(data);

        Assert.Equal(3, data.Verifactu!.Count);
        var again = data.Verifactu[2];
        Assert.Equal((VerifactuLinkKind.Anulacion, true, "S", VerifactuLinkStatus.Waiting), (again.Kind, again.SinRegistroPrevio, again.RechazoPrevio, again.Status));
        Assert.Equal(again.Huella, invoice.Spain!.Cancellation!.Ids.Huella);
        Assert.Equal((2, SpainModule.File(again).FileName), (invoice.Spain.Cancellation.FileCount, invoice.Spain.Cancellation.FileName));

        _aeat.States.Clear();
        Later();
        await Run(data);

        var sent = _aeat.Calls.Last().Records.Single();
        Assert.Equal(("S", "S"), (Value(sent, "SinRegistroPrevio"), Value(sent, "RechazoPrevio")));
        Assert.Equal(EInvoiceStatus.Accepted, invoice.Spain.Cancellation.Status);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public void ACancellation_CanBeTakenBack_UntilItIsSent()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);

        var undo = EInvoiceLock.Withdraw(data, invoice, Now);
        Assert.Equal(2, data.Verifactu!.Count);
        undo();

        Assert.Single(data.Verifactu!);
        Assert.Null(invoice.Spain?.Cancellation);
        Assert.DoesNotContain(data.EInvoiceOutbox!, i => i.Action == EInvoiceOutboxAction.FollowUp);
    }

    [Fact]
    public async Task WithoutTheCertificate_NothingIsSent_AndTheRecordWaits()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        data.Settings.EInvoicing!.Credentials.AeatCertificate = null;

        await Run(data);

        Assert.Empty(_aeat.Calls);
        Assert.Equal((EInvoiceStatus.WaitingToSend, VerifactuRoute.WaitingForCertificate), (invoice.EInvoice!.Status, invoice.EInvoice.History.Last().Text));
    }

    [Fact]
    public async Task TestConnection_AsksForThisMonthsRecords_AndSaysWhichServiceItReached()
    {
        var data = Company();
        var route = new SpainModule().CreateRoute(Context(data, _aeat, _scope.Clock))!;

        var result = await route.TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(VerifactuRoute.ConnectedTest, result.Summary);
        var query = System.Xml.Linq.XDocument.Parse(Assert.Single(_aeat.Calls).Body);
        Assert.Equal(("2027", "03", "S"), (SpainTestKit.Value(query.Root!, "Ejercicio"), SpainTestKit.Value(query.Root!, "Periodo"),
            SpainTestKit.Value(query.Root!, "MostrarSistemaInformatico")));
        Assert.Empty(VerifactuSchemas.Validate(query.Descendants(VerifactuXml.Consulta + "ConsultaFactuSistemaFacturacion").Single()));
    }

    [Fact]
    public async Task TestConnection_WarnsWhenAnotherCopyOfArgoSendsForTheSameBusiness()
    {
        var data = Company();
        Issue(data, Coffee(data));
        _aeat.Held.Add(("F2027-0001", data.Verifactu!.Single().Huella, Verifactu.SystemId));
        _aeat.Held.Add(("F2027-0002", new string('A', 64), Verifactu.SystemId));
        var route = new SpainModule().CreateRoute(Context(data, _aeat, _scope.Clock))!;

        var result = await route.TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(VerifactuRoute.OtherCopySending, result.Summary);
    }

    [Fact]
    public async Task TestConnection_ExplainsTheAeatsRefusal()
    {
        var data = Company();
        _aeat.Overrides.Enqueue(() => FakeAeat.Fault(false, "Codigo[4104].El NIF del titular en la cabecera no está identificado."));
        var route = new SpainModule().CreateRoute(Context(data, _aeat, _scope.Clock))!;

        var result = await route.TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(VerifactuMessages.OwnNifUnknown, result.Summary);
    }
}
