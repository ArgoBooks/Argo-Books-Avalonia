using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Syntax;
using static ArgoBooks.Core.EInvoicing.Nav.NavXml;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>The technical user a business created for Argo in the Online Számla web app.</summary>
public sealed record NavCredentials(string Login, string Password, string SigningKey, string ExchangeKey, string TaxNumber)
{
    public bool IsComplete => !string.IsNullOrWhiteSpace(Login) && !string.IsNullOrWhiteSpace(Password) && !string.IsNullOrWhiteSpace(SigningKey)
                              && !string.IsNullOrWhiteSpace(ExchangeKey) && TaxNumber.Length == 8;
}

/// <summary>NAV answered with an error, or its answer could not be read.</summary>
public sealed class NavException(int httpStatus, string code, string? navMessage, IReadOnlyList<NavValidation> validation, TimeSpan? retryAfter, bool answered)
    : Exception($"NAV {code}: {navMessage}")
{
    public int HttpStatus { get; } = httpStatus;
    public string Code { get; } = code;
    public string? NavMessage { get; } = navMessage;
    public IReadOnlyList<NavValidation> Validation { get; } = validation;
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>True when NAV itself answered, so a request that failed was certainly not taken in.</summary>
    public bool Answered { get; } = answered;

    /// <summary>Errors that pass by themselves: outages, throttling, an expired token, a server fault or an answer that was not NAV's.</summary>
    public bool IsTemporary => Code is "MAINTENANCE_MODE" or "SERVICE_UNAVAILABLE" or "OPERATION_FAILED" or "TOO_MANY_REQUESTS"
                                   or "INVALID_EXCHANGE_TOKEN" or "REQUEST_ID_NOT_UNIQUE" or "ANNULMENT_VERIFICATION_BLOCKED"
                               || HttpStatus is 429 or >= 500 || !Answered;

    /// <summary>Errors only the business can fix, in the technical user or the tax number.</summary>
    public bool IsLogin => Code is "INVALID_SECURITY_USER" or "NOT_REGISTERED_CUSTOMER" or "INVALID_CUSTOMER" or "INVALID_USER_RELATION"
        or "FORBIDDEN" or "INVALID_REQUEST_SIGNATURE" or "EXCHANGE_KEY" or "INVALID_TIMESTAMP";
}

/// <summary>One technical or business validation message.</summary>
public sealed record NavValidation(string Result, string? Code, string? Message, int? Line = null)
{
    public bool IsWarning => Result is "WARN" or "INFO";
}

public sealed record NavToken(string Token, DateTime? ValidFrom, DateTime? ValidTo);

public sealed record NavProcessingResult(int Index, string Status, IReadOnlyList<NavValidation> Technical, IReadOnlyList<NavValidation> Business, byte[]? OriginalRequest);

public sealed record NavTransactionStatus(IReadOnlyList<NavProcessingResult> Results, string? AnnulmentStatus, byte[] Response);

public sealed record NavTransaction(string Id, DateTime? InsertedAt, string RequestStatus, bool TechnicalAnnulment, int ItemCount);

public sealed record NavTransactionPage(int CurrentPage, int AvailablePage, IReadOnlyList<NavTransaction> Items);

public sealed record NavDigest(string Number, int? BatchIndex, string Operation, DateOnly? IssueDate, string SupplierTaxNumber, string SupplierName,
    DateOnly? PaymentDate, string? Currency, decimal? Net, decimal? Vat, bool Completeness);

public sealed record NavDigestPage(int CurrentPage, int AvailablePage, IReadOnlyList<NavDigest> Items);

/// <summary>What queryTaxpayer says about a Hungarian tax number, enough to fill in a customer.</summary>
public sealed record NavTaxpayer(bool? Valid, string? Name, string? ShortName, NavTaxNumber? TaxNumber, string? Incorporation, string? VatGroup,
    Model.EInvoiceAddress? Address);

/// <summary>Calls NAV's Online Számla 3.0 REST interface with a business's own technical user.</summary>
public sealed class NavClient(HttpClient http, NavCredentials credentials, EInvoiceEnvironment environment, TimeProvider clock)
{
    public const string TestUrl = "https://api-test.onlineszamla.nav.gov.hu/invoiceService/v3";
    public const string ProductionUrl = "https://api.onlineszamla.nav.gov.hu/invoiceService/v3";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string BaseUrl(EInvoiceEnvironment environment) => environment == EInvoiceEnvironment.Production ? ProductionUrl : TestUrl;

    /// <summary>The requestId of the last request made.</summary>
    public string? LastRequestId { get; private set; }

    public async Task<NavToken> TokenExchangeAsync(CancellationToken cancellationToken)
    {
        var response = await PostAsync("tokenExchange", Request("TokenExchangeRequest", null), cancellationToken);
        var encoded = response.Element(ApiNs + "encodedExchangeToken").Value() ?? throw Unreadable("tokenExchange");
        string token;
        try
        {
            token = NavCrypto.DecryptToken(encoded, credentials.ExchangeKey);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new NavException(200, "EXCHANGE_KEY", null, [], null, answered: true);
        }

        return new NavToken(token, Timestamp(response.Element(ApiNs + "tokenValidityFrom").Value()), Timestamp(response.Element(ApiNs + "tokenValidityTo").Value()));
    }

    /// <summary>Sends invoice operations and returns the transactionId.</summary>
    public async Task<string> ManageInvoiceAsync(string token, IReadOnlyList<(string Operation, byte[] Data)> operations, CancellationToken cancellationToken)
    {
        var encoded = operations.Select(o => (o.Operation, Data: Convert.ToBase64String(o.Data))).ToList();
        var request = Request("ManageInvoiceRequest", encoded,
            new XElement(ApiNs + "exchangeToken", token),
            new XElement(ApiNs + "invoiceOperations",
                new XElement(ApiNs + "compressedContent", "false"),
                encoded.Select((o, i) => new XElement(ApiNs + "invoiceOperation",
                    new XElement(ApiNs + "index", i + 1),
                    new XElement(ApiNs + "invoiceOperation", o.Operation),
                    new XElement(ApiNs + "invoiceData", o.Data)))));
        var response = await PostAsync("manageInvoice", request, cancellationToken);
        return response.Element(ApiNs + "transactionId").Value() ?? throw Unreadable("manageInvoice");
    }

    /// <summary>Asks for technical annulments and returns the transactionId.</summary>
    public async Task<string> ManageAnnulmentAsync(string token, IReadOnlyList<byte[]> annulments, CancellationToken cancellationToken)
    {
        var encoded = annulments.Select(a => (Operation: "ANNUL", Data: Convert.ToBase64String(a))).ToList();
        var request = Request("ManageAnnulmentRequest", encoded,
            new XElement(ApiNs + "exchangeToken", token),
            new XElement(ApiNs + "annulmentOperations",
                encoded.Select((o, i) => new XElement(ApiNs + "annulmentOperation",
                    new XElement(ApiNs + "index", i + 1),
                    new XElement(ApiNs + "annulmentOperation", o.Operation),
                    new XElement(ApiNs + "invoiceAnnulment", o.Data)))));
        var response = await PostAsync("manageAnnulment", request, cancellationToken);
        return response.Element(ApiNs + "transactionId").Value() ?? throw Unreadable("manageAnnulment");
    }

    public async Task<NavTransactionStatus> QueryTransactionStatusAsync(string transactionId, bool returnOriginalRequest, CancellationToken cancellationToken)
    {
        var request = Request("QueryTransactionStatusRequest", null,
            new XElement(ApiNs + "transactionId", transactionId),
            new XElement(ApiNs + "returnOriginalRequest", returnOriginalRequest ? "true" : "false"));
        var (response, raw) = await PostRawAsync("queryTransactionStatus", request, cancellationToken);
        var results = response.Element(ApiNs + "processingResults")?.Elements(ApiNs + "processingResult").Select(r => new NavProcessingResult(
            int.TryParse(r.Element(ApiNs + "index").Value(), out var index) ? index : 0,
            r.Element(ApiNs + "invoiceStatus").Value() ?? string.Empty,
            [.. r.Elements(ApiNs + "technicalValidationMessages").Select(m => Validation(m, CommonNs))],
            [.. r.Elements(ApiNs + "businessValidationMessages").Select(m => Validation(m, ApiNs))],
            Original(r))).ToList() ?? [];
        var annulment = response.Element(ApiNs + "processingResults")?.Element(ApiNs + "annulmentData")?.Element(ApiNs + "annulmentVerificationStatus").Value();
        return new NavTransactionStatus(results, annulment, raw);
    }

    public async Task<NavTransactionPage> QueryTransactionListAsync(DateTime fromUtc, DateTime toUtc, int page, CancellationToken cancellationToken)
    {
        var request = Request("QueryTransactionListRequest", null,
            new XElement(ApiNs + "page", page),
            new XElement(ApiNs + "insDate",
                new XElement(ApiNs + "dateTimeFrom", Stamp(fromUtc)),
                new XElement(ApiNs + "dateTimeTo", Stamp(toUtc))));
        var result = (await PostAsync("queryTransactionList", request, cancellationToken)).Element(ApiNs + "transactionListResult");
        return new NavTransactionPage(Page(result, "currentPage"), Page(result, "availablePage"),
            [.. result?.Elements(ApiNs + "transaction").Select(t => new NavTransaction(
                t.Element(ApiNs + "transactionId").Value() ?? string.Empty,
                Timestamp(t.Element(ApiNs + "insDate").Value()),
                t.Element(ApiNs + "requestStatus").Value() ?? string.Empty,
                t.Element(ApiNs + "technicalAnnulment").Value() == "true",
                int.TryParse(t.Element(ApiNs + "itemCount").Value(), out var count) ? count : 0)) ?? []]);
    }

    /// <summary>One page of invoices by insertion time, which can span at most 35 days.</summary>
    public async Task<NavDigestPage> QueryInvoiceDigestAsync(string direction, DateTime fromUtc, DateTime toUtc, int page, CancellationToken cancellationToken)
    {
        var request = Request("QueryInvoiceDigestRequest", null,
            new XElement(ApiNs + "page", page),
            new XElement(ApiNs + "invoiceDirection", direction),
            new XElement(ApiNs + "invoiceQueryParams",
                new XElement(ApiNs + "mandatoryQueryParams",
                    new XElement(ApiNs + "insDate",
                        new XElement(ApiNs + "dateTimeFrom", Stamp(fromUtc)),
                        new XElement(ApiNs + "dateTimeTo", Stamp(toUtc))))));
        var result = (await PostAsync("queryInvoiceDigest", request, cancellationToken)).Element(ApiNs + "invoiceDigestResult");
        return new NavDigestPage(Page(result, "currentPage"), Page(result, "availablePage"),
            [.. result?.Elements(ApiNs + "invoiceDigest").Select(d => new NavDigest(
                d.Element(ApiNs + "invoiceNumber").Value() ?? string.Empty,
                int.TryParse(d.Element(ApiNs + "batchIndex").Value(), out var batch) ? batch : null,
                d.Element(ApiNs + "invoiceOperation").Value() ?? "CREATE",
                EInvoiceXml.ParseDate(d.Element(ApiNs + "invoiceIssueDate").Value()),
                d.Element(ApiNs + "supplierTaxNumber").Value() ?? string.Empty,
                d.Element(ApiNs + "supplierName").Value() ?? string.Empty,
                EInvoiceXml.ParseDate(d.Element(ApiNs + "paymentDate").Value()),
                d.Element(ApiNs + "currency").Value(),
                EInvoiceXml.ParseDecimal(d.Element(ApiNs + "invoiceNetAmount").Value()),
                EInvoiceXml.ParseDecimal(d.Element(ApiNs + "invoiceVatAmount").Value()),
                d.Element(ApiNs + "completenessIndicator").Value() == "true")) ?? []]);
    }

    /// <summary>The invoiceData of one invoice, unzipped when NAV holds it compressed, or null when NAV has none.</summary>
    public async Task<byte[]?> QueryInvoiceDataAsync(string number, string direction, string? supplierTaxNumber, int? batchIndex, CancellationToken cancellationToken)
    {
        var request = Request("QueryInvoiceDataRequest", null,
            new XElement(ApiNs + "invoiceNumberQuery",
                new XElement(ApiNs + "invoiceNumber", number),
                new XElement(ApiNs + "invoiceDirection", direction),
                batchIndex == null ? null : new XElement(ApiNs + "batchIndex", batchIndex),
                string.IsNullOrWhiteSpace(supplierTaxNumber) || direction != "INBOUND" ? null : new XElement(ApiNs + "supplierTaxNumber", supplierTaxNumber)));
        var result = (await PostAsync("queryInvoiceData", request, cancellationToken)).Element(ApiNs + "invoiceDataResult");
        if (result?.Element(ApiNs + "invoiceData").Value() is not { } data)
            return null;
        var bytes = Convert.FromBase64String(data);
        return result.Element(ApiNs + "compressedContentIndicator").Value() == "true" ? Gunzip(bytes) : bytes;
    }

    public async Task<NavTaxpayer?> QueryTaxpayerAsync(string taxNumber, CancellationToken cancellationToken)
    {
        var request = Request("QueryTaxpayerRequest", null, new XElement(ApiNs + "taxNumber", taxNumber));
        var response = await PostAsync("queryTaxpayer", request, cancellationToken);
        var validity = response.Element(ApiNs + "taxpayerValidity").Value();
        var data = response.Element(ApiNs + "taxpayerData");
        if (data == null)
            return validity == null ? null : new NavTaxpayer(validity == "true", null, null, null, null, null, null);

        var number = data.Element(ApiNs + "taxNumberDetail");
        var items = data.Element(ApiNs + "taxpayerAddressList")?.Elements(ApiNs + "taxpayerAddressItem").ToList() ?? [];
        var main = items.FirstOrDefault(i => i.Element(ApiNs + "taxpayerAddressType").Value() == "HQ") ?? items.FirstOrDefault();
        var address = main?.Element(ApiNs + "taxpayerAddress");
        return new NavTaxpayer(
            validity == null ? null : validity == "true",
            data.Element(ApiNs + "taxpayerName").Value(),
            data.Element(ApiNs + "taxpayerShortName").Value(),
            number?.Element(BaseNs + "taxpayerId").Value() is { } id
                ? new NavTaxNumber(id, number.Element(BaseNs + "vatCode").Value(), number.Element(BaseNs + "countyCode").Value())
                : null,
            data.Element(ApiNs + "incorporation").Value(),
            data.Element(ApiNs + "vatGroupMembership").Value(),
            address == null ? null : new Model.EInvoiceAddress
            {
                Line1 = string.Join(" ", new[] { "streetName", "publicPlaceCategory", "number", "building", "staircase", "floor", "door" }
                    .Select(n => address.Element(BaseNs + n).Value()).Where(v => v != null)),
                City = address.Element(BaseNs + "city").Value(),
                PostCode = address.Element(BaseNs + "postalCode").Value(),
                Subdivision = address.Element(BaseNs + "region").Value(),
                CountryCode = address.Element(BaseNs + "countryCode").Value() ?? "HU"
            });
    }

    /// <summary>A request's envelope: header, user with its signature, and software, followed by the operation's own elements.</summary>
    private XElement Request(string root, IReadOnlyList<(string Operation, string Data)>? operations, params object?[] body)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        now = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        var requestId = NewRequestId(now);
        LastRequestId = requestId;
        return new XElement(ApiNs + root,
            new XAttribute(XNamespace.Xmlns + "common", CommonNs.NamespaceName),
            new XElement(CommonNs + "header",
                new XElement(CommonNs + "requestId", requestId),
                new XElement(CommonNs + "timestamp", Stamp(now)),
                new XElement(CommonNs + "requestVersion", "3.0"),
                new XElement(CommonNs + "headerVersion", "1.0")),
            new XElement(CommonNs + "user",
                new XElement(CommonNs + "login", credentials.Login),
                new XElement(CommonNs + "passwordHash", new XAttribute("cryptoType", "SHA-512"), NavCrypto.PasswordHash(credentials.Password)),
                new XElement(CommonNs + "taxNumber", credentials.TaxNumber),
                new XElement(CommonNs + "requestSignature", new XAttribute("cryptoType", "SHA3-512"),
                    NavCrypto.RequestSignature(requestId, now, credentials.SigningKey, operations))),
            Software(),
            body);
    }

    public static XElement Software() =>
        new(ApiNs + "software",
            new XElement(ApiNs + "softwareId", NavSoftware.SoftwareId),
            new XElement(ApiNs + "softwareName", NavSoftware.SoftwareName),
            new XElement(ApiNs + "softwareOperation", NavSoftware.Operation),
            new XElement(ApiNs + "softwareMainVersion", NavSoftware.MainVersion),
            new XElement(ApiNs + "softwareDevName", NavSoftware.DeveloperName),
            new XElement(ApiNs + "softwareDevContact", NavSoftware.DeveloperContact),
            new XElement(ApiNs + "softwareDevCountryCode", NavSoftware.DeveloperCountry));

    /// <summary>A requestId NAV accepts ([+a-zA-Z0-9_]{1,30}) that is unique for the technical user: the time to the millisecond and random letters.</summary>
    private static string NewRequestId(DateTime now)
    {
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var random = string.Create(9, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = letters[RandomNumberGenerator.GetInt32(letters.Length)];
        });
        return "ARGO" + now.ToString("yyyyMMddHHmmssfff", Invariant) + random;
    }

    private async Task<XElement> PostAsync(string operation, XElement request, CancellationToken cancellationToken) =>
        (await PostRawAsync(operation, request, cancellationToken)).Root;

    private async Task<(XElement Root, byte[] Raw)> PostRawAsync(string operation, XElement request, CancellationToken cancellationToken)
    {
        var bytes = EInvoiceXml.Save(new XDocument(new XDeclaration("1.0", "UTF-8", null), request));
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl(environment)}/{operation}") { Content = new ByteArrayContent(bytes) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/xml") { CharSet = "UTF-8" };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xml"));

        using var response = await http.SendAsync(message, cancellationToken);
        var raw = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var root = TryLoad(raw);
        var result = root?.Element(CommonNs + "result") ?? (root?.Name == CommonNs + "GeneralExceptionResponse" ? root : null);
        var funcCode = result?.Element(CommonNs + "funcCode").Value();
        if (response.IsSuccessStatusCode && root != null && funcCode == "OK")
            return (root, raw);

        var status = (int)response.StatusCode;
        var code = result?.Element(CommonNs + "errorCode").Value() ?? (status == 429 ? "TOO_MANY_REQUESTS" : status is 503 or 527 ? "SERVICE_UNAVAILABLE" : $"HTTP_{status}");
        var validation = root?.Elements(ApiNs + "technicalValidationMessages").Select(m => Validation(m, CommonNs)).ToList() ?? [];
        var retryAfter = response.Headers.RetryAfter?.Delta;
        throw new NavException(status, code, result?.Element(CommonNs + "message").Value(), validation, retryAfter, answered: result != null);
    }

    private static XElement? TryLoad(byte[] raw)
    {
        if (raw.Length == 0)
            return null;
        try
        {
            return EInvoiceXml.Load(raw).Root;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private static NavValidation Validation(XElement message, XNamespace ns)
    {
        var pointer = message.Element(ApiNs + "pointer");
        return new NavValidation(
            message.Element(ns + "validationResultCode").Value() ?? "ERROR",
            message.Element(ns + "validationErrorCode").Value(),
            message.Element(ns + "message").Value(),
            int.TryParse(pointer?.Element(ApiNs + "line").Value(), out var line) ? line : null);
    }

    private static byte[]? Original(XElement result)
    {
        if (result.Element(ApiNs + "originalRequest").Value() is not { } data)
            return null;
        var bytes = Convert.FromBase64String(data);
        return result.Element(ApiNs + "compressedContentIndicator").Value() == "true" ? Gunzip(bytes) : bytes;
    }

    private static byte[] Gunzip(byte[] bytes)
    {
        using var input = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }

    private static int Page(XElement? result, string name) => int.TryParse(result?.Element(ApiNs + name).Value(), out var page) ? page : 1;

    public static string Stamp(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", Invariant);

    private static DateTime? Timestamp(string? text) =>
        DateTime.TryParse(text, Invariant, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    private static NavException Unreadable(string operation) => new(200, "INVALID_RESPONSE", $"{operation} answer could not be read", [], null, answered: false);
}
