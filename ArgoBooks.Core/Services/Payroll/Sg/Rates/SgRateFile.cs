using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Sg.Rates;

/// <summary>Reads and writes a Singapore edition as a gzipped JSON file.</summary>
public static class SgRateFile
{
    public static PayrollEditionFile<SgPayrollRateTable> File { get; } = new(SgRateJson.Options);

    /// <summary>The edition in the stream, or null when it is not gzip, not JSON or names no edition.</summary>
    public static SgPayrollRateTable? Read(Stream gzip) => File.Read(gzip);

    public static byte[] Write(SgPayrollRateTable table) => File.Write(table);
}
