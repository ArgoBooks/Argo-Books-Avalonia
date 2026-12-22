using System.Globalization;
using System.Net;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Client for Steamworks' Partner Financials API, which reads a partner's sales reports with a Financial API group key.</summary>
public class SteamApiClient
{
    private const string BaseUrl = "https://partner.steam-api.com/IPartnerFinancialsService/";
    private const string KeyHeader = "x-webapi-key";
    private const int MaxPages = 200;
    private const string GenericLabel = "Steamworks partner";
    public const string KeyMissingMessage = "Enter your Steam key first.";
    public const string KeyRejectedMessage = "Steam turned that key down. Copy the key from your Financial API group again, and if the group lists IP addresses, add this computer's.";
    public const string UnreachableMessage = "Could not reach Steam. Check your internet connection and try again.";
    public const string UnexpectedStatusMessage = "Steam returned an unexpected error (HTTP {0}).";
    private static readonly TimeSpan[] RetryWaits = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];

    private readonly HttpClient _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public SteamApiClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _delay = delay ?? Task.Delay;
    }

    public async Task<SteamValidationResult> ValidateKeyAsync(string key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            return new SteamValidationResult(false, null, KeyMissingMessage);

        var trimmed = key.Trim();
        try
        {
            var changed = await GetChangedDatesAsync(trimmed, "0", ct);
            var latest = LatestDate(changed.Dates);
            var partner = latest == null ? null : (await GetDaySalesAsync(trimmed, latest, ct)).PartnerName;
            return new SteamValidationResult(true, string.IsNullOrWhiteSpace(partner) ? GenericLabel : partner, null);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            return new SteamValidationResult(false, null, KeyRejectedMessage);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            return Unexpected(status);
        }
        catch (HttpRequestException)
        {
            return Unreachable();
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Unreachable();
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return Unexpected(HttpStatusCode.OK);
        }
    }

    public async Task<SteamChangedDates> GetChangedDatesAsync(string key, string highwatermark, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync(key, $"GetChangedDatesForPartner/v001/?highwatermark={Uri.EscapeDataString(highwatermark)}", ct);
        var response = Response(doc);

        var dates = new List<string>();
        if (response.TryGetProperty("dates", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var date in list.EnumerateArray())
            {
                if (date.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(date.GetString()))
                    dates.Add(date.GetString()!);
            }
        }

        // Without a new watermark the old one is kept, so the next sync asks again rather than starting over.
        return new SteamChangedDates(dates, Str(response, "result_highwatermark") ?? highwatermark);
    }

    public async Task<SteamDaySales> GetDaySalesAsync(string key, string rawDate, CancellationToken ct = default)
    {
        var rows = new List<SteamSalesRow>();
        var packages = new Dictionary<long, string>();
        var apps = new Dictionary<long, string>();
        var items = new Dictionary<(long, long), SteamGameItem>();
        string? partner = null;

        var sent = new HashSet<string>();
        var id = "0";
        for (var page = 0; page < MaxPages; page++)
        {
            sent.Add(id);
            using var doc = await GetJsonAsync(key, $"GetDetailedSales/v001/?date={DateParam(rawDate)}&highwatermark_id={Uri.EscapeDataString(id)}", ct);
            var response = Response(doc);

            foreach (var row in ArrayOf(response, "results"))
                rows.Add(ReadRow(row, rawDate));
            foreach (var p in ArrayOf(response, "package_info"))
                if (Str(p, "package_name") is { } name) packages[Long(p, "packageid")] = name;
            foreach (var a in ArrayOf(response, "app_info"))
                if (Str(a, "app_name") is { } name) apps[Long(a, "appid")] = name;
            foreach (var g in ArrayOf(response, "game_item_info"))
            {
                if (Str(g, "game_item_description") is not { } description) continue;
                var item = new SteamGameItem(Long(g, "appid"), Long(g, "game_item_id"), description);
                items[(item.AppId, item.GameItemId)] = item;
            }
            foreach (var p in ArrayOf(response, "partner_info"))
                partner ??= Str(p, "partner_name");

            var next = Str(response, "max_id");
            if (string.IsNullOrEmpty(next) || sent.Contains(next))
                break;
            id = next;
        }

        return new SteamDaySales(rawDate, rows, packages, apps, items.Values.ToList(), partner);
    }

    /// <summary>The most recent of Steam's dates, which come in no promised order and in more than one format.</summary>
    private static string? LatestDate(IReadOnlyList<string> dates)
    {
        string? latest = null;
        foreach (var date in dates)
        {
            if (latest == null || string.CompareOrdinal(Digits(date), Digits(latest)) > 0)
                latest = date;
        }
        return latest;
    }

    private static string Digits(string date) => new(date.Where(char.IsAsciiDigit).ToArray());

    /// <summary>Slashes are legal in a query and Steam's own examples send the date with them, so only the rest is escaped.</summary>
    private static string DateParam(string rawDate) =>
        Uri.EscapeDataString(rawDate).Replace("%2F", "/", StringComparison.OrdinalIgnoreCase);

    private static SteamValidationResult Unreachable() =>
        new(false, null, UnreachableMessage);

    private static SteamValidationResult Unexpected(HttpStatusCode status) =>
        new(false, null, string.Format(CultureInfo.InvariantCulture, UnexpectedStatusMessage, (int)status), (int)status);

    private async Task<JsonDocument> GetJsonAsync(string key, string path, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
            req.Headers.TryAddWithoutValidation(KeyHeader, key);

            using var resp = await _http.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync(ct);
                return JsonDocument.Parse(json);
            }

            var status = resp.StatusCode;
            var busy = status == HttpStatusCode.TooManyRequests || (int)status >= 500;
            if (!busy || attempt >= RetryWaits.Length)
                throw new HttpRequestException($"Steam returned HTTP {(int)status}.", null, status);

            await _delay(RetryWaits[attempt], ct);
        }
    }

    private static JsonElement Response(JsonDocument doc) =>
        doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("response", out var response)
            ? response
            : doc.RootElement;

    private static IEnumerable<JsonElement> ArrayOf(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray()
            : [];

    private static SteamSalesRow ReadRow(JsonElement row, string rawDate) => new(
        Str(row, "date") ?? rawDate,
        Str(row, "line_item_type") ?? "",
        Str(row, "package_sale_type"),
        Long(row, "packageid"),
        Long(row, "appid"),
        Long(row, "primary_appid"),
        Long(row, "game_item_id"),
        Str(row, "country_code"),
        (int)Long(row, "gross_units_sold"),
        (int)Long(row, "gross_units_returned"),
        Dec(row, "gross_sales_usd"),
        Dec(row, "gross_returns_usd"),
        Dec(row, "net_tax_usd"),
        (int)Long(row, "net_units_sold"),
        Dec(row, "net_sales_usd"),
        (int)Long(row, "additional_revenue_share_tier"));

    private static string? Str(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null
        };
    }

    /// <summary>Steam writes 64-bit numbers and money as strings, and other numbers as numbers, so both are read.</summary>
    private static decimal Dec(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return 0m;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDecimal(),
            JsonValueKind.String when !string.IsNullOrWhiteSpace(v.GetString()) =>
                decimal.Parse(v.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture),
            _ => 0m
        };
    }

    private static long Long(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number)
            return v.TryGetInt64(out var n) ? n : (long)v.GetDecimal();
        return (long)Dec(el, name);
    }
}
