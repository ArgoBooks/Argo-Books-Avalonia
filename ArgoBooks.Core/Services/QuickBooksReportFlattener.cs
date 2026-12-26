using System.Globalization;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Rewrites a QuickBooks Open Invoices report as a plain table. The report names each customer on a
/// heading row above their invoices, with total rows closing each group and sub-customers or jobs nested
/// inside their parent, and only following that nesting says whose invoice each row is.
/// </summary>
public static class QuickBooksReportFlattener
{
    private const string TotalForPrefix = "Total for ";

    /// <summary>
    /// Writes the plain table into <paramref name="outputFolder"/> as an .xlsx named after the report and
    /// returns its path, or null when the file is not an Open Invoices report in this layout.
    /// </summary>
    public static string? FlattenOpenInvoices(string path, string outputFolder)
    {
        string? converted = null;
        XLWorkbook? book = null;
        try
        {
            IXLWorksheet? sheet;
            try
            {
                book = Open(path, ref converted);
                sheet = book?.Worksheets.FirstOrDefault();
            }
            catch (Exception)
            {
                // The import reads the same file next and explains whatever stops it, so a report this can't open goes through unchanged.
                return null;
            }

            return sheet == null ? null : Flatten(sheet, path, outputFolder);
        }
        finally
        {
            book?.Dispose();
            DeleteQuietly(converted);
        }
    }

    private static XLWorkbook? Open(string path, ref string? converted)
    {
        if (SpreadsheetFiles.IsDelimitedText(path))
            return WorkbookFromText(path);

        // QuickBooks Desktop saves .xls when the computer has Excel 2003 or older.
        if (SpreadsheetFiles.NeedsConversion(path))
        {
            converted = SpreadsheetFiles.ConvertToTempXlsx(path);
            return new XLWorkbook(converted);
        }

        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase))
            return null;

        using var stream = SharedFileReader.OpenRead(path);
        return new XLWorkbook(stream);
    }

    private static string? Flatten(IXLWorksheet sheet, string path, string outputFolder)
    {
        var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;

        var headerRow = Enumerable.Range(1, lastRow).FirstOrDefault(r => IsHeader(sheet, r, lastColumn));
        if (headerRow == 0)
            return null;

        // Customer and job names sit in the unheaded columns left of the first heading; Desktop gives each level its own column.
        var firstData = Math.Max(2, Enumerable.Range(1, lastColumn).First(c => sheet.Cell(headerRow, c).GetString().Trim().Length > 0));

        // Desktop's "Space between columns" option adds empty, unheaded columns, which the table leaves out.
        var dataColumns = Enumerable.Range(firstData, lastColumn - firstData + 1)
            .Where(c => sheet.Cell(headerRow, c).GetString().Trim().Length > 0)
            .ToList();

        var groups = new List<string>();
        var invoices = new List<(string Customer, List<XLCellValue> Cells)>();
        for (var row = headerRow + 1; row <= lastRow; row++)
        {
            var label = Enumerable.Range(1, firstData - 1)
                .Select(c => sheet.Cell(row, c).GetString().Trim())
                .FirstOrDefault(text => text.Length > 0) ?? string.Empty;
            var dataEmpty = Enumerable.Range(firstData, lastColumn - firstData + 1).All(c => sheet.Cell(row, c).IsEmpty());

            if (label.Equals("TOTAL", StringComparison.OrdinalIgnoreCase))
                break;

            if (label.StartsWith(TotalForPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (groups.Count > 0)
                    groups.RemoveAt(groups.Count - 1);
                continue;
            }

            // Desktop closes a group with "Total Name", which also closes any job inside it that had no total row of its own.
            var closed = groups.FindLastIndex(name => label.Equals("Total " + name, StringComparison.OrdinalIgnoreCase));
            if (closed >= 0)
                groups.RemoveRange(closed, groups.Count - closed);
            else if (label.Length > 0 && dataEmpty)
                groups.Add(label);
            else if (label.Length == 0 && !dataEmpty && groups.Count > 0)
                invoices.Add((string.Join(":", groups), dataColumns.Select(c => sheet.Cell(row, c).Value).ToList()));
        }

        if (invoices.Count == 0)
            return null;

        using var output = new XLWorkbook();
        var table = output.AddWorksheet("Open Invoices");
        table.Cell(1, 1).Value = "Customer";
        var headings = dataColumns.Select(c => sheet.Cell(headerRow, c).GetString().Trim()).ToList();
        for (var i = 0; i < headings.Count; i++)
            table.Cell(1, i + 2).Value = headings[i];
        for (var n = 0; n < invoices.Count; n++)
        {
            table.Cell(n + 2, 1).Value = invoices[n].Customer;
            for (var c = 0; c < invoices[n].Cells.Count; c++)
                table.Cell(n + 2, c + 2).Value = IsAmountHeading(headings[c]) ? AsAmount(invoices[n].Cells[c]) : invoices[n].Cells[c];
        }

        Directory.CreateDirectory(outputFolder);
        var written = Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(path) + ".xlsx");
        output.SaveAs(written);
        return written;
    }

    private static bool IsHeader(IXLWorksheet sheet, int row, int lastColumn)
    {
        var cells = Enumerable.Range(1, lastColumn).Select(c => sheet.Cell(row, c).GetString().Trim()).ToList();
        return cells.Contains("Open balance", StringComparer.OrdinalIgnoreCase) && cells.Contains("Num", StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsAmountHeading(string heading) =>
        heading.Contains("balance", StringComparison.OrdinalIgnoreCase) || heading.Contains("amount", StringComparison.OrdinalIgnoreCase);

    /// <summary>Turns a CSV amount such as "1,239.00" into a number; QuickBooks writes two decimals, so anything else stays text for the import to read.</summary>
    private static XLCellValue AsAmount(XLCellValue value)
    {
        if (!value.IsText)
            return value;

        var text = value.GetText().Trim();
        var point = text.LastIndexOf('.');
        var twoDecimals = point >= 0 && text.Length - point - 1 - (text.EndsWith(')') ? 1 : 0) == 2;
        return twoDecimals && decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowParentheses, CultureInfo.InvariantCulture, out var number)
            ? number
            : value;
    }

    /// <summary>Lays a CSV export out as a sheet, every cell as text.</summary>
    private static XLWorkbook WorkbookFromText(string path)
    {
        var text = TextFileDecoder.ReadAllText(path);
        var rows = CsvReader.ParseRows(text, CsvReader.DetectDelimiter(text));
        var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Report");
        for (var r = 0; r < rows.Count; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                var value = rows[r][c].Trim();
                if (value.Length > 0)
                    sheet.Cell(r + 1, c + 1).Value = value;
            }
        }
        return book;
    }

    private static void DeleteQuietly(string? path)
    {
        if (path == null)
            return;

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the system's temp cleanup.
        }
    }
}
