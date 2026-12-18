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
}
