using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Reads and writes a country's sales tax rules as a gzipped JSON file.</summary>
public static class SalesTaxRulesFile
{
    /// <summary>Unknown keys are ignored, so a file a later release added fields to still reads.</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The rules in the stream, or null when it is not gzip, not JSON or names no country.</summary>
    public static SalesTaxRules? Read(Stream gzip)
    {
        try
        {
            using var unzipped = new GZipStream(gzip, CompressionMode.Decompress, leaveOpen: true);
            var rules = JsonSerializer.Deserialize<SalesTaxRules>(unzipped, Options);
            return rules == null || string.IsNullOrWhiteSpace(rules.Country) ? null : rules;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            return null;
        }
    }

    public static byte[] Write(SalesTaxRules rules)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            JsonSerializer.Serialize(zip, rules, Options);
        }

        return buffer.ToArray();
    }
}
