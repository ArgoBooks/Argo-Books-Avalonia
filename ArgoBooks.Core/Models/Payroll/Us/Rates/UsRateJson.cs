using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

/// <summary>The serializer options every rate edition is written and read with.</summary>
public static class UsRateJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The same options, refusing any field the type being read doesn't have, so a misspelt field throws instead of reading as zero.</summary>
    public static JsonSerializerOptions StrictOptions { get; } = new(Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
}
