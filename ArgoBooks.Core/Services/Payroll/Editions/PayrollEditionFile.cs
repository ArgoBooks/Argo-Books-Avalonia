using System.IO.Compression;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.Payroll.Editions;

/// <summary>Reads and writes a country's rate edition as a gzipped JSON file, with that country's serializer options.</summary>
public sealed class PayrollEditionFile<T>(JsonSerializerOptions options) where T : class, IPayrollEdition
{
    /// <summary>The edition in the stream, or null when it is not gzip, not JSON or names no edition.</summary>
    public T? Read(Stream gzip)
    {
        try
        {
            using var unzipped = new GZipStream(gzip, CompressionMode.Decompress, leaveOpen: true);
            var table = JsonSerializer.Deserialize<T>(unzipped, options);
            return table == null || string.IsNullOrWhiteSpace(table.EditionId) ? null : table;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            return null;
        }
    }

    public byte[] Write(T table)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            JsonSerializer.Serialize(zip, table, options);
        }

        return buffer.ToArray();
    }
}
