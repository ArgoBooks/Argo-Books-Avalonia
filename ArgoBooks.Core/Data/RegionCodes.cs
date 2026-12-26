using System.Globalization;
using System.Text;
using ArgoBooks.Core.Services.Payroll.Us;

namespace ArgoBooks.Core.Data;

/// <summary>The two-letter code of a Canadian province, US state, Indian state or union territory, or Pakistani province, which rules files match regions by.</summary>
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

    // ISO 3166-2:IN codes, so a sale's state and the business's own compare the same whether typed as a code or a name.
    private static readonly Dictionary<string, string> IndianStates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AN"] = "Andaman and Nicobar Islands",
        ["AP"] = "Andhra Pradesh",
        ["AR"] = "Arunachal Pradesh",
        ["AS"] = "Assam",
        ["BR"] = "Bihar",
        ["CH"] = "Chandigarh",
        ["CG"] = "Chhattisgarh",
        ["DH"] = "Dadra and Nagar Haveli and Daman and Diu",
        ["DL"] = "Delhi",
        ["GA"] = "Goa",
        ["GJ"] = "Gujarat",
        ["HR"] = "Haryana",
        ["HP"] = "Himachal Pradesh",
        ["JK"] = "Jammu and Kashmir",
        ["JH"] = "Jharkhand",
        ["KA"] = "Karnataka",
        ["KL"] = "Kerala",
        ["LA"] = "Ladakh",
        ["LD"] = "Lakshadweep",
        ["MP"] = "Madhya Pradesh",
        ["MH"] = "Maharashtra",
        ["MN"] = "Manipur",
        ["ML"] = "Meghalaya",
        ["MZ"] = "Mizoram",
        ["NL"] = "Nagaland",
        ["OD"] = "Odisha",
        ["PY"] = "Puducherry",
        ["PB"] = "Punjab",
        ["RJ"] = "Rajasthan",
        ["SK"] = "Sikkim",
        ["TN"] = "Tamil Nadu",
        ["TS"] = "Telangana",
        ["TR"] = "Tripura",
        ["UP"] = "Uttar Pradesh",
        ["UK"] = "Uttarakhand",
        ["WB"] = "West Bengal",
    };

    // Older codes and spellings still seen in addresses, each with the code it means now.
    private static readonly Dictionary<string, string> IndianAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CT"] = "CG",
        ["OR"] = "OD",
        ["UT"] = "UK",
        ["TG"] = "TS",
        ["DN"] = "DH",
        ["DD"] = "DH",
        ["Orissa"] = "OD",
        ["Uttaranchal"] = "UK",
        ["Pondicherry"] = "PY",
        ["Tamilnadu"] = "TN",
        ["NCT of Delhi"] = "DL",
        ["New Delhi"] = "DL",
        ["Jammu & Kashmir"] = "JK",
        ["Andaman & Nicobar Islands"] = "AN",
        ["Daman and Diu"] = "DH",
        ["Dadra and Nagar Haveli"] = "DH",
    };

    private static readonly Dictionary<string, string> PakistaniProvinces = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BA"] = "Balochistan",
        ["GB"] = "Gilgit-Baltistan",
        ["IS"] = "Islamabad",
        ["JK"] = "Azad Jammu and Kashmir",
        ["KP"] = "Khyber Pakhtunkhwa",
        ["PB"] = "Punjab",
        ["SD"] = "Sindh",
    };

    private static readonly Dictionary<string, string> PakistaniAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Islamabad Capital Territory"] = "IS",
        ["ICT"] = "IS",
        ["Baluchistan"] = "BA",
        ["KPK"] = "KP",
        ["Khyber-Pakhtunkhwa"] = "KP",
        ["Azad Kashmir"] = "JK",
    };

    /// <summary>The region's code when the country is Canada, the US, India or Pakistan and the region is a code or an English or accented name, otherwise the region trimmed, or null when blank.</summary>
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
            "IN" => CodeIn(IndianStates, IndianAliases, trimmed) ?? trimmed,
            "PK" => CodeIn(PakistaniProvinces, PakistaniAliases, trimmed) ?? trimmed,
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

    /// <summary>The code of the Canadian, Indian or Pakistani province or the US or Indian state the region names, or elsewhere the region trimmed; null when it is blank or names none.</summary>
    public static string? Known(string? country, string? region)
    {
        string? code = Normalize(country, region);
        return Countries.Find(country)?.Code switch
        {
            "CA" => code != null && CanadianProvinces.ContainsKey(code) ? code : null,
            "US" => UsStates.CodeOf(code) != null ? code : null,
            "IN" => code != null && IndianStates.ContainsKey(code) ? code : null,
            "PK" => code != null && PakistaniProvinces.ContainsKey(code) ? code : null,
            _ => code
        };
    }

    /// <summary>The English name of a Canadian, Indian or Pakistani province or a US or Indian state code, or the code itself elsewhere.</summary>
    public static string NameOf(string? country, string code) => Countries.Find(country)?.Code switch
    {
        "CA" => CanadianProvinces.GetValueOrDefault(code, code),
        "US" => UsStates.Name(code),
        "IN" => IndianStates.GetValueOrDefault(code, code),
        "PK" => PakistaniProvinces.GetValueOrDefault(code, code),
        _ => code
    };

    private static string? CodeIn(Dictionary<string, string> names, Dictionary<string, string> aliases, string value)
    {
        if (names.ContainsKey(value))
        {
            return value.ToUpperInvariant();
        }

        string plain = WithoutAccents(value).Replace(" & ", " and ");
        return names.FirstOrDefault(p => string.Equals(p.Value, plain, StringComparison.OrdinalIgnoreCase)).Key
               ?? aliases.GetValueOrDefault(value);
    }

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
