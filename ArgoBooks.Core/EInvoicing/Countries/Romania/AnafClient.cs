using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>What ANAF's validator said about a file: ok, or the rules it broke.</summary>
public sealed record AnafValidation(bool Ok, IReadOnlyList<string> Messages);

/// <summary>ANAF's answer to an upload: the upload index (index_incarcare), or the reasons it refused the file.</summary>
public sealed record AnafUpload(string? Index, IReadOnlyList<string> Errors);

/// <summary>ANAF's answer to stareMesaj: ok, nok, in prelucrare or XML cu erori nepreluat de sistem, with the download ID once there is an answer.</summary>
public sealed record AnafState(string? State, string? DownloadId, IReadOnlyList<string> Errors)
{
    public const string Accepted = "ok";
    public const string Rejected = "nok";
    public const string Processing = "in prelucrare";
    public const string Unreadable = "XML cu erori nepreluat de sistem";
}

/// <summary>One message in ANAF's list: a received invoice, an error file or a sent invoice's answer.</summary>
public sealed record AnafMessage(string Id, string Type, string? Cif, string? UploadIndex, string? Details, DateTime? CreatedAt)
{
    public const string ReceivedInvoice = "FACTURA PRIMITA";
}

/// <summary>ANAF's list of messages, or the error it gave instead, such as "Nu exista mesaje in ultimele 15 zile".</summary>
public sealed record AnafMessageList(IReadOnlyList<AnafMessage> Messages, string? Error)
{
    public bool NoMessages => Error != null && Error.StartsWith("Nu exista mesaje", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A downloaded message: ANAF's ZIP, or the error it gave instead.</summary>
public sealed record AnafDownload(byte[]? Zip, string? Error);

/// <summary>
/// Calls RO e-Factura: the validator and the CUI lookup on ANAF's public host, and upload, uploadb2c, stareMesaj,
/// listaMesajeFactura and descarcare on the certificate host, through the HTTP client it is given.
/// </summary>
public sealed class AnafClient(HttpClient http, EInvoiceEnvironment environment = EInvoiceEnvironment.Production)
{
    public const string ValidatorUrl = "https://webservicesp.anaf.ro/prod/FCTEL/rest/validare/";
    public const string LookupUrl = "https://webservicesp.anaf.ro/api/PlatitorTvaRest/v9/tva";

    public static string CertificateHost(EInvoiceEnvironment environment) => environment == EInvoiceEnvironment.Production
        ? "https://webserviceapl.anaf.ro/prod/FCTEL/rest/"
        : "https://webserviceapl.anaf.ro/test/FCTEL/rest/";

    private string Host => CertificateHost(environment);

    /// <summary>Checks a file with ANAF's validator: FACT1 for an invoice, FCN for a credit note.</summary>
    public async Task<AnafValidation> ValidateAsync(byte[] xml, bool creditNote, CancellationToken cancellationToken)
    {
        var body = await PostAsync(ValidatorUrl + (creditNote ? "FCN" : "FACT1"), Xml(xml), cancellationToken);
        using var json = Json(body);
        var root = json.RootElement;
        var state = Text(root, "stare");
        var messages = new List<string>();
        if (root.TryGetProperty("Messages", out var list) && list.ValueKind == JsonValueKind.Array)
            messages.AddRange(list.EnumerateArray().Select(m => Text(m, "message")).OfType<string>());
        if (state == null)
            throw new AnafException(Text(root, "eroare") ?? Text(root, "message") ?? AnafMessages.UnclearAnswer);
        return new AnafValidation(string.Equals(state, "ok", StringComparison.OrdinalIgnoreCase), messages);
    }

    /// <summary>Uploads a file: to uploadb2c for a consumer, to upload otherwise, with extern=DA for a customer outside Romania.</summary>
    public async Task<AnafUpload> UploadAsync(byte[] xml, string standard, string cif, bool consumer, bool foreignBuyer, CancellationToken cancellationToken)
    {
        var query = $"?standard={standard}&cif={Uri.EscapeDataString(cif)}" + (foreignBuyer ? "&extern=DA" : string.Empty);
        var body = await PostAsync(Host + (consumer ? "uploadb2c" : "upload") + query, Xml(xml), cancellationToken);
        var root = Load(body).Root ?? throw new AnafException(AnafMessages.UnclearAnswer);
        var errors = Errors(root);
        var index = (string?)root.Attribute("index_incarcare");
        var ok = (string?)root.Attribute("ExecutionStatus") == "0";
        if (ok && !string.IsNullOrWhiteSpace(index))
            return new AnafUpload(index.Trim(), []);
        return new AnafUpload(null, errors.Count > 0 ? errors : [AnafMessages.UnclearAnswer]);
    }

    /// <summary>Asks where an upload stands.</summary>
    public async Task<AnafState> StateAsync(string uploadIndex, CancellationToken cancellationToken)
    {
        var body = await GetAsync(Host + "stareMesaj?id_incarcare=" + Uri.EscapeDataString(uploadIndex), cancellationToken);
        var root = Load(body).Root ?? throw new AnafException(AnafMessages.UnclearAnswer);
        var state = ((string?)root.Attribute("stare"))?.Trim();
        var id = ((string?)root.Attribute("id_descarcare"))?.Trim();
        return new AnafState(string.IsNullOrEmpty(state) ? null : state, string.IsNullOrEmpty(id) ? null : id, Errors(root));
    }

    /// <summary>Downloads a message: the signed invoice, or the errors, as ANAF's ZIP.</summary>
    public async Task<AnafDownload> DownloadAsync(string id, CancellationToken cancellationToken)
    {
        var body = await GetAsync(Host + "descarcare?id=" + Uri.EscapeDataString(id), cancellationToken);
        if (AnafZip.IsZip(body))
            return new AnafDownload(body, null);
        try
        {
            using var json = Json(body);
            return new AnafDownload(null, Text(json.RootElement, "eroare") ?? AnafMessages.UnclearAnswer);
        }
        catch (AnafException)
        {
            return new AnafDownload(null, AnafMessages.UnclearAnswer);
        }
    }

    /// <summary>The messages of the last 1 to 60 days for a CUI, filtered by P for received invoices, T for sent, E for errors or R for buyers' messages.</summary>
    public async Task<AnafMessageList> ListAsync(int days, string cif, string? filter, CancellationToken cancellationToken)
    {
        var url = $"{Host}listaMesajeFactura?zile={Math.Clamp(days, 1, 60).ToString(CultureInfo.InvariantCulture)}&cif={Uri.EscapeDataString(cif)}"
                  + (filter == null ? string.Empty : "&filtru=" + filter);
        var body = await GetAsync(url, cancellationToken);
        using var json = Json(body);
        var root = json.RootElement;
        if (Text(root, "eroare") is { } error)
            return new AnafMessageList([], error);
        var messages = new List<AnafMessage>();
        if (root.TryGetProperty("mesaje", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in list.EnumerateArray())
            {
                if (Text(m, "id") is not { } id)
                    continue;
                messages.Add(new AnafMessage(id, Text(m, "tip") ?? string.Empty, Text(m, "cif"), Text(m, "id_solicitare"), Text(m, "detalii"),
                    AnafTime(Text(m, "data_creare"))));
            }
        }
        return new AnafMessageList(messages, null);
    }

    /// <summary>Looks a CUI up in ANAF's register of taxpayers for the given day.</summary>
    public async Task<JsonDocument> LookUpAsync(string cui, DateOnly day, CancellationToken cancellationToken)
    {
        var number = long.Parse(cui, CultureInfo.InvariantCulture);
        var request = $"[{{\"cui\": {number.ToString(CultureInfo.InvariantCulture)}, \"data\": \"{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}\"}}]";
        var body = await PostAsync(LookupUrl, new StringContent(request, Encoding.UTF8, "application/json"), cancellationToken);
        return Json(body);
    }

    /// <summary>A time in ANAF's yyyyMMddHHmm form, which is Romanian local time, as UTC.</summary>
    public static DateTime? AnafTime(string? text)
    {
        if (text == null || !DateTime.TryParseExact(text.Trim(), "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return null;
        try
        {
            return TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest"));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return DateTime.SpecifyKind(local.AddHours(-2), DateTimeKind.Utc);
        }
    }

    private static ByteArrayContent Xml(byte[] xml)
    {
        var content = new ByteArrayContent(xml);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain") { CharSet = "utf-8" };
        return content;
    }

    private async Task<byte[]> PostAsync(string url, HttpContent content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        return await SendAsync(request, cancellationToken);
    }

    private async Task<byte[]> GetAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync(request, cancellationToken);
    }

    private async Task<byte[]> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        // ANAF answers a bad request with its own error body, so only the statuses that say nothing about the file are thrown.
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
            || (int)response.StatusCode >= 500 || body.Length == 0)
            throw new HttpRequestException($"ANAF answered {(int)response.StatusCode}", null, response.StatusCode);
        return body;
    }

    private static List<string> Errors(XElement root) =>
        root.Elements().Where(e => e.Name.LocalName is "Errors" or "Error")
            .Select(e => ((string?)e.Attribute("errorMessage"))?.Trim()).OfType<string>().Where(m => m.Length > 0).ToList();

    private static XDocument Load(byte[] body)
    {
        try
        {
            return EInvoiceXml.Load(body);
        }
        catch (XmlException)
        {
            throw new AnafException(AnafMessages.UnclearAnswer);
        }
    }

    private static JsonDocument Json(byte[] body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new AnafException(AnafMessages.UnclearAnswer);
        }
    }

    internal static string? Text(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
            return null;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}

/// <summary>A call ANAF answered without doing what was asked, such as an unknown upload index or a CUI with no SPV rights.</summary>
public sealed class AnafException(string message) : Exception(message);
