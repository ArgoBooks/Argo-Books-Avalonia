namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>The serializer options every Singapore rate edition is written and read with.</summary>
public static class SgRateJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The same options, refusing any field the type being read doesn't have, so a misspelt field throws instead of reading as zero.</summary>
    public static JsonSerializerOptions StrictOptions { get; } = new(Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
}
