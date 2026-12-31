using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>What the SAT holds for a CFDI.</summary>
public enum CfdiSatState
{
    /// <summary>Vigente: a valid CFDI.</summary>
    Current,

    /// <summary>Cancelado: the issuer cancelled it.</summary>
    Cancelled,

    /// <summary>The SAT has no CFDI with this folio fiscal (N 602).</summary>
    NotFound,

    /// <summary>The SAT could not read the details it was asked about (N 601).</summary>
    Unreadable
}

/// <summary>Whether the issuer can still cancel a CFDI, and whether the receiver has to agree (EsCancelable).</summary>
public enum CfdiCancellable
{
    /// <summary>No cancelable: another valid CFDI relates to it.</summary>
    No,
    WithoutAcceptance,
    WithAcceptance
}

/// <summary>Where a request to cancel a CFDI stands (EstatusCancelacion).</summary>
public enum CfdiCancellationStage
{
    /// <summary>En proceso: waiting for the receiver to accept or reject it.</summary>
    WaitingForAcceptance,

    /// <summary>Solicitud rechazada: the receiver said no, so the CFDI stays valid.</summary>
    Refused,

    CancelledWithAcceptance,
    CancelledWithoutAcceptance,

    /// <summary>Plazo vencido: the receiver said nothing in time, which counts as yes.</summary>
    CancelledAfterDeadline
}

/// <summary>The SAT's answer about one received CFDI, kept on the incoming invoice.</summary>
public sealed class CfdiSatStatus
{
    [JsonPropertyName("checkedAt")]
    public DateTime CheckedAt { get; set; }

    [JsonPropertyName("state")]
    public CfdiSatState State { get; set; }

    [JsonPropertyName("cancellable")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CfdiCancellable? Cancellable { get; set; }

    [JsonPropertyName("cancellation")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CfdiCancellationStage? Cancellation { get; set; }

    /// <summary>True when the SAT lists the issuer among businesses that invoice simulated operations (ValidacionEFOS 100, CFF article 69-B).</summary>
    [JsonPropertyName("issuerListed")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IssuerListed { get; set; }
}

/// <summary>
/// Asks the SAT's public ConsultaCFDIService whether a CFDI is current or cancelled, whether it can be cancelled and where a cancellation stands,
/// as the SAT's "Documentación del Servicio de Consulta de CFDI" version 1.3 describes it.
/// </summary>
public sealed class SatStatusClient(HttpClient http, TimeProvider? clock = null)
{
    public const string Address = "https://consultaqr.facturaelectronica.sat.gob.mx/ConsultaCFDIService.svc";
    public const string SoapAction = "http://tempuri.org/IConsultaCFDIService/Consulta";

    /// <summary>The public verification page the expression starts with, from Anexo 20 section I.D.</summary>
    public const string VerifyAddress = "https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx";

    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Service = "http://tempuri.org/";

    /// <summary>
    /// The CFDI's "expresión impresa", the data of its QR code in Anexo 20's order: folio fiscal, issuer and receiver RFC, total and the last eight characters of the seal.
    /// Null for a file without a stamp.
    /// </summary>
    public static string? Expression(CfdiFacts facts) =>
        facts.Uuid == null || facts.IssuerRfc.Length == 0 || facts.ReceiverRfc.Length == 0
            ? null
            : $"{VerifyAddress}?id={facts.Uuid}&re={facts.IssuerRfc}&rr={facts.ReceiverRfc}&tt={Total(facts.Total)}&fe={facts.SealTail}";

    /// <summary>The total without the zeros that add nothing, keeping one decimal, such as 1682.0 or 9533.33.</summary>
    public static string Total(decimal total)
    {
        var text = Math.Round(total, 6, MidpointRounding.AwayFromZero).ToString("0.000000", CultureInfo.InvariantCulture).TrimEnd('0');
        return text.EndsWith('.') ? text + "0" : text;
    }

    /// <summary>Asks the SAT about the CFDI; null when the SAT could not be reached or gave no answer Argo can read.</summary>
    public async Task<CfdiSatStatus?> CheckAsync(string expression, CancellationToken cancellationToken = default)
    {
        var envelope = new XDocument(new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "soapenv", Soap),
            new XAttribute(XNamespace.Xmlns + "tem", Service),
            new XElement(Soap + "Header"),
            new XElement(Soap + "Body", new XElement(Service + "Consulta", new XElement(Service + "expresionImpresa", expression)))));
        using var request = new HttpRequestMessage(HttpMethod.Post, Address) { Content = new ByteArrayContent(EInvoiceXml.Save(envelope)) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/xml") { CharSet = Encoding.UTF8.WebName };
        request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{SoapAction}\"");

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return null;
            return Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken), (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Reads the service's Acuse: CodigoEstatus, Estado, EsCancelable, EstatusCancelacion and ValidacionEFOS.</summary>
    public static CfdiSatStatus? Parse(byte[] response, DateTime checkedAt)
    {
        XElement? result;
        try
        {
            result = EInvoiceXml.Load(response).Descendants().FirstOrDefault(e => e.Name.LocalName == "ConsultaResult");
        }
        catch (XmlException)
        {
            return null;
        }
        if (result == null)
            return null;

        string Field(string name) => Plain(result.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value);
        var code = Field("CodigoEstatus");
        var state = Field("Estado");
        var cancellable = Field("EsCancelable");
        var stage = Field("EstatusCancelacion");
        return new CfdiSatStatus
        {
            CheckedAt = checkedAt,
            State = code.StartsWith('n') ? (code.Contains("601") ? CfdiSatState.Unreadable : CfdiSatState.NotFound)
                : state.Contains("cancelado") ? CfdiSatState.Cancelled
                : state.Contains("vigente") ? CfdiSatState.Current
                : state.Contains("no encontrado") ? CfdiSatState.NotFound
                : CfdiSatState.Unreadable,
            Cancellable = cancellable.Contains("no cancelable") ? CfdiCancellable.No
                : cancellable.Contains("sin aceptacion") ? CfdiCancellable.WithoutAcceptance
                : cancellable.Contains("con aceptacion") ? CfdiCancellable.WithAcceptance
                : null,
            Cancellation = stage.Contains("rechazad") ? CfdiCancellationStage.Refused
                : stage.Contains("vencido") ? CfdiCancellationStage.CancelledAfterDeadline
                : stage.Contains("proceso") || stage.Contains("espera") ? CfdiCancellationStage.WaitingForAcceptance
                : stage.Contains("sin aceptacion") ? CfdiCancellationStage.CancelledWithoutAcceptance
                : stage.Contains("con aceptacion") ? CfdiCancellationStage.CancelledWithAcceptance
                : null,
            IssuerListed = Field("ValidacionEFOS") == "100"
        };
    }

    // The SAT writes its states in Spanish with accents and varying capitals, such as "Cancelable con aceptación".
    private static string Plain(string? text)
    {
        var decomposed = (text ?? string.Empty).Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }
}
