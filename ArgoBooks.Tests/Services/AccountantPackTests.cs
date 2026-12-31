using System.IO.Compression;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Which receipts go in the year-end pack sent to an accountant. A receipt left out, or one from the
/// wrong year, is a gap in the books the accountant is signing off on.
/// </summary>
public class AccountantPackTests
{
    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Receipts.Add(new Receipt { Id = "RCP-1", FileName = "fuel.jpg", FileData = Base64("one") });
        data.Receipts.Add(new Receipt { Id = "RCP-2", FileName = "sale.pdf", FileData = Base64("two") });
        data.Receipts.Add(new Receipt { Id = "RCP-3", FileName = "lost.png", FileData = null });

        data.Expenses.Add(new Expense { Id = "EXP-1", Date = new DateTime(2025, 3, 1, 14, 30, 0), ReceiptId = "RCP-1" });
        data.Revenues.Add(new Revenue { Id = "REV-1", Date = new DateTime(2025, 12, 31, 23, 0, 0), ReceiptId = "RCP-2" });
        data.Expenses.Add(new Expense { Id = "EXP-2", Date = new DateTime(2026, 1, 1), ReceiptId = "RCP-2" });
        data.Expenses.Add(new Expense { Id = "EXP-3", Date = new DateTime(2025, 6, 1), ReceiptId = "RCP-3" });
        data.Expenses.Add(new Expense { Id = "EXP-4", Date = new DateTime(2025, 7, 1) });
        return data;
    }

    // Chosen by the transaction's date, including the last evening of the year, and a receipt with no
    // stored file is skipped rather than written as an empty file.
    [Fact]
    public void ReceiptsInRange_PicksByTransactionDate_AndSkipsReceiptsWithNoFile()
    {
        var receipts = AccountantPack.ReceiptsInRange(Company(), new DateTime(2025, 1, 1), new DateTime(2025, 12, 31));

        Assert.Equal(["Receipts/2025-03-01 EXP-1.jpg", "Receipts/2025-12-31 REV-1.pdf"], receipts.Select(r => r.EntryName));
    }

    [Fact]
    public void ReceiptsInRange_ListsASharedReceiptOnce()
    {
        var receipts = AccountantPack.ReceiptsInRange(Company(), new DateTime(2025, 1, 1), new DateTime(2026, 12, 31));

        Assert.Single(receipts, r => r.Receipt.Id == "RCP-2");
    }

    /// <summary>
    /// A record can hold several documents, for instance the booking report and the bank transfer
    /// that paid it. Sending one of them leaves the accountant short of the evidence for the entry.
    /// </summary>
    [Fact]
    public void ReceiptsInRange_SendsEveryDocumentOnARecord()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "EXP-9", Date = new DateTime(2025, 5, 2) };
        data.Expenses.Add(expense);
        data.Receipts.Add(new Receipt
        {
            Id = "RCP-A", TransactionId = "EXP-9", TransactionType = "Expense",
            FileName = "booking.pdf", FileData = Base64("a"), CreatedAt = new DateTime(2025, 5, 2, 9, 0, 0)
        });
        data.Receipts.Add(new Receipt
        {
            Id = "RCP-B", TransactionId = "EXP-9", TransactionType = "Expense",
            FileName = "transfer.pdf", FileData = Base64("b"), CreatedAt = new DateTime(2025, 5, 2, 10, 0, 0)
        });

        var receipts = AccountantPack.ReceiptsInRange(data, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31));

        Assert.Equal(
            ["Receipts/2025-05-02 EXP-9 (1).pdf", "Receipts/2025-05-02 EXP-9 (2).pdf"],
            receipts.Select(r => r.EntryName));
    }

    /// <summary>
    /// A sale and an expense can hold the same id, so one's documents must not travel with the other.
    /// </summary>
    [Fact]
    public void ReceiptsInRange_KeepsASaleAndAnExpenseWithTheSameIdApart()
    {
        var data = new CompanyData();
        data.Expenses.Add(new Expense { Id = "T-1", Date = new DateTime(2025, 4, 1) });
        data.Revenues.Add(new Revenue { Id = "T-1", Date = new DateTime(2025, 4, 2) });
        data.Receipts.Add(new Receipt
        {
            Id = "RCP-X", TransactionId = "T-1", TransactionType = "Expense",
            FileName = "bought.pdf", FileData = Base64("x")
        });
        data.Receipts.Add(new Receipt
        {
            Id = "RCP-Y", TransactionId = "T-1", TransactionType = "Revenue",
            FileName = "sold.pdf", FileData = Base64("y")
        });

        var receipts = AccountantPack.ReceiptsInRange(data, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31));

        Assert.Equal(["Receipts/2025-04-01 T-1.pdf", "Receipts/2025-04-02 T-1.pdf"], receipts.Select(r => r.EntryName));
        Assert.Equal(["RCP-X", "RCP-Y"], receipts.Select(r => r.Receipt.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("abc")]
    [InlineData("a longer receipt body")]
    public void DecodedSize_MatchesTheDecodedLength(string text)
    {
        var base64 = Base64(text);

        Assert.Equal(Convert.FromBase64String(base64).Length, AccountantPack.DecodedSize(base64));
    }

    // A year with nothing in it would otherwise be sent as a set of blank statements.
    [Fact]
    public void HasDataInRange_IsFalseForAPeriodWithNothingInIt()
    {
        var data = Company();

        Assert.True(AccountantPack.HasDataInRange(data, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)));
        Assert.False(AccountantPack.HasDataInRange(data, new DateTime(2024, 1, 1), new DateTime(2024, 12, 31)));
    }

    [Fact]
    public void PeriodLabel_NamesACalendarYearByItsYear()
    {
        Assert.Equal("2025", AccountantPack.PeriodLabel(new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)));
        Assert.Equal("2025-04-01 to 2026-03-31", AccountantPack.PeriodLabel(new DateTime(2025, 4, 1), new DateTime(2026, 3, 31)));
    }

    [Fact]
    public void WriteZip_HoldsTheFilesReceiptsAndReadme()
    {
        var data = Company();
        var report = Path.Combine(Path.GetTempPath(), $"accountant-pack-test-{Guid.NewGuid():N}.pdf");
        File.WriteAllText(report, "report");
        try
        {
            using var zip = new MemoryStream();
            AccountantPack.WriteZip(zip,
                [("Reports/Income Statement.pdf", report)],
                AccountantPack.ReceiptsInRange(data, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)),
                "readme");

            zip.Position = 0;
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
            Assert.Equal(
                ["README.txt", "Receipts/2025-03-01 EXP-1.jpg", "Receipts/2025-12-31 REV-1.pdf", "Reports/Income Statement.pdf"],
                archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));

            using var reader = new StreamReader(archive.GetEntry("Receipts/2025-03-01 EXP-1.jpg")!.Open());
            Assert.Equal("one", reader.ReadToEnd());
        }
        finally
        {
            File.Delete(report);
        }
    }

    /// <summary>
    /// The company file goes in only when it is asked for, and the copy holds the edits not yet saved
    /// while the open company stays unsaved and in its own file.
    /// </summary>
    [Fact]
    public async Task WriteZip_HoldsTheCompanyFileOnlyWhenAsked()
    {
        var root = Path.Combine(Path.GetTempPath(), $"accountant-pack-test-{Guid.NewGuid():N}");
        var staging = Path.Combine(root, "staging");
        var companyPath = Path.Combine(root, "Acme.argo");
        Directory.CreateDirectory(staging);
        var footerService = new FooterService();
        using var manager = new CompanyManager(
            new FileService(new CompressionService(), footerService, new EncryptionService()),
            new GlobalSettingsService(new TempPlatform(Path.Combine(root, "appdata"))),
            footerService);
        try
        {
            await manager.CreateCompanyAsync(companyPath, "Acme");
            manager.CompanyData!.Customers.Add(new Customer { Id = "CUS-001", Name = "Northwind Traders" });
            manager.MarkAsChanged();

            var copy = await AccountantPack.WriteCompanyFileAsync(manager, staging);

            Assert.True(manager.HasUnsavedChanges);
            Assert.Equal(companyPath, manager.CurrentFilePath);
            Assert.False(copy.IsProtected);

            using var without = new MemoryStream();
            AccountantPack.WriteZip(without, [], [], "readme");
            without.Position = 0;
            using (var archive = new ZipArchive(without, ZipArchiveMode.Read))
                Assert.Equal(["README.txt"], archive.Entries.Select(e => e.FullName));

            var extracted = Path.Combine(root, "From the pack.argo");
            using var with = new MemoryStream();
            AccountantPack.WriteZip(with, [], [], "readme", copy);
            with.Position = 0;
            using (var archive = new ZipArchive(with, ZipArchiveMode.Read))
            {
                Assert.Equal(["Acme.argo", "README.txt"], archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
                archive.GetEntry("Acme.argo")!.ExtractToFile(extracted);
            }

            await manager.CloseCompanyAsync();
            Assert.True(await manager.OpenCompanyAsync(extracted));
            Assert.Equal("Northwind Traders", Assert.Single(manager.CompanyData!.Customers).Name);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// The accountant is told how to open the company file only when it is in the pack, and is sent to
    /// the client for the password of a protected one, which is never written down.
    /// </summary>
    [Fact]
    public void Readme_MentionsTheCompanyFileOnlyWhenItIsIncluded()
    {
        var without = AccountantPack.Readme("Acme", "2025", true, true, 2);
        var open = AccountantPack.Readme("Acme", "2025", true, true, 2, new AccountantPack.CompanyFileCopy("Acme.argo", "unused", false));
        var locked = AccountantPack.Readme("Acme", "2025", true, true, 2, new AccountantPack.CompanyFileCopy("Acme.argo", "unused", true));

        Assert.DoesNotContain("Acme.argo", without);
        Assert.DoesNotContain(AccountantPack.DownloadUrl, without);
        Assert.Contains($"- Acme.argo: the company file, with everything in the books. It opens in Argo Books, which is free from {AccountantPack.DownloadUrl}", open);
        Assert.DoesNotContain("password", open);
        Assert.Contains("Ask Acme for the password.", locked);
    }

    private sealed class TempPlatform(string root) : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => root;
        public string GetCachePath() => Path.Combine(root, "cache");
        public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
        public bool SupportsFileSystem => true;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("Not supported");
        public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
        public void StorePasswordForBiometric(string fileId, string password) { }
        public string? GetPasswordForBiometric(string fileId) => null;
        public void ClearPasswordForBiometric(string fileId) { }
        public bool SupportsAutoUpdate => false;
        public int MaxRecentCompanies => 10;
        public string NormalizePath(string path) => path;
        public string CombinePaths(params string[] paths) => Path.Combine(paths);
        public string GetMachineId() => "test-machine-id";
        public StringComparer PathComparer => StringComparer.Ordinal;
    }
}
