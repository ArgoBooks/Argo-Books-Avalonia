using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The sample company the app's build makes, and the bank statement the sample offers to try Bank Matching with.</summary>
public class SampleCompanyBuildTests
{
    [Fact]
    public async Task TheAppShipsTheSampleCompanyBuiltFromItsWorkbook()
    {
        var (data, footer) = await OpenShippedSampleAsync();

        Assert.Equal("Sample Company", data.Settings.Company.Name);
        Assert.NotEmpty(data.Revenues);
        Assert.NotEmpty(data.Expenses);
        Assert.NotEmpty(data.Quotes);

        // Stamped with this version, or the app throws the copy away and makes it again on every open.
        Assert.Equal(AppInfo.VersionNumber, footer?.Version);
    }

    [Fact]
    public async Task TheSampleStatementMatchesTheSampleBooks()
    {
        var (data, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);

        var statement = SampleBankStatement.Build(data, DateTime.Today);
        SampleBankStatement.PairTwins(statement.Lines, statement, data);
        var result = new BankMatchingService().MatchDeterministic(statement.Lines, data, new BankMatchingOptions());

        // One line to confirm, two charges the books are missing, and every other line matched.
        Assert.Equal(1, result.SuggestedCount);
        Assert.Equal(2, result.UnmatchedLineCount);
        Assert.Equal(statement.Lines.Count - 3, statement.Lines.Count(l => l.MatchStatus == BankLineMatchStatus.Matched));
        Assert.NotEmpty(statement.SourcesOfTwins);
        Assert.True(result.AutoMatchedCount > statement.SourcesOfTwins.Count);
    }

    [Fact]
    public async Task TheSampleStatementLeavesOutMoneyNotYetPaid()
    {
        var (data, _) = await OpenShippedSampleAsync();
        var unpaid = data.Revenues.Where(r => !RevenueAggregator.IsCollected(r)).Select(r => r.Total)
            .Concat(data.Expenses.Where(e => !e.IsPaid).Select(e => -e.Total))
            .ToList();
        Assert.NotEmpty(unpaid);

        var statement = SampleBankStatement.Build(data, DateTime.Today);
        SampleBankStatement.PairTwins(statement.Lines, statement, data);
        var result = new BankMatchingService().MatchDeterministic(statement.Lines, data, new BankMatchingOptions());

        // Besides the unpaid ones, only the newest record, which hasn't cleared, and the one shown by the bank's code wait.
        // A record of $0 moved no money, so it is left out of the count.
        Assert.Equal(unpaid.Count + 2, result.UnmatchedBookRecords.Count(r => r.Amount != 0m && r.Type is BookRecordType.Revenue or BookRecordType.Expense));
    }

    [Fact]
    public async Task TheSampleImportStatementNamesOneProductAndOneSupplierOrCustomerPerLine()
    {
        var (data, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);

        var lines = SampleBankStatement.BuildUnrecorded(data, DateTime.Today);

        Assert.Equal(4, lines.Count(l => l.Amount < 0));
        Assert.Equal(2, lines.Count(l => l.Amount > 0));
        foreach (var line in lines)
        {
            var text = MerchantNormalizer.Normalize(line.Description);
            bool Named(string name) => MerchantNormalizer.Normalize(name) is { Length: >= 3 } n && text.Contains(n, StringComparison.Ordinal);

            var kind = line.Amount > 0 ? CategoryType.Revenue : CategoryType.Expense;
            Assert.Single(data.Products.Where(p => p.Type == kind && Named(p.Name)));
            Assert.Single(line.Amount > 0
                ? data.Customers.Select(c => c.Name).Where(Named)
                : data.Suppliers.Select(s => s.Name).Where(Named));
            Assert.InRange(line.Date, DateTime.Today.AddDays(-8), DateTime.Today);
        }
    }

    private static async Task<(CompanyData Data, FileFooter? Footer)> OpenShippedSampleAsync()
    {
        await using var resource = typeof(App).Assembly.GetManifestResourceStream("ArgoBooks.Resources.SampleCompany.argo");
        Assert.NotNull(resource);

        var dir = Path.Combine(Path.GetTempPath(), "ArgoBooksTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "Sample Company.argo");
            await using (var file = File.Create(path))
            {
                await resource.CopyToAsync(file);
            }

            var footers = new FooterService();
            var files = new FileService(new CompressionService(), footers);
            var footer = await footers.ReadFooterAsync(path);
            var extracted = await files.OpenCompanyAsync(path);
            try
            {
                return (await files.LoadCompanyDataAsync(Directory.GetDirectories(extracted).Single()), footer);
            }
            finally
            {
                Directory.Delete(extracted, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
