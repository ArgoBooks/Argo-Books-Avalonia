using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>E-invoicing secrets live only in a password-protected company file and never leave it in a copy or an export.</summary>
[Collection("ExchangeRateSingleton")]
public class EInvoiceCredentialTests
{
    private const string Password = "CorrectHorse#1";
    private const string KsefToken = "KSEF-TOKEN-PLANTED";

    private static readonly string[] AllDataItems =
    [
        "Customers", "Invoices", "Invoice Line Items", "Purchases", "Products", "Inventory", "Payments", "Suppliers", "Sales",
        "Rental Inventory", "Rental Records", "Categories", "Locations", "Recurring Invoices", "Stock Adjustments", "Purchase Orders",
        "Purchase Order Line Items", "Employees", "Pay Runs", "Assets", "Owner Money", "Sales Tax Filings", "Loans", "Loan Entries", "Trips"
    ];

    private static CompanyData PlantedCompany(out IReadOnlyList<string> secrets)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Secrets Sp. z o.o.";
        data.Settings.Company.Country = "Poland";
        data.Settings.EInvoicing = new EInvoicingSettings { Poland = new PolandEInvoiceSettings { Enabled = true } };
        secrets = PlantedEInvoiceSecrets.Plant(data.Settings.EInvoicing.Credentials);
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Northwind Traders" });
        return data;
    }

    [Fact]
    public void Set_RefusesWithoutAFilePassword()
    {
        var data = new CompanyData();

        Assert.False(EInvoiceCredentialStore.CanStore(false));
        Assert.False(EInvoiceCredentialStore.Set(data, false, c => c.KsefToken = KsefToken));
        Assert.False(EInvoiceCredentialStore.HasAny(data));

        Assert.True(EInvoiceCredentialStore.Set(data, true, c => c.KsefToken = KsefToken));
        Assert.Equal(KsefToken, data.Settings.EInvoicing!.Credentials.KsefToken);
        Assert.True(EInvoiceCredentialStore.HasAny(data));
    }

    [Fact]
    public void StripAll_ClearsEverySecretAndKeepsTheSettings()
    {
        CompanyData data = PlantedCompany(out IReadOnlyList<string> secrets);

        EInvoiceCredentialStore.StripAll(data);

        Assert.True(data.Settings.EInvoicing!.Credentials.IsEmpty);
        Assert.True(data.Settings.EInvoicing.Poland!.Enabled);
        string json = JsonSerializer.Serialize(data.Settings, FileService.JsonOptions);
        foreach (string secret in secrets)
            Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
    }

    [Fact]
    public void StripAll_OnTheSettingsFile_ClearsEverySecretAndKeepsTheRest()
    {
        CompanyData data = PlantedCompany(out IReadOnlyList<string> secrets);
        string json = JsonSerializer.Serialize(data.Settings, FileService.JsonOptions);
        foreach (string secret in secrets)
            Assert.Contains(secret, json, StringComparison.Ordinal);

        string stripped = EInvoiceCredentialStore.StripAll(json);

        foreach (string secret in secrets)
            Assert.DoesNotContain(secret, stripped, StringComparison.Ordinal);
        var settings = JsonSerializer.Deserialize<CompanySettings>(stripped, FileService.JsonOptions)!;
        Assert.Equal("Secrets Sp. z o.o.", settings.Company.Name);
        Assert.True(settings.EInvoicing!.Poland!.Enabled);
        Assert.True(settings.EInvoicing.Credentials.IsEmpty);
        Assert.Equal("{}", EInvoiceCredentialStore.StripAll("{}"));
    }

    [Fact]
    public async Task AccountantCopy_LeavesOutTheSecretsButTheOwnersBackupKeepsThem()
    {
        var root = Path.Combine(Path.GetTempPath(), $"einvoice-secrets-{Guid.NewGuid():N}");
        var companyPath = Path.Combine(root, "Secrets.argo");
        var staging = Path.Combine(root, "staging");
        var backupPath = Path.Combine(root, "Secrets--backup.argobk");
        Directory.CreateDirectory(staging);
        var footerService = new FooterService();
        using var manager = new CompanyManager(
            new FileService(new CompressionService(), footerService, new EncryptionService()),
            new GlobalSettingsService(new TempPlatform(Path.Combine(root, "appdata"))),
            footerService);
        try
        {
            await manager.CreateCompanyAsync(companyPath, "Secrets", Password);
            manager.CompanyData!.Settings.EInvoicing = new EInvoicingSettings { Poland = new PolandEInvoiceSettings { Enabled = true } };
            PlantedEInvoiceSecrets.Plant(manager.CompanyData.Settings.EInvoicing.Credentials);
            manager.CompanyData.Settings.EInvoicing.Credentials.KsefToken = KsefToken;
            await manager.SaveCompanyAsync();

            AccountantPack.CompanyFileCopy copy = await AccountantPack.WriteCompanyFileAsync(manager, staging);
            await manager.ExportBackupAsync(backupPath);

            Assert.True(copy.IsProtected);
            Assert.Equal(KsefToken, manager.CompanyData!.Settings.EInvoicing!.Credentials.KsefToken);

            await manager.CloseCompanyAsync();
            Assert.True(await manager.OpenCompanyAsync(copy.FilePath, Password));
            Assert.True(manager.CompanyData!.Settings.EInvoicing!.Credentials.IsEmpty);
            Assert.True(manager.CompanyData.Settings.EInvoicing.Poland!.Enabled);

            await manager.CloseCompanyAsync();
            var restored = Path.Combine(root, "Restored.argo");
            File.Copy(backupPath, restored);
            Assert.True(await manager.OpenCompanyAsync(restored, Password));
            Assert.Equal(KsefToken, manager.CompanyData!.Settings.EInvoicing!.Credentials.KsefToken);

            await manager.CloseCompanyAsync();
            Assert.True(await manager.OpenCompanyAsync(companyPath, Password));
            Assert.Equal(KsefToken, manager.CompanyData!.Settings.EInvoicing!.Credentials.KsefToken);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public async Task SpreadsheetExports_NeverCarryASecret()
    {
        _ = PendingConversionService.Instance ?? new PendingConversionService();
        CompanyData data = PlantedCompany(out IReadOnlyList<string> secrets);
        var service = new SpreadsheetExportService { SalesTaxRules = SalesTaxRulesService.BuiltInOnly() };
        string csv = Path.Combine(Path.GetTempPath(), $"einvoice-secrets-{Guid.NewGuid():N}.csv");
        string xlsx = Path.ChangeExtension(csv, ".xlsx");
        try
        {
            await service.ExportToCsvAsync(csv, data, [.. AllDataItems], null, null);
            await service.ExportToExcelAsync(xlsx, data, [.. AllDataItems], null, null);

            string csvText = await File.ReadAllTextAsync(csv);
            Assert.Contains("Northwind Traders", csvText);
            using var workbook = new XLWorkbook(xlsx);
            string cells = string.Join('\n', workbook.Worksheets.SelectMany(w => w.CellsUsed()).Select(c => c.GetString()));
            foreach (string secret in secrets)
            {
                Assert.DoesNotContain(secret, csvText, StringComparison.Ordinal);
                Assert.DoesNotContain(secret, cells, StringComparison.Ordinal);
            }
        }
        finally
        {
            File.Delete(csv);
            File.Delete(xlsx);
        }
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
