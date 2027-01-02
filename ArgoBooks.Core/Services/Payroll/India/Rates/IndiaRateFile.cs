using System.IO.Compression;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

/// <summary>Reads and writes an Indian edition as a gzipped JSON file.</summary>
public static class IndiaRateFile
{
    /// <summary>The edition in the stream, or null when it is not gzip, not JSON or names no edition.</summary>
    public static IndiaPayrollRateTable? Read(Stream gzip)
    {
        try
        {
            using var unzipped = new GZipStream(gzip, CompressionMode.Decompress, leaveOpen: true);
            var table = JsonSerializer.Deserialize<IndiaPayrollRateTable>(unzipped, IndiaRateJson.Options);
            return table == null || string.IsNullOrWhiteSpace(table.EditionId) ? null : table;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            return null;
        }
    }

    public static byte[] Write(IndiaPayrollRateTable table)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            JsonSerializer.Serialize(zip, table, IndiaRateJson.Options);
        }

        return buffer.ToArray();
    }
}
