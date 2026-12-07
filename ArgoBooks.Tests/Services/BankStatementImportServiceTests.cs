using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class BankStatementImportServiceTests
{
    // Headers already use the target column names, so an empty mapping leaves them untouched.
    private static SheetAnalysis EmptyMapping(string sheetName) => new()
    {
        SourceSheetName = sheetName,
        DetectedType = SpreadsheetSheetType.BankStatement,
        ColumnMappings = []
    };

    private static async Task<string> WriteTempCsvAsync(string content)
    {
        var path = Path.GetTempFileName() + ".csv";
        await File.WriteAllTextAsync(path, content);
        return path;
    }

    private static string WriteTempXlsxWithPreamble()
    {
        var path = Path.GetTempFileName() + ".xlsx";
        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("Statement");
        // Two metadata rows many banks put above the real header (each has >= 2 non-empty cells).
        ws.Cell(1, 1).Value = "Account:";
        ws.Cell(1, 2).Value = "Checking ****5678";
        ws.Cell(2, 1).Value = "Statement Period:";
        ws.Cell(2, 2).Value = "01/01 - 01/31";
        // The real header and data.
        ws.Cell(4, 1).Value = "Date";
        ws.Cell(4, 2).Value = "Description";
        ws.Cell(4, 3).Value = "Amount";
        ws.Cell(5, 1).Value = "2025-01-05";
        ws.Cell(5, 2).Value = "Coffee shop";
        ws.Cell(5, 3).Value = -12.50;
        ws.Cell(6, 1).Value = "2025-01-06";
        ws.Cell(6, 2).Value = "Client deposit";
        ws.Cell(6, 3).Value = 250.00;
        wb.SaveAs(path);
        return path;
    }

    [Fact]
    public async Task ParseExcelAsync_FileThatWillNotOpen_ThrowsInsteadOfLookingEmpty()
    {
        // An empty list here reads to the caller as "opened fine, no transactions in it", which is
        // what sent a user back to the same unopenable file eight times.
        var path = Path.GetTempFileName() + ".xlsx";
        await File.WriteAllTextAsync(path, "this is not a workbook");
        try
        {
            await Assert.ThrowsAsync<UnreadableStatementFileException>(
                () => new BankStatementImportService().ParseExcelAsync(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseExcelAsync_StatementWithPreambleRows_FindsHeaderAndImportsLines()
    {
        // Many banks export Excel statements with a couple of metadata rows before the column header.
        var path = WriteTempXlsxWithPreamble();
        try
        {
            var lines = await new BankStatementImportService().ParseExcelAsync(path);

            Assert.Equal(2, lines.Count);
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// Comment lines above the columns are left out when working out the separator, as every other
    /// CSV the app reads does, so separators inside them can't outvote the real rows.
    /// </summary>
    [Fact]
    public async Task ParseCsvAsync_CommentLinesWithOtherSeparators_DoNotChooseTheSeparator()
    {
        var path = await WriteTempCsvAsync(
            "# Account;Chequing;1234\r\n# Period;Oct;Nov\r\n# Branch;Main;Street\r\n# Owner;A;Sample\r\n" +
            "Date,Description,Amount\r\n" +
            "2026-10-02,COFFEE,-4.50\r\n" +
            "2026-10-03,PAYMENT RECEIVED,200.00\r\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            Assert.Equal(-4.50m, Assert.Single(lines, l => l.Description == "COFFEE").Amount);
            Assert.Equal(200.00m, Assert.Single(lines, l => l.Description == "PAYMENT RECEIVED").Amount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_LongAccountDetailsAboveColumns_FindsHeaderAndImportsLines()
    {
        // Laid out like a Standard Bank export: eleven lines of bank, address and statement details come before the columns.
        var path = await WriteTempCsvAsync(
            "Example Bank\r\nMAIN BRANCH\r\n\r\n\r\nMR. A SAMPLE\r\n1 SAMPLE ROAD\r\nSAMPLETOWN\r\n 1234\r\n\r\n" +
            "Statement Date      : 26 September 2026\r\n" +
            "Statement Period    : 26 August 2026 to 26 September 2026\r\n" +
            "Statement Frequency : Monthly\r\n" +
            "Statement Number    :     9\r\n\r\n" +
            "CURRENT ACCOUNT, Account Number  10000000000\r\n\r\n" +
            "Date,Description,Service Fee,Amount,Balance\r\n" +
            "2026/08/26,BALANCE BROUGHT FORWARD,,,          1000.00\r\n" +
            "2026/08/27,CARD PURCHASE GROCER,,           -371.00,          629.00\r\n" +
            "2026/08/29,PAYMENT RECEIVED,,           2000.00,          2629.00\r\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            var purchase = Assert.Single(lines, l => l.Description == "CARD PURCHASE GROCER");
            Assert.Equal(new DateTime(2026, 8, 27), purchase.Date);
            Assert.Equal(-371.00m, purchase.Amount);
            Assert.Equal(2000.00m, Assert.Single(lines, l => l.Description == "PAYMENT RECEIVED").Amount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_RowsWithoutADateOrAnAmount_AreNotImported()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Amount\n" +
            "2025-01-05,Coffee shop,-12.50\n" +
            ",Total,-12.50\n" +
            "Pending,Card hold,-3.00\n" +
            "2025-01-06,Opening balance,\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            var line = Assert.Single(lines);
            Assert.Equal("Coffee shop", line.Description);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_DatesInAFormNotRecognised_StillGiveTheRows()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Amount\n" +
            "5 janv. 2025,Coffee shop,-12.50\n" +
            "6 janv. 2025,Client deposit,250.00\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            Assert.Equal(2, lines.Count);
            Assert.All(lines, line => Assert.Equal(DateTime.MinValue, line.Date));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_LineBreakInsideAQuotedDescription_KeepsTheRowWhole()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Amount\n" +
            "2025-03-05,\"ACME STORE\nBRANCH 12\",-45.00\n" +
            "2025-03-06,Client deposit,250.00\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            Assert.Equal(2, lines.Count);
            Assert.Equal(-45.00m, lines[0].Amount);
            Assert.Equal("ACME STORE\nBRANCH 12", lines[0].Description);
            Assert.Equal(250.00m, lines[1].Amount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_SignedAmountColumn_KeepsSignAndParses()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Amount,Balance\n" +
            "2025-01-05,Coffee shop,-12.50,100.00\n" +
            "2025-01-06,Client deposit,250.00,350.00\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvWithAnalysisAsync(path, EmptyMapping(Path.GetFileNameWithoutExtension(path)));

            Assert.Equal(2, lines.Count);
            Assert.Equal(-12.50m, lines[0].Amount);
            Assert.Equal("Coffee shop", lines[0].Description);
            Assert.Equal(250.00m, lines[1].Amount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_DebitCreditColumns_NormalizesToSignedAmount()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Debit,Credit,Balance\n" +
            "2025-02-03,Supplies,142.10,,8500.00\n" +
            "2025-02-06,Deposit,,980.00,9480.00\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvWithAnalysisAsync(path, EmptyMapping(Path.GetFileNameWithoutExtension(path)));

            Assert.Equal(2, lines.Count);
            Assert.Equal(-142.10m, lines[0].Amount); // debit => money out (negative)
            Assert.Equal(142.10m, lines[0].Debit);
            Assert.Equal(980.00m, lines[1].Amount);  // credit => money in (positive)
            Assert.Equal(980.00m, lines[1].Credit);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_ParenthesesNegativeAndCurrencySymbol_Parsed()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Amount\n" +
            "2025-03-01,Refund,\"($45.00)\"\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvWithAnalysisAsync(path, EmptyMapping(Path.GetFileNameWithoutExtension(path)));

            Assert.Single(lines);
            Assert.Equal(-45.00m, lines[0].Amount);
        }
        finally { File.Delete(path); }
    }

    // A file is written one way. 15/03 can only be day-first, so 05/03 in the same column is
    // 5 March; reading each row on its own made it 3 May.
    [Fact]
    public async Task ParseCsvAsync_DayFirstFile_ReadsEveryRowDayFirst()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Amount\n" +
            "05/03/2024,Coffee shop,-4.50\n" +
            "15/03/2024,Client deposit,250.00\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            Assert.Equal(new DateTime(2024, 3, 5), lines[0].Date);
            Assert.Equal(new DateTime(2024, 3, 15), lines[1].Date);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseCsvAsync_MonthFirstFile_StaysMonthFirst()
    {
        var path = await WriteTempCsvAsync(
            "Date,Description,Amount\n" +
            "03/05/2024,Coffee shop,-4.50\n" +
            "03/15/2024,Client deposit,250.00\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            Assert.Equal(new DateTime(2024, 3, 5), lines[0].Date);
            Assert.Equal(new DateTime(2024, 3, 15), lines[1].Date);
        }
        finally { File.Delete(path); }
    }

    // The same statement twice, or one that overlaps an earlier one, must not double its lines.
    // Counted, so two identical purchases on one day are both kept.
    [Fact]
    public void WithoutAlreadyImported_LeavesOutOnlyAsManyAsAreAlreadyHeld()
    {
        static BankStatementLine L(int day, decimal amount, string text) =>
            new() { Id = Guid.NewGuid().ToString("N"), Date = new DateTime(2026, 3, day), Amount = amount, Description = text };

        var held = new BankImportSession { Lines = [L(1, -4.50m, "COFFEE"), L(2, -80m, "FUEL")] };
        var incoming = new List<BankStatementLine>
        {
            L(1, -4.50m, "coffee "), L(1, -4.50m, "COFFEE"), L(2, -80m, "FUEL"), L(3, 500m, "DEPOSIT")
        };

        var fresh = BankStatementImportService.WithoutAlreadyImported(incoming, [held]);

        Assert.Equal(2, fresh.Count);
        Assert.Contains(fresh, l => l.Description == "COFFEE");
        Assert.Contains(fresh, l => l.Description == "DEPOSIT");
    }

    /// <summary>Chase's checking export puts DEBIT or CREDIT in a Details column ahead of the real Description.</summary>
    [Fact]
    public async Task ParseCsvAsync_ChaseChecking_ReadsTheDescriptionColumn()
    {
        var path = await WriteTempCsvAsync(
            "Details,Posting Date,Description,Amount,Type,Balance,Check or Slip #\n" +
            "DEBIT,01/15/2025,\"STARBUCKS STORE 1234\",-5.75,DEBIT_CARD,1234.56,,\n" +
            "DEBIT,01/15/2025,\"SHELL OIL 5678\",-5.75,DEBIT_CARD,1240.31,,\n");
        try
        {
            var lines = await new BankStatementImportService().ParseCsvAsync(path);

            Assert.Equal(["STARBUCKS STORE 1234", "SHELL OIL 5678"], lines.Select(l => l.Description));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MapBankHeaders_SecondDateColumn_IsNotTakenAsTheDescription()
    {
        List<string> headers = ["Date", "Transaction Date", "Description", "Amount"];

        BankStatementImportService.MapBankHeaders(headers);

        Assert.Equal(["Date", "Transaction Date", "Description", "Amount"], headers);
    }

    [Fact]
    public void SwapMoneyInAndOut_TurnsACardStatementsPurchasesIntoMoneyOut()
    {
        List<BankStatementLine> lines =
        [
            new() { Amount = 40m, Debit = 40m },
            new() { Amount = 12.5m, Debit = 12.5m },
            new() { Amount = -100m, Credit = 100m }
        ];

        Assert.True(BankStatementImportService.IsMostlyMoneyIn(lines));

        BankStatementImportService.SwapMoneyInAndOut(lines);

        Assert.Equal([-40m, -12.5m, 100m], lines.Select(l => l.Amount));
        Assert.Equal([null, null, 100m], lines.Select(l => l.Debit));
        Assert.Equal([40m, 12.5m, null], lines.Select(l => l.Credit));
        Assert.False(BankStatementImportService.IsMostlyMoneyIn(lines));
    }
}
