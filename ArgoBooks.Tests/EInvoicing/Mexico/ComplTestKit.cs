using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>One call the fake Facturapi received.</summary>
internal sealed record ComplCall(string Method, string PathAndQuery, string Body);

/// <summary>Stands in for Facturapi's API, answering each method and path with the shapes its API reference documents. Each answers in turn and keeps repeating its last.</summary>
internal sealed class ComplFakeFacturapi : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<HttpResponseMessage>>> _answers = [];

    public List<ComplCall> Calls { get; } = [];

    /// <summary>Sets the answers a call gives, keyed by method and path without the query, such as "POST /v2/invoices".</summary>
    public void On(string key, params (HttpStatusCode Status, string Body)[] answers) =>
        _answers[key] = new Queue<Func<HttpResponseMessage>>(answers.Select(a => (Func<HttpResponseMessage>)(() => Answer(a.Status, a.Body))));

    public void Fail(string key) => _answers[key] = new Queue<Func<HttpResponseMessage>>([() => throw new HttpRequestException("Connection refused")]);

    public IEnumerable<ComplCall> To(string key) => Calls.Where(c => Key(c.Method, c.PathAndQuery) == key);

    private static string Key(string method, string pathAndQuery) => method + " " + pathAndQuery.Split('?')[0];

    private static HttpResponseMessage Answer(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, body.StartsWith('<') ? "application/xml" : "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var call = new ComplCall(request.Method.Method, request.RequestUri!.PathAndQuery, body);
        Calls.Add(call);
        if (!_answers.TryGetValue(Key(call.Method, call.PathAndQuery), out var queue) || queue.Count == 0)
            return Answer(HttpStatusCode.NotFound, """{"ok":false,"message":"Not found","status":404,"code":"not_found"}""");
        return (queue.Count > 1 ? queue.Dequeue() : queue.Peek())();
    }
}

internal static class ComplTestKit
{
    public const string CompanyRfc = "EKU9003173C9";
    public const string CustomerRfc = "XIA190128J61";
    public const string InvoiceUuid = "C81D2E6F-4A93-4B7C-8E05-91F3A6D2B7E4";
    public const string SecondUuid = "5F3A9C21-7B4D-4E8A-9C61-2D7E8F1A4B30";
    public const string ComplementUuid = "8A2F7C10-3D6E-4B91-A5C2-7E0F9D4B1A63";
    public const string ComplementId = "fapi_complement_0001";

    /// <summary>A Mexican company with CFDIs on in test mode, a made-up Facturapi test key and one customer with its SAT details.</summary>
    public static CompanyData Company()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        var data = new CompanyData();
        data.Settings.Company.Country = "Mexico";
        var settings = data.Settings.EInvoicing ??= new EInvoicingSettings();
        var mexico = settings.Ensure(EInvoiceCountry.Mexico);
        mexico.Enabled = true;
        mexico.Environment = EInvoiceEnvironment.Test;
        settings.Credentials.FacturapiKey = "sk_test_madeUpKeyForTests0001";
        data.Customers.Add(new Customer
        {
            Id = "CUS-MX",
            Name = "Xenon Industrial Articles",
            TaxNumber = CustomerRfc,
            EInvoicing = new CustomerEInvoiceDetails { MexicoRegimenFiscal = "601", MexicoPostalCode = "76343" }
        });
        return data;
    }

    /// <summary>
    /// A stamped PPD invoice: Facturapi's payment receipt guide's figures, a total of 345.60 with 297.93 under IVA at 16%.
    /// </summary>
    public static Invoice StampedInvoice(CompanyData data, string id = "INV-MX-1", string number = "A-0042", string uuid = InvoiceUuid,
        decimal subtotal = 297.93m, decimal tax = 47.67m, string method = SatCatalogs.PaidLater)
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = number,
            CustomerId = "CUS-MX",
            IssueDate = new DateTime(2027, 2, 20),
            DueDate = new DateTime(2027, 3, 20),
            OriginalCurrency = "MXN",
            Subtotal = subtotal,
            TaxAmount = tax,
            Total = subtotal + tax,
            Balance = subtotal + tax,
            Status = InvoiceStatus.Sent,
            EInvoiceDetails = new InvoiceEInvoiceDetails { MexicoMetodoPago = method, MexicoFormaPago = SatCatalogs.NotYetKnown, MexicoUsoCfdi = "G03" },
            EInvoice = new EInvoiceRecord
            {
                Country = EInvoiceCountry.Mexico,
                Format = EInvoiceFormat.Cfdi40,
                Route = EInvoiceRouteKind.Provider,
                Environment = EInvoiceEnvironment.Test,
                Status = EInvoiceStatus.Accepted,
                Ids = new EInvoiceIdentifiers { Uuid = uuid, FacturapiId = "fapi_" + id },
                Receipts = [new EInvoiceReceipt { Kind = CfdiComplement.ReceiptKind, FileName = uuid + ".xml", Content = Encoding.UTF8.GetBytes(Xml(subtotal, tax, uuid)) }]
            }
        };
        invoice.EInvoice.Log(new DateTime(2027, 2, 20, 10, 0, 0), FacturapiMessages.Stamped);
        data.Invoices.Add(invoice);
        return invoice;
    }

    public static Payment Pay(CompanyData data, Invoice invoice, decimal amount, DateTime date, string id, PaymentMethod method = PaymentMethod.BankTransfer,
        string? reference = null, string? groupId = null)
    {
        var payment = new Payment
        {
            Id = id,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            Date = date,
            Amount = amount,
            PaymentMethod = method,
            ReferenceNumber = reference,
            OriginalCurrency = invoice.OriginalCurrency,
            GroupId = groupId
        };
        data.Payments.Add(payment);
        return payment;
    }

    /// <summary>The stamped CFDI 4.0 XML Facturapi returns, cut to what a payment complement reads back from it.</summary>
    public static string Xml(decimal subtotal, decimal tax, string uuid) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"""
        <?xml version="1.0" encoding="utf-8"?>
        <cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" xmlns:tfd="http://www.sat.gob.mx/TimbreFiscalDigital" Version="4.0" Serie="A" Folio="42"
          Fecha="2027-02-20T10:00:00" SubTotal="{subtotal:0.00}" Moneda="MXN" Total="{subtotal + tax:0.00}" TipoDeComprobante="I" Exportacion="01" MetodoPago="PPD" FormaPago="99" LugarExpedicion="26015">
          <cfdi:Emisor Rfc="{CompanyRfc}" Nombre="ESCUELA KEMPER URGATE" RegimenFiscal="601" />
          <cfdi:Receptor Rfc="{CustomerRfc}" Nombre="XENON INDUSTRIAL ARTICLES" DomicilioFiscalReceptor="76343" RegimenFiscalReceptor="601" UsoCFDI="G03" />
          <cfdi:Conceptos>
            <cfdi:Concepto ClaveProdServ="43211503" Cantidad="1" ClaveUnidad="H87" Descripcion="Laptop" ValorUnitario="{subtotal:0.00}" Importe="{subtotal:0.00}" ObjetoImp="02">
              <cfdi:Impuestos>
                <cfdi:Traslados>
                  <cfdi:Traslado Base="{subtotal:0.00}" Impuesto="002" TipoFactor="Tasa" TasaOCuota="0.160000" Importe="{tax:0.00}" />
                </cfdi:Traslados>
              </cfdi:Impuestos>
            </cfdi:Concepto>
          </cfdi:Conceptos>
          <cfdi:Impuestos TotalImpuestosTrasladados="{tax:0.00}">
            <cfdi:Traslados><cfdi:Traslado Base="{subtotal:0.00}" Impuesto="002" TipoFactor="Tasa" TasaOCuota="0.160000" Importe="{tax:0.00}" /></cfdi:Traslados>
          </cfdi:Impuestos>
          <cfdi:Complemento><tfd:TimbreFiscalDigital Version="1.1" UUID="{uuid}" FechaTimbrado="2027-02-20T10:00:03" RfcProvCertif="SPR190613I52" NoCertificadoSAT="30001000000500003456" /></cfdi:Complemento>
        </cfdi:Comprobante>
        """);

    /// <summary>The complement's Invoice object in the shape Facturapi's API reference gives it.</summary>
    public static string Cfdi(string status, string id = ComplementId, string? uuid = ComplementUuid, string cancellation = "none") => $$"""
        {"id":"{{id}}","livemode":false,"status":"{{status}}","cancellation_status":"{{cancellation}}","type":"P","uuid":{{(uuid == null ? "null" : $"\"{uuid}\"")}},
         "total":0,"verification_url":"https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx?id={{uuid}}&re={{CompanyRfc}}&rr={{CustomerRfc}}&tt=0&fe=Xk9fQw==",
         "stamp":{"date":"2027-03-10T03:00:05","sat_cert_number":"30001000000500003456","sat_signature":"c2F0","signature":"Y2Zk"}
        }
        """;

    public const string StampedComplementXml = """<?xml version="1.0" encoding="utf-8"?><cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" Version="4.0" TipoDeComprobante="P" Total="0" />""";

    /// <summary>The payment node of a complement body.</summary>
    public static JsonObject PaymentNode(byte[] body) => (JsonObject)JsonNode.Parse(body)!["complements"]![0]!["data"]![0]!;

    public static JsonObject Related(byte[] body, int index = 0) => (JsonObject)PaymentNode(body)["related_documents"]![index]!;
}
