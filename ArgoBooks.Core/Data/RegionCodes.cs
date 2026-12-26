using System.Globalization;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Us;

namespace ArgoBooks.Core.Data;

/// <summary>The two-letter code of a Canadian province or US state, which rules files match regions by.</summary>
public static class RegionCodes
{
    private static readonly Dictionary<string, string> CanadianProvinces = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AB"] = "Alberta",
        ["BC"] = "British Columbia",
        ["MB"] = "Manitoba",
        ["NB"] = "New Brunswick",
        ["NL"] = "Newfoundland and Labrador",
        ["NT"] = "Northwest Territories",
        ["NS"] = "Nova Scotia",
        ["NU"] = "Nunavut",
        ["ON"] = "Ontario",
        ["PE"] = "Prince Edward Island",
        ["QC"] = "Quebec",
        ["SK"] = "Saskatchewan",
        ["YT"] = "Yukon",
    };

    /// <summary>The region's code when the country is Canada or the US and the region is a code or an English or accented name, otherwise the region trimmed, or null when blank.</summary>
    public static string? Normalize(string? country, string? region)
    {
        if (string.IsNullOrWhiteSpace(region))
        {
            return null;
        }

        string trimmed = region.Trim();
        return Countries.Find(country)?.Code switch
        {
            "CA" => CanadianProvince(trimmed) ?? trimmed,
            "US" => UsStates.CodeOf(trimmed) ?? trimmed,
            "ES" => SpanishTerritory(trimmed) ?? trimmed,
            _ => trimmed
        };
    }

    // The Canary Islands' two provinces share one tax, so both match the rules file's one region for the islands.
    private static string? SpanishTerritory(string value) =>
        CanaryIslands.Contains(WithoutAccents(value)) ? "Canarias" : null;

    private static readonly HashSet<string> CanaryIslands = new(StringComparer.OrdinalIgnoreCase)
    {
        "Canarias", "Islas Canarias", "Canary Islands", "Las Palmas", "Santa Cruz de Tenerife"
    };

    /// <summary>The code of the Canadian province or US state the region names, or elsewhere the region trimmed; null when it is blank or names no province or state.</summary>
    public static string? Known(string? country, string? region)
    {
        string? code = Normalize(country, region);
        return Countries.Find(country)?.Code switch
        {
            "CA" => code != null && CanadianProvinces.ContainsKey(code) ? code : null,
            "US" => UsStates.CodeOf(code) != null ? code : null,
            _ => code
        };
    }

    /// <summary>The English name of a Canadian province or US state code, or the code itself elsewhere.</summary>
    public static string NameOf(string? country, string code) => Countries.Find(country)?.Code switch
    {
        "CA" => CanadianProvinces.GetValueOrDefault(code, code),
        "US" => UsStates.Name(code),
        _ => code
    };

    private static string? CanadianProvince(string value)
    {
        if (CanadianProvinces.ContainsKey(value))
        {
            return value.ToUpperInvariant();
        }

        string plain = WithoutAccents(value);
        return CanadianProvinces.FirstOrDefault(p => string.Equals(p.Value, plain, StringComparison.OrdinalIgnoreCase)).Key;
    }

    // Older files hold the province as typed, so French spellings such as Québec must match too.
    private static string WithoutAccents(string value) =>
        new(value.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .ToArray());
}
