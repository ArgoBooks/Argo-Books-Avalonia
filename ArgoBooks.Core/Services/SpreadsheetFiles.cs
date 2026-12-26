using ClosedXML.Excel;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Which spreadsheet files the importers take and how each is read: as delimited text through
/// <see cref="CsvReader"/>, or as a workbook through ClosedXML, after conversion for the formats
/// ClosedXML cannot open.
/// </summary>
public static class SpreadsheetFiles
{
    /// <summary>Delimited text. A .tsv or a tab-separated .txt is read like a CSV, since the separator is detected.</summary>
    public static readonly string[] DelimitedTextExtensions = [".csv", ".tsv", ".txt"];

    /// <summary>Workbooks. ClosedXML opens .xlsx and the macro-enabled .xlsm, and the others are converted first.</summary>
    public static readonly string[] WorkbookExtensions = [".xlsx", ".xlsm", ".xls", ".ods"];

    public static bool IsDelimitedText(string? path) => HasExtension(path, DelimitedTextExtensions);

    public static bool NeedsConversion(string? path) => HasExtension(path, [".xls", ".ods"]);

    /// <summary>Writes a workbook ClosedXML cannot open to a temporary .xlsx and returns its path. The caller deletes it.</summary>
    public static string ConvertToTempXlsx(string path) =>
        HasExtension(path, [".ods"])
            ? OdsConverter.ConvertOdsToTempXlsx(path)
            : LegacyXlsConverter.ConvertXlsToTempXlsx(path);

    /// <summary>
    /// A temporary copy of a workbook ClosedXML cannot open, rewritten through NPOI, or null when the file opens
    /// as it is or NPOI cannot read it either. The caller deletes the copy.
    /// </summary>
    public static string? RewriteIfUnopenable(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var workbook = new XLWorkbook(stream);
            return null;
        }
        // A locked or missing file is no fault of the workbook, so it is left to the reader that reports it.
        catch (Exception ex) when (ex is not IOException and not UnauthorizedAccessException)
        {
        }

        try
        {
            return LegacyXlsConverter.RewriteXlsxToTempXlsx(path);
        }
        catch (Exception)
        {
            // The original then fails where it is read, which reports why.
            return null;
        }
    }

    private static bool HasExtension(string? path, string[] extensions) =>
        extensions.Contains(Path.GetExtension(path ?? "").ToLowerInvariant());
}
