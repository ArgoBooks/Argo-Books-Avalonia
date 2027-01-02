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
        if (StateOf(root, Path.Combine(countryFolder, "rules.json")) != "ready")
        {
            return null;
        }

        foreach (string key in new[] { "implemented", "dropped", "reason" })
        {
            root.Remove(key);
        }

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
        string path = Path.Combine(countryFolder, "rules.json");
        string country = Text(root, "country", path) ?? Path.GetFileName(countryFolder);
        string name = Text(root, "name", path) ?? country;
        string state = StateOf(root, path);
        return (country, name, state, state == "dropped" ? Text(root, "reason", path) : null);
    }

    private static JsonObject ReadRoot(string countryFolder)
    {
        string path = Path.Combine(countryFolder, "rules.json");
        return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException($"{path} is not a JSON object.");
    }

    private static string StateOf(JsonObject root, string path)
    {
        if (Flag(root, "dropped", path) == true)
        {
            return "dropped";
        }

        return Flag(root, "implemented", path) == false ? "stub" : "ready";
    }

    private static string? Text(JsonObject root, string key, string path) =>
        root[key] is null ? null : root[key] is JsonValue v && v.TryGetValue(out string? text) ? text : throw WrongType(key, path);

    private static bool? Flag(JsonObject root, string key, string path) =>
        root[key] is null ? null : root[key] is JsonValue v && v.TryGetValue(out bool flag) ? flag : throw WrongType(key, path);

    private static JsonException WrongType(string key, string path) => new($"{path} has a \"{key}\" field of the wrong type.");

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
