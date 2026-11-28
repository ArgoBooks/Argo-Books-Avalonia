using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class BankImportReminderTests
{
    private static readonly DateTime Today = new(2026, 12, 10);

    private static CompanyData WithMatchedLine(DateTime date)
    {
        var data = new CompanyData();
        data.BankImportSessions.Add(new BankImportSession { Id = "S1", ImportedAt = Today, Lines = [new BankStatementLine { Id = "L1", Date = date }] });
        return data;
    }

    [Fact]
    public void ACompanyThatNeverImportedAStatement_IsNotReminded()
    {
        var data = new CompanyData();
        data.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(2026, 1, 5) });
        data.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2026, 1, 5), ImportSource = ImportTracking.Spreadsheet });

        Assert.Null(BankImportReminder.Coverage(data));
    }

    /// <summary>The newest line counts, not the day of the import, so bringing in last year's statement today does not put the reminder off.</summary>
    [Fact]
    public void Coverage_GoesByTheNewestStatementLine()
    {
        var data = WithMatchedLine(new DateTime(2026, 10, 31));
        data.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(2026, 9, 30), ImportSource = ImportTracking.BankPdf });

        var coverage = BankImportReminder.Coverage(data)!;

        Assert.Equal(new DateTime(2026, 10, 31), coverage.UpTo);
        Assert.True(coverage.FromMatching);
    }

    [Fact]
    public void RecordsCreatedFromAStatement_CountAsImported()
    {
        var data = WithMatchedLine(new DateTime(2026, 8, 31));
        data.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2026, 11, 2), ImportSource = ImportTracking.BankFile });

        var coverage = BankImportReminder.Coverage(data)!;

        Assert.Equal(new DateTime(2026, 11, 2), coverage.UpTo);
        Assert.False(coverage.FromMatching);
    }

    [Theory]
    [InlineData(2026, 11, 30, false)]
    [InlineData(2026, 11, 5, false)]
    [InlineData(2026, 11, 4, true)]
    [InlineData(2026, 10, 31, true)]
    public void AStatementIsOverdue_FiveWeeksAfterTheLastLine(int year, int month, int day, bool overdue)
    {
        var coverage = new StatementCoverage(new DateTime(year, month, day), FromMatching: true);

        Assert.Equal(overdue, BankImportReminder.IsOverdue(coverage, Today));
    }
}
