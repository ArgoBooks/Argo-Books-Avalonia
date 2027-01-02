using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>A Mexican business receiving its suppliers' CFDI files: the SAT's test RFC as its own, and the saved CFDI fixtures.</summary>
internal static class RecvKit
{
    public const string CompanyRfc = "EKU9003173C9";
    public const string FibraRfc = "FOC120115LM2";
    public const string FibraUuid = "9B2E4C71-3A5F-4D8E-B1C6-7F0A2E9D5C43";
    public const string FibraFile = "cfdi40-fibra-occidente.xml";

    public static readonly DateTime ReceivedAt = new(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);

    private static readonly Lazy<SalesTaxRulesService> Service = new(() => SalesTaxTestRules.Service("MX"));

    public static SalesTaxRulesService Rules => Service.Value;

    public static byte[] File(string name) => System.IO.File.ReadAllBytes(EInvoiceTestData.Fixture("Mexico", name));

    /// <summary>A company in Mexico registered with the SAT under <paramref name="rfc"/>, with no e-invoicing set up.</summary>
    public static CompanyData Company(string? rfc = CompanyRfc)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Mexico";
        data.Settings.Company.Name = "Escuela Kemper Urgate";
        data.Settings.Localization.Currency = "MXN";
        if (rfc != null)
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "MX", AgencyId = "mx-sat", IsHome = true, Number = rfc });
        return data;
    }

    /// <summary>A small CFDI 4.0 of the given type, stamped when <paramref name="uuid"/> is given.</summary>
    public static byte[] Cfdi(string type, string? uuid, string receiver = CompanyRfc, string total = "500.00", string complement = "")
    {
        var stamp = uuid == null
            ? string.Empty
            : $"""<tfd:TimbreFiscalDigital Version="1.1" UUID="{uuid}" FechaTimbrado="2027-01-15T10:00:30" RfcProvCertif="SPR190613I52" SelloCFD="QUJD" NoCertificadoSAT="30001000000500003456" SelloSAT="QUJD"/>""";
        var taxes = type == "I"
            ? """<cfdi:Impuestos><cfdi:Traslados><cfdi:Traslado Base="431.03" Impuesto="002" TipoFactor="Tasa" TasaOCuota="0.160000" Importe="68.97"/></cfdi:Traslados></cfdi:Impuestos>"""
            : string.Empty;
        var concept = type == "I"
            ? $"""<cfdi:Concepto ClaveProdServ="78101800" Cantidad="1" ClaveUnidad="E48" Descripcion="Flete local" ValorUnitario="431.03" Importe="431.03" ObjetoImp="02">{taxes}</cfdi:Concepto>"""
            : """<cfdi:Concepto ClaveProdServ="84111505" Cantidad="1" ClaveUnidad="ACT" Descripcion="Concepto" ValorUnitario="0" Importe="0" ObjetoImp="01"/>""";
        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" xmlns:tfd="http://www.sat.gob.mx/TimbreFiscalDigital" Version="4.0" Folio="77" Fecha="2027-01-15T10:00:00" Sello="U2VsbG9EZVBydWViYQ==" SubTotal="{(type == "I" ? "431.03" : "0")}" Moneda="{(type == "I" ? "MXN" : "XXX")}" Total="{(type == "I" ? total : "0")}" TipoDeComprobante="{type}" Exportacion="01" LugarExpedicion="44100">
              <cfdi:Emisor Rfc="TRA0911104G6" Nombre="Transportes Ruta Sur" RegimenFiscal="601"/>
              <cfdi:Receptor Rfc="{receiver}" Nombre="ESCUELA KEMPER URGATE" DomicilioFiscalReceptor="26015" RegimenFiscalReceptor="601" UsoCFDI="G03"/>
              <cfdi:Conceptos>{concept}</cfdi:Conceptos>
              {taxes}
              <cfdi:Complemento>{complement}{stamp}</cfdi:Complemento>
            </cfdi:Comprobante>
            """;
        return Encoding.UTF8.GetBytes(xml);
    }
}

/// <summary>Stands in for the SAT's ConsultaCFDIService: answers each request the way a test says and keeps what it was sent.</summary>
internal sealed class RecvFakeSat(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request, request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
        return answer(request);
    }

    public static RecvFakeSat Answering(string acuse) =>
        new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(acuse, Encoding.UTF8, "text/xml") });

    /// <summary>A ConsultaResponse in the shape the service's WSDL gives, with the Acuse fields in its data contract namespace.</summary>
    public static string Acuse(string code, string state, string? cancellable = null, string? stage = null, string efos = "200")
    {
        static string Field(string name, string? value) => value == null ? $"<a:{name} i:nil=\"true\"/>" : $"<a:{name}>{value}</a:{name}>";
        return $"""
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
              <s:Body>
                <ConsultaResponse xmlns="http://tempuri.org/">
                  <ConsultaResult xmlns:a="http://schemas.datacontract.org/2004/07/Sat.Cfdi.Negocio.ConsultaCfdi.Servicio" xmlns:i="http://www.w3.org/2001/XMLSchema-instance">
                    {Field("CodigoEstatus", code)}
                    {Field("EsCancelable", cancellable)}
                    {Field("Estado", state)}
                    {Field("EstatusCancelacion", stage)}
                    {Field("ValidacionEFOS", efos)}
                  </ConsultaResult>
                </ConsultaResponse>
              </s:Body>
            </s:Envelope>
            """;
    }

    // The codes are the messages of section 3 of the service's documentation, word for word.
    public const string Found = "S Comprobante obtenido satisfactoriamente.";
    public const string NotFound = "N 602: Comprobante no encontrado.";
    public const string Unreadable = "N 601: La expresión impresa proporcionada no es válida.";
}
