using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the FileService class.
/// </summary>
public class FileServiceTests
{
    private static FileService CreateService() =>
        new(new CompressionService(), new FooterService(), new EncryptionService());

    #region IsFileEncryptedAsync Tests

    [Fact]
    public async Task IsFileEncryptedAsync_NonExistentFile_ThrowsOrReturnsFalse()
    {
        var compressionService = new CompressionService();
        var footerService = new FooterService();
        var service = new FileService(compressionService, footerService);

        // Non-existent file should throw or handle gracefully
        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await service.IsFileEncryptedAsync("/nonexistent/file.argo"));
    }

    #endregion

    #region Unreadable Data File Tests

    /// <summary>A company file holds many data files, so a report of one that will not parse has to say which.</summary>
    [Fact]
    public async Task ReadJsonAsync_ADamagedFile_IsNamedInTheErrorReport()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "customers.json"), "[{\"id\": \"CUS-1\",");
            var logger = new ErrorLogger();

            var failure = await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(
                () => CreateService().ReadJsonAsync<List<ArgoBooks.Core.Models.Entities.Customer>>(directory, "customers.json"));
            logger.LogError(failure, ArgoBooks.Core.Models.Telemetry.ErrorCategory.FileSystem, "Failed to open company");

            var context = Assert.Single(logger.GetRecentErrors()).Context;
            Assert.StartsWith("Failed to open company (customers.json line 1, byte ", context);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    #endregion

    #region Encrypted Open Round-Trip Tests

    [Fact]
    public async Task EncryptedSaveThenOpen_CorrectPassword_RoundTripsCompanyData()
    {
        var service = CreateService();
        const string password = "Sup3r$ecret!";
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}.argo");
        string? tempForSave = null;
        string? tempForOpen = null;

        try
        {
            // Create a company, then save it encrypted.
            await service.CreateCompanyAsync(filePath, "Round Trip Co");
            tempForSave = await service.OpenCompanyAsync(filePath);
            await service.SaveCompanyAsync(filePath, tempForSave, password);

            Assert.True(await service.IsFileEncryptedAsync(filePath));

            // Open with the correct password (exercises DecryptWithVerificationAsync).
            tempForOpen = await service.OpenCompanyAsync(filePath, password);
            var data = await service.LoadCompanyDataAsync(tempForOpen);

            Assert.Equal("Round Trip Co", data.Settings.Company.Name);
        }
        finally
        {
            CleanupTemp(tempForSave);
            CleanupTemp(tempForOpen);
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    [Fact]
    public async Task EncryptedOpen_WrongPassword_ThrowsUnauthorized()
    {
        var service = CreateService();
        const string password = "CorrectHorse1!";
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}.argo");
        string? tempForSave = null;

        try
        {
            await service.CreateCompanyAsync(filePath, "Locked Co");
            tempForSave = await service.OpenCompanyAsync(filePath);
            await service.SaveCompanyAsync(filePath, tempForSave, password);

            await Assert.ThrowsAsync<CompanyPasswordException>(async () =>
                await service.OpenCompanyAsync(filePath, "wrong-password"));
        }
        finally
        {
            CleanupTemp(tempForSave);
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    private static void CleanupTemp(string? dir)
    {
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
        }
    }

    #endregion

    #region Deferred Receipts Tests

    [Fact]
    public async Task LoadCompanyData_WithLoadReceiptsFalse_DefersReceipts()
    {
        var service = CreateService();
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}.argo");
        string? temp = null;

        try
        {
            await service.CreateCompanyAsync(filePath, "Receipts Co");
            temp = await service.OpenCompanyAsync(filePath);

            // Place a receipt into the extracted company so receipts.json is non-empty.
            var receipt = new Receipt { Id = "RCP-1", FileName = "r.jpg", FileData = "QUJD" };
            await service.WriteJsonAsync(temp, "receipts.json", new List<Receipt> { receipt });

            // Deferred load leaves Receipts empty...
            var deferred = await service.LoadCompanyDataAsync(temp, loadReceipts: false);
            Assert.Empty(deferred.Receipts);

            // ...but the receipts are still readable separately, intact.
            var loaded = await service.LoadReceiptsAsync(temp);
            Assert.Single(loaded);
            Assert.Equal("RCP-1", loaded[0].Id);
            Assert.Equal("QUJD", loaded[0].FileData);

            // Default load still loads receipts eagerly (back-compat for other callers).
            var eager = await service.LoadCompanyDataAsync(temp);
            Assert.Single(eager.Receipts);
        }
        finally
        {
            CleanupTemp(temp);
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    #endregion

    #region Tax Codes Round-Trip Tests

    [Fact]
    public async Task CompanyDataRoundTrip_KeepsTaxCodesAndRegistrations()
    {
        var service = CreateService();
        var data = new CompanyData();
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-rq", Frequency = SalesTaxFrequency.Quarterly,
            YearStartMonth = 4, FilingMethodId = "quick", SchemeOption = "services", Number = "1234567890TQ0001", IsHome = true
        });
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:tax-14", Name = "Tax at 14%", Treatment = TaxTreatment.Standard, Country = "EG",
            Parts = [new TaxCodePart { Id = "part-14", AgencyId = "custom:EG", Name = "Tax", Percent = 14, ClaimableShare = 0.5m }]
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", TaxCodeId = "CA:gst-qst", PricesIncludeTax = true, SupplyPlace = new SupplyPlace { Country = "CA", Region = "QC" },
            TaxParts = [new RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 100m, Amount = 9.98m, ClaimableShare = 1 }]
        });

        var temp = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            await service.SaveCompanyDataAsync(temp, data);
            var loaded = await service.LoadCompanyDataAsync(temp);

            var reg = Assert.Single(loaded.Settings.Company.SalesTaxRegistrations);
            Assert.Equal(("ca-rq", SalesTaxFrequency.Quarterly, 4, "quick", "services", "1234567890TQ0001", true),
                (reg.AgencyId, reg.Frequency, reg.YearStartMonth, reg.FilingMethodId, reg.SchemeOption, reg.Number, reg.IsHome));
            var code = Assert.Single(loaded.TaxCodes);
            Assert.Equal("custom:tax-14", code.Id);
            var codePart = Assert.Single(code.Parts);
            Assert.Equal(("part-14", 14m, 0.5m), (codePart.Id, codePart.Percent, codePart.ClaimableShare));
            var revenue = Assert.Single(loaded.Revenues);
            Assert.Equal("CA:gst-qst", revenue.TaxCodeId);
            Assert.True(revenue.PricesIncludeTax);
            Assert.Equal("QC", revenue.SupplyPlace!.Region);
            Assert.Equal(9.98m, Assert.Single(revenue.TaxParts).Amount);
        }
        finally
        {
            CleanupTemp(temp);
        }
    }

    [Fact]
    public async Task OldCompanyFile_LoadsWithNoTaxCodesOrRegistrations()
    {
        var service = CreateService();
        var temp = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            await service.SaveCompanyDataAsync(temp, new CompanyData());
            File.Delete(Path.Combine(temp, "taxCodes.json"));

            var loaded = await service.LoadCompanyDataAsync(temp);

            Assert.Empty(loaded.TaxCodes);
            Assert.Empty(loaded.Settings.Company.SalesTaxRegistrations);
        }
        finally
        {
            CleanupTemp(temp);
        }
    }

    [Fact]
    public async Task CustomTaxPartWithoutId_GetsOneOnceOnOpen_AndKeepsItAfterSaving()
    {
        var service = CreateService();
        var temp = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            await service.SaveCompanyDataAsync(temp, new CompanyData());
            await File.WriteAllTextAsync(Path.Combine(temp, "taxCodes.json"),
                """[{"id":"custom:tax-14","name":"Tax at 14%","treatment":"Standard","country":"EG","parts":[{"agencyId":"custom:EG","name":"Tax","percent":14,"claimableShare":1}]}]""");

            var opened = await service.LoadCompanyDataAsync(temp);
            opened.MarkAsSaved();
            CompanyManager.AssignTaxCodePartIds(opened);
            var id = Assert.Single(Assert.Single(opened.TaxCodes).Parts).Id;
            Assert.False(string.IsNullOrEmpty(id));
            Assert.True(opened.ChangesMade);

            await service.SaveCompanyDataAsync(temp, opened);
            var reopened = await service.LoadCompanyDataAsync(temp);
            reopened.MarkAsSaved();
            CompanyManager.AssignTaxCodePartIds(reopened);

            Assert.Equal(id, Assert.Single(Assert.Single(reopened.TaxCodes).Parts).Id);
            Assert.False(reopened.ChangesMade);
        }
        finally
        {
            CleanupTemp(temp);
        }
    }

    #endregion

    #region Save State Tests

    [Fact]
    public async Task SaveCompanyDataAsync_StagesToTemp_DoesNotMarkSaved()
    {
        // SaveCompanyDataAsync only stages JSON into the temp directory, so the data is not durable until the caller commits the .argo file.
        var service = CreateService();
        var data = new CompanyData();
        data.MarkAsModified();
        Assert.True(data.ChangesMade);

        var temp = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            await service.SaveCompanyDataAsync(temp, data);

            Assert.True(data.ChangesMade);
        }
        finally
        {
            CleanupTemp(temp);
        }
    }

    #endregion
}
