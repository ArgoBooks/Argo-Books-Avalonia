using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Rates;

/// <summary>Builds one edition from a folder of per-jurisdiction source files, without validating it.</summary>
public static class UsEditionAssembler
{
    /// <summary>
    /// Reads edition.json, federal.json, deductions.json, every states/*.json and every local/*.json in the folder.
    /// A state whose first entry says <c>"implemented": false</c> is left out.
    /// </summary>
    public static UsPayrollRateTable Assemble(string editionFolder)
    {
        var table = Read<UsPayrollRateTable>(Path.Combine(editionFolder, "edition.json"));
        table.FormatVersion = UsPayrollRateTable.CurrentFormatVersion;
        table.Federal = Read<UsFederalRates>(Path.Combine(editionFolder, "federal.json"));
        table.Deductions = Read<UsDeductionRules>(Path.Combine(editionFolder, "deductions.json"));

        string states = Path.Combine(editionFolder, "states");
        if (Directory.Exists(states))
        {
            foreach (string file in Directory.GetFiles(states, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                AddState(table, file);
            }
        }

        string local = Path.Combine(editionFolder, "local");
        if (Directory.Exists(local))
        {
            foreach (string file in Directory.GetFiles(local, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                AddLocal(table, file);
            }
        }

        return table;
    }

    private static void AddState(UsPayrollRateTable table, string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        JsonElement root = document.RootElement;
        var entries = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : [root];
        if (entries.Count == 0 || IsUnimplemented(entries[0]))
        {
            return;
        }

        var versions = entries.Select(e => ReadState(file, e)).ToList();
        string stem = Path.GetFileNameWithoutExtension(file);
        foreach (UsStateRates version in versions)
        {
            if (!string.Equals(version.State, stem, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{file} holds an entry for state '{version.State}', but the file is named for {stem}.");
            }
        }

        table.States[stem.ToUpperInvariant()] = versions;
    }

    // The implemented flag is for this tool only, so it is taken off before the entry is read strictly.
    private static UsStateRates ReadState(string file, JsonElement entry)
    {
        try
        {
            JsonNode? node = JsonNode.Parse(entry.GetRawText());
            if (node is JsonObject fields)
            {
                fields.Remove("implemented");
            }

            return node.Deserialize<UsStateRates>(UsRateJson.StrictOptions)
                ?? throw new InvalidDataException($"{file} has an empty state entry.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    private static bool IsUnimplemented(JsonElement entry) =>
        entry.ValueKind == JsonValueKind.Object
        && entry.TryGetProperty("implemented", out JsonElement flag)
        && flag.ValueKind == JsonValueKind.False;

    private static void AddLocal(UsPayrollRateTable table, string file)
    {
        var part = Read<LocalFile>(file);
        foreach (UsLocalAreaRates area in part.Areas)
        {
            if (table.LocalAreas.Any(a => string.Equals(a.Id, area.Id, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"{file} repeats local area id '{area.Id}', which another local file or entry already has.");
            }

            table.LocalAreas.Add(area);
        }

        foreach (UsCollector collector in part.Collectors)
        {
            if (table.Collectors.Any(c => string.Equals(c.Id, collector.Id, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"{file} repeats collector id '{collector.Id}', which another local file or entry already has.");
            }

            table.Collectors.Add(collector);
        }
        Merge(table.Zips, part.Zips);
        Merge(table.ZipMajority, part.ZipMajority);
        Merge(table.Census, part.Census);
        if (part.CarriedForward)
        {
            table.LocalCarriedForward.Add(Path.GetFileNameWithoutExtension(file).ToUpperInvariant());
        }
    }

    private static void Merge(Dictionary<string, List<string>> into, Dictionary<string, List<string>> from)
    {
        foreach ((string key, List<string> ids) in from)
        {
            if (!into.TryGetValue(key, out var existing))
            {
                existing = [];
                into[key] = existing;
            }

            foreach (string id in ids.Where(id => !existing.Contains(id)))
            {
                existing.Add(id);
            }
        }
    }

    // The tool reads its own sources strictly, so a misspelt field stops the build; the app reads the finished file leniently.
    private static T Read<T>(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), UsRateJson.StrictOptions)
                ?? throw new InvalidDataException($"{file} is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    private class LocalFile
    {
        [JsonPropertyName("areas")]
        public List<UsLocalAreaRates> Areas { get; set; } = [];

        [JsonPropertyName("collectors")]
        public List<UsCollector> Collectors { get; set; } = [];

        [JsonPropertyName("zips")]
        public Dictionary<string, List<string>> Zips { get; set; } = [];

        [JsonPropertyName("census")]
        public Dictionary<string, List<string>> Census { get; set; } = [];

        [JsonPropertyName("zipMajority")]
        public Dictionary<string, List<string>> ZipMajority { get; set; } = [];

        /// <summary>Where the file's figures came from, read so the strict read accepts them; the edition doesn't carry them.</summary>
        [JsonPropertyName("sources")]
        public List<UsSource> Sources { get; set; } = [];

        /// <summary>True when the file repeats the previous edition's areas and rates because its builder hasn't been run for this edition.</summary>
        [JsonPropertyName("carriedForward")]
        public bool CarriedForward { get; set; }
    }
}
