using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.PeruChile.PeruChileKit;

namespace ArgoBooks.Tests.EInvoicing.PeruChile;

// The answers follow Nubefact's "DOC API JSON V1" manual: the generar and consultar operations, their fields, and the error codes.
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class PeruIssuingTests : IDisposable
{
    private const string Xml = "GET /cpe/7f1c2d.xml";
    private const string Cdr = "GET /cpe/7f1c2d.cdr";

    private readonly EInvoicingScope _scope = new();

    public PeruIssuingTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Peru, true);
        _scope.Clock.Now = Now;
    }

    public void Dispose() => _scope.Dispose();

    private static string Answer(int numero = 482, bool accepted = true, string code = "0", string? note = null, string serie = "F001", int type = 1,
        string total = "1299.50") => new JsonObject
    {
        ["tipo_de_comprobante"] = type, ["serie"] = serie, ["numero"] = numero, ["enlace"] = "https://www.nubefact.com/cpe/7f1c2d",
        ["aceptada_por_sunat"] = accepted, ["sunat_description"] = accepted ? $"La Factura numero {serie}-{numero}, ha sido aceptada" : "El RUC no tiene OSE",
        ["sunat_note"] = note, ["sunat_responsecode"] = code, ["sunat_soap_error"] = "",
        ["cadena_para_codigo_qr"] = $"{Ruc} | 01 | {serie} | {numero} | 169.50 | {total} | 20/01/2027 | 6 | 20549138277 |",
        ["codigo_hash"] = "xMLFMnbgp1/bHEy572RKRTE9hPY=",
        ["enlace_del_xml"] = "https://www.nubefact.com/cpe/7f1c2d.xml", ["enlace_del_cdr"] = "https://www.nubefact.com/cpe/7f1c2d.cdr"
    }.ToJsonString();

    private static string Error(int code, string text) => new JsonObject { ["errors"] = text, ["codigo"] = code }.ToJsonString();

    private static FakeProvider WithFiles(FakeProvider fake) => fake.On(Xml, "<Invoice/>").On(Cdr, [0x50, 0x4B, 3, 4, 0, 0, 0, 0, 0], HttpStatusCode.OK, "application/zip");

    [Fact]
    public void Issuing_TakesTheSeriesNextNumber_AndWritesNubefactsFields()
    {
        var data = Peru();
        var invoice = Accepted482(data);

        var (issue, submission) = Issue(data, invoice);

        Assert.Equal("F001-482", invoice.InvoiceNumber);
        Assert.Equal(483, data.Settings.EInvoicing!.Peru!.Series[0].NextNumber);
        Assert.Equal(("F001", 482, PeruDocumentType.Factura, false), (issue.Record!.Peru!.Serie, issue.Record.Peru.Numero, issue.Record.Peru.Type, issue.Record.Peru.InDailySummary));
        Assert.Equal(new DateTime(2027, 1, 24).AddTicks(-1), issue.Record.Deadline);
        var body = Body(submission.File.Content);
        Assert.Equal("generar_comprobante", (string?)body["operacion"]);
        Assert.Equal((1, "F001", 482), ((int)body["tipo_de_comprobante"]!, (string?)body["serie"], (int)body["numero"]!));
        Assert.Equal(("6", "20549138277", "Consultora Andina de Proyectos S.A.C."),
            ((string?)body["cliente_tipo_de_documento"], (string?)body["cliente_numero_de_documento"], (string?)body["cliente_denominacion"]));
        Assert.Equal((15m, 1130.00m, 169.50m, 1299.50m),
            ((decimal)body["porcentaje_de_igv"]!, (decimal)body["total_gravada"]!, (decimal)body["total_igv"]!, (decimal)body["total"]!));
        Assert.Equal(("20-01-2027", "CONTADO", "ARGO-01-F001-482"), ((string?)body["fecha_de_emision"], (string?)body["condiciones_de_pago"], (string?)body["codigo_unico"]));
        var menu = body["items"]!.AsArray()[0]!.AsObject();
        Assert.Equal(("NIU", 14m, 50.00m, 57.50m, 700.00m, 1, 105.00m, 805.00m),
            ((string?)menu["unidad_de_medida"], (decimal)menu["cantidad"]!, (decimal)menu["valor_unitario"]!, (decimal)menu["precio_unitario"]!,
                (decimal)menu["subtotal"]!, (int)menu["tipo_de_igv"]!, (decimal)menu["igv"]!, (decimal)menu["total"]!));
    }

    [Fact]
    public void ABoleta_TakesItsOwnSeries_AndWaitsForTheDailySummaryUntilTheSeventhDay()
    {
        var data = Peru();
        var boleta = PeruSale(data, "DRAFT-PE-B", ParedesId, PeruDocumentType.Boleta, (6, "Ceviche clásico", 46.00m), (6, "Pisco sour", 28.75m), (4, "Chicha morada (jarra)", 23.00m));

        var (issue, submission) = Issue(data, boleta);

        Assert.Equal("B001-3918", boleta.InvoiceNumber);
        Assert.True(issue.Record!.Peru!.InDailySummary);
        Assert.Equal(new DateTime(2027, 1, 28).AddTicks(-1), issue.Record.Deadline);
        var body = Body(submission.File.Content);
        Assert.Equal((2, "1", "45871236", "TICKET"), ((int)body["tipo_de_comprobante"]!, (string?)body["cliente_tipo_de_documento"],
            (string?)body["cliente_numero_de_documento"], (string?)body["formato_de_pdf"]));
    }

    [Fact]
    public void ABoletaOverSevenHundredSoles_NamesItsBuyer()
    {
        var data = Peru();
        data.Customers.Single(c => c.Id == ParedesId).TaxNumber = null;
        var boleta = PeruSale(data, "DRAFT-PE-B", ParedesId, PeruDocumentType.Boleta, (10, "Menú ejecutivo corporativo", 57.50m), (6, "Pisco sour", 28.75m));

        var issue = EInvoiceIssuer.Begin(data, boleta)!;

        Assert.Contains(issue.Problems, p => p.Code == "ARGO-PE-BOLETA-ID");
        Assert.Equal(3918, data.Settings.EInvoicing!.Peru!.Series[1].NextNumber);
        Assert.Equal("DRAFT-PE-B", boleta.InvoiceNumber);
    }

    [Fact]
    public void AnAbandonedIssue_GivesItsNumberBack()
    {
        var data = Peru();
        var invoice = Accepted482(data);
        var (issue, _) = Issue(data, invoice);

        issue.Abandon();

        Assert.Equal(482, data.Settings.EInvoicing!.Peru!.Series[0].NextNumber);
    }

    [Fact]
    public void ANextNumberTypedTooLow_NeverRepeatsOneAlreadyIssued()
    {
        var data = Peru();
        var first = Accepted482(data, "DRAFT-PE-1");
        Issue(data, first).Issue.Complete();
        data.Settings.EInvoicing!.Peru!.Series[0].NextNumber = 480;
        data.Invoices.Add(new Invoice { Id = "F001-480", InvoiceNumber = "F001-480", EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Peru } });

        Assert.Equal("F001-481", EInvoiceIssuer.PeekNumber(data, Accepted482(data, "DRAFT-PE-2"), Today));
    }

    [Fact]
    public async Task Sending_GetsSunatsAnswer_TheHashQrAndBothFiles()
    {
        var data = Peru();
        var (_, submission) = Issue(data, Accepted482(data));
        var fake = WithFiles(new FakeProvider().On("generar_comprobante", Answer()));

        var result = await Route(data, EInvoiceCountry.Peru, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Accepted, NubefactMessages.Accepted), (result.Status, result.HistoryText));
        var track = submission.Record.Peru!;
        Assert.Equal((PeruSunatAnswer.Accepted, "xMLFMnbgp1/bHEy572RKRTE9hPY=", "https://www.nubefact.com/cpe/7f1c2d"), (track.Answer, track.Hash, track.Link));
        Assert.StartsWith(Ruc + " | 01 | F001 | 482", track.QrText);
        Assert.Equal(["20607814539-01-F001-482.xml", "R-20607814539-01-F001-482.zip"], result.Receipts.Select(r => r.FileName));
        var request = Assert.Single(fake.To("generar_comprobante"));
        Assert.Equal(NubefactToken, request.Authorization);
        Assert.Equal(submission.File.Content, request.Body);
    }

    [Fact]
    public async Task AnObservation_IsAcceptedWithItsCode()
    {
        var data = Peru();
        var (_, submission) = Issue(data, Accepted482(data));
        var fake = WithFiles(new FakeProvider().On("generar_comprobante", Answer(note: "4019 - El cálculo del IGV es incorrecto")));

        var result = await Route(data, EInvoiceCountry.Peru, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Accepted, NubefactMessages.AcceptedWithObservation), (result.Status, result.HistoryText));
        Assert.Equal((PeruSunatAnswer.AcceptedWithObservations, "4019"), (submission.Record.Peru!.Answer, submission.Record.Peru.SunatCode));
    }

    [Fact]
    public async Task ABoleta_StaysSendingUntilNubefactsDailySummaryIsAccepted()
    {
        var data = Peru();
        var boleta = PeruSale(data, "DRAFT-PE-B", ParedesId, PeruDocumentType.Boleta, (2, "Ceviche clásico", 46.00m));
        var (_, submission) = Issue(data, boleta);
        var fake = WithFiles(new FakeProvider()
            .On("generar_comprobante", Answer(3918, accepted: false, code: "", serie: "B001", type: 2))
            .On("consultar_comprobante", Answer(3918, serie: "B001", type: 2)));
        var route = Route(data, EInvoiceCountry.Peru, fake, _scope.Clock);

        var sent = await route.SendAsync(submission, CancellationToken.None);
        var polled = await route.PollAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Sending, TimeSpan.FromHours(3), NubefactMessages.InDailySummary), (sent.Status, sent.CheckAgainAfter, sent.HistoryText));
        Assert.Equal((EInvoiceStatus.Accepted, NubefactMessages.SummaryAccepted), (polled.Status, polled.HistoryText));
        Assert.Equal((2, "B001", 3918), ((int)Body(fake.To("consultar_comprobante").Single().Body)["tipo_de_comprobante"]!,
            (string?)Body(fake.To("consultar_comprobante").Single().Body)["serie"], (int)Body(fake.To("consultar_comprobante").Single().Body)["numero"]!));
    }

    [Fact]
    public async Task ARejectedFactura_GoesAgainUnderTheNextNumber_AndKeepsItsHistory()
    {
        var data = Peru();
        var invoice = Accepted482(data);
        Issue(data, invoice).Issue.Complete();
        var fake = WithFiles(new FakeProvider().On("generar_comprobante", Answer(accepted: false, code: "0154")));

        var pass = await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        var rejected = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Rejected, PeruSunatAnswer.Rejected, "0154"), (rejected.Status, rejected.Peru!.Answer, rejected.Peru.SunatCode));
        var problem = Assert.Single(rejected.Problems);
        Assert.Equal((NubefactMessages.OseMissing, "PeruOseRegistered"), (problem.Meaning, problem.Field!.Name));
        Assert.Single(pass.Rejections);

        _scope.Clock.Advance(TimeSpan.FromHours(1));
        var sale = new Revenue { Id = "REV-1", InvoiceId = invoice.Id, Description = "Invoice F001-482", ReferenceNumber = "F001-482", Notes = "Auto-created from invoice F001-482" };
        data.Revenues.Add(sale);
        var again = EInvoiceIssuer.Resubmit(data, invoice)!;

        Assert.False(again.Stopped);
        Assert.Equal("F001-483", invoice.InvoiceNumber);
        Assert.Equal(("Invoice F001-483", "F001-483", "Auto-created from invoice F001-483"), (sale.Description, sale.ReferenceNumber, sale.Notes));
        Assert.Equal(484, data.Settings.EInvoicing!.Peru!.Series[0].NextNumber);
        Assert.Equal((483, EInvoiceStatus.WaitingToSend), (invoice.EInvoice!.Peru!.Numero, invoice.EInvoice.Status));
        Assert.Contains(invoice.EInvoice.History, h => h.Text == NubefactMessages.Rejected);
        Assert.Contains(invoice.EInvoice.History, h => h.Text == EInvoiceIssuer.SentAgainUnder && h.Values is ["F001-482", "F001-483"]);
        Assert.Equal(483, (int)Body(invoice.EInvoice.File!)["numero"]!);
    }

    [Fact]
    public async Task ANumberNubefactAlreadyHolds_ForAnotherSale_IsUsedUp()
    {
        var data = Peru();
        var (_, submission) = Issue(data, Accepted482(data));
        var fake = new FakeProvider()
            .On("generar_comprobante", Error(23, "Este documento ya existe en NubeFacT"), HttpStatusCode.BadRequest)
            .On("consultar_comprobante", Answer(total: "87.00"));

        var result = await Route(data, EInvoiceCountry.Peru, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(("NUBEFACT-23", NubefactMessages.NumberTaken), (result.Problems[0].Code, result.Problems[0].Meaning));
        Assert.True(PeruChileNumbers.TakesNewNumber(new EInvoiceRecord { Status = EInvoiceStatus.Rejected, Country = EInvoiceCountry.Peru, Peru = submission.Record.Peru }));
    }

    [Fact]
    public async Task ANumberNubefactAlreadyHolds_ForThisSameSale_IsTakenOver_EvenOnTheFirstTry()
    {
        var data = Peru();
        var invoice = Accepted482(data);
        var (_, submission) = Issue(data, invoice);
        var fake = WithFiles(new FakeProvider()
            .On("generar_comprobante", Error(23, "Este documento ya existe en NubeFacT"), HttpStatusCode.BadRequest)
            .On("consultar_comprobante", Answer()));

        var result = await Route(data, EInvoiceCountry.Peru, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Accepted, PeruSunatAnswer.Accepted), (result.Status, submission.Record.Peru!.Answer));
        Assert.Equal("F001-482", invoice.InvoiceNumber);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public async Task AfterATryThatMayHaveArrived_TheSameNumberIsAskedAboutInsteadOfSentTwice()
    {
        var data = Peru();
        var invoice = Accepted482(data);
        Issue(data, invoice).Issue.Complete();
        var fake = new FakeProvider().Fail("generar_comprobante");
        var outbox = new EInvoiceOutboxService(_scope.Clock, fake.Client());

        var first = await outbox.RunAsync(data);
        Assert.Equal((1, EInvoiceStatus.WaitingToSend), (first.TriedAgainLater, invoice.EInvoice!.Status));

        fake = WithFiles(new FakeProvider()
            .On("generar_comprobante", Error(23, "Este documento ya existe en NubeFacT"), HttpStatusCode.BadRequest)
            .On("consultar_comprobante", Answer()));
        _scope.Clock.Advance(TimeSpan.FromHours(2));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, "F001-482"), (invoice.EInvoice.Status, invoice.InvoiceNumber));
        Assert.Single(fake.To("consultar_comprobante"));
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(11, false)]
    [InlineData(24, true)]
    public async Task TestingTheConnection_AsksForANumberNoSeriesReaches(int code, bool connected)
    {
        var data = Peru();
        var fake = new FakeProvider().On("consultar_comprobante", Error(code, "Mensaje de Nubefact"), code == 24 ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized);

        var result = await Route(data, EInvoiceCountry.Peru, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None);

        Assert.Equal(connected, result.Ok);
        Assert.Equal(code switch { 10 => NubefactMessages.TokenRefused, 11 => NubefactMessages.RutaRefused, _ => NubefactMessages.Connected }, result.Summary);
        Assert.Equal(99999999, (int)Body(fake.Requests.Single().Body)["numero"]!);
    }

    [Fact]
    public async Task TestingTheConnection_RefusesARutaOutsideNubefact_WithoutCallingIt()
    {
        var data = Peru();
        data.Settings.EInvoicing!.Peru!.Ruta = "https://example.com/api/v1/6e3b1f0a";
        var fake = new FakeProvider();

        var result = await Route(data, EInvoiceCountry.Peru, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((false, NubefactMessages.NotARuta), (result.Ok, result.Summary));
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task ABaja_IsSentWithItsReason_AndWatchedUntilSunatAcceptsIt()
    {
        var data = Peru();
        var invoice = Accepted482(data);
        Issue(data, invoice).Issue.Complete();
        await new EInvoiceOutboxService(_scope.Clock, WithFiles(new FakeProvider().On("generar_comprobante", Answer())).Client()).RunAsync(data);
        Assert.True(PeruBajas.CanVoid(invoice, Today));

        Assert.True(PeruBajas.Request(data, invoice, "Emitida por error a otro cliente", _scope.Clock.GetUtcNow().UtcDateTime));
        var fake = new FakeProvider()
            .On("generar_anulacion", new JsonObject { ["numero"] = 1, ["sunat_ticket_numero"] = "1768603520871", ["aceptada_por_sunat"] = false }.ToJsonString())
            .On("consultar_anulacion", new JsonObject { ["numero"] = 1, ["sunat_ticket_numero"] = "1768603520871", ["aceptada_por_sunat"] = true, ["sunat_description"] = "La Comunicacion de baja RA-20270120-1, ha sido aceptada" }.ToJsonString());
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        var baja = invoice.EInvoice!.Peru!.Baja!;
        Assert.Equal((PeruBajaState.Sent, "1768603520871"), (baja.State, baja.Ticket));
        var request = Body(fake.To("generar_anulacion").Single().Body);
        Assert.Equal((1, "F001", 482, "Emitida por error a otro cliente"), ((int)request["tipo_de_comprobante"]!, (string?)request["serie"], (int)request["numero"]!, (string?)request["motivo"]));

        _scope.Clock.Advance(TimeSpan.FromMinutes(30));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        Assert.Equal(PeruBajaState.Accepted, baja.State);
        Assert.Contains(invoice.EInvoice.History, h => h.Text == NubefactMessages.BajaAccepted);
        Assert.Same(invoice, Assert.Single(PeruBajas.VoidedButOpen(data)));
        Assert.False(PeruBajas.CanVoid(invoice, Today));
    }

    [Fact]
    public void ABaja_IsRefusedAfterTheSeventhDay()
    {
        var invoice = new Invoice
        {
            IssueDate = new DateTime(2027, 1, 12),
            EInvoice = new EInvoiceRecord { Status = EInvoiceStatus.Accepted, IssuedAt = new DateTime(2027, 1, 12, 16, 5, 0), Peru = new PeruTrack() }
        };

        Assert.True(PeruBajas.CanVoid(invoice, new DateTime(2027, 1, 19)));
        Assert.False(PeruBajas.CanVoid(invoice, new DateTime(2027, 1, 20)));
    }

    [Fact]
    public void TheRestaurantRate_IsChosenForNewSalesOnlyWhileTheSwitchIsOn()
    {
        var on = Peru(hospitality: true);
        var off = Peru(hospitality: false);

        Assert.Equal("PE:mype-hospitality", TaxCodeChooser.ForSaleLine(on, SalesTaxRulesService.Shared, Today, AndinaId, null).CodeId);
        Assert.Equal("PE:standard", TaxCodeChooser.ForSaleLine(off, SalesTaxRulesService.Shared, Today, AndinaId, null).CodeId);
        Assert.Equal((15m, 18m), (PeruModule.HospitalityRate(on, new DateOnly(2027, 1, 20)), PeruModule.StandardRate(on, new DateOnly(2027, 1, 20))));
    }

    [Fact]
    public void TheRestaurantRate_WithTheSwitchOff_StopsTheFactura()
    {
        var data = Peru(hospitality: false);
        var invoice = Accepted482(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.Contains(issue.Problems, p => p.Code == "ARGO-PE-MYPE");
    }

    [Fact]
    public void AFactura_NeedsTheBuyersRuc_AndASeriesStartingWithF()
    {
        var data = Peru();
        data.Customers.Single(c => c.Id == AndinaId).TaxNumber = "20549138278";
        data.Settings.EInvoicing!.Peru!.Series[0].Serie = "B002";

        var issue = EInvoiceIssuer.Begin(data, Accepted482(data))!;

        Assert.Contains(issue.Problems, p => p.Code == "ARGO-PE-RUC");
        Assert.Contains(issue.Problems, p => p.Code == "ARGO-PE-SERIES");
        Assert.True(PeruIds.IsRuc(Ruc));
        Assert.True(PeruIds.IsRuc("20549138277"));
    }

    [Fact]
    public void ADebitNoteWithoutASeriesOfItsOwn_IsNumberedBesideItsCreditNotes()
    {
        var data = Peru();
        var original = Accepted482(data);
        original.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Peru, Peru = new PeruTrack { Type = PeruDocumentType.Factura, Serie = "F001", Numero = 482 } };
        var credit = new CorrectionNote { Kind = DocumentKind.CreditNote, Date = Today };
        var debit = new CorrectionNote { Kind = DocumentKind.DebitNote, Date = Today };

        Assert.Equal("FC01-24", PeruChileNumbers.ForNote(data, original, credit, Today));
        var claimedCredit = PeruChileNumbers.Claim(data, EInvoiceCountry.Peru, original, credit, Today)!;
        var claimedDebit = PeruChileNumbers.Claim(data, EInvoiceCountry.Peru, original, debit, Today)!;

        Assert.Equal(("FC01-24", "FC01-1"), (claimedCredit.Number, claimedDebit.Number));
        var settings = data.Settings.EInvoicing!.Peru!;
        Assert.Contains(settings.Series, s => s is { Type: PeruDocumentType.DebitNote, Serie: "FC01", NextNumber: 2 });
        Assert.True(PeruChileNumbers.Release(data, claimedDebit.Series));
        Assert.Contains(settings.Series, s => s is { Type: PeruDocumentType.DebitNote, NextNumber: 1 });
        Assert.Equal(25, settings.Series.Single(s => s is { Type: PeruDocumentType.CreditNote, Serie: "FC01" }).NextNumber);
    }

    [Fact]
    public void ADebitNote_CountsOnlyDebitNotes_SoItDoesntSkipTheCreditNotesNumbers_AndKeepsAnIdOfItsOwn()
    {
        var data = Peru();
        var original = Accepted482(data);
        original.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Peru, Peru = new PeruTrack { Type = PeruDocumentType.Factura, Serie = "F001", Numero = 482 } };
        data.CorrectionNotes =
        [
            new CorrectionNote
            {
                Id = "FC01-1", Number = "FC01-1", Kind = DocumentKind.CreditNote, Date = Today,
                EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Peru, Peru = new PeruTrack { Type = PeruDocumentType.CreditNote, Serie = "FC01", Numero = 1 } }
            }
        ];
        var debit = new CorrectionNote { Kind = DocumentKind.DebitNote, Date = Today };

        Assert.Equal("FC01-1", PeruChileNumbers.ForNote(data, original, debit, Today));
        var claimed = PeruChileNumbers.Claim(data, EInvoiceCountry.Peru, original, debit, Today)!;

        Assert.Equal("FC01-1", claimed.Number);
        Assert.Equal("FC01-1-ND", PeruChileNumbers.NoteId(data, debit, claimed.Number));
        Assert.Equal("FC01-24", PeruChileNumbers.ForNote(data, original, new CorrectionNote { Kind = DocumentKind.CreditNote, Date = Today }, Today));
    }

    [Fact]
    public void ADollarComprobante_GoesAsMoneda2_WithItsExchangeRate_AndOtherCurrenciesAreRefused()
    {
        var data = Peru();
        var invoice = Accepted482(data);
        invoice.OriginalCurrency = "USD";

        var document = EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Peru, invoice, null);
        document.TaxCurrencyRate = 3.7468m;
        var body = NubefactPayload.For(data, document, null);

        Assert.Equal("USD", document.Currency);
        Assert.Equal((2, 3.747m), ((int)body["moneda"]!, (decimal)body["tipo_de_cambio"]!));
        Assert.DoesNotContain(new PeruModule().Check(data, document), p => p.Code is "ARGO-PE-CURRENCY" or "ARGO-RATE");

        invoice.OriginalCurrency = "EUR";
        var euros = EInvoiceIssuer.Begin(data, invoice)!;
        Assert.Contains(euros.Problems, p => p.Code == "ARGO-PE-CURRENCY");
        Assert.Equal(("DRAFT-PE-1", 482), (invoice.InvoiceNumber, data.Settings.EInvoicing!.Peru!.Series[0].NextNumber));
        Assert.Null(Body(Issue(data, Accepted482(data, "DRAFT-PE-2")).Submission.File.Content)["tipo_de_cambio"]);
    }
}
