using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountant;

namespace ArgoBooks.Tests.Services.Accountant;

/// <summary>A small client company, and the steps that make a copy of it, change it the way an accountant would, and bring the changes back, in memory or through real files.</summary>
internal static class AccountantBooksKit
{
    public const string CompanyPassword = "Company#Pass1";
    public const string CopyPassword = "copy-pass-123";
    public const string ChangesKey = "dGVzdC1jaGFuZ2VzLWtleS10aGF0LWlzLXJhbmRvbQ==";
    public const string CompanyId = "5f0c2a52-8a1e-4d55-9b7a-2b9a1c0e7d11";
    public static readonly DateTime Dividing = new(2026, 6, 30);

    public static Expense Expense(string id, DateTime date, decimal total, string? supplierId = "SUP-001") => new()
    {
        Id = id, Date = date, Description = "Paper", OriginalCurrency = "USD", Amount = total, Total = total, TotalUSD = total, SupplierId = supplierId,
        CreatedAt = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc)
    };

    /// <summary>Two suppliers' worth of books: one expense before the dividing date and one after, a customer, and a sent invoice before it.</summary>
    public static void Seed(CompanyData data)
    {
        data.Settings.CompanyId ??= CompanyId;
        data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Staples" });
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Northwind", Email = "ap@northwind.test" });
        data.Expenses.Add(Expense("PUR-2026-00001", new DateTime(2026, 3, 1), 100m));
        data.Expenses.Add(Expense("PUR-2026-00002", new DateTime(2026, 8, 1), 40m));
        data.Invoices.Add(new Invoice
        {
            Id = "INV-2026-00001", InvoiceNumber = "#INV-2026-00001", CustomerId = "CUS-001",
            IssueDate = new DateTime(2026, 4, 1), DueDate = new DateTime(2026, 5, 1), Status = InvoiceStatus.Sent,
            Subtotal = 500m, Total = 500m, TotalUSD = 500m, Balance = 500m
        });
        data.IdCounters.Supplier = Math.Max(data.IdCounters.Supplier, 1);
        data.IdCounters.Customer = Math.Max(data.IdCounters.Customer, 1);
        data.IdCounters.Expense = Math.Max(data.IdCounters.Expense, 2);
        data.IdCounters.Invoice = Math.Max(data.IdCounters.Invoice, 1);
    }

    /// <summary>A seeded client company held in memory.</summary>
    public static CompanyData Client()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Acme";
        Seed(data);
        return data;
    }

    /// <summary>The copy an accountant gets, made in memory the way the client's app makes it, with the copy out recorded on the client's side.</summary>
    public static (CompanyData Copy, OutstandingCopy Out) MakeCopy(CompanyData client, DateTime? dividing = null)
    {
        var date = dividing ?? Dividing;
        var copy = JsonClone.Of(client);
        copy.AccountantBaseline = BooksSnapshot.Baseline(copy);
        var copyOut = new OutstandingCopy
        {
            CopyId = Guid.NewGuid().ToString("D"),
            DividingDate = date,
            SentAt = DateTime.UtcNow,
            Accountant = new AccountantContact { Name = "Priya Shah", Firm = "Shah & Co" },
            ChangesKey = ChangesKey,
            LockedRecords = AccountantLock.LockableKeys(client, date)
        };
        (client.Settings.AccountantBooks ??= new AccountantBooksSettings()).CopyOut = copyOut;
        copy.Settings.AccountantBooks = new AccountantBooksSettings
        {
            Copy = new CopyManifest { CopyId = copyOut.CopyId, CompanyId = client.Settings.CompanyId!, DividingDate = date, ChangesKey = ChangesKey, LockedRecords = copyOut.LockedRecords },
            Work = new CopyWork()
        };
        return (copy, copyOut);
    }

    /// <summary>The changes file's contents for what the accountant did to <paramref name="copy"/>.</summary>
    public static ChangesPayload Changes(CompanyData copy, OutstandingCopy copyOut) => new()
    {
        CopyId = copyOut.CopyId,
        CompanyId = copy.Settings.CompanyId!,
        CompanyName = copy.Settings.Company.Name,
        DividingDate = copyOut.DividingDate,
        Accountant = new AccountantIdentity { Name = "Priya Shah", Firm = "Shah & Co" },
        AppVersion = AppInfo.VersionNumber,
        SentAt = DateTime.UtcNow,
        Steps = ChangeTracker.Diff(copy.AccountantBaseline!, copy)
    };

    public static CompanyManager NewManager(string root)
    {
        var footer = new FooterService();
        return new CompanyManager(
            new FileService(new CompressionService(), footer, new EncryptionService()),
            new GlobalSettingsService(new TempPlatform(root)),
            footer);
    }

    public sealed class TempPlatform(string root) : IPlatformService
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
