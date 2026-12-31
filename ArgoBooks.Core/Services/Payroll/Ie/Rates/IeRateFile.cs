using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Ie.Rates;

/// <summary>Reads and writes an Irish edition as a gzipped JSON file.</summary>
public static class IeRateFile
{
    public static PayrollEditionFile<IePayrollRateTable> File { get; } = new(IeRateJson.Options);

    /// <summary>The edition in the stream, or null when it is not gzip, not JSON or names no edition.</summary>
    public static IePayrollRateTable? Read(Stream gzip) => File.Read(gzip);

    public static byte[] Write(IePayrollRateTable table) => File.Write(table);
}
