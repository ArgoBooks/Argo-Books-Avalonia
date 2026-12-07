using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Telemetry;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services;

/// <summary>
/// The file could not be opened at all, which is a different answer to the caller than a file that
/// opened fine and held no transactions. Told "no transactions found", a user retries the same
/// unopenable file instead of re-saving it.
/// </summary>
public class UnreadableStatementFileException(string fileName, Exception innerException)
    : Exception($"Could not read {fileName}.", innerException)
{
    public string FileName { get; } = fileName;
}

/// <summary>
/// Parses a bank statement spreadsheet/CSV into a list of <see cref="BankStatementLine"/>.
/// Local header heuristics handle the common case; when they cannot find the essential columns,
/// the caller falls back to the AI-mapped overloads (which apply the smart importer's column
/// mappings first). Never commits anything to CompanyData; produces reference data only.
/// </summary>
public class BankStatementImportService(IErrorLogger? errorLogger = null)
{
    // Canonical column names the row reader looks up after the headers are normalised.
    private const string ColDate = "Date";
    private const string ColDescription = "Description";
    private const string ColAmount = "Amount";
    private const string ColDebit = "Debit";
    private const string ColCredit = "Credit";
    private const string ColBalance = "Balance";
    private const string ColReference = "Reference";

    #region Local (header-heuristics) parsing

    /// <summary>Parses an Excel bank statement using local header detection.</summary>
    public Task<List<BankStatementLine>> ParseExcelAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.Run(() => ParseExcelCore(filePath, MapBankHeaders, requireEssentials: true, cancellationToken), cancellationToken);

    /// <summary>Parses a CSV bank statement using local header detection (tolerates preamble rows).</summary>
    public async Task<List<BankStatementLine>> ParseCsvAsync(string filePath, CancellationToken cancellationToken = default) =>
        await ParseCsvCore(filePath, detectHeaderRow: true, MapBankHeaders, requireEssentials: true, cancellationToken);

    #endregion

    #region AI-mapped parsing (backup)

    /// <summary>
    /// Parses an Excel bank statement using the smart importer's AI column mappings, then normalises
    /// to canonical bank columns. Used as a backup when local detection finds no usable columns.
    /// </summary>
    public Task<List<BankStatementLine>> ParseExcelWithAnalysisAsync(string filePath, SheetAnalysis analysis, CancellationToken cancellationToken = default) =>
        Task.Run(() => ParseExcelCore(filePath, headers =>
        {
            SpreadsheetImportService.ApplyColumnMapping(headers, analysis);
            MapBankHeaders(headers);
        }, requireEssentials: false, cancellationToken), cancellationToken);

    /// <summary>
    /// Parses a CSV bank statement using the smart importer's AI column mappings, then normalises to
    /// canonical bank columns. The analysis was produced against the first row, so the first row is
    /// treated as the header here.
    /// </summary>
    public async Task<List<BankStatementLine>> ParseCsvWithAnalysisAsync(string filePath, SheetAnalysis analysis, CancellationToken cancellationToken = default) =>
        await ParseCsvCore(filePath, detectHeaderRow: false, headers =>
        {
            SpreadsheetImportService.ApplyColumnMapping(headers, analysis);
            MapBankHeaders(headers);
        }, requireEssentials: false, cancellationToken);

    #endregion

    private List<BankStatementLine> ParseExcelCore(string filePath, Action<List<string>> normalize, bool requireEssentials, CancellationToken cancellationToken)
    {
        // ClosedXML cannot open a legacy .xls or an .ods, so they are converted first. Done here rather
        // than at the two call sites, which is why the temp file is deleted below.
        string? tempXlsx = null;
        try
        {
            if (SpreadsheetFiles.NeedsConversion(filePath))
            {
                tempXlsx = SpreadsheetFiles.ConvertToTempXlsx(filePath);
                filePath = tempXlsx;
            }

            using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var workbook = new XLWorkbook(fileStream);

            var worksheet = workbook.Worksheets.FirstOrDefault(w => SpreadsheetRowReader.GetHeaders(w).Count > 0)
                            ?? workbook.Worksheets.FirstOrDefault();
            if (worksheet == null) return [];

            // When essentials are required (a bank statement), scan for the row that actually yields a Date + money column rather than the first row with >= 2 cells.
            var headerRow = requireEssentials
                ? FindExcelHeaderRow(worksheet, normalize)
                : SpreadsheetRowReader.FindHeaderRow(worksheet);

            var headers = SpreadsheetRowReader.GetHeaders(worksheet, headerRow);
            if (headers.Count == 0) return [];

            var rows = SpreadsheetRowReader.GetDataRows(worksheet, headers.Count, headerRow);
            normalize(headers);
            if (requireEssentials && !HasEssentialColumns(headers)) return [];

            return BuildLines(headers, rows, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            UserFileFailure.Report(errorLogger, ex, $"Failed to parse bank statement ({Path.GetExtension(filePath)})", ErrorCategory.Import, "StatementFileUnreadable");
            throw new UnreadableStatementFileException(Path.GetFileName(filePath), ex);
        }
        finally
        {
            if (tempXlsx != null)
            {
                try { File.Delete(tempXlsx); } catch { /* a temp file we could not remove is not worth failing an import over */ }
            }
        }
    }

    private async Task<List<BankStatementLine>> ParseCsvCore(string filePath, bool detectHeaderRow, Action<List<string>> normalize, bool requireEssentials, CancellationToken cancellationToken)
    {
        try
        {
            var text = await Task.Run(() => TextFileDecoder.ReadAllText(filePath), cancellationToken);
            // The whole text is parsed at once, because a bank can put a line break inside a quoted description.
            var parsed = CsvReader.ParseRows(text, CsvReader.DetectDelimiter(text))
                .Where(row => row.Any(field => !string.IsNullOrWhiteSpace(field)))
                .Select(row => row.ToList())
                .ToList();
            if (parsed.Count < 2) return [];

            var headerIndex = detectHeaderRow ? FindHeaderRowIndex(parsed) : 0;
            var headers = parsed[headerIndex];
            normalize(headers);
            if (requireEssentials && !HasEssentialColumns(headers)) return [];

            var rows = parsed.Skip(headerIndex + 1).Select(r => r.Cast<object?>().ToList()).ToList();
            return BuildLines(headers, rows, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            UserFileFailure.Report(errorLogger, ex, "Failed to parse bank statement CSV", ErrorCategory.Import, "StatementFileUnreadable");
            throw new UnreadableStatementFileException(Path.GetFileName(filePath), ex);
        }
    }

    /// <summary>How far down to look for the column names, since some banks put a dozen or more lines of account details above them.</summary>
    private const int HeaderSearchRows = 50;

    /// <summary>A statement is usable only if it has a date and at least one money column.</summary>
    private static bool HasEssentialColumns(List<string> headers) =>
        headers.Contains(ColDate) && (headers.Contains(ColAmount) || headers.Contains(ColDebit) || headers.Contains(ColCredit));

    /// <summary>
    /// Finds the row most likely to be the header by scanning the first rows for one that yields a
    /// Date column plus at least one money column. Falls back to the first row.
    /// </summary>
    private static int FindHeaderRowIndex(List<List<string>> rows)
    {
        var limit = Math.Min(rows.Count, HeaderSearchRows);
        for (int i = 0; i < limit; i++)
        {
            var copy = new List<string>(rows[i]);
            MapBankHeaders(copy);
            if (HasEssentialColumns(copy))
                return i;
        }
        return 0;
    }

    /// <summary>
    /// Excel counterpart of <see cref="FindHeaderRowIndex"/>: scans the first rows for the one whose
    /// mapped headers yield a Date plus a money column, so metadata/preamble rows above the real
    /// header don't get mistaken for it. Falls back to the generic first-non-empty-row heuristic.
    /// </summary>
    private static int FindExcelHeaderRow(IXLWorksheet worksheet, Action<List<string>> normalize)
    {
        var lastRow = Math.Min(worksheet.LastRowUsed()?.RowNumber() ?? 1, HeaderSearchRows);
        for (int rowNum = 1; rowNum <= lastRow; rowNum++)
        {
            var copy = new List<string>(SpreadsheetRowReader.GetHeaders(worksheet, rowNum));
            normalize(copy);
            if (HasEssentialColumns(copy))
                return rowNum;
        }
        return SpreadsheetRowReader.FindHeaderRow(worksheet);
    }

    /// <summary>
    /// Renames recognised bank-statement headers to canonical names in place, using keyword
    /// heuristics. More specific columns are claimed before generic ones (e.g. Balance and
    /// Debit/Credit before Amount) so each source header is mapped at most once.
    /// </summary>
    internal static void MapBankHeaders(List<string> headers)
    {
        var used = new HashSet<int>();

        int Pick(Func<string, bool> predicate)
        {
            for (int i = 0; i < headers.Count; i++)
            {
                if (used.Contains(i)) continue;
                if (predicate(headers[i].Trim().ToLowerInvariant())) { used.Add(i); return i; }
            }
            return -1;
        }

        void Assign(string canonical, params Func<string, bool>[] predicates)
        {
            foreach (var predicate in predicates)
            {
                var i = Pick(predicate);
                if (i < 0) continue;
                headers[i] = canonical;
                return;
            }
        }

        Assign(ColDate, h => h.Contains("date") || h.Contains("posted"));
        Assign(ColDebit, h => h.Contains("debit") || h.Contains("withdraw") || h.Contains("paid out") || h.Contains("money out"));
        Assign(ColCredit, h => h.Contains("credit") || h.Contains("deposit") || h.Contains("paid in") || h.Contains("money in"));
        Assign(ColBalance, h => h.Contains("balance") || h.Contains("bal"));
        Assign(ColAmount, h => h is "amount" or "value" or "amt" || (h.Contains("amount") && !h.Contains("tax")));
        Assign(ColReference, h => h.Contains("reference") || h is "ref" || h.Contains("ref no") || h.Contains("cheque") || h.Contains("check") || h.Contains("trans id") || h.Contains("transaction id"));
        // Chase puts DEBIT or CREDIT in a Details column ahead of its Description, so the vaguer names are tried only when no clearer one is there.
        Assign(ColDescription,
            h => h.Contains("desc"),
            h => h.Contains("memo") || h.Contains("narrat") || h.Contains("particular") || h.Contains("payee") || h.Contains("name"),
            h => !h.Contains("date") && (h.Contains("detail") || h.Contains("transaction")));
    }

    private static List<BankStatementLine> BuildLines(List<string> headers, List<List<object?>> rows, CancellationToken cancellationToken)
    {
        var result = new List<BankStatementLine>(rows.Count);

        // Decided for the whole column: parsing each row on its own read 05/03 as 3 May and 15/03
        // as 15 March in the same UK/EU file.
        var dateOrder = SpreadsheetRowReader.DetectDateOrder(rows, headers, ColDate);

        // A row without a readable date is a total or a pending line only when other rows' dates read, since otherwise the dates are in a form not recognised and every row would go.
        var datesRead = rows.Any(row => SpreadsheetRowReader.GetDateTime(row, headers, ColDate, dateOrder) != DateTime.MinValue);

        for (int i = 0; i < rows.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows[i];

            var date = SpreadsheetRowReader.GetDateTime(row, headers, ColDate, dateOrder);
            var description = SpreadsheetRowReader.GetString(row, headers, ColDescription);
            var debit = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColDebit);
            var credit = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColCredit);
            var signedAmount = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColAmount);
            var balance = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColBalance);
            var reference = SpreadsheetRowReader.GetString(row, headers, ColReference);

            // Every bank transaction has an amount, so a row without one, such as an opening balance, is not one.
            if ((date == DateTime.MinValue && datesRead) || (signedAmount is null && debit is null && credit is null))
                continue;

            // Canonical signed amount: negative = money out, positive = money in.
            // Prefer an explicit signed Amount column; otherwise derive from Credit - Debit.
            // Some banks write debits as negative numbers, which subtracted as they are would turn spending into income.
            var amount = signedAmount ?? (Math.Abs(credit ?? 0m) - Math.Abs(debit ?? 0m));

            result.Add(new BankStatementLine
            {
                Id = Guid.NewGuid().ToString("N"),
                Date = date,
                Description = description,
                Amount = amount,
                Debit = debit,
                Credit = credit,
                Balance = balance,
                RawReference = reference,
                MatchStatus = BankLineMatchStatus.Unmatched,
                SourceRowIndex = i
            });
        }

        return result;
    }

    /// <summary>
    /// True when most of a statement's lines are money in, which is how a card statement that lists
    /// purchases as positive amounts reads.
    /// </summary>
    public static bool IsMostlyMoneyIn(IReadOnlyCollection<BankStatementLine> lines) =>
        lines.Count > 0 && lines.Count(l => l.Amount > 0) * 2 > lines.Count;

    /// <summary>Turns every line's money in into money out and back.</summary>
    public static void SwapMoneyInAndOut(IEnumerable<BankStatementLine> lines)
    {
        foreach (var line in lines)
        {
            line.Amount = -line.Amount;
            (line.Debit, line.Credit) = (line.Credit, line.Debit);
        }
    }

    /// <summary>
    /// The lines of a newly read statement that are not in one already imported. Counted rather
    /// than simply matched, so two identical purchases on one day both survive: a line is left
    /// out only as many times as it is already held.
    /// </summary>
    public static List<BankStatementLine> WithoutAlreadyImported(
        IReadOnlyList<BankStatementLine> lines, IEnumerable<BankImportSession> existing)
    {
        static (DateTime, decimal, string) Key(BankStatementLine l) =>
            (l.Date.Date, l.Amount, l.Description.Trim().ToUpperInvariant());

        var held = existing.SelectMany(s => s.Lines)
            .GroupBy(Key)
            .ToDictionary(g => g.Key, g => g.Count());

        var fresh = new List<BankStatementLine>();
        foreach (var line in lines)
        {
            var key = Key(line);
            if (held.TryGetValue(key, out var count) && count > 0)
                held[key] = count - 1;
            else
                fresh.Add(line);
        }

        return fresh;
    }
}
