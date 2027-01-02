using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class QifStatementReaderTests
{
    /// <summary>Laid out as FNB's QIF specification shows it: month-first dates, a count in N and the description and reference together in M.</summary>
    [Fact]
    public void FnbDownload_ReadsMonthFirstDatesAndTheMemo()
    {
        var lines = QifStatementReader.Parse("""
            !Type:Bank
            D03/27/2026
            T-1,421.00
            N1
            MPOS PURCHASE ENGEN SOMERSET WEST 470724*6051
            ^
            D04/02/2026
            T30000.00
            N2
            MFNB APP PAYMENT FROM NALEDI MOLEFE INV 3310
            ^
            """);

        Assert.Equal(
            [
                (new DateTime(2026, 3, 27), -1421.00m, "POS PURCHASE ENGEN SOMERSET WEST 470724*6051"),
                (new DateTime(2026, 4, 2), 30000.00m, "FNB APP PAYMENT FROM NALEDI MOLEFE INV 3310")
            ],
            lines.Select(l => (l.Date, l.Amount, l.Description)));
        Assert.Equal("1", lines[0].RawReference);
    }

    [Fact]
    public void DayFirstDates_AreSettledByADayOverTwelve()
    {
        var lines = QifStatementReader.Parse("""
            !Type:Bank
            D27/03/2026
            T-99.99
            PCHECKERS SOMERSET WEST
            MCARD PURCHASE
            ^
            D05/04/2026
            T1500.00
            PTHANDI MAHLANGU
            ^
            """);

        Assert.Equal([new DateTime(2026, 3, 27), new DateTime(2026, 4, 5)], lines.Select(l => l.Date));
        Assert.Equal("CHECKERS SOMERSET WEST CARD PURCHASE", lines[0].Description);
    }

    [Fact]
    public void AccountDetailsAndInvestmentSections_HoldNoBankLines()
    {
        var lines = QifStatementReader.Parse("""
            !Account
            NBusiness Cheque
            TBank
            ^
            !Type:Bank
            D 3/ 7'26
            U-250.00
            T-250.00
            PTELKOM
            ^
            !Type:Invst
            D3/8'26
            NBuy
            T1000.00
            ^
            """);

        var line = Assert.Single(lines);
        Assert.Equal(new DateTime(2026, 3, 7), line.Date);
        Assert.Equal(-250.00m, line.Amount);
        Assert.Equal("TELKOM", line.Description);
    }

    [Fact]
    public void RecordsWithoutADateOrAnAmount_AreLeftOut()
    {
        var lines = QifStatementReader.Parse("!Type:Bank\nT-10.00\nPNO DATE\n^\nD03/09/2026\nPNO AMOUNT\n^\nD03/10/2026\nT-5.00\nPBANK CHARGE\n^\n");

        Assert.Equal("BANK CHARGE", Assert.Single(lines).Description);
    }

    [Theory]
    [InlineData("statement.qif", true)]
    [InlineData("STATEMENT.QIF", true)]
    [InlineData("statement.ofx", false)]
    public void RecognisesQifFilesByName(string path, bool expected) =>
        Assert.Equal(expected, QifStatementReader.IsQifFile(path));
}
