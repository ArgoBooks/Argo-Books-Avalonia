using System.Text.Json;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Asks the US Census Bureau's free geocoder which places, county subdivisions, counties and school districts one street address lies in.</summary>
public class UsCensusGeocoder
{
    private const string Endpoint = "https://geocoding.geo.census.gov/geocoder/geographies/address";
    private const string Options = "benchmark=Public_AR_Current&vintage=Current_Current&layers=all&format=json";
    private const int ZipLength = 5;

    // The geocoder's layer names, as its geographies answer spells them, and the key prefix each becomes.
    private static readonly Dictionary<string, string> Layers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Incorporated Places"] = "place",
        ["Census Designated Places"] = "place",
        ["County Subdivisions"] = "cousub",
        ["Counties"] = "county",
        ["Unified School Districts"] = "unsd",
        ["Elementary School Districts"] = "elsd",
        ["Secondary School Districts"] = "scsd",
    };

    private readonly HttpClient _http;

    public UsCensusGeocoder(HttpMessageHandler? handler = null)
    {
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
    }

    /// <summary>The Census keys the edition maps to local tax areas, such as "place:3918000"; empty when the address can't be matched or the geocoder can't be reached.</summary>
    public async Task<IReadOnlyList<string>> LookupAsync(Address address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        string street = (address.Street ?? string.Empty).Trim();
        string city = (address.City ?? string.Empty).Trim();
        string state = (address.State ?? string.Empty).Trim();
        string zip = (address.ZipCode ?? string.Empty).Trim();
        if (zip.Length > ZipLength)
        {
            zip = zip[..ZipLength];
        }

        // The geocoder needs the street with either the ZIP code or the city and state.
        if (street.Length == 0 || (zip.Length == 0 && (city.Length == 0 || state.Length == 0)))
        {
            return [];
        }

        var parts = new List<string> { "street=" + Uri.EscapeDataString(street) };
        if (city.Length > 0)
        {
            parts.Add("city=" + Uri.EscapeDataString(city));
        }

        if (state.Length > 0)
        {
            parts.Add("state=" + Uri.EscapeDataString(state));
        }

        if (zip.Length > 0)
        {
            parts.Add("zip=" + Uri.EscapeDataString(zip));
        }

        string url = $"{Endpoint}?{string.Join('&', parts)}&{Options}";

        try
        {
            using HttpResponseMessage response = await _http.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using JsonDocument json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
            return Keys(json.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
                                       or InvalidOperationException or IOException)
        {
            // Offline, timed out or an unexpected answer: the owner picks the area from the list instead.
            return [];
        }
    }

    private static IReadOnlyList<string> Keys(JsonElement root)
    {
        if (!root.TryGetProperty("result", out JsonElement result)
            || !result.TryGetProperty("addressMatches", out JsonElement matches)
            || matches.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<SortedSet<string>> found = matches.EnumerateArray().Select(MatchKeys).ToList();

        // Two matches in different places can't say which one the employee is at.
        if (found.Count == 0 || found.Skip(1).Any(other => !other.SetEquals(found[0])))
        {
            return [];
        }

        return found[0].ToList();
    }

    private static SortedSet<string> MatchKeys(JsonElement match)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        if (match.ValueKind != JsonValueKind.Object
            || !match.TryGetProperty("geographies", out JsonElement geographies)
            || geographies.ValueKind != JsonValueKind.Object)
        {
            return keys;
        }

        foreach (JsonProperty layer in geographies.EnumerateObject())
        {
            if (!Layers.TryGetValue(layer.Name, out string? prefix) || layer.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement area in layer.Value.EnumerateArray())
            {
                if (area.ValueKind == JsonValueKind.Object
                    && area.TryGetProperty("GEOID", out JsonElement geoid)
                    && geoid.ValueKind == JsonValueKind.String
                    && geoid.GetString() is { Length: > 0 } id)
                {
                    keys.Add($"{prefix}:{id}");
                }
            }
        }

        return keys;
    }
}
