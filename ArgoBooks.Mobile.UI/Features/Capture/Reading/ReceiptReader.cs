using ArgoBooks.Core.Services;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Platform;
using System.Text.Json;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Reading;

public enum ReadResult { Read, Offline, LimitReached, NotAReceipt, TryAgain }

public sealed record ReadOutcome(ReadResult Result, ReceiptRead? Read = null)
{
    public static ReadOutcome Offline { get; } = new(ReadResult.Offline);
}

/// <summary>Reads a saved receipt with the AI; never throws, and never touches the files it is given.</summary>
public interface IReceiptReader
{
    Task<ReadOutcome> ReadAsync(IReadOnlyList<string> files, bool fromScanner, CancellationToken ct = default);
}

/// <summary>How many free reads are left this month, for the free plan only.</summary>
public interface IReadAllowance
{
    /// <summary>Reads left, or null when the plan has no monthly count to show.</summary>
    Task<int?> RemainingAsync(PhoneSnapshot? books);

    Task UsedOneAsync();
}

/// <summary>Reads through the AI service the computer uses, signed in as this phone.</summary>
public sealed class AiReceiptReader : IReceiptReader
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(180) };

    public async Task<ReadOutcome> ReadAsync(IReadOnlyList<string> files, bool fromScanner, CancellationToken ct = default)
    {
        if (!MobileApp.Connectivity.IsOnline)
            return ReadOutcome.Offline;
        var copy = await ReadingCopy.MakeAsync(files, ct).ConfigureAwait(false);
        if (copy is null)
            return new ReadOutcome(ReadResult.NotAReceipt);

        var auth = (await DeviceApiAuth.CreateAsync(MobileApp.SecureStore).ConfigureAwait(false)).ForCompany(MobileApp.Books?.DeviceToken);
        using var service = new GeminiReceiptScannerService(ApiConfig.BaseUrl, auth, httpClient: Http, phoneReads: true);
        // The scanner has already flattened and cleaned its pages, so they go as they are; imported photos get the usual clean-up.
        var result = await service.ScanReceiptAsync(copy.Value.Bytes, copy.Value.FileName, skipPreprocessing: fromScanner || copy.Value.IsPdf, ct)
            .ConfigureAwait(false);
        return Outcome(result, MobileApp.Connectivity.IsOnline);
    }

    /// <summary>Turns the service's answer into one of the plain outcomes the screens show.</summary>
    public static ReadOutcome Outcome(ReceiptScanResult result, bool online)
    {
        if (result.IsSuccess)
            return new ReadOutcome(ReadResult.Read, ReceiptRead.From(result));
        if (result.IsScanLimitReached)
            return new ReadOutcome(ReadResult.LimitReached);
        if (!online || result.ErrorMessage?.StartsWith("Network", StringComparison.OrdinalIgnoreCase) == true)
            return ReadOutcome.Offline;
        if (result.ErrorCode is null && result.ErrorMessage?.Contains("valid receipt", StringComparison.OrdinalIgnoreCase) == true)
            return new ReadOutcome(ReadResult.NotAReceipt);
        return new ReadOutcome(ReadResult.TryAgain);
    }
}

/// <summary>The month's count from the server for the company's plan, or the phone's own count when the server can't be asked.</summary>
public sealed class PhoneReadAllowance(ISecureStore? store = null) : IReadAllowance
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(5);
    private static readonly object Sync = new();
    private static (string Token, int? Remaining, DateTime At)? _known;

    public async Task<int?> RemainingAsync(PhoneSnapshot? books)
    {
        if (books is null)
            return null;
        if (MobileApp.Books?.DeviceToken is { } token && await FromServerAsync(token).ConfigureAwait(false) is { } server)
            return server.Remaining;
        if (!string.Equals(books.Company.Plan, SnapPlans.Free, StringComparison.OrdinalIgnoreCase))
            return null;
        var used = await ScanUsageStore.GetCountAsync(store ?? MobileApp.SecureStore).ConfigureAwait(false);
        return ScanQuota.Remaining(used);
    }

    public Task UsedOneAsync()
    {
        lock (Sync)
            _known = null;
        return ScanUsageStore.IncrementAsync(store ?? MobileApp.SecureStore);
    }

    /// <summary>Reads the server's answer: true with the reads left on the free plan, or with null on a plan with no count to show.</summary>
    public static bool ServerRemaining(string json, out int? remaining)
    {
        remaining = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True
                || !root.TryGetProperty("tier", out var tier) || tier.ValueKind != JsonValueKind.String)
                return false;
            if (!string.Equals(tier.GetString(), "free", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!root.TryGetProperty("remaining", out var left) || !left.TryGetInt32(out var count))
                return false;
            remaining = Math.Max(0, count);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<ServerCount?> FromServerAsync(string token)
    {
        lock (Sync)
        {
            if (_known is { } known && known.Token == token && DateTime.UtcNow - known.At < KeepFor)
                return new ServerCount(known.Remaining);
        }
        if (!MobileApp.Connectivity.IsOnline)
            return null;
        try
        {
            using var body = new MemoryStream();
            using (var writer = new Utf8JsonWriter(body))
            {
                writer.WriteStartObject();
                writer.WriteString("action", "check");
                writer.WriteString("sync_device_token", token);
                writer.WriteEndObject();
            }
            using var content = new ByteArrayContent(body.ToArray());
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            using var response = await Http.PostAsync(ApiConfig.BaseUrl + "/api/receipt/usage.php", content).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!ServerRemaining(json, out var remaining))
                return null;
            lock (Sync)
                _known = (token, remaining, DateTime.UtcNow);
            return new ServerCount(remaining);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }
}

internal sealed record ServerCount(int? Remaining);
