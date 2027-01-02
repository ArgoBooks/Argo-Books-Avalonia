using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>Which way a file sent through Argo goes: a copy from the client, changes from the accountant, a franchise template from head office, or a location's monthly report.</summary>
public enum TransferKind
{
    Copy,
    Changes,
    Template,
    Report
}

/// <summary>A locked file to send through Argo, with what the website needs to email the other side.</summary>
public sealed record TransferUpload
{
    public required TransferKind Kind { get; init; }
    public required string FilePath { get; init; }
    public required string CompanyId { get; init; }
    public string? CompanyName { get; init; }
    public string? OwnerName { get; init; }
    public string? CopyId { get; init; }
    public DateTime? DividingDate { get; init; }
    public string? Note { get; init; }
    public string? AccountantEmail { get; init; }
    public string? ClientEmail { get; init; }
}

/// <summary>A file the website holds now, and whether it emailed the other side a link to it.</summary>
public sealed record TransferSent(string TransferId, string? DownloadUrl, bool Emailed);

/// <summary>A file sent through Argo, as the website lists it for a company.</summary>
public sealed record TransferItem(string TransferId, TransferKind Kind, string? CopyId, string? From, string? Note, string? DownloadUrl,
    DateTime? SentAt, DateTime? AcceptedAt, string State);

/// <summary>Sending through Argo failed, with the website's own words when it gave any.</summary>
public sealed class AccountantTransferException(string? message, string? code = null, Exception? inner = null)
    : Exception(message ?? "Sending through Argo failed.", inner)
{
    /// <summary>The website's error code, such as UNAUTHORIZED, or null when it could not be reached.</summary>
    public string? Code { get; } = code;

    /// <summary>The website's message, which is meant for the person, or null when it could not be reached.</summary>
    public string? ServerMessage { get; } = message;
}

/// <summary>Sending copies and changes files through Argo, behind an interface so tests can give their own answers.</summary>
public interface IAccountantTransfers
{
    /// <summary>Uploads the locked file in chunks, and once it is whole the website emails the other side a download link.</summary>
    /// <exception cref="AccountantTransferException">The website refused the file or could not be reached.</exception>
    Task<TransferSent> UploadAsync(TransferUpload upload, string licenceKey, string deviceId, IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>The files sent through Argo for a company, newest first, or null when the website could not be reached.</summary>
    Task<IReadOnlyList<TransferItem>?> ListForCompanyAsync(string licenceKey, string deviceId, string companyId, CancellationToken cancellationToken = default);

    /// <summary>Downloads a file the website holds to <paramref name="outputPath"/>.</summary>
    /// <exception cref="AccountantTransferException">The file is gone or could not be downloaded.</exception>
    Task DownloadAsync(string downloadUrl, string outputPath, CancellationToken cancellationToken = default);

    /// <summary>Tells the website the client accepted the changes, so the accountant's client list shows it.</summary>
    Task MarkAcceptedAsync(string licenceKey, string deviceId, string companyId, string transferId, string? acceptedBy,
        CancellationToken cancellationToken = default);
}

/// <summary>Talks to the website's transfer endpoints: start, chunks and finish for an upload, and the status list for what has arrived.</summary>
public sealed class AccountantTransferClient(HttpClient? httpClient = null, IErrorLogger? errorLogger = null) : IAccountantTransfers
{
    // Chunks are up to 8 MB, which a slow connection takes minutes to send.
    private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromMinutes(10) };
    private const string Base = ApiConfig.BaseUrl + "/api/accountant/transfer/";

    private readonly HttpClient _http = httpClient ?? SharedClient;

    public async Task<TransferSent> UploadAsync(TransferUpload upload, string licenceKey, string deviceId, IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var size = new FileInfo(upload.FilePath).Length;
        string sha;
        await using (var file = File.OpenRead(upload.FilePath))
            sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken));

        var start = await PostAsync("upload.php", new Dictionary<string, object?>
        {
            ["action"] = "start",
            ["license_key"] = licenceKey,
            ["device_id"] = deviceId,
            ["kind"] = KindName(upload.Kind),
            ["company_id"] = upload.CompanyId,
            ["company_name"] = upload.CompanyName,
            ["owner_name"] = upload.OwnerName,
            ["copy_id"] = upload.CopyId,
            ["dividing_date"] = upload.DividingDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["size_bytes"] = size,
            ["sha256"] = sha,
            ["note"] = upload.Note,
            ["accountant_email"] = upload.AccountantEmail,
            ["client_email"] = upload.ClientEmail
        }, cancellationToken);

        var transferId = Str(start, "transfer_id") ?? throw new AccountantTransferException(null);
        var token = Str(start, "upload_token") ?? throw new AccountantTransferException(null);
        var chunkUrl = Str(start, "chunk_url") ?? throw new AccountantTransferException(null);
        var chunkBytes = Math.Max(64 * 1024, Long(start, "chunk_bytes") ?? 8L * 1024 * 1024);

        try
        {
            await SendChunksAsync(upload.FilePath, size, chunkUrl, token, chunkBytes, progress, cancellationToken);
            var finished = await PostAsync("upload.php", new Dictionary<string, object?>
            {
                ["action"] = "finish",
                ["transfer_id"] = transferId,
                ["upload_token"] = token
            }, cancellationToken);
            var transfer = finished.TryGetProperty("transfer", out var t) ? t : default;
            return new TransferSent(transferId, Str(transfer, "download_url"), Bool(finished, "emailed"));
        }
        catch
        {
            await CancelQuietlyAsync(transferId, token);
            throw;
        }
    }

    private async Task SendChunksAsync(string path, long size, string chunkUrl, string token, long chunkBytes, IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[chunkBytes];
        await using var file = File.OpenRead(path);
        long offset = 0;
        while (offset < size)
        {
            var read = await file.ReadAtLeastAsync(buffer, (int)Math.Min(chunkBytes, size - offset), throwOnEndOfStream: false, cancellationToken);
            if (read == 0)
                break;

            using var request = new HttpRequestMessage(HttpMethod.Post, chunkUrl + offset.ToString(CultureInfo.InvariantCulture));
            request.Headers.Add("X-Upload-Token", token);
            request.Content = new ByteArrayContent(buffer, 0, read);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var answer = await SendAsync(request, cancellationToken);
            offset = Long(answer, "received_bytes") ?? offset + read;
            file.Position = offset;
            progress?.Report(size == 0 ? 1 : (double)offset / size);
        }
    }

    private async Task CancelQuietlyAsync(string transferId, string token)
    {
        try
        {
            await PostAsync("upload.php", new Dictionary<string, object?>
            {
                ["action"] = "cancel",
                ["transfer_id"] = transferId,
                ["upload_token"] = token
            }, CancellationToken.None);
        }
        catch (AccountantTransferException)
        {
            // An upload left unfinished is deleted by the website's daily cleanup.
        }
    }

    public async Task<IReadOnlyList<TransferItem>?> ListForCompanyAsync(string licenceKey, string deviceId, string companyId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var answer = await PostAsync("status.php", new Dictionary<string, object?>
            {
                ["license_key"] = licenceKey,
                ["device_id"] = deviceId,
                ["company_id"] = companyId
            }, cancellationToken);
            return ReadTransfers(answer);
        }
        catch (AccountantTransferException ex)
        {
            errorLogger?.LogWarning($"Listing files sent through Argo failed: {ex.Message}");
            return null;
        }
    }

    internal static IReadOnlyList<TransferItem> ReadTransfers(JsonElement answer)
    {
        if (!answer.TryGetProperty("transfers", out var list) || list.ValueKind != JsonValueKind.Array)
            return [];
        return
        [
            .. list.EnumerateArray()
                .Where(t => Str(t, "transfer_id") != null)
                .Select(t => new TransferItem(Str(t, "transfer_id")!, KindOf(Str(t, "kind")),
                    Str(t, "copy_id"), Str(t, "from"), Str(t, "note"), Str(t, "download_url"), Date(t, "created_at"), Date(t, "accepted_at"),
                    Str(t, "state") ?? string.Empty))
        ];
    }

    /// <summary>The website's name for a kind of file.</summary>
    internal static string KindName(TransferKind kind) => kind switch
    {
        TransferKind.Copy => "copy",
        TransferKind.Template => "template",
        TransferKind.Report => "report",
        _ => "changes"
    };

    private static TransferKind KindOf(string? name) => name switch
    {
        "copy" => TransferKind.Copy,
        "template" => TransferKind.Template,
        "report" => TransferKind.Report,
        _ => TransferKind.Changes
    };

    public async Task DownloadAsync(string downloadUrl, string outputPath, CancellationToken cancellationToken = default)
    {
        if (!downloadUrl.StartsWith(ApiConfig.BaseUrl + "/", StringComparison.OrdinalIgnoreCase))
            throw new AccountantTransferException(null, "NOT_ARGO");
        try
        {
            using var response = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new AccountantTransferException(null, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
            await using var output = File.Create(outputPath);
            await response.Content.CopyToAsync(output, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new AccountantTransferException(null, null, ex);
        }
    }

    public async Task MarkAcceptedAsync(string licenceKey, string deviceId, string companyId, string transferId, string? acceptedBy,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await PostAsync("status.php", new Dictionary<string, object?>
            {
                ["action"] = "accept",
                ["license_key"] = licenceKey,
                ["device_id"] = deviceId,
                ["company_id"] = companyId,
                ["transfer_id"] = transferId,
                ["accepted_by"] = acceptedBy
            }, cancellationToken);
        }
        catch (AccountantTransferException ex)
        {
            errorLogger?.LogWarning($"Telling the website the changes were accepted failed: {ex.Message}");
        }
    }

    private Task<JsonElement> PostAsync(string endpoint, Dictionary<string, object?> body, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Base + endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        return SendAsync(request, cancellationToken, dispose: true);
    }

    /// <summary>Sends the request and returns the answer when it says success, otherwise throws with the website's message.</summary>
    private async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken, bool dispose = false)
    {
        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            JsonElement answer;
            try
            {
                using var document = JsonDocument.Parse(text);
                answer = document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new AccountantTransferException(null, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), ex);
            }
            if (!Bool(answer, "success"))
                throw new AccountantTransferException(Str(answer, "message"), Str(answer, "errorCode"));
            return answer;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            errorLogger?.LogWarning($"Transfer request {request.RequestUri?.AbsolutePath} failed: {ex.Message}");
            throw new AccountantTransferException(null, null, ex);
        }
        finally
        {
            if (dispose)
                request.Dispose();
        }
    }

    private static string? Str(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool Bool(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static long? Long(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : null;

    private static DateTime? Date(JsonElement json, string name) =>
        Str(json, name) is { Length: > 0 } text
        && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : null;
}
