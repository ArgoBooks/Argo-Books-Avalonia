using System.Text;
using ArgoBooks.Core.Services;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Downloads laid out like those of Capitec, FNB, Standard Bank, Absa and Nedbank, with made-up names and account numbers.</summary>
public class SouthAfricanBankStatementTests : IDisposable
{
    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var f in _files)
        {
            try { File.Delete(f); } catch { /* best effort */ }
        }
    }

    private string Write(string extension, string content) => Write(extension, Encoding.UTF8.GetBytes(content));

    private string Write(string extension, byte[] content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"za-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, content);
        _files.Add(path);
        return path;
    }

    private static Task<List<Core.Models.BankMatching.BankStatementLine>> ReadCsv(string path) =>
        new BankStatementImportService().ParseCsvAsync(path);

    private const string CapitecPersonal = """
        Nr,Account,Posting Date,Transaction Date,Description,Original Description,Parent Category,Category,Money In,Money Out,Fee,Balance
        1,1234567890,2026-10-01,2026-09-30,Lindiwe Dube,Received: Lindiwe Dube Invoice 1042,Income,Other Income,1500.00,,,3500.00
        2,1234567890,2026-10-02,2026-10-02,Makro,Card Purchase: Makro Centurion,Shopping,Groceries,,-845.20,,2654.80
        3,1234567890,2026-10-02,2026-10-02,Karoo Packaging,Payment: Karoo Packaging INV 1044,Business,Suppliers,,-2000.00,-6.00,648.80
        4,1234567890,2026-10-03,2026-10-03,,Monthly Account Admin Fee,Fees,Bank Fees,,,-7.50,641.30
        """;

    [Fact]
    public async Task CapitecPersonal_FeesBecomeLinesOfTheirOwn()
    {
        var lines = await ReadCsv(Write(".csv", CapitecPersonal));

        Assert.Equal(
            [
                (new DateTime(2026, 10, 1), 1500.00m, "Lindiwe Dube"),
                (new DateTime(2026, 10, 2), -845.20m, "Makro"),
                (new DateTime(2026, 10, 2), -2000.00m, "Karoo Packaging"),
                (new DateTime(2026, 10, 2), -6.00m, "Fee: Karoo Packaging"),
                (new DateTime(2026, 10, 3), -7.50m, "Monthly Account Admin Fee")
            ],
            lines.Select(l => (l.Date, l.Amount, l.Description)));
        Assert.Equal(641.30m - 2000.00m, lines.Sum(l => l.Amount));
    }

    [Fact]
    public async Task CapitecPersonal_NewestFirstWithDayFirstDates_StillTakesTheFeeOff()
    {
        var lines = await ReadCsv(Write(".csv", """
            Nr,Account,Posting Date,Transaction Date,Description,Original Description,Parent Category,Category,Money In,Money Out,Fee,Balance
            1,1234567890,15/10/2026,15/10/2026,Payshap,Payshap Payment: Pieter Botha,Transfer,Transfers,,-300.00,-1.00,1199.00
            2,1234567890,14/10/2026,14/10/2026,Spar,Card Purchase: Spar Rosebank,Food,Groceries,,-120.00,,1500.00
            """));

        Assert.Equal([-300.00m, -1.00m, -120.00m], lines.Select(l => l.Amount));
        Assert.Equal(new DateTime(2026, 10, 15), lines[1].Date);
        Assert.Equal("Fee: Payshap", lines[1].Description);
    }

    private const string CapitecBusiness = """
        Balance brought forward:,52310.40,,,,,
        ,,,,,,
        Account,Date,Description,Reference,Amount,Fees,Balance
        1052233344,03/03/2026,Inward EFT Credit,MOKOENA TRADING INV 2201,18500.00,,70810.40
        1052233344,05/03/2026,Debit Order,SANTAM 99887766,-1528.49,-3.00,69278.91
        1052233344,14/03/2026,Payment,THABO PLUMBING SUPPLIES,-4200.00,-2.50,65076.41
        1052233344,31/03/2026,Month S/Fee,,,-50.00,65026.41
        1052233344,31/03/2026,Notify Fee,,,-29.40,64997.01
        Total:,,,,12771.51,-84.90,64997.01
        """;

    [Fact]
    public async Task CapitecBusiness_NamesTheOtherPartyAndKeepsEveryFee()
    {
        var lines = await ReadCsv(Write(".csv", CapitecBusiness));

        Assert.Equal(
            [
                (new DateTime(2026, 3, 3), 18500.00m, "Inward EFT Credit MOKOENA TRADING INV 2201"),
                (new DateTime(2026, 3, 5), -1528.49m, "Debit Order SANTAM 99887766"),
                (new DateTime(2026, 3, 5), -3.00m, "Fee: Debit Order SANTAM 99887766"),
                (new DateTime(2026, 3, 14), -4200.00m, "Payment THABO PLUMBING SUPPLIES"),
                (new DateTime(2026, 3, 14), -2.50m, "Fee: Payment THABO PLUMBING SUPPLIES"),
                (new DateTime(2026, 3, 31), -50.00m, "Month S/Fee"),
                (new DateTime(2026, 3, 31), -29.40m, "Notify Fee")
            ],
            lines.Select(l => (l.Date, l.Amount, l.Description)));
        Assert.Equal(64997.01m - 52310.40m, lines.Sum(l => l.Amount));
        Assert.Equal("SANTAM 99887766", lines[1].RawReference);
    }

    [Fact]
    public async Task CapitecBusiness_ExcelDownloadReadsTheSame()
    {
        string path;
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Transactions");
            sheet.Cell(1, 1).Value = "Balance brought forward:";
            sheet.Cell(1, 2).Value = 52310.40;
            string[] names = ["Account", "Date", "Description", "Reference", "Amount", "Fees", "Balance"];
            for (var c = 0; c < names.Length; c++) sheet.Cell(3, c + 1).Value = names[c];
            object[][] rows =
            [
                ["1052233344", new DateTime(2026, 3, 3), "Inward EFT Credit", "MOKOENA TRADING INV 2201", 18500.00, "", 70810.40],
                ["1052233344", new DateTime(2026, 3, 5), "Debit Order", "SANTAM 99887766", -1528.49, -3.00, 69278.91],
                ["1052233344", new DateTime(2026, 3, 31), "Month S/Fee", "", "", -50.00, 69228.91]
            ];
            for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
            {
                switch (rows[r][c])
                {
                    case DateTime d: sheet.Cell(r + 4, c + 1).Value = d; break;
                    case double n: sheet.Cell(r + 4, c + 1).Value = n; break;
                    case string { Length: > 0 } s: sheet.Cell(r + 4, c + 1).Value = s; break;
                }
            }
            path = Path.Combine(Path.GetTempPath(), $"za-{Guid.NewGuid():N}.xlsx");
            workbook.SaveAs(path);
            _files.Add(path);
        }

        var lines = await new BankStatementImportService().ParseExcelAsync(path);

        Assert.Equal([18500.00m, -1528.49m, -3.00m, -50.00m], lines.Select(l => l.Amount));
        Assert.Equal(new DateTime(2026, 3, 5), lines[2].Date);
        Assert.Equal("Month S/Fee", lines[3].Description);
    }

    [Fact]
    public async Task FnbTransactionHistory_ServiceFeeIsAccruedSoNoFeeLinesAreAdded()
    {
        var lines = await ReadCsv(Write(".csv", """
            ACCOUNT TRANSACTION HISTORY
            FOR ACCOUNT NUMBER 62000000001
            Date,SERVICE FEE,Amount,DESCRIPTION,REFERENCE,Balance,CHEQUE NUMBER
            2026/11/20,0.00,-655.00,#MONTHLY ACCOUNT FEE,#MONTHLY ACCOUNT FEE,16544.11,0
            2026/11/19,3.50,-1421.00,POS PURCHASE ENGEN SOMERSET WEST,470724*6051 17 NOV,17199.11,0
            2026/11/18,0.00,30000.00,FNB APP PAYMENT FROM NALEDI MOLEFE,INV 3310,18620.11,0
            """));

        Assert.Equal([-655.00m, -1421.00m, 30000.00m], lines.Select(l => l.Amount));
        Assert.Equal(new DateTime(2026, 11, 19), lines[1].Date);
        Assert.Equal("POS PURCHASE ENGEN SOMERSET WEST", lines[1].Description);
    }

    [Fact]
    public async Task FnbNumbered_QuotedValuesAndThreeDescriptionColumns()
    {
        var lines = await ReadCsv(Write(".csv", """
            2,'62000000001','Gold Business Account','SIPHO NKOSI TRADING'
            3,'Number','Date','Description1','Description2','Description3','Amount','Balance','Accrued Charges'
            5,1,'01 Oct 2026','Magtape Credit','KAROO TRADERS','INV 7781',5000.00,15000.00,0.00
            5,2,'02 Oct 2026','POS Purchase','PICK N PAY, CLAREMONT','470724*6051',-182.97,14817.03,1.20
            5,3,'02 Oct 2026','#Monthly Account Fee','','',-150.00,14667.03,0.00
            """));

        Assert.Equal(
            [
                (new DateTime(2026, 10, 1), 5000.00m, "Magtape Credit KAROO TRADERS INV 7781"),
                (new DateTime(2026, 10, 2), -182.97m, "POS Purchase PICK N PAY, CLAREMONT 470724*6051"),
                (new DateTime(2026, 10, 2), -150.00m, "#Monthly Account Fee")
            ],
            lines.Select(l => (l.Date, l.Amount, l.Description)));
        Assert.Equal(14817.03m, lines[1].Balance);
    }

    [Fact]
    public async Task FnbStatementSummaryAboveTheColumns_IsNotTakenForThem()
    {
        var lines = await ReadCsv(Write(".csv", """
            Recreated Statement,Date,Account Nickname,Account Number,Opening Balance,Closing Balance,Debits,Credits,Number of Debits,Number of Credits
            ,20260331,BUSINESS CHEQUE,62000000001,10000.00,8579.00,1421.00,0.00,1,0
            Effective Date,Description,Reference,Service Fee,Amount,Balance
            20260319,POS PURCHASE ENGEN SOMERSET WEST,470724*6051,3.50,-1421.00,8579.00
            """));

        var line = Assert.Single(lines);
        Assert.Equal(new DateTime(2026, 3, 19), line.Date);
        Assert.Equal(-1421.00m, line.Amount);
        Assert.Equal("470724*6051", line.RawReference);
    }

    [Fact]
    public async Task TwoByteTextWithNoByteOrderMark_StillReads()
    {
        var text = "Date,Amount,Balance,Description\r\n2026/11/20,-655.00,16544.11,#MONTHLY ACCOUNT FEE\r\n2026/11/18,30000.00,17199.11,FNB APP PAYMENT FROM NALEDI MOLEFE\r\n";

        var lines = await ReadCsv(Write(".csv", Encoding.Unicode.GetBytes(text)));

        Assert.Equal([-655.00m, 30000.00m], lines.Select(l => l.Amount));
        Assert.Equal("#MONTHLY ACCOUNT FEE", lines[0].Description);
    }

    [Fact]
    public async Task StandardBankRecords_HistRowsWithNoColumnNames()
    {
        var lines = await ReadCsv(Write(".csv", """
            ACC-NO,000123456789,CURRENT ACCOUNT
            OPEN,20261001,,8000.00,OPEN BALANCE,,
            HIST,20261001,,-35.50,MONTHLY MANAGEMENT FEE,,0
            HIST,20261002,,2500.00,IB TRANSFER FROM,ZANELE KHUMALO,0
            HIST,20261003,,-1999.99,DEBIT ORDER,SECURE ALARM CO 88123,0
            CLOSE,20261005,,8464.51,CLOSE BALANCE,,
            """));

        Assert.Equal(
            [
                (new DateTime(2026, 10, 1), -35.50m, "MONTHLY MANAGEMENT FEE"),
                (new DateTime(2026, 10, 2), 2500.00m, "IB TRANSFER FROM ZANELE KHUMALO"),
                (new DateTime(2026, 10, 3), -1999.99m, "DEBIT ORDER SECURE ALARM CO 88123")
            ],
            lines.Select(l => (l.Date, l.Amount, l.Description)));
        Assert.Equal("ZANELE KHUMALO", lines[1].RawReference);
    }

    [Fact]
    public async Task StandardBankBusinessStatement_LeavesOutTheOpenAndCloseBalances()
    {
        var lines = await ReadCsv(Write(".csv", """
            Statement of Account
            Account Name:,BLUE GUM JOINERY (PTY) LTD
            Account No:,012345678 - SBZAZAJJ
            A/C Type:,ORD CURRENT ACCOUNT
            Bank Name:,STANDARD BANK OF SA LTD
            Currency:,ZAR - SOUTH AFRICAN RAND
            Date,Value Date,Statement Number,Description,Amount,Balance,Type,Originator Reference,Customer Reference
            2026/04/01,2026/04/01,0250,OPEN BALANCE 0104 000000000000000,,+50991.25,,OPEN BALANCE,
            2026/04/02,2026/04/02,0250,IB PAYMENT TO TSHWANE TIMBER 0204 000000000000111,-7000.00,+43991.25,TRF,TSHWANE TIMBER,
            2026/04/03,2026/04/03,0250,CREDIT TRANSFER FROM AMANDLA HOMES 0304,15000.00,+58991.25,TRF,AMANDLA HOMES,INV 455
            2026/04/03,2026/04/03,0250,CLOSE BALANCE 0304 000000000000000,,+58991.25,TRF,CLOSE BALANCE,
            """));

        Assert.Equal([-7000.00m, 15000.00m], lines.Select(l => l.Amount));
        Assert.Equal(new DateTime(2026, 4, 2), lines[0].Date);
        Assert.Equal(58991.25m, lines[1].Balance);
        Assert.Equal("AMANDLA HOMES", lines[1].RawReference);
    }

    [Fact]
    public async Task StandardBankBusinessOnline_InAndOutColumnsAndBankFeesTakenOff()
    {
        var lines = await ReadCsv(Write(".csv", """
            Date,Reference,In,Out,Bank fees,Latest Balance
            2026/05/02,ZANELE KHUMALO INV 88,4500.00,,,14500.00
            2026/05/03,SASOL DURBANVILLE,,850.00,9.50,13640.50
            """));

        Assert.Equal(
            [(4500.00m, "ZANELE KHUMALO INV 88"), (-850.00m, "SASOL DURBANVILLE"), (-9.50m, "Fee: SASOL DURBANVILLE")],
            lines.Select(l => (l.Amount, l.Description)));
    }

    [Fact]
    public async Task Absa_DatesWithNoSeparators()
    {
        var lines = await ReadCsv(Write(".csv", """
            Date,Description,Amount,Balance
            20260120,DIGITAL PAYMENT DT SARS VAT201,-12400.00,13255.00
            20260121,ACB CREDIT KHANYISA CATERING,4300.00,17555.00
            """));

        Assert.Equal([new DateTime(2026, 1, 20), new DateTime(2026, 1, 21)], lines.Select(l => l.Date));
        Assert.Equal([-12400.00m, 4300.00m], lines.Select(l => l.Amount));
    }

    [Fact]
    public async Task NedbankStatementEnquiry_RowsWithNoColumnNames()
    {
        var lines = await ReadCsv(Write(".csv", """
            Statement Enquiry :,
            Account Number :,1987654321
            Account Description :,CURRENT
            Statement Number :,3000
            01Mar2026,ROADCOVER 260301,-33.00,54676.77
            03Mar2026,TRANSFER TO SAVINGS,-1000.00,53676.77
            27Mar2026,VAT 25/02-26/03 = R15.22,,53676.77
            27Mar2026,SERVICE FEE 25/02 - 26/03,-41.60,53635.17
            27Mar2026,CARRIED FORWARD,,53635.17
            27Mar2026,BROUGHT FORWARD,0.00,53635.17
            27Mar2026,PROVISIONAL STATEMENT,,
            31Mar2026,EFT CREDIT NOMVULA DESIGNS,"9 106,98","62 742,15"
            """));

        Assert.Equal(
            [
                (new DateTime(2026, 3, 1), -33.00m, "ROADCOVER 260301"),
                (new DateTime(2026, 3, 3), -1000.00m, "TRANSFER TO SAVINGS"),
                (new DateTime(2026, 3, 27), -41.60m, "SERVICE FEE 25/02 - 26/03"),
                (new DateTime(2026, 3, 31), 9106.98m, "EFT CREDIT NOMVULA DESIGNS")
            ],
            lines.Select(l => (l.Date, l.Amount, l.Description)));
        Assert.Equal(62742.15m, lines[3].Balance);
    }

    [Fact]
    public async Task NedbankStatementEnquiry_ExcelDownloadWithRealDates()
    {
        string path;
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Statement");
            sheet.Cell(1, 1).Value = "Statement Enquiry :";
            sheet.Cell(2, 1).Value = "Account Number :";
            sheet.Cell(2, 2).Value = "1987654321";
            sheet.Cell(3, 1).Value = new DateTime(2026, 3, 1);
            sheet.Cell(3, 2).Value = "ROADCOVER 260301";
            sheet.Cell(3, 3).Value = -33.00;
            sheet.Cell(3, 4).Value = 54676.77;
            sheet.Cell(4, 1).Value = new DateTime(2026, 3, 27);
            sheet.Cell(4, 2).Value = "BROUGHT FORWARD";
            sheet.Cell(4, 4).Value = 54676.77;
            sheet.Cell(5, 1).Value = new DateTime(2026, 3, 31);
            sheet.Cell(5, 2).Value = "EFT CREDIT NOMVULA DESIGNS";
            sheet.Cell(5, 3).Value = 9106.98;
            sheet.Cell(5, 4).Value = 63783.75;
            path = Path.Combine(Path.GetTempPath(), $"za-{Guid.NewGuid():N}.xlsx");
            workbook.SaveAs(path);
            _files.Add(path);
        }

        var lines = await new BankStatementImportService().ParseExcelAsync(path);

        Assert.Equal([new DateTime(2026, 3, 1), new DateTime(2026, 3, 31)], lines.Select(l => l.Date));
        Assert.Equal([-33.00m, 9106.98m], lines.Select(l => l.Amount));
    }

    [Fact]
    public void FnbOfcWithNoTransactionTags_ReadsEachPostedTransaction()
    {
        var lines = OfxStatementReader.Parse("""
            <OFC>
            <ACCTSTMT>
            <ACCTFROM>
            <BANKID>25065500
            <ACCTID>62000000001
            <ACCTTYPE>0
            </ACCTFROM>
            <STMTRS>
            <DTSTART>20260301
            <DTEND>20260331
            <LEDGER>16544.11
            <TRNTYPE>1
            <DTPOSTED>20260319
            <TRNAMT>-1421.00
            <FITID>202603191
            <MEMO>POS PURCHASE ENGEN SOMERSET WEST
            <TRNTYPE>1
            <DTPOSTED>20260320
            <TRNAMT>-655.00
            <FITID>202603201
            <MEMO>#MONTHLY ACCOUNT FEE
            </STMTRS>
            </ACCTSTMT>
            </OFC>
            """);

        Assert.Equal(
            [(new DateTime(2026, 3, 19), -1421.00m, "POS PURCHASE ENGEN SOMERSET WEST"), (new DateTime(2026, 3, 20), -655.00m, "#MONTHLY ACCOUNT FEE")],
            lines.Select(l => (l.Date, l.Amount, l.Description)));
    }

    [Fact]
    public void OfcFiles_GoToTheOfxReader()
    {
        Assert.True(OfxStatementReader.IsOfxFile("statement.OFC"));
    }
}
