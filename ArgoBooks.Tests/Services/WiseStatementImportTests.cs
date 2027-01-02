using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;
using Xunit;
using static ArgoBooks.Tests.Services.WiseStatementSamples;

namespace ArgoBooks.Tests.Services;

/// <summary>The studio's Wise balances going into Bank Matching: one account per currency, fees, conversions, repeats, balances and undo.</summary>
public class WiseStatementImportTests
{
    private static CompanyData Studio()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "GBP";
        data.ChangesMade = false;
        return data;
    }

    private static List<WiseStatement> Read(params WiseStatementFile[] files)
    {
        var read = WiseStatementReader.Read(files);
        Assert.Empty(read.NotWise);
        return read.Statements;
    }

    private static BankImportSession Session(CompanyData data, string currency) =>
        Assert.Single(data.BankImportSessions, s => s.FeedAccountId == "wise:" + currency);

    private static BankStatementLine Line(CompanyData data, string currency, string description) =>
        Session(data, currency).Lines.Single(l => l.Description == description);

    private const string ConvertedText = "Converted 3,000.00 EUR to 2,583.60 GBP";

    [Fact]
    public void EachCurrency_GoesToItsOwnBalance()
    {
        var data = Studio();

        var result = WiseStatementImport.Import(data, AllThree());

        Assert.Equal(3, data.BankImportSessions.Count);
        Assert.Equal((4, 10, 2), (Session(data, "GBP").Lines.Count, Session(data, "EUR").Lines.Count, Session(data, "USD").Lines.Count));
        Assert.All(Session(data, "EUR").Lines, l => Assert.Equal("EUR", l.Currency));
        Assert.All(Session(data, "GBP").Lines, l => Assert.Equal("GBP", l.Currency));
        Assert.Equal("Wise EUR", Session(data, "EUR").SourceFileName);
        Assert.Equal(16, result.LinesAdded);
        Assert.Equal(0, result.LinesSkipped);
        Assert.True(result.Changed);
        Assert.True(data.ChangesMade);

        var accounts = data.Settings.Integrations.Wise.Accounts.OrderBy(a => a.Id).ToList();
        Assert.Equal(
            [
                ("EUR", "EUR balance", "Wise EUR", "EUR", "BE71 •••• 4402", 6911.40m, true),
                ("GBP", "GBP balance", "Wise GBP", "GBP", null, 18204.55m, true),
                ("USD", "USD balance", "Wise USD", "USD", null, 2310.08m, true)
            ],
            accounts.Select(a => (a.Id, a.BankName, a.Name, a.Currency, a.MaskedNumber, a.Balance, a.Included)));
        Assert.Equal(new DateTime(2027, 1, 4), accounts[0].StatementUpTo);
        Assert.Equal(new DateTime(2027, 1, 3), accounts[1].StatementUpTo);
        Assert.Null(accounts[0].LastSyncTime);
        Assert.Equal("Lumen Row Studio Ltd", data.Settings.Integrations.Wise.HolderName);
        Assert.False(data.Settings.Integrations.Wise.Connected);
    }

    [Fact]
    public void EveryBalance_RunsFromItsOpeningToItsClosingBalance()
    {
        var data = Studio();

        WiseStatementImport.Import(data, AllThree());

        Assert.Equal(6911.40m, EurOpening + Session(data, "EUR").Lines.Sum(l => l.Amount));
        Assert.Equal(18204.55m, GbpOpening + Session(data, "GBP").Lines.Sum(l => l.Amount));
        Assert.Equal(2310.08m, UsdOpening + Session(data, "USD").Lines.Sum(l => l.Amount));
    }

    [Fact]
    public void FlatStatement_MarksTheFeeLineWithoutSplittingAnything()
    {
        var data = Studio();

        var result = WiseStatementImport.Import(data, Read(File("eur.csv", Csv(Eur(), EurOpening))));

        var lines = Session(data, "EUR").Lines;
        Assert.Equal(10, lines.Count);
        var fee = Assert.Single(lines, l => l.IsFeeLine);
        Assert.Equal(("Wise fee for converting EUR to GBP", -10.86m, "BALANCE-5501:fee"), (fee.Description, fee.Amount, fee.FeedLineId));
        Assert.Equal("Wise", fee.CounterpartyName);
        Assert.Equal(1, result.FeeLines);
        Assert.Equal("BALANCE-5501", Line(data, "EUR", ConvertedText).FeedLineId);
        Assert.Equal("CARD-7101", Line(data, "EUR", "Card transaction of 71.39 EUR issued by Adobe").FeedLineId);
    }

    [Fact]
    public void TotalFeesColumn_SplitsTheFeeOntoItsOwnLine()
    {
        var data = Studio();

        var result = WiseStatementImport.Import(data, Read(File("eur.csv", Csv(EurCompact(), EurOpening))));

        var lines = Session(data, "EUR").Lines;
        Assert.Equal(10, lines.Count);
        var conversion = Line(data, "EUR", ConvertedText);
        Assert.Equal((-3000.00m, 3543.18m, false), (conversion.Amount, conversion.Balance, conversion.IsFeeLine));
        var fee = Assert.Single(lines, l => l.IsFeeLine);
        Assert.Equal(("Wise fee for converting EUR to GBP", -10.86m, 3532.32m), (fee.Description, fee.Amount, fee.Balance));
        Assert.Equal(new DateTime(2026, 12, 14), fee.Date);
        Assert.Equal(1, result.FeeLines);
        Assert.Equal(6911.40m, EurOpening + lines.Sum(l => l.Amount));
    }

    [Fact]
    public void Conversion_SetsBothLinesAsideWithWhereTheMoneyWent()
    {
        var data = Studio();

        var result = WiseStatementImport.Import(data, AllThree());

        Assert.Equal(1, result.Conversions);
        var from = Line(data, "EUR", ConvertedText);
        var to = Line(data, "GBP", ConvertedText);
        Assert.Equal((BankLineMatchStatus.Ignored, "Moved to Wise GBP"), (from.MatchStatus, from.IgnoreReason));
        Assert.Equal((BankLineMatchStatus.Ignored, "Moved from Wise EUR"), (to.MatchStatus, to.IgnoreReason));
        Assert.NotEqual(BankLineMatchStatus.Ignored, Line(data, "EUR", "Wise fee for converting EUR to GBP").MatchStatus);
    }

    [Fact]
    public void Conversion_IsPairedBySameDayAndAmountsWhenTheIdsDiffer()
    {
        var data = Studio();
        var gbp = Gbp();
        gbp[1] = gbp[1] with { Id = "BALANCE-5502" };

        var result = WiseStatementImport.Import(data, Read(File("eur.csv", Csv(EurCompact(), EurOpening)), File("gbp.csv", Csv(gbp, GbpOpening))));

        Assert.Equal(1, result.Conversions);
        Assert.Equal("Moved to Wise GBP", Line(data, "EUR", ConvertedText).IgnoreReason);
        Assert.Equal("Moved from Wise EUR", Line(data, "GBP", ConvertedText).IgnoreReason);
    }

    [Fact]
    public void Conversion_StaysInBankMatchingWhenTheSettingIsOff()
    {
        var data = Studio();
        data.Settings.Integrations.Wise.ConversionsAsTransfers = false;

        var result = WiseStatementImport.Import(data, AllThree());

        Assert.Equal(1, result.Conversions);
        Assert.NotEqual(BankLineMatchStatus.Ignored, Line(data, "EUR", ConvertedText).MatchStatus);
        Assert.NotEqual(BankLineMatchStatus.Ignored, Line(data, "GBP", ConvertedText).MatchStatus);
    }

    [Fact]
    public void Conversion_PairsWithTheOtherBalanceFromAnEarlierImport()
    {
        var data = Studio();
        WiseStatementImport.Import(data, Read(File("eur.csv", Csv(Eur(), EurOpening))));
        var from = Line(data, "EUR", ConvertedText);
        Assert.Equal(BankLineMatchStatus.Unmatched, from.MatchStatus);

        var second = WiseStatementImport.Import(data, Read(File("gbp.csv", Csv(Gbp(), GbpOpening))));

        Assert.Equal(1, second.Conversions);
        Assert.Equal((BankLineMatchStatus.Ignored, "Moved to Wise GBP"), (from.MatchStatus, from.IgnoreReason));
        Assert.Equal("Moved from Wise EUR", Line(data, "GBP", ConvertedText).IgnoreReason);

        second.Undo(data);

        Assert.Equal((BankLineMatchStatus.Unmatched, (string?)null), (from.MatchStatus, from.IgnoreReason));
        Assert.DoesNotContain(data.BankImportSessions, s => s.FeedAccountId == "wise:GBP");
    }

    [Fact]
    public void ImportingTheSameFilesAgain_SkipsEveryLine()
    {
        var data = Studio();
        WiseStatementImport.Import(data, AllThree());
        data.ChangesMade = false;

        var again = WiseStatementImport.Import(data, AllThree());

        Assert.Equal(0, again.LinesAdded);
        Assert.Equal(16, again.LinesSkipped);
        Assert.False(again.Changed);
        Assert.False(data.ChangesMade);
        Assert.Equal(3, data.BankImportSessions.Count);
        Assert.Equal(16, data.BankImportSessions.Sum(s => s.Lines.Count));
    }

    [Fact]
    public void LaterStatement_AddsOnlyItsNewLinesToTheSameBalance()
    {
        var data = Studio();
        var december = Eur().Where(r => r.Date < new DateTime(2027, 1, 1)).ToList();
        WiseStatementImport.Import(data, Read(File("eur-december.csv", Csv(december, EurOpening))));
        Assert.Equal(5782.32m - 57.12m, data.Settings.Integrations.Wise.Accounts.Single().Balance);

        var result = WiseStatementImport.Import(data, Read(File("eur.csv", Csv(Eur(), EurOpening))));

        Assert.Equal((2, 8), (result.LinesAdded, result.LinesSkipped));
        Assert.Equal(10, Session(data, "EUR").Lines.Count);
        var account = data.Settings.Integrations.Wise.Accounts.Single();
        Assert.Equal((6911.40m, new DateTime(2027, 1, 4)), (account.Balance, account.StatementUpTo));
    }

    [Fact]
    public void OlderStatement_KeepsTheNewerBalance()
    {
        var data = Studio();
        WiseStatementImport.Import(data, Read(File("eur.csv", Csv(Eur(), EurOpening))));
        var december = Eur().Where(r => r.Date < new DateTime(2026, 12, 14)).ToList();

        WiseStatementImport.Import(data, Read(File("eur-early-december.csv", Csv(december, EurOpening))));

        var account = data.Settings.Integrations.Wise.Accounts.Single();
        Assert.Equal((6911.40m, new DateTime(2027, 1, 4)), (account.Balance, account.StatementUpTo));
    }

    [Fact]
    public void RenamedBalance_KeepsItsNameAndGivesItToTheConversionReason()
    {
        var data = Studio();
        WiseStatementImport.Import(data, Read(File("gbp.csv", Csv(Gbp().Take(1).ToList(), GbpOpening))));
        data.Settings.Integrations.Wise.Accounts.Single().Name = "Wise pounds";

        WiseStatementImport.Import(data, AllThree());

        Assert.Equal("Wise pounds", data.Settings.Integrations.Wise.Accounts.Single(a => a.Id == "GBP").Name);
        Assert.Equal("Moved to Wise pounds", Line(data, "EUR", ConvertedText).IgnoreReason);
    }

    [Fact]
    public void RefundWithThePaymentsId_IsKeptAndNotDoubledLater()
    {
        var data = Studio();
        var rows = Usd();
        rows.Add(new Row("CARD-7301", new DateTime(2026, 12, 21), "Card transaction of 45.00 USD issued by Figma refunded", 45.00m, "USD", "CARD"));

        var first = WiseStatementImport.Import(data, Read(File("usd.csv", Csv(rows, UsdOpening))));
        var again = WiseStatementImport.Import(data, Read(File("usd-refund.csv", Csv(rows.Skip(2).ToList(), UsdOpening + 1805.00m))));

        Assert.Equal(3, first.LinesAdded);
        Assert.Equal((0, 1), (again.LinesAdded, again.LinesSkipped));
        Assert.Equal(2, Session(data, "USD").Lines.Count(l => l.FeedLineId == "CARD-7301"));
    }

    [Fact]
    public void LineThatIsOnlyWisesFee_IsAFeeLineForTheWholeAmount()
    {
        var data = Studio();
        var rows = EurCompact();
        rows.Insert(4, new Row("CARD_ORDER-55", new DateTime(2026, 12, 12), "Card order", -7.00m, "EUR", "CARD_ORDER", Fees: 7.00m));

        WiseStatementImport.Import(data, Read(File("eur.csv", Csv(rows, EurOpening))));

        var line = Line(data, "EUR", "Card order");
        Assert.Equal((-7.00m, true), (line.Amount, line.IsFeeLine));
    }

    /// <summary>The euro rows with the hotel giving back part of its bill twice, each refund carrying the payment's id.</summary>
    private static List<Row> EurWithTwoRefunds()
    {
        var rows = Eur();
        rows.Add(new Row("CARD-7102", new DateTime(2026, 12, 11), "Card transaction of 236.00 EUR issued by Hotel Kanaal Amsterdam refunded", 36.00m, "EUR", "CARD"));
        rows.Add(new Row("CARD-7102", new DateTime(2026, 12, 16), "Card transaction of 236.00 EUR issued by Hotel Kanaal Amsterdam refunded", 20.00m, "EUR", "CARD"));
        return rows.OrderBy(r => r.Date).ToList();
    }

    [Fact]
    public void CsvAndCamtOfTheSamePeriod_BringEachLineInOnce()
    {
        var data = Studio();
        var rows = EurWithTwoRefunds();

        var fromCsv = WiseStatementImport.Import(data, Read(File("eur.csv", Csv(rows, EurOpening))));
        var fromCamt = WiseStatementImport.Import(data, Read(File("eur.xml", Camt(rows, "EUR", EurOpening, "BE71967012344402"))));

        Assert.Equal(12, fromCsv.LinesAdded);
        Assert.Equal((0, 12), (fromCamt.LinesAdded, fromCamt.LinesSkipped));
    }

    [Fact]
    public void OverlappingFileWithOnlyTheSecondRefund_AddsThatRefund()
    {
        var data = Studio();
        var rows = EurWithTwoRefunds();
        var twelfth = new DateTime(2026, 12, 12);
        var early = rows.Where(r => r.Date <= new DateTime(2026, 12, 14)).ToList();
        var late = rows.Where(r => r.Date >= twelfth).ToList();
        WiseStatementImport.Import(data, Read(File("eur-early.csv", Csv(early, EurOpening))));

        var overlapping = WiseStatementImport.Import(data, Read(File("eur-late.csv", Csv(late, EurOpening + rows.Where(r => r.Date < twelfth).Sum(r => r.Amount)))));
        var again = WiseStatementImport.Import(data, Read(File("eur.csv", Csv(rows, EurOpening))));

        Assert.Equal((5, 2), (overlapping.LinesAdded, overlapping.LinesSkipped));
        Assert.Equal([36.00m, 20.00m], Session(data, "EUR").Lines.Where(l => l.FeedLineId == "CARD-7102" && l.Amount > 0).Select(l => l.Amount));
        Assert.Equal((0, 12), (again.LinesAdded, again.LinesSkipped));
    }

    [Fact]
    public void NewLines_AreMatchedToTheBooks()
    {
        var data = Studio();
        var revenue = new Revenue
        {
            Id = "REV-041", Date = new DateTime(2026, 12, 1), Description = "Van Doorn Studio B.V. INV-2026-041", Quantity = 1,
            UnitPrice = 4800.00m, Amount = 4800.00m, Subtotal = 4800.00m, Total = 4800.00m, OriginalCurrency = "EUR",
            PaymentStatus = RevenuePaymentStatus.Paid
        };
        data.Revenues.Add(revenue);

        var result = WiseStatementImport.Import(data, AllThree());

        Assert.Equal(1, result.Matched);
        var line = Line(data, "EUR", "Received money from Van Doorn Studio B.V. with reference INV-2026-041");
        Assert.Equal((BankLineMatchStatus.Matched, "REV-041"), (line.MatchStatus, line.MatchedRecordId));
        Assert.True(revenue.BankMatched);
        Assert.Equal(line.Id, revenue.BankMatchedLineId);
    }

    [Fact]
    public void Undo_TakesTheWholeImportBackOut_AndRedoPutsItBack()
    {
        var data = Studio();
        var revenue = new Revenue
        {
            Id = "REV-041", Date = new DateTime(2026, 12, 1), Description = "Van Doorn Studio B.V. INV-2026-041", Quantity = 1,
            UnitPrice = 4800.00m, Amount = 4800.00m, Subtotal = 4800.00m, Total = 4800.00m, OriginalCurrency = "EUR",
            PaymentStatus = RevenuePaymentStatus.Paid
        };
        data.Revenues.Add(revenue);
        var result = WiseStatementImport.Import(data, AllThree());
        data.ChangesMade = false;

        result.Undo(data);

        Assert.Empty(data.BankImportSessions);
        Assert.Empty(data.Settings.Integrations.Wise.Accounts);
        Assert.Null(data.Settings.Integrations.Wise.HolderName);
        Assert.False(revenue.BankMatched);
        Assert.True(data.ChangesMade);

        data.ChangesMade = false;
        result.Redo(data);

        Assert.Equal(3, data.BankImportSessions.Count);
        Assert.Equal(16, data.BankImportSessions.Sum(s => s.Lines.Count));
        Assert.Equal(3, data.Settings.Integrations.Wise.Accounts.Count);
        Assert.Equal(6911.40m, data.Settings.Integrations.Wise.Accounts.Single(a => a.Id == "EUR").Balance);
        Assert.True(revenue.BankMatched);
        Assert.Equal("Moved to Wise GBP", Line(data, "EUR", ConvertedText).IgnoreReason);
        Assert.True(data.ChangesMade);
    }

    [Fact]
    public void Undo_OfALaterImport_LeavesTheEarlierLinesAndBalance()
    {
        var data = Studio();
        var december = Eur().Where(r => r.Date < new DateTime(2027, 1, 1)).ToList();
        WiseStatementImport.Import(data, Read(File("eur-december.csv", Csv(december, EurOpening))));
        var later = WiseStatementImport.Import(data, Read(File("eur.csv", Csv(Eur(), EurOpening))));

        later.Undo(data);

        Assert.Equal(8, Session(data, "EUR").Lines.Count);
        var account = data.Settings.Integrations.Wise.Accounts.Single();
        Assert.Equal((5725.20m, new DateTime(2026, 12, 22)), (account.Balance, account.StatementUpTo));
    }

    [Fact]
    public void MaskedNumbers_KeepOnlyTheLastFourCharacters()
    {
        Assert.Equal("BE71 •••• 4402", WiseStatementImport.Masked("BE71 9670 1234 4402"));
        Assert.Equal("•••• 7731", WiseStatementImport.Masked("53017731"));
    }
}
