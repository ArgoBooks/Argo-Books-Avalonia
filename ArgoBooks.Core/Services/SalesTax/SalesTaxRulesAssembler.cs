using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Reads a country's folder (rules.json plus any regions/*.json) into one rules file.</summary>
public static class SalesTaxRulesAssembler
{
    // The tool refuses unknown fields, so a misspelt field is caught here where the app would ignore it.
    private static readonly JsonSerializerOptions Strict = new()
    {
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>The folder's rules, or null when it is a stub or a dropped country.</summary>
    public static SalesTaxRules? Assemble(string countryFolder)
    {
        JsonObject root = ReadRoot(countryFolder);
        if (StateOf(root) != "ready")
        {
            return null;
        }

        root.Remove("implemented");
        var rules = root.Deserialize<SalesTaxRules>(Strict) ?? throw new JsonException($"{countryFolder} has no rules.");
        if (rules.FormatVersion == 0)
        {
            rules.FormatVersion = SalesTaxRules.CurrentFormatVersion;
        }

        string regions = Path.Combine(countryFolder, "regions");
        foreach (string file in Directory.Exists(regions) ? Directory.GetFiles(regions, "*.json").Order(StringComparer.Ordinal).ToArray() : [])
        {
            RegionFile region = JsonSerializer.Deserialize<RegionFile>(File.ReadAllText(file), Strict)
                                ?? throw new JsonException($"{file} is empty.");
            rules.Agencies.AddRange(region.Agencies);
            rules.Parts.AddRange(region.Parts);
            rules.Codes.AddRange(region.Codes);
            rules.Thresholds.AddRange(region.Thresholds);
            rules.Sources.AddRange(region.Sources);
        }

        return rules;
    }

    /// <summary>The folder's country, name and state (stub, dropped or ready), with the drop reason when there is one.</summary>
    public static (string Country, string Name, string State, string? Reason) Status(string countryFolder)
    {
        JsonObject root = ReadRoot(countryFolder);
        string country = root["country"]?.GetValue<string>() ?? Path.GetFileName(countryFolder);
        string name = root["name"]?.GetValue<string>() ?? country;
        string state = StateOf(root);
        return (country, name, state, state == "dropped" ? root["reason"]?.GetValue<string>() : null);
    }

    private static JsonObject ReadRoot(string countryFolder)
    {
        string path = Path.Combine(countryFolder, "rules.json");
        return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException($"{path} is not a JSON object.");
    }

    private static string StateOf(JsonObject root)
    {
        if (root["dropped"]?.GetValue<bool>() == true)
        {
            return "dropped";
        }

        return root["implemented"]?.GetValue<bool>() == false ? "stub" : "ready";
    }

    private class RegionFile
    {
        [JsonPropertyName("agencies")]
        public List<TaxAgencyRule> Agencies { get; set; } = [];

        [JsonPropertyName("parts")]
        public List<TaxPartRule> Parts { get; set; } = [];

        [JsonPropertyName("codes")]
        public List<TaxCodeRule> Codes { get; set; } = [];

        [JsonPropertyName("thresholds")]
        public List<ThresholdRule> Thresholds { get; set; } = [];

        [JsonPropertyName("sources")]
        public List<RulesSource> Sources { get; set; } = [];
    }
}
