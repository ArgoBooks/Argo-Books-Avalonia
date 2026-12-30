using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Za.Rates;

/// <summary>Reads and writes a South African edition as a gzipped JSON file.</summary>
public static class ZaRateFile
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The same options, refusing any field the type being read doesn't have, so a misspelt field in a source file throws instead of reading as zero.</summary>
    public static JsonSerializerOptions StrictOptions { get; } = new(Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static PayrollEditionFile<ZaPayrollRateTable> File { get; } = new(Options);

    /// <summary>The edition in the stream, or null when it is not gzip, not JSON or names no edition.</summary>
    public static ZaPayrollRateTable? Read(Stream gzip) => File.Read(gzip);

    public static byte[] Write(ZaPayrollRateTable table) => File.Write(table);

    /// <summary>A separate copy, so a test or a rework can change figures without touching the edition every pay run shares.</summary>
    public static ZaPayrollRateTable Copy(ZaPayrollRateTable table) =>
        JsonSerializer.Deserialize<ZaPayrollRateTable>(JsonSerializer.SerializeToUtf8Bytes(table, Options), Options)!;
}
