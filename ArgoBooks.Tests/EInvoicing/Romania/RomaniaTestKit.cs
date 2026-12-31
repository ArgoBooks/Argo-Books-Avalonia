using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Tests.EInvoicing.Romania;

/// <summary>A Romanian company, and ANAF's answers as its documentation shows them, so no test reaches ANAF.</summary>
internal static class RomaniaTestKit
{
    public static readonly DateTime IssueDay = new(2027, 3, 10);
    public const string Cui = "12345678";

    /// <summary>A VAT-paying company in Cluj with RO e-Factura on, a VAT-paying business customer in Bucharest's sector 3, and the file route.</summary>
    public static CompanyData Company(EInvoiceRouteChoice route = EInvoiceRouteChoice.FileExport, string? thumbprint = null)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Carpați Soft SRL";
        company.Address = "Strada Memorandumului 28";
        company.City = "Cluj-Napoca";
        company.PostalCode = "400114";
        company.Country = "Romania";
        company.Email = "facturi@carpati.example";
        company.EInvoicing = new CompanyEInvoiceIdentity { Subdivision = "Cluj", LegalRegistrationId = "J12/1234/2020", Iban = "RO49AAAA1B31007593840000" };
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "RO", AgencyId = "ro-anaf", IsHome = true, Number = "RO" + Cui });

        data.Customers.Add(new Customer
        {
            Id = "CUS-1",
            Name = "Ana Ionescu",
            CompanyName = "Dacia Distribuție SRL",
            Email = "contabilitate@dacia.example",
            TaxNumber = "RO 87654321",
            Address = new Address { Street = "Bulevardul Unirii 10", City = "Sectorul 3", ZipCode = "030167", State = "București", Country = "Romania" }
        });

        var settings = (RomaniaEInvoiceSettings)(data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Romania);
        settings.Enabled = true;
        settings.Route = route;
        settings.CertificateThumbprint = thumbprint;
        return data;
    }

    /// <summary>A consumer customer: a private person in Iași, with a CNP when one is given.</summary>
    public static void MakeConsumer(CompanyData data, string? cnp = null)
    {
        var customer = data.Customers.Single();
        customer.CompanyName = null;
        customer.Name = "Mihai Popa";
        customer.TaxNumber = cnp;
        customer.Address = new Address { Street = "Strada Lăpușneanu 5", City = "Iași", ZipCode = "700057", State = "Iași", Country = "Romania" };
        customer.EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true };
    }

    /// <summary>A lei invoice with two lines at 21%, still a draft.</summary>
    public static Invoice Invoice(CompanyData data, string id = "INV-1", string taxCode = "RO:standard")
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = "#" + id,
            CustomerId = "CUS-1",
            IssueDate = IssueDay,
            DueDate = IssueDay.AddDays(30),
            OriginalCurrency = "RON",
            Status = InvoiceStatus.Draft,
            LineItems =
            [
                new LineItem { Description = "Dezvoltare software", Quantity = 2, UnitPrice = 500m, TaxCodeId = taxCode, Unit = "hr" },
                new LineItem { Description = "Licență anuală", Quantity = 1, UnitPrice = 300m, TaxCodeId = taxCode }
            ]
        };
        invoice.Subtotal = 1300m;
        invoice.TaxAmount = taxCode == "RO:standard" ? 273m : 0m;
        invoice.Total = invoice.Subtotal + invoice.TaxAmount;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    public static string ValidatorOk => """{"stare":"ok","trace_id":"0f0e8b1c-2a3d-4e5f-9a8b-7c6d5e4f3a2b"}""";

    public static string ValidatorNok(params string[] messages) =>
        "{\"stare\":\"nok\",\"Messages\":[" + string.Join(",", messages.Select(m => "{\"message\":" + System.Text.Json.JsonSerializer.Serialize(m) + "}")) +
        "],\"trace_id\":\"0f0e8b1c-2a3d-4e5f-9a8b-7c6d5e4f3a2b\"}";

    public static string UploadOk(string index = "5001120362") =>
        $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><header xmlns="mfp:anaf:dgti:spv:respUploadFisier:v1" dateResponse="202703101140" ExecutionStatus="0" index_incarcare="{index}"/>""";

    public static string UploadError(string message) =>
        $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><header xmlns="mfp:anaf:dgti:spv:respUploadFisier:v1" dateResponse="202703101144" ExecutionStatus="1"><Errors errorMessage="{message}"/></header>""";

    public static string State(string state, string? downloadId = null) =>
        $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><header xmlns="mfp:anaf:dgti:efactura:stareMesajFactura:v1" stare="{state}"{(downloadId == null ? "" : $" id_descarcare=\"{downloadId}\"")}/>""";

    public static string StateError(string message) =>
        $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><header xmlns="mfp:anaf:dgti:efactura:stareMesajFactura:v1"><Errors errorMessage="{message}"/></header>""";

    public static string NoMessages(int days = 1) => $$"""{"eroare":"Nu exista mesaje in ultimele {{days}} zile","titlu":"Lista Mesaje"}""";

    public static string Messages(params (string Id, string Type, string UploadIndex)[] messages) =>
        "{\"mesaje\":[" + string.Join(",", messages.Select(m =>
            $$"""{"data_creare":"202703101335","cif":"{{Cui}}","id_solicitare":"{{m.UploadIndex}}","detalii":"Factura cu id_incarcare={{m.UploadIndex}} emisa de cif_emitent=8000000000 pentru cif_beneficiar={{Cui}}","tip":"{{m.Type}}","id":"{{m.Id}}"}""")) +
        $$"""],"serial":"1234AA456","cui":"{{Cui}}","titlu":"Lista Mesaje disponibile din ultimele 1 zile"}""";

    /// <summary>The ZIP ANAF gives for an accepted upload: the invoice as uploaded and ANAF's signature.</summary>
    public static byte[] SignedZip(string index, byte[] invoice) => Zip((index + ".xml", invoice), ("semnatura_" + index + ".xml", Signature));

    /// <summary>The ZIP ANAF gives for a rejected upload: its file of errors and ANAF's signature.</summary>
    public static byte[] ErrorZip(string index, params string[] errors) => Zip(
        (index + ".xml", Encoding.UTF8.GetBytes(
            $"""<?xml version="1.0" encoding="UTF-8"?><header xmlns="mfp:anaf:dgti:efactura:mesajEroriFactuta:v1" Index_incarcare="{index}" Cif_emitent="{Cui}">""" +
            string.Concat(errors.Select(e => $"<Error errorMessage=\"{System.Security.SecurityElement.Escape(e)}\"/>")) + "</header>")),
        ("semnatura_" + index + ".xml", Signature));

    public static readonly byte[] Signature = Encoding.UTF8.GetBytes(
        """<?xml version="1.0" encoding="UTF-8"?><Signature xmlns="http://www.w3.org/2000/09/xmldsig#"><SignedInfo/><SignatureValue>AAAA</SignatureValue></Signature>""");

    public static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        }
        return stream.ToArray();
    }

    /// <summary>ANAF's register answer for a VAT-paying company in Cluj, shaped as the v9 documentation shows it.</summary>
    public static string LookupFound(string cui = "87654321", bool vatPayer = true) => $$$"""
        {"cod":200,"message":"SUCCESS","found":[{"date_generale":{"cui":{{{cui}}},"data":"2027-03-10","denumire":"DACIA DISTRIBUTIE SRL","adresa":"MUN. CLUJ-NAPOCA, STR. OBSERVATORULUI, NR.34","nrRegCom":"J12/987/2015","telefon":"0264000000","fax":"","codPostal":"400500","act":"","stare_inregistrare":"INREGISTRAT din data 01.02.2015","data_inregistrare":"2015-02-01","cod_CAEN":"4690","iban":"","statusRO_e_Factura":true,"organFiscalCompetent":"Administraţia Judeţeană a Finanţelor Publice Cluj","forma_de_proprietate":"PROPRIETATE PRIVATA-CAPITAL PRIVAT AUTOHTON","forma_organizare":"PERSOANA JURIDICA","forma_juridica":"SOCIETATE COMERCIALĂ CU RĂSPUNDERE LIMITATĂ"},
        "inregistrare_scop_Tva":{"scpTVA":{{{(vatPayer ? "true" : "false")}}},"perioade_TVA":[]},
        "inregistrare_RTVAI":{"dataInceputTvaInc":"","dataSfarsitTvaInc":"","dataActualizareTvaInc":"","dataPublicareTvaInc":"","tipActTvaInc":"","statusTvaIncasare":false},
        "stare_inactiv":{"dataInactivare":"","dataReactivare":"","dataPublicare":"","dataRadiere":"","statusInactivi":false},
        "inregistrare_SplitTVA":{"dataInceputSplitTVA":"","dataAnulareSplitTVA":"","statusSplitTVA":false},
        "adresa_sediu_social":{"sdenumire_Strada":"Str. Observatorului","snumar_Strada":"34","sdenumire_Localitate":"Mun. Cluj-Napoca","scod_Localitate":"54975","sdenumire_Judet":"CLUJ","scod_Judet":"12","scod_JudetAuto":"CJ","stara":"","sdetalii_Adresa":"","scod_Postal":"400500"},
        "adresa_domiciliu_fiscal":{"ddenumire_Strada":"Str. Observatorului","dnumar_Strada":"34","ddenumire_Localitate":"Mun. Cluj-Napoca","dcod_Localitate":"54975","ddenumire_Judet":"CLUJ","dcod_Judet":"12","dcod_JudetAuto":"CJ","dtara":"","ddetalii_Adresa":"","dcod_Postal":"400500"}}],"notFound":[]}
        """;

    public static string LookupNotFound(string cui) => $$"""{"cod":200,"message":"SUCCESS","found":[],"notFound":[{{cui}}]}""";

    /// <summary>A self-signed certificate made in memory, standing in for a qualified certificate on a token.</summary>
    public static X509Certificate2 Certificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Ion Popescu, O=Carpati Soft SRL", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2028, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }
}

/// <summary>Stands in for the computer's certificate store, holding one certificate whose token can be plugged in or out.</summary>
internal sealed class FakeCertificates(X509Certificate2 certificate) : IAnafCertificateStore
{
    public bool IsSupported { get; set; } = true;

    public bool PluggedIn { get; set; } = true;

    public X509Certificate2 Certificate { get; } = certificate;

    public IReadOnlyList<EInvoiceCertificateInfo> List() =>
        PluggedIn ? [new EInvoiceCertificateInfo(Certificate.Thumbprint, "Ion Popescu", "Ion Popescu", Certificate.NotAfter)] : [];

    public X509Certificate2? Find(string thumbprint) =>
        PluggedIn && string.Equals(thumbprint, Certificate.Thumbprint, StringComparison.OrdinalIgnoreCase) ? Certificate : null;
}

/// <summary>Stands in for ANAF's hosts: each call answers from a queue the test fills, and every request is kept.</summary>
internal sealed class FakeAnaf : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<HttpResponseMessage>>> _answers = new(StringComparer.Ordinal);

    public List<(string Operation, Uri Url, byte[] Body, string? MediaType)> Requests { get; } = [];

    public HttpClient Client() => new(this) { Timeout = TimeSpan.FromSeconds(60) };

    public FakeAnaf Answer(string operation, string body, HttpStatusCode status = HttpStatusCode.OK) =>
        Answer(operation, () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, body.TrimStart().StartsWith('<') ? "application/xml" : "application/json") });

    public FakeAnaf Answer(string operation, byte[] body) =>
        Answer(operation, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });

    public FakeAnaf Answer(string operation, Func<HttpResponseMessage> answer)
    {
        if (!_answers.TryGetValue(operation, out var queue))
            _answers[operation] = queue = new Queue<Func<HttpResponseMessage>>();
        queue.Enqueue(answer);
        return this;
    }

    public FakeAnaf Fail(string operation, Exception error) => Answer(operation, () => throw error);

    public IEnumerable<(string Operation, Uri Url, byte[] Body, string? MediaType)> Calls(string operation) => Requests.Where(r => r.Operation == operation);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var url = request.RequestUri!;
        var operation = url.AbsolutePath.Contains("/validare/", StringComparison.Ordinal) ? "validare" : url.AbsolutePath.Split('/').Last();
        Requests.Add((operation, url, body, request.Content?.Headers.ContentType?.MediaType));
        if (!_answers.TryGetValue(operation, out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        return queue.Dequeue()();
    }
}
