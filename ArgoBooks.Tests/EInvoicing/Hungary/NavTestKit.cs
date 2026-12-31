using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

/// <summary>A Hungarian company, NAV's schemas, and a stand-in for NAV's servers that answers the way the interface specification documents.</summary>
internal static class NavTestKit
{
    public const string Login = "argotech01";
    public const string Password = "Jelszo123!";
    public const string SigningKey = "ce-8f5e-215119fa7dd621DLMRHRLH2S";
    public const string ExchangeKey = "a1b2c3d4e5f6g7h8";
    public const string Token = "b1aca173-d9e8-4561-9237-0511eed99eaa2P0ZHLXBRI2U";

    public static readonly DateTime IssueDay = new(2027, 3, 10);

    public static string Fixture(params string[] parts) => EInvoiceTestData.Fixture(["Hungary", .. parts]);

    private static readonly Lazy<XmlSchemaSet> Set = new(() =>
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        foreach (var name in new[] { "common.xsd", "invoiceBase.xsd", "invoiceData.xsd", "invoiceApi.xsd", "invoiceAnnulment.xsd" })
        {
            using var reader = XmlReader.Create(Fixture("Schemas", name), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            set.Add(null, reader);
        }
        set.Compile();
        return set;
    });

    /// <summary>Every way the bytes break NAV's schemas, or none when they are valid.</summary>
    public static List<string> SchemaErrors(byte[] xml)
    {
        var errors = new List<string>();
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = Set.Value, DtdProcessing = DtdProcessing.Prohibit };
        settings.ValidationEventHandler += (_, e) => errors.Add($"{e.Severity}: {e.Message} (line {e.Exception?.LineNumber})");
        using var reader = XmlReader.Create(new MemoryStream(xml), settings);
        while (reader.Read())
        {
        }
        return errors;
    }

    public static void AssertValid(byte[] xml)
    {
        var errors = SchemaErrors(xml);
        Assert.True(errors.Count == 0, string.Join("\n", errors) + "\n" + Encoding.UTF8.GetString(xml));
    }

    /// <summary>A Hungarian company with its full tax number, a Hungarian business customer and NAV turned on in the test environment.</summary>
    public static CompanyData Company(bool credentials = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Duna Kereskedelmi Kft.";
        company.Address = "Fő utca 1.";
        company.City = "Budapest";
        company.PostalCode = "1011";
        company.Country = "Hungary";
        company.EInvoicing = new CompanyEInvoiceIdentity { NationalTaxId = "12345678-2-41", Iban = "HU42117730161111101800000000" };
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "HU", AgencyId = "hu-nav", IsHome = true, Number = "HU12345678" });

        data.Customers.Add(new Customer
        {
            Id = "CUS-1",
            Name = "Kiss Péter",
            CompanyName = "Tisza Szolgáltató Zrt.",
            Email = "szamla@tisza.example",
            TaxNumber = "87654321-2-13",
            Address = new Address { Street = "Petőfi Sándor utca 12.", City = "Szeged", ZipCode = "6720", Country = "Hungary" }
        });

        var settings = (HungaryEInvoiceSettings)(data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Hungary);
        settings.Enabled = true;
        settings.Environment = EInvoiceEnvironment.Test;
        if (credentials)
        {
            settings.Login = Login;
            var secrets = data.Settings.EInvoicing.Credentials;
            secrets.NavPassword = Password;
            secrets.NavSigningKey = SigningKey;
            secrets.NavExchangeKey = ExchangeKey;
        }
        return data;
    }

    /// <summary>A forint invoice with a 27% line and a 5% line, still a draft.</summary>
    public static Invoice Invoice(CompanyData data, string id = "INV-1", string number = "DUNA-2027-0001")
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = number,
            CustomerId = "CUS-1",
            IssueDate = IssueDay,
            DueDate = IssueDay.AddDays(8),
            OriginalCurrency = "HUF",
            Status = InvoiceStatus.Draft,
            LineItems =
            [
                new LineItem { Description = "Tanácsadás", Quantity = 3, UnitPrice = 20000m, TaxCodeId = "HU:standard", Unit = "hr" },
                new LineItem { Description = "Szakkönyv", Quantity = 2, UnitPrice = 4500m, TaxCodeId = "HU:books" }
            ]
        };
        invoice.Subtotal = 69000m;
        invoice.TaxAmount = 16650m;
        invoice.Total = invoice.Subtotal + invoice.TaxAmount;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    public static NavCredentials Credentials => new(Login, Password, SigningKey, ExchangeKey, "12345678");

    /// <summary>An answer in NAV's response envelope: header, result and software, then the operation's own elements.</summary>
    public static string Response(string root, string body = "", string funcCode = "OK", string? errorCode = null, string? message = null) =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <{root} xmlns="http://schemas.nav.gov.hu/OSA/3.0/api" xmlns:common="http://schemas.nav.gov.hu/NTCA/1.0/common" xmlns:base="http://schemas.nav.gov.hu/OSA/3.0/base">
          <common:header>
            <common:requestId>RID0000000001</common:requestId>
            <common:timestamp>2027-03-10T09:00:00.000Z</common:timestamp>
            <common:requestVersion>3.0</common:requestVersion>
            <common:headerVersion>1.0</common:headerVersion>
          </common:header>
          <common:result>
            <common:funcCode>{funcCode}</common:funcCode>{(errorCode == null ? "" : $"<common:errorCode>{errorCode}</common:errorCode>")}{(message == null ? "" : $"<common:message>{message}</common:message>")}
          </common:result>
          <software>
            <softwareId>{NavSoftware.SoftwareId}</softwareId>
            <softwareName>{NavSoftware.SoftwareName}</softwareName>
            <softwareOperation>LOCAL_SOFTWARE</softwareOperation>
            <softwareMainVersion>2.0.28</softwareMainVersion>
            <softwareDevName>{NavSoftware.DeveloperName}</softwareDevName>
            <softwareDevContact>{NavSoftware.DeveloperContact}</softwareDevContact>
          </software>
          {body}
        </{root}>
        """;

    public static string TokenResponse(string exchangeKey = ExchangeKey) => Response("TokenExchangeResponse",
        $"<encodedExchangeToken>{NavCrypto.EncryptToken(Token, exchangeKey)}</encodedExchangeToken>" +
        "<tokenValidityFrom>2027-03-10T09:00:00.000Z</tokenValidityFrom><tokenValidityTo>2027-03-10T09:05:00.000Z</tokenValidityTo>");

    public static string ManageResponse(string transactionId = "4Q0M6V0Q8XY2ZX1A") =>
        Response("ManageInvoiceResponse", $"<transactionId>{transactionId}</transactionId>");

    /// <summary>A queryTransactionStatus answer for index 1 with the given status and validation messages.</summary>
    public static string StatusResponse(string status, string messages = "", string? originalRequest = null, string? annulment = null) =>
        Response("QueryTransactionStatusResponse",
            "<processingResults><processingResult><index>1</index>" +
            $"<invoiceStatus>{status}</invoiceStatus>{messages}<compressedContentIndicator>false</compressedContentIndicator>" +
            (originalRequest == null ? "" : $"<originalRequest>{originalRequest}</originalRequest>") +
            "</processingResult><originalRequestVersion>3.0</originalRequestVersion>" +
            (annulment == null ? "" : $"<annulmentData><annulmentVerificationStatus>{annulment}</annulmentVerificationStatus></annulmentData>") +
            "</processingResults>");

    public static string Business(string result, string code, string message, int? line = null) =>
        $"<businessValidationMessages><validationResultCode>{result}</validationResultCode><validationErrorCode>{code}</validationErrorCode>" +
        $"<message>{message}</message>{(line == null ? "" : $"<pointer><tag>lineNumber</tag><line>{line}</line></pointer>")}</businessValidationMessages>";

    public static string Technical(string result, string code, string message) =>
        $"<technicalValidationMessages><common:validationResultCode>{result}</common:validationResultCode>" +
        $"<common:validationErrorCode>{code}</common:validationErrorCode><common:message>{message}</common:message></technicalValidationMessages>";

    /// <summary>The GeneralErrorResponse NAV sends for an authentication, permission or validation fault.</summary>
    public static string ErrorResponse(string code, string message, string technical = "") =>
        Response("GeneralErrorResponse", technical, "ERROR", code, message);

    public static string ExceptionResponse(string code, string message) =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <GeneralExceptionResponse xmlns="http://schemas.nav.gov.hu/NTCA/1.0/common"><funcCode>ERROR</funcCode><errorCode>{code}</errorCode><message>{message}</message></GeneralExceptionResponse>
        """;
}

/// <summary>Stands in for NAV's servers: each operation answers from a queue the test fills, and every request is kept.</summary>
internal sealed class FakeNav : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<HttpResponseMessage>>> _answers = new(StringComparer.Ordinal);

    public List<(string Operation, XDocument Body, byte[] Raw, HttpRequestMessage Message)> Requests { get; } = [];

    public HttpClient Client() => new(this) { Timeout = TimeSpan.FromSeconds(60) };

    public FakeNav Answer(string operation, string xml, HttpStatusCode status = HttpStatusCode.OK, TimeSpan? retryAfter = null) =>
        Answer(operation, () =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(xml, Encoding.UTF8, "application/xml") };
            if (retryAfter != null)
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(retryAfter.Value);
            return response;
        });

    public FakeNav Answer(string operation, Func<HttpResponseMessage> answer)
    {
        if (!_answers.TryGetValue(operation, out var queue))
            _answers[operation] = queue = new Queue<Func<HttpResponseMessage>>();
        queue.Enqueue(answer);
        return this;
    }

    public FakeNav Fail(string operation, Exception error) => Answer(operation, () => throw error);

    public IEnumerable<XDocument> Bodies(string operation) => Requests.Where(r => r.Operation == operation).Select(r => r.Body);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var raw = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var operation = request.RequestUri!.AbsolutePath.Split('/').Last();
        Requests.Add((operation, XDocument.Load(new MemoryStream(raw)), raw, request));
        if (!_answers.TryGetValue(operation, out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        return queue.Dequeue()();
    }
}
