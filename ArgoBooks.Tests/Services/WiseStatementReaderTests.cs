using ArgoBooks.Core.Services.Integrations;
using Xunit;
using static ArgoBooks.Tests.Services.WiseStatementSamples;

namespace ArgoBooks.Tests.Services;

/// <summary>Wise statement files for the studio of the feeds design, in Wise's older and newer CSV layouts, as CAMT.053 and in a zip.</summary>
public class WiseStatementReaderTests
{
    private static WiseStatement Single(WiseStatementReadResult read)
    {
        Assert.Empty(read.NotWise);
        return Assert.Single(read.Statements);
    }

    private static (DateTime, decimal) DateAndAmount(WiseStatementLine line) => (line.Date, line.Amount);

    [Fact]
    public void OlderCsv_ReadsTheEuroBalanceOldestFirst()
    {
        var statement = Single(WiseStatementReader.Read([File("statement_EUR.csv", Csv(Eur(), EurOpening))]));

        Assert.Equal("EUR", statement.Currency);
        Assert.Equal(Eur().Select(r => (r.Date, r.Amount)), statement.Lines.Select(DateAndAmount));
        Assert.Equal(EurOpening, statement.OpeningBalance);
        Assert.Equal(6911.40m, statement.ClosingBalance);
        Assert.Equal(new DateTime(2026, 12, 1), statement.StartDate);
        Assert.Equal(new DateTime(2027, 1, 4), statement.EndDate);
        Assert.Null(statement.AccountNumber);

        var first = statement.Lines[0];
        Assert.Equal("TRANSFER-9001001", first.Id);
        Assert.Equal("Van Doorn Studio B.V.", first.CounterpartyName);
        Assert.Equal("INV-2026-041", first.Reference);
        Assert.Equal(6869.97m, first.RunningBalance);
        Assert.Equal("Hotel Kanaal Amsterdam", statement.Lines[2].CounterpartyName);
    }

    [Fact]
    public void OlderCsv_RecognisesTheConversionAndTheFeeLine()
    {
        var statement = Single(WiseStatementReader.Read([File("statement_EUR.csv", Csv(Eur(), EurOpening))]));

        var conversion = statement.Lines[4];
        Assert.True(conversion.IsConversion);
        Assert.False(conversion.IsFee);
        Assert.Equal(("EUR", 3000.00m, "GBP", 2583.60m), (conversion.SourceCurrency, conversion.SourceAmount, conversion.TargetCurrency, conversion.TargetAmount));

        var fee = statement.Lines[5];
        Assert.True(fee.IsFee);
        Assert.False(fee.IsConversion);
        Assert.Equal(-10.86m, fee.Amount);
        Assert.Equal(1, statement.Lines.Count(l => l.IsFee));
        Assert.Equal(1, statement.Lines.Count(l => l.IsConversion));
    }

    [Fact]
    public void NewerCsv_FindsTheColumnsByName()
    {
        var older = Single(WiseStatementReader.Read([File("old.csv", Csv(Eur(), EurOpening))]));
        var newer = Single(WiseStatementReader.Read([File("new.csv", Csv(Eur(), EurOpening, newer: true))]));

        Assert.Equal(older.Lines.Select(l => (l.Id, l.Date, l.Amount, l.RunningBalance, l.Description, l.IsFee, l.IsConversion)),
            newer.Lines.Select(l => (l.Id, l.Date, l.Amount, l.RunningBalance, l.Description, l.IsFee, l.IsConversion)));
        Assert.Equal(6911.40m, newer.ClosingBalance);
        Assert.All(newer.Lines, l => Assert.NotNull(l.Time));
    }

    [Fact]
    public void NewerCsv_TakesTheConversionFromTheDetailsType()
    {
        var rows = Gbp();
        rows[1] = rows[1] with { Description = "Moved 2,583.60 GBP from EUR" };

        var statement = Single(WiseStatementReader.Read([File("gbp.csv", Csv(rows, GbpOpening, newer: true))]));

        var conversion = statement.Lines[1];
        Assert.True(conversion.IsConversion);
        Assert.Equal(("EUR", "GBP", 2583.60m), (conversion.SourceCurrency, conversion.TargetCurrency, conversion.TargetAmount));
        Assert.False(statement.Lines[3].IsConversion);
    }

    [Fact]
    public void CompactCsv_KeepsTheFeeInsideItsLine()
    {
        var statement = Single(WiseStatementReader.Read([File("eur.csv", Csv(EurCompact(), EurOpening))]));

        Assert.Equal(9, statement.Lines.Count);
        Assert.DoesNotContain(statement.Lines, l => l.IsFee);
        var conversion = statement.Lines[4];
        Assert.Equal((-3010.86m, 10.86m), (conversion.Amount, conversion.Fees));
        Assert.Equal(6911.40m, statement.ClosingBalance);
    }

    [Fact]
    public void Camt053_ReadsBookedEntriesBalancesAndTheAccount()
    {
        var statement = Single(WiseStatementReader.Read([File("eur.xml", Camt(Eur(), "EUR", EurOpening, "BE71967012344402", withPending: true))]));

        Assert.Equal("EUR", statement.Currency);
        Assert.Equal("BE71967012344402", statement.AccountNumber);
        Assert.Equal("Lumen Row Studio Ltd", statement.HolderName);
        Assert.Equal(EurOpening, statement.OpeningBalance);
        Assert.Equal(6911.40m, statement.ClosingBalance);
        Assert.Equal(new DateTime(2027, 1, 4), statement.EndDate);
        Assert.Equal(Eur().Select(r => (r.Date, r.Amount)), statement.Lines.Select(DateAndAmount));
        Assert.DoesNotContain(statement.Lines, l => l.Id == "CARD-7999");

        var received = statement.Lines[0];
        Assert.Equal(("TRANSFER-9001001", "Van Doorn Studio B.V.", "INV-2026-041"), (received.Id, received.CounterpartyName, received.Reference));
        Assert.Equal("Received money from Van Doorn Studio B.V. with reference INV-2026-041", received.Description);
        Assert.Equal("Adobe", statement.Lines[1].CounterpartyName);
        Assert.True(statement.Lines[4].IsConversion);
        Assert.True(statement.Lines[5].IsFee);
    }

    [Fact]
    public void Zip_GivesOneStatementPerCurrency()
    {
        var read = WiseStatementReader.Read([
            Zip("statements.zip",
                ("statement_GBP.csv", Csv(Gbp(), GbpOpening)),
                ("statement_EUR.xml", Camt(Eur(), "EUR", EurOpening, "BE71967012344402")),
                ("statement_USD.csv", Csv(Usd(), UsdOpening)),
                ("readme.txt", "Statements for Lumen Row Studio Ltd"))
        ]);

        Assert.Empty(read.NotWise);
        Assert.Equal(
            [("EUR", 6911.40m, 10), ("GBP", 18204.55m, 4), ("USD", 2310.08m, 2)],
            read.Statements.OrderBy(s => s.Currency).Select(s => (s.Currency, s.ClosingBalance ?? 0, s.Lines.Count)));
    }

    [Fact]
    public void TwoFilesOfOneBalance_MergeWithoutDoubling()
    {
        var rows = Eur();
        var december = rows.Where(r => r.Date < new DateTime(2027, 1, 1)).ToList();
        var fromMidDecember = rows.Where(r => r.Date >= new DateTime(2026, 12, 14)).ToList();
        var openingMidDecember = EurOpening + rows.Where(r => r.Date < new DateTime(2026, 12, 14)).Sum(r => r.Amount);

        var statement = Single(WiseStatementReader.Read([
            File("eur-2.csv", Csv(fromMidDecember, openingMidDecember)),
            File("eur-1.csv", Csv(december, EurOpening))
        ]));

        Assert.Equal(rows.Select(r => (r.Date, r.Amount)), statement.Lines.Select(DateAndAmount));
        Assert.Equal(EurOpening, statement.OpeningBalance);
        Assert.Equal(6911.40m, statement.ClosingBalance);
        Assert.Equal(new DateTime(2027, 1, 4), statement.EndDate);
    }

    [Fact]
    public void CsvFromAnotherBank_IsNotAWiseStatement()
    {
        var read = WiseStatementReader.Read([
            File("rbc-chequing.csv", "Date,Description,Amount,Balance\n2026-12-01,DEPOSIT,4800.00,6869.97\n")
        ]);

        Assert.Empty(read.Statements);
        Assert.Equal(["rbc-chequing.csv"], read.NotWise);
    }

    [Fact]
    public void CamtFromAnotherBank_IsNotAWiseStatement()
    {
        var other = Camt(Eur(), "EUR", EurOpening, "FR7630006000011234567890189")
            .Replace("TRWIBEB1XXX", "AGRIFRPPXXX").Replace("Wise Europe SA", "Crédit Agricole")
            .Replace("TRANSFER-", "T").Replace("CARD-", "C").Replace("BALANCE-", "B").Replace("Atelier Brun SARL", "Wise Payments Limited");

        var read = WiseStatementReader.Read([File("ca.xml", other)]);

        Assert.Empty(read.Statements);
        Assert.Equal(["ca.xml"], read.NotWise);
    }

    [Fact]
    public void OnlyTheFileThatIsNotWise_IsLeftOut()
    {
        var read = WiseStatementReader.Read([
            File("statement_USD.csv", Csv(Usd(), UsdOpening)),
            new WiseStatementFile("photo.zip", [0x50, 0x4B, 0x03, 0x04, 0x00, 0x01]),
            File("notes.csv", "hello")
        ]);

        Assert.Equal("USD", Assert.Single(read.Statements).Currency);
        Assert.Equal(["photo.zip", "notes.csv"], read.NotWise);
    }
}
