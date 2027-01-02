using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>One call the fake Facturapi received.</summary>
internal sealed record FacturapiCall(HttpMethod Method, string Path, string Query, string? Authorization)
{
    public string Key => $"{Method} {Path}";
}

/// <summary>Stands in for Facturapi's API with the invoice and error shapes of its API reference and its cancellation and error guides; each path answers in turn, repeating the last.</summary>
internal sealed class CancelFakeFacturapi : HttpMessageHandler
{
    public const string InvoiceId = "58e93bd8e86eb318b019743d";
    public const string Uuid = "39c85a3f-275b-4341-b259-e8971d9f8a94";
    public const string ReplacementId = "6650f4bd2a8b5c001a9d3e71";
    public const string ReplacementUuid = "7d1c1f8e-5b3a-4e7c-9a42-2f0b6c9d8e15";
    public const string Acuse = "<?xml version=\"1.0\" encoding=\"utf-8\"?><Acuse Fecha=\"2027-03-14T10:00:00\" RfcEmisor=\"EKU9003173C9\"><Folios><UUID>39C85A3F-275B-4341-B259-E8971D9F8A94</UUID><EstatusUUID>201</EstatusUUID></Folios></Acuse>";

    private readonly Dictionary<string, Queue<(HttpStatusCode Status, string? Body)>> _answers = [];
    public List<FacturapiCall> Calls { get; } = [];
    public bool Down { get; set; }

    /// <summary>A stamped invoice as DELETE and GET /invoices/{id} return it.</summary>
    public static string Invoice(string status, string cancellation, string motive = "02") => $$"""
        {"id":"{{InvoiceId}}","created_at":"2027-03-01T17:20:00.000Z","livemode":false,"status":"{{status}}","cancellation_status":"{{cancellation}}",
         "cancellation":{"status":"{{cancellation}}","requested_at":"2027-03-14T10:00:00.000Z","motive":"{{motive}}"},
         "uuid":"{{Uuid}}","total":11600,"type":"I","series":"A","folio_number":41}
        """;

    public static string Error(int status, string code, string message) => $$"""
        {"ok":false,"message":"{{message}}","status":{{status}},"code":"{{code}}","path":null,
         "errors":[{"message":"{{message}}","code":"{{code}}","source":"facturapi"}]}
        """;

    public CancelFakeFacturapi()
    {
        On("DELETE /invoices/" + InvoiceId, Invoice("canceled", "accepted"));
        On("GET /invoices/" + InvoiceId, Invoice("canceled", "accepted"));
        On("GET /invoices/" + InvoiceId + "/cancellation_receipt/xml", Acuse);
    }

    public void On(string key, params string[] bodies) => On(key, bodies.Select(b => (HttpStatusCode.OK, (string?)b)).ToArray());

    public void On(string key, params (HttpStatusCode Status, string? Body)[] answers) => _answers[key] = new Queue<(HttpStatusCode, string?)>(answers);

    public IEnumerable<FacturapiCall> To(string key) => Calls.Where(c => c.Key == key);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var path = uri.AbsolutePath.StartsWith("/v2", StringComparison.Ordinal) ? uri.AbsolutePath[3..] : uri.AbsolutePath;
        Calls.Add(new FacturapiCall(request.Method, path, Uri.UnescapeDataString(uri.Query), request.Headers.Authorization?.ToString()));
        if (Down)
            throw new HttpRequestException("Connection refused");
        if (!_answers.TryGetValue($"{request.Method} {path}", out var queue) || queue.Count == 0)
            return Task.FromResult(Answer(HttpStatusCode.NotFound, Error(404, "not_found", "No se encontró el recurso.")));
        var (status, text) = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        return Task.FromResult(Answer(status, text));
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string? text)
    {
        var response = new HttpResponseMessage(status);
        if (text != null)
            response.Content = new StringContent(text, Encoding.UTF8, text.StartsWith('{') ? "application/json" : "application/xml");
        return response;
    }
}

/// <summary>A Mexican company whose invoice A-0041 Facturapi stamped in test mode, with the SAT's test RFC EKU9003173C9 and made-up customers.</summary>
internal static class MexicoCancelKit
{
    public const string SellerRfc = "EKU9003173C9";
    public const string CustomerRfc = "AAA010101AAA";
    public const string TestKey = "sk_test_cancelkit0000000000";
    public const string LiveKey = "sk_live_cancelkit0000000000";
    public static readonly DateTime StampedOn = new(2027, 3, 1);
    public static readonly DateTime Today = new(2027, 3, 14);

    public static CompanyData Company(string? key = TestKey, string sellerRfc = SellerRfc) => Mexican(new CompanyData(), key, sellerRfc);

    /// <summary>Makes the company Mexican, with Facturapi in test mode and the two customers.</summary>
    public static CompanyData Mexican(CompanyData data, string? key = TestKey, string sellerRfc = SellerRfc)
    {
        data.Settings.Company.Name = "Escuela Kemper Urgate";
        data.Settings.Company.Country = "Mexico";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "MX", AgencyId = "mx-sat", IsHome = true, Number = sellerRfc });
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Cliente Ficticio", CompanyName = "Cliente Ficticio S.A. de C.V.", TaxNumber = CustomerRfc, Email = "facturas@cliente.example" });
        data.Customers.Add(new Customer { Id = "CUS-GP", Name = "Público en general", TaxNumber = SatCatalogs.GeneralPublicRfc });

        var einvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        var settings = einvoicing.Ensure(EInvoiceCountry.Mexico);
        settings.Enabled = true;
        settings.Environment = EInvoiceEnvironment.Test;
        einvoicing.Credentials.FacturapiKey = key;
        return data;
    }

    /// <summary>Invoice A-0041 for MX$11,600, stamped by Facturapi and on the books as sent.</summary>
    public static Invoice Stamped(CompanyData data, string id = "INV-1", string number = "A-0041", string customer = "CUS-1", string facturapiId = CancelFakeFacturapi.InvoiceId,
        string uuid = CancelFakeFacturapi.Uuid)
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = number,
            CustomerId = customer,
            IssueDate = StampedOn,
            DueDate = StampedOn.AddDays(30),
            TaxRate = 16m,
            OriginalCurrency = "MXN",
            Status = InvoiceStatus.Sent,
            LineItems = [new LineItem { Description = "Consultoría", Quantity = 1, UnitPrice = 10000m }]
        };
        invoice.Subtotal = 10000m;
        invoice.TaxAmount = 1600m;
        invoice.Total = 11600m;
        invoice.Balance = invoice.Total;
        invoice.EInvoice = StampedRecord(facturapiId, uuid, StampedOn.AddHours(17));
        data.Invoices.Add(invoice);
        return invoice;
    }

    public static EInvoiceRecord StampedRecord(string facturapiId, string uuid, DateTime at)
    {
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Mexico, Format = EInvoiceFormat.Cfdi40, Route = EInvoiceRouteKind.Provider, Environment = EInvoiceEnvironment.Test,
            Status = EInvoiceStatus.Accepted, IssuedAt = at, SentAt = at, DecidedAt = at, FileName = "A-0041.json", File = "{}"u8.ToArray(),
            Ids = new EInvoiceIdentifiers { FacturapiId = facturapiId, Uuid = uuid }
        };
        record.Log(at, FacturapiMessages.Stamped);
        return record;
    }

    /// <summary>Starts a corrective document of the kind on the invoice, dated <see cref="Today"/>, with the motive given.</summary>
    public static CorrectionNote Note(CompanyData data, Invoice invoice, CorrectionKind kind, string? motive = null, DateTime? date = null)
    {
        var note = EInvoiceCorrections.Start(data, invoice, kind, date ?? Today);
        note.SatMotive = motive;
        if (kind is CorrectionKind.CreditPart or CorrectionKind.ChargeMore)
        {
            note.ReasonText = "Descuento acordado";
            note.After![0].UnitPrice = kind == CorrectionKind.CreditPart ? 9000m : 11000m;
        }
        return note;
    }

    /// <summary>Issues the corrective document the way the corrective window does.</summary>
    public static CorrectionIssued Issue(CompanyData data, Invoice invoice, CorrectionKind kind, string? motive = null, DateTime? date = null) =>
        EInvoiceCorrections.Issue(data, invoice, Note(data, invoice, kind, motive, date));

    /// <summary>A payment on the invoice whose payment complement Facturapi stamped.</summary>
    public static Payment PaymentWithComplement(CompanyData data, Invoice invoice, EInvoiceStatus status = EInvoiceStatus.Accepted)
    {
        var payment = new Payment
        {
            Id = "PAY-1", InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = StampedOn.AddDays(5), Amount = 5800m, OriginalCurrency = "MXN",
            PaymentMethod = PaymentMethod.BankTransfer,
            EInvoice = StampedRecord("6650f4bd2a8b5c001a9d3e99", "0a6b3c2d-1e4f-4a5b-8c7d-9e0f1a2b3c4d", StampedOn.AddDays(5))
        };
        payment.EInvoice.Status = status;
        payment.EInvoice.File = Encoding.UTF8.GetBytes($$"""{"type":"P","complements":[{"type":"pago","data":[{"related_documents":[{"uuid":"{{invoice.EInvoice!.Ids.Uuid}}"}]}]}]}""");
        data.Payments.Add(payment);
        return payment;
    }

    /// <summary>The corrective document as the issuer builds it for the note.</summary>
    public static EInvoiceDocument DocumentOf(CompanyData data, CorrectionNote note) =>
        EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Mexico, data.GetInvoice(note.InvoiceId)!, note);

    public static CfdiCancellationRequest Request(EInvoiceRecord record) => CfdiCancellationRequest.Read(record.File)!;
}
