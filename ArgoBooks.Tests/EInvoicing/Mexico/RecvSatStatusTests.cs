using System.Net;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The SAT's ConsultaCFDIService, answered from the responses its documentation describes; the real service is never called.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class RecvSatStatusTests : IDisposable
{
    private const string FibraExpression =
        "https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx?id=9B2E4C71-3A5F-4D8E-B1C6-7F0A2E9D5C43&re=FOC120115LM2&rr=EKU9003173C9&tt=1682.0&fe=rH8/bw==";

    private static readonly DateTime Now = new(2027, 1, 4, 15, 30, 0, DateTimeKind.Utc);

    private readonly EInvoicingScope _scope = new();
    private readonly bool _receivedWasOn = EInvoicingRelease.MexicoReceived;

    public RecvSatStatusTests()
    {
        EInvoicingRelease.MexicoReceived = true;
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
    }

    public void Dispose()
    {
        EInvoicingRelease.MexicoReceived = _receivedWasOn;
        _scope.Dispose();
    }

    private static Task<CfdiSatStatus?> Ask(RecvFakeSat sat) =>
        new SatStatusClient(new HttpClient(sat), new FixedClock(Now)).CheckAsync(FibraExpression);

    [Fact]
    public void TheExpression_IsTheQrCodesData()
    {
        Assert.Equal(FibraExpression, SatStatusClient.Expression(CfdiReader.Facts(RecvKit.File(RecvKit.FibraFile))!));
        Assert.Null(SatStatusClient.Expression(CfdiReader.Facts(RecvKit.Cfdi("I", null))!));
    }

    [Theory]
    [InlineData("1682.00", "1682.0")]
    [InlineData("9533.33", "9533.33")]
    [InlineData("1000.10", "1000.1")]
    [InlineData("0", "0.0")]
    [InlineData("1234.567891", "1234.567891")]
    public void TheTotal_DropsTheZerosThatAddNothing(string total, string expected) =>
        Assert.Equal(expected, SatStatusClient.Total(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public async Task TheRequest_IsTheSoapCallTheWsdlDescribes()
    {
        var sat = RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Found, "Vigente", "Cancelable con aceptación"));

        await Ask(sat);

        var (request, body) = Assert.Single(sat.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(SatStatusClient.Address, request.RequestUri!.ToString());
        Assert.Equal("\"http://tempuri.org/IConsultaCFDIService/Consulta\"", Assert.Single(request.Headers.GetValues("SOAPAction")));
        Assert.Equal(("text/xml", "utf-8"), (request.Content!.Headers.ContentType!.MediaType, request.Content.Headers.ContentType.CharSet));
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/", service = "http://tempuri.org/";
        var envelope = XDocument.Parse(body).Root!;
        Assert.Equal(soap + "Envelope", envelope.Name);
        var consulta = Assert.Single(envelope.Element(soap + "Body")!.Elements());
        Assert.Equal(service + "Consulta", consulta.Name);
        Assert.Equal(FibraExpression, consulta.Element(service + "expresionImpresa")!.Value);
        Assert.Contains("&amp;re=FOC120115LM2&amp;rr=EKU9003173C9&amp;tt=1682.0&amp;fe=rH8/bw==<", body);
    }

    [Fact]
    public async Task AValidCfdi_IsCurrent_AndSaysHowItCanBeCancelled()
    {
        var status = await Ask(RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Found, "Vigente", "Cancelable con aceptación")));

        Assert.Equal((CfdiSatState.Current, (CfdiCancellable?)CfdiCancellable.WithAcceptance, (CfdiCancellationStage?)null, false, Now),
            (status!.State, status.Cancellable, status.Cancellation, status.IssuerListed, status.CheckedAt));
        Assert.Empty(SatStatusMessages.WarningsFor(status));
    }

    [Theory]
    [InlineData("Vigente", "No cancelable", null, CfdiSatState.Current, CfdiCancellable.No, null)]
    [InlineData("Vigente", "Cancelable sin aceptación", null, CfdiSatState.Current, CfdiCancellable.WithoutAcceptance, null)]
    [InlineData("Vigente", "Cancelable con aceptación", "En espera de aceptación", CfdiSatState.Current, CfdiCancellable.WithAcceptance, CfdiCancellationStage.WaitingForAcceptance)]
    [InlineData("Vigente", "Cancelable con aceptación", "En proceso", CfdiSatState.Current, CfdiCancellable.WithAcceptance, CfdiCancellationStage.WaitingForAcceptance)]
    [InlineData("Vigente", "Cancelable con aceptación", "Solicitud rechazada", CfdiSatState.Current, CfdiCancellable.WithAcceptance, CfdiCancellationStage.Refused)]
    [InlineData("Cancelado", "Cancelable sin aceptación", "Cancelado sin aceptación", CfdiSatState.Cancelled, CfdiCancellable.WithoutAcceptance, CfdiCancellationStage.CancelledWithoutAcceptance)]
    [InlineData("Cancelado", "Cancelable con aceptación", "Cancelado con aceptación", CfdiSatState.Cancelled, CfdiCancellable.WithAcceptance, CfdiCancellationStage.CancelledWithAcceptance)]
    [InlineData("Cancelado", "Cancelable con aceptación", "Cancelado plazo vencido", CfdiSatState.Cancelled, CfdiCancellable.WithAcceptance, CfdiCancellationStage.CancelledAfterDeadline)]
    public async Task EachStateOfTheCancellationScheme_IsRead(string state, string cancellable, string? stage,
        CfdiSatState expectedState, CfdiCancellable expectedCancellable, CfdiCancellationStage? expectedStage)
    {
        var status = await Ask(RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Found, state, cancellable, stage)));

        Assert.Equal((expectedState, (CfdiCancellable?)expectedCancellable, expectedStage), (status!.State, status.Cancellable, status.Cancellation));
    }

    [Fact]
    public async Task ACancelledCfdi_AndAListedIssuer_AreWarnedAbout()
    {
        var status = await Ask(RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Found, "Cancelado", "Cancelable sin aceptación", "Cancelado sin aceptación", efos: "100")));

        Assert.True(status!.IssuerListed);
        Assert.Equal([SatStatusMessages.IssuerListedWarning, SatStatusMessages.CancelledWarning], SatStatusMessages.WarningsFor(status));
    }

    [Fact]
    public async Task TheRejectionMessages_AreNotFoundAndUnreadable()
    {
        var missing = await Ask(RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.NotFound, "No Encontrado")));
        var unreadable = await Ask(RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Unreadable, "No Encontrado")));

        Assert.Equal(CfdiSatState.NotFound, missing!.State);
        Assert.Equal([SatStatusMessages.NotFoundWarning], SatStatusMessages.WarningsFor(missing));
        Assert.Equal(CfdiSatState.Unreadable, unreadable!.State);
    }

    [Fact]
    public async Task NoAnswer_IsNull()
    {
        Assert.Null(await Ask(new RecvFakeSat(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))));
        Assert.Null(await Ask(new RecvFakeSat(_ => throw new HttpRequestException("No route to host"))));
        Assert.Null(await Ask(new RecvFakeSat(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Mantenimiento</html>", Encoding.UTF8, "text/html") })));
        Assert.Null(await Ask(new RecvFakeSat(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Mantenimiento", Encoding.UTF8, "text/plain") })));
    }

    [Fact]
    public async Task CheckStatus_KeepsTheAnswerOnTheIncomingInvoice()
    {
        var data = RecvKit.Company();
        IncomingEInvoices.AddFiles(data, [(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))], RecvKit.ReceivedAt);
        var item = data.IncomingEInvoices!.Single();
        var sat = RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Found, "Vigente", "Cancelable con aceptación"));

        var status = await MexicoIncoming.CheckStatusAsync(data, item, new HttpClient(sat), new FixedClock(Now));

        Assert.Same(status, item.SatStatus);
        Assert.Equal((CfdiSatState.Current, Now), (item.SatStatus!.State, item.SatStatus.CheckedAt));
        Assert.Single(sat.Requests);
    }

    [Fact]
    public async Task WhileStampingIsOff_TheSatIsNeverAsked()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, false);
        var data = RecvKit.Company();
        IncomingEInvoices.AddFiles(data, [(RecvKit.FibraFile, RecvKit.File(RecvKit.FibraFile))], RecvKit.ReceivedAt);
        var item = data.IncomingEInvoices!.Single();
        var sat = RecvFakeSat.Answering(RecvFakeSat.Acuse(RecvFakeSat.Found, "Vigente"));

        Assert.False(MexicoIncoming.CanCheckStatus(item));
        Assert.Null(await MexicoIncoming.CheckStatusAsync(data, item, new HttpClient(sat)));
        Assert.Empty(sat.Requests);
        Assert.Null(item.SatStatus);
    }

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }
}
