using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Czech;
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
/// <param name="translations">Words the reader writes into a line itself, such as the name of a fee it splits out; English when null.</param>
public class BankStatementImportService(IErrorLogger? errorLogger = null, ITranslationProvider? translations = null)
{
    // Canonical column names the row reader looks up after the headers are normalised.
    internal const string ColDate = "Date";
    internal const string ColDescription = "Description";
    internal const string ColAmount = "Amount";
    internal const string ColDebit = "Debit";
    internal const string ColCredit = "Credit";
    internal const string ColBalance = "Balance";
    internal const string ColReference = "Reference";
    internal const string ColFee = "Fee";

    /// <summary>The Czech bank statement the last CSV turned out to be, which names its bank and account.</summary>
    public CzechStatement? RecognizedCzechStatement { get; private set; }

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

            if (requireEssentials && SouthAfricanBankStatements.Read(WorksheetRows(worksheet)) is { } bankTable)
                return BuildLines(bankTable.Headers, bankTable.Rows, cancellationToken, bankTable.FeesCharged);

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
            var content = await Task.Run(() => TextFileDecoder.ReadAllBytes(filePath), cancellationToken);
            if (detectHeaderRow && CzechBankStatements.ReadText(content) is { } czech)
            {
                RecognizedCzechStatement = czech;
                return czech.Lines;
            }

            var text = TextFileDecoder.Decode(content);
            // The whole text is parsed at once, because a bank can put a line break inside a quoted description.
            var parsed = CsvReader.ParseRows(text, CsvReader.DetectDelimiter(text))
                .Where(row => row.Any(field => !string.IsNullOrWhiteSpace(field)))
                .Select(row => row.ToList())
                .ToList();
            if (parsed.Count < 2) return [];

            if (detectHeaderRow && SouthAfricanBankStatements.Read(parsed.Select(r => r.Cast<object?>().ToList()).ToList()) is { } bankTable)
                return BuildLines(bankTable.Headers, bankTable.Rows, cancellationToken, bankTable.FeesCharged);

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
    internal const int HeaderSearchRows = 50;

    /// <summary>A statement is usable only if it has a date and at least one money column.</summary>
    private static bool HasEssentialColumns(List<string> headers) =>
        headers.Contains(ColDate) && (headers.Contains(ColAmount) || headers.Contains(ColDebit) || headers.Contains(ColCredit));

    /// <summary>True when a row names the transaction columns: a date and at least one money column.</summary>
    internal static bool IsHeaderRow(IEnumerable<string> cells, Action<List<string>>? normalize = null)
    {
        var copy = cells.Select(c => c ?? "").ToList();
        // A statement summary, such as FNB's, names a date and debit and credit totals beside its opening balance, so it could pass for the transaction columns.
        if (copy.Any(c => c.Contains("opening balance", StringComparison.OrdinalIgnoreCase)))
            return false;
        (normalize ?? MapBankHeaders)(copy);
        return HasEssentialColumns(copy);
    }

    /// <summary>
    /// Finds the row most likely to be the header by scanning the first rows for one that yields a
    /// Date column plus at least one money column. Falls back to the first row.
    /// </summary>
    private static int FindHeaderRowIndex(List<List<string>> rows)
    {
        var limit = Math.Min(rows.Count, HeaderSearchRows);
        for (int i = 0; i < limit; i++)
        {
            if (IsHeaderRow(rows[i]))
                return i;
        }
        return 0;
    }

    /// <summary>Every row of a worksheet that holds anything, as the cells' own values, so a bank's layout can be recognised from the details above its columns too.</summary>
    private static List<List<object?>> WorksheetRows(IXLWorksheet worksheet)
    {
        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 0;
        var lastColumn = worksheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        var rows = new List<List<object?>>();
        for (var r = 1; r <= lastRow; r++)
        {
            var row = worksheet.Row(r);
            var cells = Enumerable.Range(1, lastColumn).Select(c => SpreadsheetRowReader.GetCellValue(row.Cell(c))).ToList();
            if (cells.Any(c => c is not null && !(c is string s && string.IsNullOrWhiteSpace(s))))
                rows.Add(cells);
        }
        return rows;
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
            if (IsHeaderRow(SpreadsheetRowReader.GetHeaders(worksheet, rowNum), normalize))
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
        Assign(ColDebit, h => h.Contains("debit") || h.Contains("withdraw") || h.Contains("paid out") || h.Contains("money out") || h is "out");
        Assign(ColCredit, h => h.Contains("credit") || h.Contains("deposit") || h.Contains("paid in") || h.Contains("money in") || h is "in");
        Assign(ColBalance, h => h.Contains("balance") || h.Contains("bal"));
        Assign(ColFee, h => h.Contains("fee"));
        Assign(ColAmount, h => h is "amount" or "value" or "amt" || (h.Contains("amount") && !h.Contains("tax")));
        Assign(ColReference, h => h.Contains("reference") || h is "ref" || h.Contains("ref no") || h.Contains("cheque") || h.Contains("check") || h.Contains("trans id") || h.Contains("transaction id"));
        // Chase puts DEBIT or CREDIT in a Details column ahead of its Description, so the vaguer names are tried only when no clearer one is there.
        Assign(ColDescription,
            h => h.Contains("desc"),
            h => h.Contains("memo") || h.Contains("narrat") || h.Contains("particular") || h.Contains("payee") || h.Contains("name"),
            h => !h.Contains("date") && (h.Contains("detail") || h.Contains("transaction")));
    }

    /// <summary>One statement row as read, before it becomes a line, and a second line when it carries a fee.</summary>
    private sealed record StatementRow(
        int Index, DateTime Date, string Description, string Reference,
        decimal? Amount, decimal? Debit, decimal? Credit, decimal? Balance, decimal Fee);

    /// <param name="feesChargedByDefault">Whether a fee column's fees come off the balance on their own row when the balances do not show it either way.</param>
    private List<BankStatementLine> BuildLines(List<string> headers, List<List<object?>> rows, CancellationToken cancellationToken, bool feesChargedByDefault = false)
    {
        // Decided for the whole column: parsing each row on its own read 05/03 as 3 May and 15/03
        // as 15 March in the same UK/EU file.
        var dateOrder = SpreadsheetRowReader.DetectDateOrder(rows, headers, ColDate);

        // A row without a readable date is a total or a pending line only when other rows' dates read, since otherwise the dates are in a form not recognised and every row would go.
        var datesRead = rows.Any(row => SpreadsheetRowReader.GetDateTime(row, headers, ColDate, dateOrder) != DateTime.MinValue);

        var read = new List<StatementRow>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows[i];

            var date = SpreadsheetRowReader.GetDateTime(row, headers, ColDate, dateOrder);
            var debit = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColDebit);
            var credit = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColCredit);
            var signedAmount = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColAmount);
            var fee = SpreadsheetRowReader.GetNullableDecimal(row, headers, ColFee) ?? 0m;
            var hasAmount = signedAmount is not null || debit is not null || credit is not null;

            // Every bank transaction has an amount, so a row without one, such as an opening balance, is not one, unless the row is a fee charged on its own.
            if ((date == DateTime.MinValue && datesRead) || (!hasAmount && fee == 0m))
                continue;

            var reference = SpreadsheetRowReader.GetString(row, headers, ColReference).Trim();
            var description = SpreadsheetRowReader.GetString(row, headers, ColDescription).Trim();

            // Canonical signed amount: negative = money out, positive = money in.
            // Prefer an explicit signed Amount column; otherwise derive from Credit - Debit.
            // Some banks write debits as negative numbers, which subtracted as they are would turn spending into income.
            read.Add(new StatementRow(i, date, description.Length > 0 ? description : reference, reference,
                hasAmount ? signedAmount ?? (Math.Abs(credit ?? 0m) - Math.Abs(debit ?? 0m)) : null,
                debit, credit, SpreadsheetRowReader.GetNullableDecimal(row, headers, ColBalance), fee));
        }

        // A fee column written only in positive numbers lists charges, which are money out.
        var feeSign = read.Any(r => r.Fee < 0) ? 1m : -1m;
        var feesCharged = FeesComeOffBalance(read, feeSign) ?? feesChargedByDefault;
        var feeLabel = (translations ?? DefaultTranslationProvider.Instance).Translate("Fee");

        var result = new List<BankStatementLine>(read.Count);
        foreach (var row in read)
        {
            var fee = feesCharged ? row.Fee * feeSign : 0m;
            if (row.Amount is { } amount)
                result.Add(Line(row, row.Description, amount, row.Debit, row.Credit, row.Balance - fee));

            if (fee != 0m)
            {
                var description = row.Amount is null && row.Description.Length > 0 ? row.Description
                    : row.Description.Length > 0 ? $"{feeLabel}: {row.Description}" : feeLabel;
                result.Add(Line(row, description, fee, fee < 0 ? -fee : null, fee > 0 ? fee : null, row.Balance));
            }
        }

        return result;
    }

    private static BankStatementLine Line(StatementRow row, string description, decimal amount, decimal? debit, decimal? credit, decimal? balance) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = row.Date,
        Description = description,
        Amount = amount,
        Debit = debit,
        Credit = credit,
        Balance = balance,
        RawReference = row.Reference,
        MatchStatus = BankLineMatchStatus.Unmatched,
        SourceRowIndex = row.Index
    };

    /// <summary>Whether the running balance shows each row's fee taken off with it, as Capitec's are, rather than gathered up and charged later on a line of its own, as FNB's service fee is. Null when no row settles it.</summary>
    private static bool? FeesComeOffBalance(List<StatementRow> rows, decimal feeSign)
    {
        int taken = 0, notTaken = 0;
        for (var i = 1; i < rows.Count; i++)
        {
            if (rows[i - 1].Balance is not { } before || rows[i].Balance is not { } after)
                continue;

            // A statement may list its oldest or its newest transaction first, so each of the two rows is tried as the later one.
            Weigh(rows[i], after - before);
            Weigh(rows[i - 1], before - after);
        }

        return taken == notTaken ? null : taken > notTaken;

        void Weigh(StatementRow row, decimal change)
        {
            var fee = row.Fee * feeSign;
            if (fee == 0m) return;
            var amount = row.Amount ?? 0m;
            if (change == amount + fee) taken++;
            else if (change == amount) notTaken++;
        }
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
