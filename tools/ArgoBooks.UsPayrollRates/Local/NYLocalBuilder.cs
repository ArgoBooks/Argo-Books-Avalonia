using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Keeps the hand-entered New York City and Yonkers tables and fills in the ZIP and Census maps from the Census files.</summary>
public class NYLocalBuilder : ILocalBuilder
{
    private static readonly string[] BoroughCounties = ["36005", "36047", "36061", "36081", "36085"];

    public string State => "NY";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        string file = Path.Combine(editionFolder, "local", "NY.json");
        JsonObject root = JsonNode.Parse(File.ReadAllText(file))?.AsObject()
            ?? throw new InvalidDataException($"{file} is empty.");

        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var keys = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);

        // A ZIP that crosses into Nassau or Westchester suggests the city only when most of its land is in the city.
        foreach (string zip in census.ZipsForPlace("3651000").Where(z => census.CoversMostOf("place", "3651000", z)))
        {
            Add(zips, zip, "NY-NYC");
        }

        foreach (string zip in census.ZipsForPlace("3684000"))
        {
            Add(zips, zip, "NY-YONKERS");
        }

        Add(keys, "place:3651000", "NY-NYC");
        Add(keys, "place:3684000", "NY-YONKERS");
        foreach (string county in BoroughCounties)
        {
            Add(keys, $"county:{county}", "NY-NYC");
        }

        root["zips"] = JsonSerializer.SerializeToNode(zips);
        root["census"] = JsonSerializer.SerializeToNode(keys);
        root.Remove("zipMajority");
        File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
    }

    private static void Add(SortedDictionary<string, List<string>> map, string key, string id)
    {
        if (key.Length == 0)
        {
            return;
        }

        if (!map.TryGetValue(key, out var ids))
        {
            map[key] = ids = [];
        }

        if (!ids.Contains(id))
        {
            ids.Add(id);
        }
    }
}
