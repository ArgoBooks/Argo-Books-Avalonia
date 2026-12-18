using System.IO.Compression;
using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Rates;

/// <summary>Reads and writes an edition as a gzipped JSON file.</summary>
public static class UsRateFile
{
    /// <summary>The edition in the stream, or null when it is not gzip, not JSON or names no edition.</summary>
    public static UsPayrollRateTable? Read(Stream gzip)
    {
        try
        {
            using var unzipped = new GZipStream(gzip, CompressionMode.Decompress, leaveOpen: true);
            var table = JsonSerializer.Deserialize<UsPayrollRateTable>(unzipped, UsRateJson.Options);
            return table == null || string.IsNullOrWhiteSpace(table.EditionId) ? null : table;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            return null;
        }
    }

    public static byte[] Write(UsPayrollRateTable table)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            JsonSerializer.Serialize(zip, table, UsRateJson.Options);
        }

        return buffer.ToArray();
    }
}
