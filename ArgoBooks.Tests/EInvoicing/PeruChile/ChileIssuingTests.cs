using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.PeruChile.PeruChileKit;

namespace ArgoBooks.Tests.EInvoicing.PeruChile;

// The calls follow SimpleAPI's published OpenAPI description: multipart "input" with the certificate and CAF as files, the envío, and its state.
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ChileIssuingTests : IDisposable
{
    private const string Sign = "/api/v1/dte/generar";
    private const string Timbre = "/api/v1/impresion/timbre";
    private const string Envelope = "/api/v1/envio/generar";
    private const string Send = "/api/v1/envio/enviar";
    private const string State = "/api/v1/consulta/envio";
    private const string Events = "/api/v1/compras/eventos";
    private const string DteState = "/api/v1/consulta/dte";

    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];

    private readonly EInvoicingScope _scope = new();
    private readonly TimeSpan _pace = SimpleApiClient.Pace;

    public ChileIssuingTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Chile, true);
        _scope.Clock.Now = Now;
        SimpleApiClient.Pace = TimeSpan.Zero;
    }

    public void Dispose()
    {
        SimpleApiClient.Pace = _pace;
        _scope.Dispose();
    }

    private static FakeProvider Sii(long trackId = 231884760) => Signing()
        .On(Send, new JsonObject { ["ok"] = true, ["trackId"] = trackId, ["estado"] = "REC", ["glosa"] = "Envío recibido" }.ToJsonString());

    private static FakeProvider Signing() => new FakeProvider()
        .On(Sign, Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><DTE version=\"1.0\"><Documento ID=\"F1249T33\"/></DTE>"), HttpStatusCode.OK, "application/xml")
        .On(Timbre, Convert.ToBase64String(Png))
        .On(Envelope, "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><EnvioDTE version=\"1.0\"/>");

    private static string Processed(int type, long accepted, long rejected, long reparos, string state = "EPR") => new JsonObject
    {
        ["estado"] = state, ["glosa"] = "Envío procesado",
        ["estados"] = new JsonArray(new JsonObject
        {
            ["tipoDocumento"] = type, ["cantidadInformados"] = 1, ["cantidadAceptados"] = accepted, ["cantidadRechazados"] = rejected, ["cantidadReparos"] = reparos
        })
    }.ToJsonString();

    [Fact]
    public void Issuing_TakesTheCafsNextFolio_AndWritesTheDteFromTheRoundedLines()
    {
        var data = Chile();
        var invoice = Main1248(data);

        var (issue, submission) = Issue(data, invoice);

        Assert.Equal("FE 1249", invoice.InvoiceNumber);
        Assert.Equal((151, 1250), (data.Settings.EInvoicing!.Chile!.Cafs[0].Left, data.Settings.EInvoicing.Chile.Cafs[0].NextFolio));
        Assert.Equal((33, 1249), (issue.Record!.Chile!.DteType, issue.Record.Chile.Folio));
        var document = Body(submission.File.Content)["Documento"]!;
        var header = document["Encabezado"]!;
        Assert.Equal((33, 1249, "2027-01-20", 2), ((int)header["IdentificacionDTE"]!["TipoDTE"]!, (int)header["IdentificacionDTE"]!["Folio"]!,
            (string?)header["IdentificacionDTE"]!["FechaEmision"], (int)header["IdentificacionDTE"]!["FormaPago"]!));
        Assert.Equal(("77482915-6", "NODO AUSTRAL CONSULTORES SPA", "Providencia"),
            ((string?)header["Emisor"]!["Rut"], (string?)header["Emisor"]!["RazonSocial"], (string?)header["Emisor"]!["ComunaOrigen"]));
        Assert.Equal([620200, 620100], header["Emisor"]!["ActividadEconomica"]!.AsArray().Select(a => (int)a!));
        Assert.Equal(("76215843-4", "Construcción de edificios", "Las Condes"),
            ((string?)header["Receptor"]!["Rut"], (string?)header["Receptor"]!["Giro"], (string?)header["Receptor"]!["Comuna"]));
        var totals = header["Totales"]!;
        Assert.Equal((3_330_000L, 19m, 632_700L, 3_962_700L), ((long)totals["MontoNeto"]!, (decimal)totals["TasaIVA"]!, (long)totals["IVA"]!, (long)totals["MontoTotal"]!));
        var lines = document["Detalles"]!.AsArray();
        Assert.Equal([(1, 2_850_000L), (2, 480_000L)], lines.Select(l => ((int)l!["NumeroLinea"]!, (long)l["MontoItem"]!)));
        Assert.Null(lines[0]!["IndicadorExento"]);
    }

    [Fact]
    public void ABoleta_CarriesPricesWithIva_AndWorksItsNetBackFromTheTotal()
    {
        var data = Chile();
        var boleta = ChileSale(data, "DRAFT-CL-B", FuentesId, DteTypes.Boleta, ("Taller de automatización con planillas, 17 de enero", 1, 45_000m));

        var (_, submission) = Issue(data, boleta);

        Assert.Equal("BE 313", boleta.InvoiceNumber);
        var header = Body(submission.File.Content)["Documento"]!["Encabezado"]!;
        Assert.Equal(3, (int)header["IdentificacionDTE"]!["IndicadorServicio"]!);
        Assert.Equal("66666666-6", (string?)header["Receptor"]!["Rut"]);
        Assert.Equal((37_815L, 7_185L, 45_000L), ((long)header["Totales"]!["MontoNeto"]!, (long)header["Totales"]!["IVA"]!, (long)header["Totales"]!["MontoTotal"]!));
        Assert.Equal(45_000L, (long)Body(submission.File.Content)["Documento"]!["Detalles"]![0]!["MontoItem"]!);
    }

    [Fact]
    public void AFacturaExenta_ShowsOnlyTheExemptAmount()
    {
        var data = Chile();
        var exempt = ChileSale(data, "DRAFT-CL-X", AndesId, DteTypes.FacturaExenta, ("Subarriendo oficina 806 sin amoblar, enero 2027", 1, 650_000m));

        var (_, submission) = Issue(data, exempt);

        var document = Body(submission.File.Content)["Documento"]!;
        Assert.Equal("FEX 13", exempt.InvoiceNumber);
        var totals = document["Encabezado"]!["Totales"]!.AsObject();
        Assert.Equal(["MontoExento", "MontoTotal"], totals.Select(t => t.Key));
        Assert.Equal((650_000L, 650_000L), ((long)totals["MontoExento"]!, (long)totals["MontoTotal"]!));
        Assert.Equal(1, (int)document["Detalles"]![0]!["IndicadorExento"]!);
    }

    [Fact]
    public void AFactura_NeedsTheBuyersRutGiroAndComuna()
    {
        var data = Chile();
        var customer = data.Customers.Single(c => c.Id == AndesId);
        customer.TaxNumber = "76215843-5";
        customer.EInvoicing!.ChileComuna = null;

        var issue = EInvoiceIssuer.Begin(data, Main1248(data))!;

        Assert.Contains(issue.Problems, p => p.Code == "ARGO-CL-RUT");
        Assert.Contains(issue.Problems, p => p.Code == "ARGO-CL-GIRO");
        Assert.Equal(1249, data.Settings.EInvoicing!.Chile!.Cafs[0].NextFolio);
        Assert.True(ChileRut.IsValid("77.482.915-6"));
        Assert.False(ChileRut.IsValid("77.482.915-7"));
    }

    [Fact]
    public void WhenTheCafsFoliosRunOut_TheNextCafIsUsed_AndWithNoneLeftNothingIsIssued()
    {
        var data = Chile();
        var chile = data.Settings.EInvoicing!.Chile!;
        chile.Cafs[0].NextFolio = 1401;
        var credentials = data.Settings.EInvoicing.Credentials;
        var caf = Encoding.Latin1.GetBytes(CafXml(DteTypes.Factura, 1401, 1600, new DateTime(2027, 1, 18)));
        Assert.Equal(ChileCafProblem.None, ChileCafFile.Add(chile, credentials, Rut, "FoliosSII331401.xml", caf));
        Assert.Equal(ChileCafProblem.AlreadyLoaded, ChileCafFile.Add(chile, credentials, Rut, "again.xml", caf));
        Assert.Equal(caf, credentials.ChileCafs!["33:1401-1600"]);

        var next = Main1248(data, "DRAFT-CL-1");
        Issue(data, next).Issue.Complete();
        Assert.Equal("FE 1401", next.InvoiceNumber);

        chile.Cafs.RemoveAt(chile.Cafs.Count - 1);
        var issue = EInvoiceIssuer.Begin(data, Main1248(data, "DRAFT-CL-2"))!;
        Assert.Equal("ARGO-CL-CAF", Assert.Single(issue.Problems).Code);
    }

    [Fact]
    public void FoliosOfAFactura_ExpireSixMonthsAfterTheSiiAuthorisedThem_ButABoletasDont()
    {
        var data = Chile();
        var chile = data.Settings.EInvoicing!.Chile!;

        Assert.Equal(new DateTime(2027, 4, 5), chile.Cafs[0].ExpiresOn);
        Assert.True(chile.Cafs[0].IsExpired(new DateTime(2027, 4, 5)));
        Assert.Null(chile.Cafs.Single(c => c.Type == DteTypes.Boleta).ExpiresOn);
        Assert.Null(ChileModule.NextCaf(chile, DteTypes.Factura, new DateTime(2027, 4, 5)));
    }

    [Fact]
    public async Task Sending_SignsDrawsTheTimbreAndSendsTheEnvio_ThenTheSiiAccepts()
    {
        var data = Chile();
        var invoice = Main1248(data);
        Issue(data, invoice).Issue.Complete();
        var fake = Sii().On(State, Processed(33, 1, 0, 0));

        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Sending, "231884760"), (record.Status, record.Chile!.TrackId));
        Assert.Equal(Png, record.Chile.Timbre);
        Assert.Single(record.Receipts, r => r.Kind == SimpleApiRoute.DteReceipt);
        var sign = Assert.Single(fake.To(Sign));
        Assert.Equal(SimpleApiKey, sign.Authorization);
        Assert.Equal("multipart/form-data", sign.ContentType);
        var input = FakeProvider.Input(sign.Body);
        Assert.Equal(("13567204-1", "sample-password"), ((string?)input["Certificado"]!["Rut"], (string?)input["Certificado"]!["Password"]));
        Assert.Contains("<TD>33</TD>", Encoding.Latin1.GetString(sign.Body));
        var envio = FakeProvider.Input(fake.To(Envelope).Single().Body);
        Assert.Equal(("77482915-6", "60803000-K", "2014-08-22", 80, 1),
            ((string?)envio["Caratula"]!["RutEmisor"], (string?)envio["Caratula"]!["RutReceptor"], (string?)envio["Caratula"]!["FechaResolucion"],
                (int)envio["Caratula"]!["NumeroResolucion"]!, (int)envio["Tipo"]!));
        Assert.Equal(1, (int)FakeProvider.Input(fake.To(Send).Single().Body)["Ambiente"]!);

        _scope.Clock.Advance(TimeSpan.FromMinutes(5));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, ChileSiiAnswer.Accepted), (record.Status, record.Chile.Answer));
        var asked = FakeProvider.Input(fake.To(State).Single().Body);
        Assert.Equal((231884760L, "77482915-6", false), ((long)asked["TrackId"]!, (string?)asked["RutEmpresa"], (bool)asked["ServidorBoletaREST"]!));
        Assert.Contains(data.EInvoiceOutbox!, i => i.FollowUp == SimpleApiRoute.BuyerFollowUp);
    }

    [Fact]
    public async Task AFailedEnvio_SendsTheSameSignedDteAgain()
    {
        var data = Chile();
        var invoice = Main1248(data);
        Issue(data, invoice).Issue.Complete();
        var fake = Signing().On(Send, "{\"ok\":false}", HttpStatusCode.ServiceUnavailable);

        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);
        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);

        var second = Sii();
        _scope.Clock.Advance(TimeSpan.FromHours(1));
        await new EInvoiceOutboxService(_scope.Clock, second.Client()).RunAsync(data);

        Assert.Empty(second.To(Sign));
        Assert.Equal("231884760", invoice.EInvoice.Chile!.TrackId);
    }

    [Fact]
    public async Task AnEnvioWithoutATrackId_IsRefusedEvenWhenSimpleApiSaysOk()
    {
        var data = Chile();
        var (_, submission) = Issue(data, Main1248(data));
        var fake = Sii(trackId: -999999);

        var result = await Route(data, EInvoiceCountry.Chile, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(SimpleApiMessages.Refused, result.Problems.Single().Meaning);
        Assert.Null(submission.Record.Chile!.TrackId);
    }

    [Theory]
    [InlineData(1, 0, 0, "EPR", EInvoiceStatus.Accepted, ChileSiiAnswer.Accepted)]
    [InlineData(1, 0, 1, "EPR", EInvoiceStatus.Accepted, ChileSiiAnswer.AcceptedWithReparos)]
    [InlineData(0, 1, 0, "EPR", EInvoiceStatus.Rejected, ChileSiiAnswer.Rejected)]
    [InlineData(0, 0, 0, "RFR", EInvoiceStatus.Rejected, ChileSiiAnswer.Rejected)]
    [InlineData(0, 0, 0, "SOK", EInvoiceStatus.Sending, ChileSiiAnswer.Received)]
    public void TheSiisAnswer_ToTheEnvio(long accepted, long rejected, long reparos, string state, EInvoiceStatus status, ChileSiiAnswer answer)
    {
        var data = Chile();
        var track = new ChileTrack { DteType = 33, Folio = 1249, TrackId = "231884760" };
        var route = new SimpleApiRoute(Core.EInvoicing.Routes.EInvoiceRouteContext.For(data, EInvoiceCountry.Chile, new FakeProvider().Client(), _scope.Clock));

        var result = route.FromEnvio(new EInvoiceRecord { Chile = track }, track, JsonNode.Parse(Processed(33, accepted, rejected, reparos, state))!.AsObject());

        Assert.Equal((status, answer, state), (result.Status, track.Answer, track.EnvioState));
    }

    [Fact]
    public async Task ARejectedDte_GoesAgainUnderTheSameFolio()
    {
        var data = Chile();
        var invoice = Main1248(data);
        Issue(data, invoice).Issue.Complete();
        var fake = Sii().On(State, Processed(33, 0, 1, 0));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);
        _scope.Clock.Advance(TimeSpan.FromMinutes(5));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);
        Assert.Equal(EInvoiceStatus.Rejected, invoice.EInvoice!.Status);

        var again = EInvoiceIssuer.Resubmit(data, invoice)!;

        Assert.False(again.Stopped);
        Assert.Equal(("FE 1249", 1249, 1250), (invoice.InvoiceNumber, invoice.EInvoice!.Chile!.Folio, data.Settings.EInvoicing!.Chile!.Cafs[0].NextFolio));
        Assert.Null(invoice.EInvoice.Chile.TrackId);
    }

    [Fact]
    public async Task TheBuyersClaim_InTheSiisRegistry_MarksTheFacturaRejectedByTheCustomer()
    {
        var data = Chile();
        var invoice = Main1248(data);
        Issue(data, invoice).Issue.Complete();
        var fake = Sii().On(State, Processed(33, 1, 0, 0))
            .On(Events, new JsonArray(new JsonObject
            {
                ["codEvento"] = "RCD", ["descripcionEvento"] = "Reclamo al contenido del documento", ["rutResponsable"] = "76215843-4", ["fechaEvento"] = "2027-01-22 18:02:00"
            }).ToJsonString());
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);
        _scope.Clock.Advance(TimeSpan.FromMinutes(5));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        _scope.Clock.Advance(TimeSpan.FromHours(7));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.RejectedByCustomer, record.Status);
        Assert.Equal("RCD", Assert.Single(record.Chile!.BuyerEvents).Code);
        Assert.Contains(record.History, h => h.Text == SimpleApiMessages.BuyerClaimed);
        var asked = FakeProvider.Input(fake.To(Events).First().Body);
        Assert.Equal((33, 1249), ((int)asked["Tipo"]!, (int)asked["Folio"]!));
    }

    [Fact]
    public void TheBuyersAcceptance_IsReadOnce()
    {
        var track = new ChileTrack { DteType = 33, Folio = 1246 };
        var events = new JsonArray(new JsonObject { ["codEvento"] = "ERM", ["fechaEvento"] = "2027-01-18 08:55:00", ["rutResponsable"] = "96873520-9" });

        Assert.Equal(1, SimpleApiRoute.AddEvents(track, events));
        Assert.Equal(0, SimpleApiRoute.AddEvents(track, events));
        Assert.True(track.IsAcceptedByBuyer);
    }

    [Fact]
    public async Task TestingTheConnection_ReadsThePlan_AndSaysWhenTheKeyIsRefused()
    {
        var data = Chile();
        var fake = new FakeProvider().On("GET /api/v1/Suscripcion/status",
            new JsonArray(new JsonObject { ["servicio"] = "DTE", ["uso"] = 12, ["maximo"] = 500 }).ToJsonString());

        var result = await Route(data, EInvoiceCountry.Chile, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, SimpleApiMessages.Connected, "DTE 500"), (result.Ok, result.Summary, result.PlanName));
        var refused = await Route(data, EInvoiceCountry.Chile, new FakeProvider().On("GET /api/v1/Suscripcion/status", "{}", HttpStatusCode.Unauthorized), _scope.Clock)
            .TestConnectionAsync(CancellationToken.None);
        Assert.Equal((false, SimpleApiMessages.KeyRefused), (refused.Ok, refused.Summary));
    }

    [Fact]
    public void OnlyAPicture_IsKeptAsTheTimbre()
    {
        Assert.True(SimpleApiRoute.IsPicture(Png));
        Assert.False(SimpleApiRoute.IsPicture(Encoding.ASCII.GetBytes("<TED version=\"1.0\"><DD>")));
    }

    [Fact]
    public void ADteInAnotherCurrency_IsRefused_AndTakesNoFolio()
    {
        var data = Chile();
        var invoice = Main1248(data);
        invoice.OriginalCurrency = "USD";

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.Contains(issue.Problems, p => p.Code == "ARGO-CL-CURRENCY");
        Assert.Equal(1249, data.Settings.EInvoicing!.Chile!.Cafs[0].NextFolio);
    }

    [Fact]
    public void ALineThatComesToAFractionOfAPeso_IsRefused_NamingTheLine()
    {
        var data = Chile();
        var invoice = ChileSale(data, "DRAFT-CL-2", AndesId, DteTypes.Factura, ("Horas de soporte", 2.5m, 333m), ("Horas de desarrollo", 2.5m, 333m), ("Licencia anual", 1, 90_000m));

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        var lines = issue.Problems.Where(p => p.Code == "ARGO-CL-PESOS").ToList();
        Assert.Equal([("1", 0), ("2", 1)], lines.Select(p => (p.Values![0], p.Field!.LineIndex!.Value)));
        Assert.All(lines, p => Assert.Equal((2, ChileModule.PesosText, ChileModule.PesosStep), (p.Values!.Length, p.Meaning, p.WhatToDo.Single())));
    }

    [Fact]
    public void ThePrintedCopy_ShowsTheDtesOwnAmounts_WithAnExemptLineApart()
    {
        var data = Chile();
        var invoice = Main1248(data);
        invoice.LineItems[1].TaxCodeId = "CL:exempt";
        invoice.LineItems[1].TaxRate = 0;
        (invoice.TaxAmount, invoice.Total) = (541_500m, 3_871_500m);
        Issue(data, invoice).Issue.Complete();

        var printout = ChileanPrintout.For(data, invoice);

        Assert.Equal((2_850_000m, 480_000m, 541_500m, 3_871_500m), (printout.Neto, printout.Exento, printout.Iva, printout.Total));
        Assert.Equal([2_850_000m, 480_000m], printout.Lines.Select(l => l.Amount));
    }

    [Fact]
    public async Task ADteTheSiiAlreadyHas_FromATryWhoseAnswerWasLost_StandsWhenItMatches()
    {
        var data = Chile();
        var invoice = Main1248(data);
        Issue(data, invoice).Issue.Complete();
        var fake = Sii()
            .On(State, new JsonObject { ["estado"] = "RPT", ["glosa"] = "Envío rechazado - Repetido" }.ToJsonString())
            .On(DteState, new JsonObject { ["estado"] = "DOK", ["glosa"] = "Documento Recibido por el SII. Datos Coinciden con los Registrados" }.ToJsonString());
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        _scope.Clock.Advance(TimeSpan.FromMinutes(5));
        await new EInvoiceOutboxService(_scope.Clock, fake.Client()).RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Accepted, ChileSiiAnswer.Accepted), (record.Status, record.Chile!.Answer));
        Assert.Contains(record.History, h => h.Text == SimpleApiMessages.AcceptedEarlier);
        var asked = FakeProvider.Input(fake.To(DteState).Single().Body);
        Assert.Equal((33, 1249, 3_962_700L, "2027-01-20", "76215843-4", "77482915-6"),
            ((int)asked["Tipo"]!, (int)asked["Folio"]!, (long)asked["Total"]!, (string?)asked["FechaDTE"], (string?)asked["RutReceptor"], (string?)asked["RutEmpresa"]));
    }

    [Fact]
    public async Task ADteTheSiiAlreadyHas_ForAnotherSale_StaysRejected()
    {
        var data = Chile();
        var (_, submission) = Issue(data, Main1248(data));
        submission.Record.Chile!.TrackId = "231884760";
        var fake = new FakeProvider()
            .On(State, new JsonObject { ["estado"] = "RPT", ["glosa"] = "Envío rechazado - Repetido" }.ToJsonString())
            .On(DteState, new JsonObject { ["estado"] = "DNK", ["glosa"] = "Documento Recibido por el SII. Datos No Coinciden con los Registrados" }.ToJsonString());

        var result = await Route(data, EInvoiceCountry.Chile, fake, _scope.Clock).PollAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Rejected, ChileSiiAnswer.Rejected), (result.Status, submission.Record.Chile.Answer));
    }
}
