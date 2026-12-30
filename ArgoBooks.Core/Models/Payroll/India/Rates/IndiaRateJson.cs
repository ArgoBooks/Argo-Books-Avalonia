namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>The serializer options every Indian rate edition is written and read with.</summary>
public static class IndiaRateJson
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
