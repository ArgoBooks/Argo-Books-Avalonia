using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Entities;

namespace ArgoBooks.Tests.EInvoicing.Croatia;

/// <summary>One SOAP call the fake services received.</summary>
internal sealed record CroatiaCall(string Url, string Action, string Body);

/// <summary>
/// Stands in for CIS and FINA, answering each SOAP action with the sample responses from the B2C specification v2.7,
/// the Tax Administration's eIzvještavanje examples and FINA's schemas. Each action answers in turn and keeps repeating its last answer.
/// </summary>
internal sealed class FakeCroatia : HttpMessageHandler
{
    public const string Jir = "2cf55235-9470-4b5c-a539-463f52b109d2";
    private readonly Dictionary<string, Queue<Func<string>>> _answers = [];
    public List<CroatiaCall> Calls { get; } = [];

    public const string RacunOk = """
        <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><tns:RacunOdgovor xmlns:tns="http://www.apis-it.hr/fin/2012/types/f73" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
         <tns:Zaglavlje><tns:IdPoruke>f81d4fae-7dec-11d0-a765-00a0c91e6bf6</tns:IdPoruke><tns:DatumVrijeme>01.09.2012T21:10:34</tns:DatumVrijeme></tns:Zaglavlje>
         <tns:Jir>2cf55235-9470-4b5c-a539-463f52b109d2</tns:Jir>
        </tns:RacunOdgovor></soap:Body></soap:Envelope>
        """;

    public const string RacunCertificateError = """
        <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><tns:RacunOdgovor xmlns:tns="http://www.apis-it.hr/fin/2012/types/f73" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
         <tns:Zaglavlje><tns:IdPoruke>f81d4fae-7dec-11d0-a765-00a0c91e6bf6</tns:IdPoruke><tns:DatumVrijeme>01.09.2012T21:10:34</tns:DatumVrijeme></tns:Zaglavlje>
         <tns:Greske><tns:Greska><tns:SifraGreske>s002</tns:SifraGreske><tns:PorukaGreske>Certifikat nije izdan od pruzatelja usluga povjerenja s pouzdanog popisa u skladu s eIDAS uredbom ili je istekao ili je ukinut.</tns:PorukaGreske></tns:Greska></tns:Greske>
        </tns:RacunOdgovor></soap:Body></soap:Envelope>
        """;

    public const string RacunSystemError = """
        <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><tns:RacunOdgovor xmlns:tns="http://www.apis-it.hr/fin/2012/types/f73">
         <tns:Zaglavlje><tns:IdPoruke>f81d4fae-7dec-11d0-a765-00a0c91e6bf6</tns:IdPoruke><tns:DatumVrijeme>01.09.2012T21:10:34</tns:DatumVrijeme></tns:Zaglavlje>
         <tns:Greske><tns:Greska><tns:SifraGreske>s006</tns:SifraGreske><tns:PorukaGreske>Sistemska pogreska prilikom obrade zahtjeva.</tns:PorukaGreske></tns:Greska></tns:Greske>
        </tns:RacunOdgovor></soap:Body></soap:Envelope>
        """;

    public const string EchoOk = """
        <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><tns:EchoResponse xmlns:tns="http://www.apis-it.hr/fin/2012/types/f73">Argo Books</tns:EchoResponse></soap:Body></soap:Envelope>
        """;

    public static string FiskOk(string root) => $"""
        <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:eiz="http://www.porezna-uprava.gov.hr/fin/2024/types/eizjestavanje"><soapenv:Body>
        <eiz:{root} eiz:id="3a8712ee-b33c-4c68-88a0-2a0cfcc017a2"><eiz:datumVrijemeSlanja>2024-06-20T09:15:43+02:00</eiz:datumVrijemeSlanja>
        <eiz:Odgovor><eiz:idZahtjeva>3ac87da8-8056-40ec-9e68-2a0cfcc086b3</eiz:idZahtjeva><eiz:prihvacenZahtjev>true</eiz:prihvacenZahtjev></eiz:Odgovor></eiz:{root}>
        </soapenv:Body></soapenv:Envelope>
        """;

    public static string FiskError(string root, string code, string text) => $"""
        <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:eiz="http://www.porezna-uprava.gov.hr/fin/2024/types/eizjestavanje"><soapenv:Body>
        <eiz:{root} eiz:id="1e9e7b3c-b2e9-4a0e-9b50-2a0cfcc0551d"><eiz:datumVrijemeSlanja>2024-02-28T09:26:40+02:00</eiz:datumVrijemeSlanja>
        <eiz:Odgovor><eiz:idZahtjeva>22bc1e3e-feb4-47d5-95cd-2a0cfcc0bd71</eiz:idZahtjeva><eiz:prihvacenZahtjev>false</eiz:prihvacenZahtjev>
        <eiz:greska><eiz:sifra>{code}</eiz:sifra><eiz:redniBrojZapisa>1</eiz:redniBrojZapisa><eiz:opis>{text}</eiz:opis></eiz:greska></eiz:Odgovor></eiz:{root}>
        </soapenv:Body></soapenv:Envelope>
        """;

    private const string Iwsc = "http://fina.hr/eracun/b2b/invoicewebservicecomponents/v0.1";

    public static string FinaAck(string root, string ns, string inner, string status = "ACCEPTED", int code = 10, int type = 9002) => $"""
        <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/"><soapenv:Body>
        <a:{root} xmlns:a="{ns}" xmlns:iwsc="{Iwsc}"><iwsc:MessageAck><iwsc:MessageID>ack-1</iwsc:MessageID><iwsc:MessageAckID>msg-1</iwsc:MessageAckID>
        <iwsc:MessageType>{type}</iwsc:MessageType><iwsc:AckStatus>{status}</iwsc:AckStatus><iwsc:AckStatusCode>{code}</iwsc:AckStatusCode><iwsc:AckStatusText>Message Received</iwsc:AckStatusText></iwsc:MessageAck>{inner}</a:{root}>
        </soapenv:Body></soapenv:Envelope>
        """;

    public static string FinaSent(long id) => FinaAck("SendB2BOutgoingInvoiceAckMsg", "http://fina.hr/eracun/b2b/pki/SendB2BOutgoingInvoice/v0.1",
        $"<a:B2BOutgoingInvoiceEnvelope><a:B2BOutgoingInvoiceProcessing><a:CorrectB2BOutgoingInvoice><a:SupplierInvoiceID>214/ZG1/1</a:SupplierInvoiceID><a:InvoiceID>{id}</a:InvoiceID><a:InvoiceTimestamp>2027-03-10T10:00:00</a:InvoiceTimestamp></a:CorrectB2BOutgoingInvoice></a:B2BOutgoingInvoiceProcessing></a:B2BOutgoingInvoiceEnvelope>");

    public static string FinaStatus(string status, string? note = null) => FinaAck("GetB2BOutgoingInvoiceStatusAckMsg", "http://fina.hr/eracun/b2b/pki/GetB2BOutgoingInvoiceStatus/v0.1",
        $"<a:B2BOutgoingInvoiceStatus><a:SupplierID>9934:12345678903</a:SupplierID><a:InvoiceID>81234</a:InvoiceID><a:SupplierInvoiceID>214/ZG1/1</a:SupplierInvoiceID><a:InvoiceTimestamp>2027-03-10T10:00:00</a:InvoiceTimestamp><iwsc:DocumentStatus><iwsc:StatusCode>{status}</iwsc:StatusCode><iwsc:StatusTimestamp>2027-03-11T08:00:00</iwsc:StatusTimestamp>{(note == null ? "" : $"<iwsc:Note>{note}</iwsc:Note>")}</iwsc:DocumentStatus></a:B2BOutgoingInvoiceStatus>",
        type: 9012);

    public static string FinaList(long id) => FinaAck("GetB2BIncomingInvoiceListAckMsg", "http://fina.hr/eracun/b2b/sync/GetB2BIncomingInvoiceList/v0.1",
        $"<a:B2BIncomingInvoiceList><a:B2BIncomingInvoice><iwsc:DocumentType><iwsc:XMLStandard>UBL</iwsc:XMLStandard><iwsc:SpecificationIdentifier>urn:cen.eu:en16931:2017</iwsc:SpecificationIdentifier><iwsc:DocumentTypeCode>380</iwsc:DocumentTypeCode><iwsc:DocumentTypeText>Račun</iwsc:DocumentTypeText></iwsc:DocumentType><iwsc:InvoiceStatus><iwsc:StatusCode>RECEIVED</iwsc:StatusCode></iwsc:InvoiceStatus><a:SupplierID>9934:98765432106</a:SupplierID><a:SupplierRegistrationName>Dobavljač d.o.o.</a:SupplierRegistrationName><a:SupplierCompanyID>01234567</a:SupplierCompanyID><a:InvoiceID>{id}</a:InvoiceID><a:SupplierInvoiceID>77-1-1</a:SupplierInvoiceID><a:DataInterchangeMethod>PKI</a:DataInterchangeMethod><a:InvoiceIssueDate>2027-03-08</a:InvoiceIssueDate><a:InvoiceDate>2027-03-08</a:InvoiceDate><a:InvoiceTimestamp>2027-03-08T12:00:00</a:InvoiceTimestamp><a:InvoicePayableAmount>125.00</a:InvoicePayableAmount></a:B2BIncomingInvoice></a:B2BIncomingInvoiceList>",
        type: 9102);

    public static string FinaIncoming(long id, byte[] ubl) => FinaAck("GetB2BIncomingInvoiceAckMsg", "http://fina.hr/eracun/b2b/sync/GetB2BIncomingInvoice/v0.1",
        $"<a:B2BIncomingInvoice><a:InvoiceID>{id}</a:InvoiceID><a:InvoiceTimestamp>2027-03-08T12:00:00</a:InvoiceTimestamp><iwsc:DocumentType><iwsc:XMLStandard>UBL</iwsc:XMLStandard><iwsc:SpecificationIdentifier>urn:cen.eu:en16931:2017</iwsc:SpecificationIdentifier><iwsc:DocumentTypeCode>380</iwsc:DocumentTypeCode><iwsc:DocumentTypeText>Račun</iwsc:DocumentTypeText></iwsc:DocumentType><iwsc:InvoiceStatus><iwsc:StatusCode>RECEIVED</iwsc:StatusCode></iwsc:InvoiceStatus><a:DataInterchangeMethod>PKI</a:DataInterchangeMethod><a:IncomingInvoiceEnvelope><a:InvoiceEnvelope>{Convert.ToBase64String(ubl)}</a:InvoiceEnvelope></a:IncomingInvoiceEnvelope></a:B2BIncomingInvoice>",
        type: 9104);

    public static string FinaChanged => FinaAck("ChangeB2BIncomingInvoiceStatusAckMsg", "http://fina.hr/eracun/b2b/ChangeB2BIncomingInvoiceStatus/v0.1", string.Empty, type: 108);

    public FakeCroatia()
    {
        On("racuni", RacunOk);
        On("echo", EchoOk);
        On("8509", FiskOk("EvidentirajERacunOdgovor"));
        On("SendB2BOutgoingInvoice", FinaSent(81234));
        On("GetB2BOutgoingInvoiceStatus", FinaStatus("RECEIVING_CONFIRMED"));
        On("Echo", FinaAck("EchoAckMsg", "http://fina.hr/eracun/b2b/pki/Echo/v0.1", string.Empty, type: 10000));
        On("ChangeB2BIncomingInvoiceStatus", FinaChanged);
    }

    /// <summary>Sets the answers one SOAP action or CIS port gives, in turn; the last repeats.</summary>
    public void On(string key, params string[] answers) => _answers[key] = new Queue<Func<string>>(answers.Select(a => (Func<string>)(() => a)));

    public void Fail(string key) => _answers[key] = new Queue<Func<string>>([() => throw new HttpRequestException("Connection refused")]);

    public IEnumerable<CroatiaCall> To(string key) => Calls.Where(c => Key(c) == key);

    private static string Key(CroatiaCall call) =>
        call.Url.Contains(":8509", StringComparison.Ordinal) ? "8509" : call.Action.Trim('"').Split('/').Last();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var action = request.Headers.TryGetValues("SOAPAction", out var values) ? values.First() : string.Empty;
        var call = new CroatiaCall(request.RequestUri!.ToString(), action, body);
        Calls.Add(call);
        if (!_answers.TryGetValue(Key(call), out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        var answer = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(), Encoding.UTF8, "text/xml") };
    }
}

internal static class CroatiaTestKit
{
    public const string SellerOib = "12345678903";
    public const string BuyerOib = "98765432106";
    public const string OperatorOib = "38429170652";
    public const string Password = "test-pass";

    /// <summary>A self-signed RSA certificate in a .p12, issued to an OIB the way FINA's certificates name it.</summary>
    public static byte[] Certificate(string oib = SellerOib, string name = "Test d.o.o.")
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}, O={name}, OID.2.5.4.97=VATHR-{oib}, C=HR", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2031, 10, 3, 0, 0, 0, TimeSpan.Zero));
        return certificate.Export(X509ContentType.Pkcs12, Password);
    }

    public static CompanyData Company(bool consumerFiscalisation = true)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Croatia";
        data.Settings.Company.Name = "Test d.o.o.";
        data.Settings.Company.EInvoicing = new Core.EInvoicing.Details.CompanyEInvoiceIdentity { NationalTaxId = SellerOib, Iban = "HR1210010051863000160" };
        var einvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        var settings = (CroatiaEInvoiceSettings)einvoicing.Ensure(EInvoiceCountry.Croatia);
        settings.Enabled = true;
        settings.CurrentPremises = "ZG1";
        settings.CurrentDevice = "1";
        settings.CurrentOperatorOib = OperatorOib;
        settings.Operators.Add(new CroatiaOperator { Name = "Ana Horvat", Oib = OperatorOib });
        settings.FiscaliseConsumerInvoices = consumerFiscalisation;
        settings.FinaAddress = "https://fina.test/eracun";
        einvoicing.Credentials.FiscalCertificate = Certificate();
        einvoicing.Credentials.FiscalCertificatePassword = Password;
        einvoicing.Credentials.FinaCertificate = Certificate();
        einvoicing.Credentials.FinaCertificatePassword = Password;
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Kupac d.o.o.", TaxNumber = "HR" + BuyerOib, Email = "racuni@kupac.test" });
        return data;
    }

    public static EInvoiceRouteContext Context(CompanyData data, FakeCroatia fake, TimeProvider? clock = null) =>
        EInvoiceRouteContext.For(data, EInvoiceCountry.Croatia, new HttpClient(fake), clock);

    /// <summary>A document for 214/ZG1/1: two lines at 25 % VAT, 100.00 net, 25.00 VAT, 125.00 in all.</summary>
    public static EInvoiceDocument Document(bool consumer)
    {
        var document = new EInvoiceDocument
        {
            Number = "214/ZG1/1",
            IssueDate = new DateOnly(2027, 3, 10),
            IssueTime = new TimeOnly(10, 15, 30),
            TypeCode = EInvoiceTypeCodes.Invoice,
            Currency = "EUR",
            DueDate = new DateOnly(2027, 3, 24),
            Seller = new EInvoiceParty { Name = "Test d.o.o.", VatId = "HR" + SellerOib, Address = new EInvoiceAddress { CountryCode = "HR", City = "Zagreb" } },
            Buyer = consumer
                ? new EInvoiceParty { Name = "Ivan Kupac", IsConsumer = true, Address = new EInvoiceAddress { CountryCode = "HR" } }
                : new EInvoiceParty { Name = "Kupac d.o.o.", VatId = "HR" + BuyerOib, Address = new EInvoiceAddress { CountryCode = "HR", City = "Split" } },
            Totals = new EInvoiceTotals { LineNetTotal = 100m, TaxExclusive = 100m, TaxTotal = 25m, TaxInclusive = 125m, Payable = 125m },
            VatBreakdown = [new EInvoiceVatBreakdown { Category = EInvoiceVatCategories.Standard, Rate = 25m, TaxableAmount = 100m, TaxAmount = 25m }],
            Lines =
            [
                new EInvoiceLine { Id = "1", Quantity = 1, UnitCode = "H87", NetPrice = 60m, NetAmount = 60m, Name = "Usluga", VatCategory = "S", VatRate = 25m, Classifications = [new EInvoiceId("62.01.11", "CG")] },
                new EInvoiceLine { Id = "2", Quantity = 2, UnitCode = "H87", NetPrice = 20m, NetAmount = 40m, Name = "Materijal", VatCategory = "S", VatRate = 25m, Classifications = [new EInvoiceId("62.01.11", "CG")] }
            ],
            PaymentInstructions = [new EInvoicePaymentInstruction { MeansCode = "58", RemittanceInformation = "214/ZG1/1", CreditTransfers = [new EInvoiceCreditTransfer { AccountId = "HR1210010051863000160" }] }]
        };
        document.Country.Croatia = new EInvoiceCroatiaData { Premises = "ZG1", Device = "1", OperatorOib = OperatorOib, PaymentMethod = "G" };
        return document;
    }

    /// <summary>The text of the first element with this local name, whatever prefix it was written with.</summary>
    public static string? Value(string xml, string localName) =>
        System.Xml.Linq.XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;

    public static EInvoiceRecord Record() => new() { Country = EInvoiceCountry.Croatia, Status = EInvoiceStatus.WaitingToSend, Environment = EInvoiceEnvironment.Test, IssuedAt = new DateTime(2027, 3, 10, 9, 15, 0) };
}
