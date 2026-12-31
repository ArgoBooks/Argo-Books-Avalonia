using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services.BooksImport;

/// <summary>One row of an export file, and whether a blank line came before it.</summary>
internal sealed record BooksRow(string[] Cells, bool AfterBlank);

/// <summary>An export file read as rows of text, with each column found by its heading, since these programs let people choose and reorder the columns.</summary>
internal sealed class BooksTable
{
    private readonly Dictionary<string, int> _columns = new(StringComparer.Ordinal);

    private BooksTable(string path, List<BooksRow> all)
    {
        Path = path;
        All = all;
    }

    public string Path { get; }

    /// <summary>Every non-blank row in the file, headings included.</summary>
    public List<BooksRow> All { get; }

    /// <summary>The rows under the heading row.</summary>
    public List<BooksRow> Rows { get; private set; } = [];

    /// <summary>The heading keys in column order.</summary>
    public List<string> Keys { get; private set; } = [];

    public string FileName => System.IO.Path.GetFileNameWithoutExtension(Path).ToLowerInvariant();

    /// <summary>Reads a CSV, tab-separated text or workbook file, or returns null when it cannot be read.</summary>
    public static BooksTable? Read(string path)
    {
        try
        {
            var rows = SpreadsheetFiles.IsDelimitedText(path) ? ReadText(TextFileDecoder.ReadAllText(path)) : ReadWorkbook(path);
            if (rows == null)
                return null;

            var table = new BooksTable(path, rows);
            // MYOB starts each export with a {} marker line above the headings.
            var first = rows.Count > 0 && rows[0].Cells.Length > 0 && rows[0].Cells[0].Trim() == "{}" ? 1 : 0;
            table.UseHeadingRow(first);
            return table;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Takes the row at <paramref name="index"/> of <see cref="All"/> as the headings, with every row below it as data.</summary>
    public void UseHeadingRow(int index)
    {
        _columns.Clear();
        Keys = [];
        Rows = [];
        if (index < 0 || index >= All.Count)
            return;

        var group = "";
        foreach (var heading in All[index].Cells)
        {
            var text = heading.Trim().Replace('\u2013', '-');
            // MYOB writes the parts of a grouped field, such as an address, as "- Line 2" after "Addr 1 - Line 1".
            if (text.StartsWith('-') && group.Length > 0)
                text = group + " " + text.TrimStart('-', ' ');
            else
                group = text.Contains(" - ", StringComparison.Ordinal) ? text[..text.IndexOf(" - ", StringComparison.Ordinal)] : "";

            var key = Key(text);
            Keys.Add(key);
            _columns.TryAdd(key, Keys.Count - 1);
        }

        Rows = All.Skip(index + 1).ToList();
    }

    /// <summary>A heading as it is compared: lower case letters and digits only, "#" read as "no", and GST read as tax, since MYOB writes either by country.</summary>
    public static string Key(string heading)
    {
        var builder = new StringBuilder(heading.Length);
        foreach (var c in heading.Replace("#", "no", StringComparison.Ordinal))
        {
            if (char.IsLetterOrDigit(c))
                builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString().Replace("gst", "tax", StringComparison.Ordinal);
    }

    public bool Has(params string[] keys) => keys.Any(_columns.ContainsKey);

    public bool HasAll(params string[] keys) => keys.All(_columns.ContainsKey);

    /// <summary>The first of the headings the file has, or -1.</summary>
    public int Column(params string[] keys)
    {
        foreach (var key in keys)
        {
            if (_columns.TryGetValue(key, out var index))
                return index;
        }

        return -1;
    }

    /// <summary>The trimmed text under the first of the headings the file has, or empty.</summary>
    public static string Text(BooksRow row, int column) =>
        column >= 0 && column < row.Cells.Length ? row.Cells[column].Trim() : "";

    public string Text(BooksRow row, params string[] keys) => Text(row, Column(keys));

    public decimal? Amount(BooksRow row, params string[] keys) => ParseAmount(Text(row, keys));

    /// <summary>An amount as the programs write it: with or without a currency sign or thousands commas, negative with a minus or in brackets.</summary>
    public static decimal? ParseAmount(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var negative = text.Contains('(') || text.Contains('-');
        var digits = new StringBuilder();
        foreach (var c in text)
        {
            if (char.IsDigit(c) || c == '.')
                digits.Append(c);
        }

        if (digits.Length == 0 || !decimal.TryParse(digits.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return null;
        return negative ? -value : value;
    }

    /// <summary>A yes from a flag column, where any character other than N marks it.</summary>
    public static bool Flag(string text) =>
        text.Length > 0 && !text.Equals("N", StringComparison.OrdinalIgnoreCase) && !text.Equals("No", StringComparison.OrdinalIgnoreCase)
        && !text.Equals("False", StringComparison.OrdinalIgnoreCase) && text != "0";

    private static readonly string[] NamedMonthFormats =
    [
        "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "dd MMMM yyyy", "d-MMM-yyyy", "dd-MMM-yyyy", "d-MMM-yy", "dd-MMM-yy", "MMM d, yyyy", "MMMM d, yyyy"
    ];

    /// <summary>A date in any of the ways these exports write one, with a date of numbers alone read day first unless <paramref name="dayFirst"/> is false.</summary>
    public static DateTime? ParseDate(string text, bool dayFirst)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;

        if (DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ssK"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
            return iso.Date;

        if (DateTime.TryParseExact(text, NamedMonthFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var named))
            return named.Date;

        if (NumberParts(text) is not { } parts)
            return null;

        var (first, second, year) = parts;
        var (day, month) = dayFirst ? (first, second) : (second, first);
        if (year < 100)
            year += year < 70 ? 2000 : 1900;
        if (month is < 1 or > 12 || day < 1 || year < 1900 || day > DateTime.DaysInMonth(year, month))
            return null;
        return new DateTime(year, month, day);
    }

    /// <summary>Whether a file's number-only dates put the day first, which any date with a first part over 12 or a second part over 12 settles.</summary>
    public static bool DayFirst(IEnumerable<string> dates, bool fallback)
    {
        foreach (var text in dates)
        {
            if (NumberParts(text.Trim()) is not { } parts)
                continue;
            if (parts.First > 12)
                return true;
            if (parts.Second > 12)
                return false;
        }

        return fallback;
    }

    private static (int First, int Second, int Year)? NumberParts(string text)
    {
        // A time after the date, as a spreadsheet adds, is left off.
        var space = text.IndexOf(' ');
        if (space > 0)
            text = text[..space];

        var pieces = text.Split(['/', '-', '.']);
        if (pieces.Length != 3 || pieces.Any(p => p.Length == 0 || !p.All(char.IsDigit)) || pieces[2].Length is not (2 or 4))
            return null;
        return (int.Parse(pieces[0], CultureInfo.InvariantCulture), int.Parse(pieces[1], CultureInfo.InvariantCulture), int.Parse(pieces[2], CultureInfo.InvariantCulture));
    }

    /// <summary>Splits delimited text into rows, keeping note of the blank lines MYOB puts between transactions.</summary>
    internal static List<BooksRow> ReadText(string text)
    {
        var firstLine = text.Split('\n', 3).FirstOrDefault(l => l.Trim().Length > 0 && l.Trim() != "{}") ?? "";
        var delimiter = firstLine.Contains('\t') ? '\t' : firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';

        var rows = new List<BooksRow>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var blankBefore = false;

        void EndRow()
        {
            cells.Add(cell.ToString());
            cell.Clear();
            if (cells.All(string.IsNullOrWhiteSpace))
                blankBefore = rows.Count > 0;
            else
            {
                rows.Add(new BooksRow([.. cells], blankBefore));
                blankBefore = false;
            }
            cells.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                    quoted = false;
                else
                    cell.Append(c);
            }
            else if (c == '"' && cell.ToString().Trim().Length == 0)
            {
                cell.Clear();
                quoted = true;
            }
            else if (c == delimiter)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else if (c == '\n')
                EndRow();
            else if (c != '\r')
                cell.Append(c);
        }

        if (cell.Length > 0 || cells.Count > 0)
            EndRow();
        return rows;
    }

    private static List<BooksRow>? ReadWorkbook(string path)
    {
        string? converted = null;
        try
        {
            var open = path;
            if (SpreadsheetFiles.NeedsConversion(path))
                open = converted = SpreadsheetFiles.ConvertToTempXlsx(path);
            else if (!open.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) && !open.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase))
                return null;

            using var stream = new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var book = new XLWorkbook(stream);
            var sheet = book.Worksheets.FirstOrDefault();
            if (sheet == null)
                return [];

            var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
            var rows = new List<BooksRow>();
            var blankBefore = false;
            foreach (var row in sheet.RowsUsed(XLCellsUsedOptions.Contents))
            {
                var cells = Enumerable.Range(1, lastColumn).Select(c => CellText(row.Cell(c))).ToArray();
                if (cells.All(string.IsNullOrWhiteSpace))
                {
                    blankBefore = rows.Count > 0;
                    continue;
                }
                rows.Add(new BooksRow(cells, blankBefore));
                blankBefore = false;
            }
            return rows;
        }
        finally
        {
            if (converted != null)
            {
                try { File.Delete(converted); } catch (IOException) { /* Left for the system's temp cleanup. */ }
            }
        }
    }

    private static string CellText(IXLCell cell)
    {
        var value = cell.Value;
        if (value.IsDateTime)
            return value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (value.IsNumber)
            return value.GetNumber().ToString(CultureInfo.InvariantCulture);
        return cell.GetString();
    }
}
