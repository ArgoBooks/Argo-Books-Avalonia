using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Adds a local file's <c>zipMajority</c> map: for each ZIP, the areas in its list one of whose Census keys holds more than half the ZIP's land.</summary>
internal static class ZipMajority
{
    public static void Add(string path, CensusFiles census)
    {
        string text = File.ReadAllText(path);
        JsonObject root = JsonNode.Parse(text)?.AsObject() ?? throw new InvalidDataException($"{path} is empty.");
        if (root.ContainsKey("zipMajority"))
        {
            throw new InvalidDataException($"{path} already has a zipMajority map; its builder must write the file afresh.");
        }

        var keysByArea = new Dictionary<string, List<string>>();
        foreach ((string key, JsonNode? ids) in root["census"]?.AsObject() ?? [])
        {
            foreach (string id in ids?.AsArray().Select(i => i!.GetValue<string>()) ?? [])
            {
                if (!keysByArea.TryGetValue(id, out List<string>? keys))
                {
                    keysByArea[id] = keys = [];
                }

                keys.Add(key);
            }
        }

        var majority = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach ((string zip, JsonNode? ids) in root["zips"]?.AsObject() ?? [])
        {
            List<string> most = (ids?.AsArray().Select(i => i!.GetValue<string>()) ?? [])
                .Where(id => keysByArea.GetValueOrDefault(id)?.Any(key => Covers(census, key, zip)) == true)
                .ToList();
            if (most.Count > 0)
            {
                majority[zip] = most;
            }
        }

        File.WriteAllText(path, Insert(text, majority), new UTF8Encoding(false));
    }

    private static bool Covers(CensusFiles census, string key, string zip)
    {
        int colon = key.IndexOf(':');
        return colon > 0 && census.CoversMostOf(key[..colon], key[(colon + 1)..], zip);
    }

    // The map goes in as the file's last field, written as text so the rest of the file keeps its layout.
    private static string Insert(string text, SortedDictionary<string, List<string>> majority)
    {
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        int close = text.LastIndexOf('}');
        int end = close - 1;
        while (end >= 0 && char.IsWhiteSpace(text[end]))
        {
            end--;
        }

        var field = new StringBuilder();
        field.Append(',').Append(newline).Append("  \"zipMajority\": {");
        field.Append(string.Join(",", majority.Select(p => $"{newline}    \"{p.Key}\": {JsonSerializer.Serialize(p.Value)}")));
        field.Append(majority.Count > 0 ? newline + "  }" : "}");

        string rest = text[(end + 1)..];
        return text[..(end + 1)] + field + (rest.EndsWith('\n') ? rest : rest + newline);
    }
}
