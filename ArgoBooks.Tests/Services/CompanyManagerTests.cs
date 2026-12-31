using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using System.Reflection;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the CompanyManager class.
/// </summary>
public class CompanyManagerTests : IDisposable
{
    private readonly CompanyManager _manager;

    public CompanyManagerTests()
    {
        var platformService = new MockPlatformService();
        var footerService = new FooterService();
        var compressionService = new CompressionService();
        var fileService = new FileService(compressionService, footerService);
        var settingsService = new GlobalSettingsService(platformService);
        _manager = new CompanyManager(fileService, settingsService, footerService);
    }

    public void Dispose()
    {
        _manager.Dispose();
    }

    #region VerifyCurrentPassword Tests

    [Fact]
    public void VerifyCurrentPassword_WhenNoCompanyOpen_ReturnsFalse()
    {
        Assert.False(_manager.VerifyCurrentPassword("test"));
    }

    [Fact]
    public void VerifyCurrentPassword_WhenNoCompanyOpen_WithNull_ReturnsFalse()
    {
        Assert.False(_manager.VerifyCurrentPassword(null));
    }

    #endregion

    #region PendingRename Tests

    [Fact]
    public void ClearPendingRename_ClearsPath()
    {
        _manager.SetPendingRename("/new/path.argo");
        _manager.ClearPendingRename();

        Assert.Null(_manager.PendingRenamePath);
    }

    [Fact]
    public void SetPendingRename_OverwritesPrevious()
    {
        _manager.SetPendingRename("/first/path.argo");
        _manager.SetPendingRename("/second/path.argo");

        Assert.Equal("/second/path.argo", _manager.PendingRenamePath);
    }

    #endregion

    #region Constructor Validation Tests

    [Fact]
    public void Constructor_NullFileService_Throws()
    {
        var platformService = new MockPlatformService();
        var footerService = new FooterService();
        var settingsService = new GlobalSettingsService(platformService);

        Assert.Throws<ArgumentNullException>(() =>
            new CompanyManager(null!, settingsService, footerService));
    }

    [Fact]
    public void Constructor_NullSettingsService_Throws()
    {
        var footerService = new FooterService();
        var compressionService = new CompressionService();
        var fileService = new FileService(compressionService, footerService);

        Assert.Throws<ArgumentNullException>(() =>
            new CompanyManager(fileService, null!, footerService));
    }

    [Fact]
    public void Constructor_NullFooterService_Throws()
    {
        var platformService = new MockPlatformService();
        var compressionService = new CompressionService();
        var footerService = new FooterService();
        var fileService = new FileService(compressionService, footerService);
        var settingsService = new GlobalSettingsService(platformService);

        Assert.Throws<ArgumentNullException>(() =>
            new CompanyManager(fileService, settingsService, null!));
    }

    #endregion

    #region HealInvoiceTotalsIfNeeded Tests

    private static CompanyData BuildCompanyWithDriftedInvoice(string? healedVersion)
    {
        return new CompanyData
        {
            Settings = new CompanySettings { InvoiceTotalsHealedVersion = healedVersion },
            Invoices =
            {
                new Invoice { Id = "INV-1", Total = 100m, OriginalCurrency = "USD" }
            },
            Payments =
            {
                new Payment { InvoiceId = "INV-1", Amount = 40m, OriginalCurrency = "USD" }
            }
        };
    }

    [Fact]
    public void HealInvoiceTotalsIfNeeded_NotYetHealed_RecalculatesAndStampsVersion()
    {
        var data = BuildCompanyWithDriftedInvoice(healedVersion: null);

        CompanyManager.HealInvoiceTotalsIfNeeded(data);

        Assert.Equal(40m, data.Invoices[0].AmountPaid);
        Assert.Equal(CompanyManager.InvoiceTotalsHealVersion, data.Settings.InvoiceTotalsHealedVersion);
    }

    [Fact]
    public void HealInvoiceTotalsIfNeeded_AlreadyHealed_SkipsRecalculation()
    {
        var data = BuildCompanyWithDriftedInvoice(healedVersion: CompanyManager.InvoiceTotalsHealVersion);

        CompanyManager.HealInvoiceTotalsIfNeeded(data);

        // Heal was skipped, so the (default) totals are left untouched.
        Assert.Equal(0m, data.Invoices[0].AmountPaid);
    }

    [Fact]
    public void HealInvoiceTotalsIfNeeded_HealedBeforeVersion4_ValuesTheUsdBalanceAtTheInvoicesRate()
    {
        var data = new CompanyData
        {
            Settings = new CompanySettings { InvoiceTotalsHealedVersion = "3" },
            Invoices =
            {
                new Invoice { Id = "INV-1", Total = 100m, TotalUSD = 110m, OriginalCurrency = "EUR", BalanceUSD = 60m }
            },
            Payments =
            {
                new Payment { InvoiceId = "INV-1", Amount = 40m, AmountUSD = 50m, OriginalCurrency = "EUR" }
            }
        };

        CompanyManager.HealInvoiceTotalsIfNeeded(data);

        Assert.Equal(66m, data.Invoices[0].BalanceUSD);
    }

    [Fact]
    public void LinkRecurringSourcesIfNeeded_LinksAScheduleToTheDraftItWasSetUpFrom()
    {
        var data = new CompanyData
        {
            RecurringInvoices = { new RecurringInvoice { Id = "REC-1" } },
            Invoices = { new Invoice { Id = "INV-1", RecurringInvoiceId = "REC-1", Status = InvoiceStatus.Draft } }
        };

        CompanyManager.LinkRecurringSourcesIfNeeded(data);

        Assert.Equal("INV-1", data.RecurringInvoices[0].SourceInvoiceId);
        Assert.Equal(CompanyManager.RecurringSourcesLinkVersion, data.Settings.RecurringSourcesLinkedVersion);
    }

    // The source invoice was deleted, so the one draft left is the schedule's own.
    [Fact]
    public void LinkRecurringSourcesIfNeeded_LeavesAScheduleWhoseOnlyDraftItMadeItself()
    {
        var data = new CompanyData
        {
            RecurringInvoices = { new RecurringInvoice { Id = "REC-1", LastGeneratedAt = new DateTime(2026, 11, 1) } },
            Invoices = { new Invoice { Id = "INV-2", RecurringInvoiceId = "REC-1", Status = InvoiceStatus.Draft } }
        };

        CompanyManager.LinkRecurringSourcesIfNeeded(data);

        Assert.Null(data.RecurringInvoices[0].SourceInvoiceId);
    }

    [Fact]
    public void LinkRecurringSourcesIfNeeded_LeavesAScheduleThatHasMadeInvoicesAlone()
    {
        var data = new CompanyData
        {
            RecurringInvoices = { new RecurringInvoice { Id = "REC-1" } },
            Invoices =
            {
                new Invoice { Id = "INV-1", RecurringInvoiceId = "REC-1", Status = InvoiceStatus.Sent },
                new Invoice { Id = "INV-2", RecurringInvoiceId = "REC-1", Status = InvoiceStatus.Draft }
            }
        };

        CompanyManager.LinkRecurringSourcesIfNeeded(data);

        Assert.Null(data.RecurringInvoices[0].SourceInvoiceId);
    }

    /// <summary>Customers can no longer be set to Archived, so one stored that way opens as Active, while other records keep Archived.</summary>
    [Fact]
    public async Task OpenCompany_ArchivedCustomerOpensActive_AndOtherArchivedRecordsStayArchived()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            data.Customers.Add(new Customer { Id = "CUS-001", Name = "Alice", Status = EntityStatus.Archived });
            data.Customers.Add(new Customer { Id = "CUS-002", Name = "Bob", Status = EntityStatus.Inactive });
            data.Products.Add(new Product { Id = "PRD-001", Name = "Widget", Status = EntityStatus.Archived });
            data.Employees.Add(new ArgoBooks.Core.Models.Payroll.Employee { Id = "EMP-001", Name = "Carol", IsArchived = true });
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            var reopened = _manager.CompanyData!;
            Assert.Equal(EntityStatus.Active, reopened.Customers.Single(c => c.Id == "CUS-001").Status);
            Assert.Equal(EntityStatus.Inactive, reopened.Customers.Single(c => c.Id == "CUS-002").Status);
            Assert.Equal(EntityStatus.Archived, reopened.Products.Single(p => p.Id == "PRD-001").Status);
            Assert.True(reopened.Employees.Single(e => e.Id == "EMP-001").IsArchived);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    #endregion

    #region New Company Language

    // Opening a company switches the app to the company's language, so a new one has to start in
    // the language the app is in, or creating it switches a French user to English.
    [Fact]
    public async Task ANewCompany_StartsInTheAppsLanguage()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        string? languageWhenOpened = null;
        _manager.CompanyOpened += (_, _) => languageWhenOpened = _manager.CompanyData?.Settings.Localization.Language;
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Acme", language: "French");

            Assert.Equal("French", languageWhenOpened);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    #endregion

    #region Deferred Receipts Round-Trip Tests

    [Fact]
    public async Task DeferredReceipts_SurviveSaveAndReopen()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Receipts Co");
            _manager.CompanyData!.Receipts.Add(new Receipt { Id = "RCP-1", FileName = "r.jpg", FileData = "QUJD" });
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            Assert.True(await _manager.OpenCompanyAsync(filePath));

            // Receipts load in the background; after ensuring, the persisted one is present.
            await _manager.EnsureReceiptsLoadedAsync();
            Assert.Single(_manager.CompanyData!.Receipts);
            Assert.Equal("RCP-1", _manager.CompanyData.Receipts[0].Id);
            Assert.Equal("QUJD", _manager.CompanyData.Receipts[0].FileData);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    /// <summary>
    /// A receipts read that fails once, as when antivirus holds the file at open, must not block
    /// every later save: the next save reads again and keeps the receipts.
    /// </summary>
    [Fact]
    public async Task DeferredReceipts_FailedRead_IsRetriedByTheNextSave()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var fileService = new FileService(new CompressionService(), new FooterService());
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Receipts Co");
            _manager.CompanyData!.Receipts.Add(new Receipt { Id = "RCP-1", FileName = "r.jpg", FileData = "QUJD" });
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reads = 0;
            _manager.ReceiptsReaderOverride = async directory =>
            {
                if (Interlocked.Increment(ref reads) == 1)
                {
                    await gate.Task;
                    throw new IOException("The file is in use by another process.");
                }
                return await fileService.LoadReceiptsAsync(directory);
            };

            Assert.True(await _manager.OpenCompanyAsync(filePath));
            var firstSave = _manager.SaveCompanyAsync();
            gate.SetResult();
            await Assert.ThrowsAsync<IOException>(() => firstSave);

            await _manager.SaveCompanyAsync();

            Assert.Single(_manager.CompanyData!.Receipts);
            Assert.Equal("RCP-1", _manager.CompanyData.Receipts[0].Id);
            Assert.Equal(2, reads);
        }
        finally
        {
            _manager.ReceiptsReaderOverride = null;
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    /// <summary>A receipts read that already failed by the time the first save asks for it is read again, so that save keeps the receipts.</summary>
    [Fact]
    public async Task DeferredReceipts_ReadThatFailedBeforeTheSave_IsReadAgainByThatSave()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var fileService = new FileService(new CompressionService(), new FooterService());
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Receipts Co");
            _manager.CompanyData!.Receipts.Add(new Receipt { Id = "RCP-1", FileName = "r.jpg", FileData = "QUJD" });
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            var firstReadDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reads = 0;
            _manager.ReceiptsReaderOverride = directory =>
            {
                if (Interlocked.Increment(ref reads) == 1)
                {
                    firstReadDone.SetResult();
                    throw new IOException("The file is in use by another process.");
                }
                return fileService.LoadReceiptsAsync(directory);
            };

            Assert.True(await _manager.OpenCompanyAsync(filePath));
            await firstReadDone.Task;
            await Task.Delay(50);

            await _manager.SaveCompanyAsync();

            Assert.Single(_manager.CompanyData!.Receipts);
            Assert.Equal(2, reads);
        }
        finally
        {
            _manager.ReceiptsReaderOverride = null;
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    [Fact]
    public async Task SaveCompanyAs_ThatFails_LeavesTheCompanyAsItWas()
    {
        var originalPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var unreachable = Path.Combine(Path.GetTempPath(), $"argo-missing-{Guid.NewGuid():N}", "Renamed Co.argo");
        try
        {
            await _manager.CreateCompanyAsync(originalPath, "Acme");
            await _manager.SaveCompanyAsync();
            var nameBefore = _manager.CompanyData!.Settings.Company.Name;
            var createdBefore = _manager.CompanyData.Settings.CreatedAt;

            await Assert.ThrowsAnyAsync<IOException>(() => _manager.SaveCompanyAsAsync(unreachable));

            Assert.Equal(nameBefore, _manager.CompanyData!.Settings.Company.Name);
            Assert.Equal(createdBefore, _manager.CompanyData.Settings.CreatedAt);
            Assert.Equal(originalPath, _manager.CurrentFilePath);
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();
            Assert.True(await _manager.OpenCompanyAsync(originalPath));
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(originalPath)) File.Delete(originalPath);
        }
    }

    [Fact]
    public async Task SaveCompanyAs_GivesTheNewFileItsOwnCreationTime()
    {
        var originalPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var saveAsPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(originalPath, "Acme");
            await _manager.CloseCompanyAsync();
            Assert.True(await _manager.OpenCompanyAsync(originalPath));
            await _manager.SaveCompanyAsync();
            var originalCreatedAt = _manager.CompanyData!.Settings.CreatedAt;
            Assert.NotNull(originalCreatedAt);

            await _manager.SaveCompanyAsAsync(saveAsPath);

            Assert.NotEqual(originalCreatedAt, _manager.CompanyData!.Settings.CreatedAt);
            Assert.Equal(originalCreatedAt, (await _manager.GetFileInfoAsync(originalPath))!.CompanyCreatedAt);
            Assert.Equal(_manager.CompanyData.Settings.CreatedAt, (await _manager.GetFileInfoAsync(saveAsPath))!.CompanyCreatedAt);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { originalPath, saveAsPath })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task SaveCompanyAs_OfACompanyWithAPhone_LeavesTheOriginalReceivingAndTheCopyNot()
    {
        var originalPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var saveAsPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(originalPath, "Acme");
            var sync = _manager.CompanyData!.Settings.MobileSync;
            sync.Enabled = true;
            sync.CompanyUid = "company-uid";
            sync.SyncKeyBase64 = Convert.ToBase64String(new byte[32]);
            sync.LineageId = "lineage-1";
            _manager.CompanyData.MarkAsModified();
            await _manager.SaveCompanyAsync();

            await _manager.SaveCompanyAsAsync(saveAsPath);
            Assert.False(_manager.CompanyData!.Settings.MobileSync.ReceiveOnThisCopy);
            await _manager.CloseCompanyAsync();

            Assert.True(await _manager.OpenCompanyAsync(saveAsPath));
            Assert.False(_manager.CompanyData!.Settings.MobileSync.ReceiveOnThisCopy);
            await _manager.CloseCompanyAsync();
            Assert.True(await _manager.OpenCompanyAsync(originalPath));
            Assert.True(_manager.CompanyData!.Settings.MobileSync.ReceiveOnThisCopy);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { originalPath, saveAsPath })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task SaveCompanyAs_ThatFails_KeepsTheCompanyReceiving()
    {
        var originalPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var unreachable = Path.Combine(Path.GetTempPath(), $"argo-missing-{Guid.NewGuid():N}", "Acme.argo");
        try
        {
            await _manager.CreateCompanyAsync(originalPath, "Acme");
            var sync = _manager.CompanyData!.Settings.MobileSync;
            sync.Enabled = true;
            sync.CompanyUid = "company-uid";
            sync.SyncKeyBase64 = Convert.ToBase64String(new byte[32]);
            sync.LineageId = "lineage-1";

            await Assert.ThrowsAnyAsync<IOException>(() => _manager.SaveCompanyAsAsync(unreachable));

            Assert.True(_manager.CompanyData!.Settings.MobileSync.ReceiveOnThisCopy);
            Assert.Equal("lineage-1", _manager.CompanyData.Settings.MobileSync.LineageId);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(originalPath)) File.Delete(originalPath);
        }
    }

    [Fact]
    public async Task SaveCompanyAs_OfACompanyWithoutAPhone_LeavesReceivingAlone()
    {
        var originalPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var saveAsPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(originalPath, "Acme");

            await _manager.SaveCompanyAsAsync(saveAsPath);

            Assert.True(_manager.CompanyData!.Settings.MobileSync.ReceiveOnThisCopy);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { originalPath, saveAsPath })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task SaveCompanyAs_ClearsPendingRename()
    {
        // A rename queued before a Save As must not survive it, since the target applied to the old path and a later save would move the new file.
        var originalPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var renameTarget = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var saveAsPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(originalPath, "Acme");
            _manager.SetPendingRename(renameTarget); // deferred rename, no save yet
            Assert.Equal(renameTarget, _manager.PendingRenamePath);

            await _manager.SaveCompanyAsAsync(saveAsPath);

            Assert.Null(_manager.PendingRenamePath);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { originalPath, renameTarget, saveAsPath })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task CreateCompanyAsync_ChosenCurrency_IsSetBeforeCompanyOpenedFires()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        string? currencyAtOpen = null;
        _manager.CompanyOpened += (_, _) => currencyAtOpen = _manager.CompanyData?.Settings.Localization.Currency;
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Acme", defaultCurrency: "EUR");

            Assert.Equal("EUR", currencyAtOpen);
            Assert.Equal("EUR", _manager.CompanyData!.Settings.Localization.Currency);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    [Fact]
    public async Task SaveCompanyAsync_WorkingDirectoryDeleted_StillWritesTheRecords()
    {
        // A disk cleaner or antivirus can take the working directory while the company is open.
        // Everything is in memory, so the save has to rebuild and write rather than give up.
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Acme");
            _manager.CompanyData!.Categories.Add(new Category
            {
                Id = "CAT-1",
                Name = "Rent",
                Type = CategoryType.Expense
            });

            // The marker file holds the directory open on Windows, which is the point of it, so it
            // has to be released before the deletion this test is simulating can happen at all.
            var lockField = typeof(CompanyManager).GetField("_workingDirectoryLock", BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((IDisposable?)lockField.GetValue(_manager))?.Dispose();
            lockField.SetValue(_manager, null);

            var tempField = typeof(CompanyManager).GetField("_currentTempDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Directory.Delete((string)tempField.GetValue(_manager)!, recursive: true);

            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(filePath);
            Assert.Contains(_manager.CompanyData!.Categories, c => c.Name == "Rent");
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    [Fact]
    public async Task SaveSettingsOnlyAsync_WorkingDirectoryDeleted_KeepsTheRecords()
    {
        // The rebuilt directory is empty, so packing it with only the settings would replace the
        // company file with one that has no records in it.
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Acme");
            _manager.CompanyData!.Categories.Add(new Category
            {
                Id = "CAT-1",
                Name = "Rent",
                Type = CategoryType.Expense
            });
            await _manager.SaveCompanyAsync();

            var lockField = typeof(CompanyManager).GetField("_workingDirectoryLock", BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((IDisposable?)lockField.GetValue(_manager))?.Dispose();
            lockField.SetValue(_manager, null);

            var tempField = typeof(CompanyManager).GetField("_currentTempDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Directory.Delete((string)tempField.GetValue(_manager)!, recursive: true);

            await _manager.SaveSettingsOnlyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(filePath);
            Assert.Contains(_manager.CompanyData!.Categories, c => c.Name == "Rent");
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    /// <summary>A save cut short, as on a full disk, leaves unsaved records in some working files, and a settings-only save must not pack those into the company file.</summary>
    [Fact]
    public async Task SaveSettingsOnlyAsync_AfterASaveStoppedPartWay_LeavesTheFileAsSaved()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Acme");
            await _manager.SaveCompanyAsync();

            var tempField = typeof(CompanyManager).GetField("_currentTempDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var products = Directory.GetFiles((string)tempField.GetValue(_manager)!, "products.json", SearchOption.AllDirectories).Single();
            File.Delete(products);
            Directory.CreateDirectory(products);

            _manager.CompanyData!.Customers.Add(new Customer { Id = "CUS-001", Name = "Unsaved" });
            _manager.MarkAsChanged();
            await Assert.ThrowsAnyAsync<Exception>(() => _manager.SaveCompanyAsync());
            Directory.Delete(products);

            Assert.False(await _manager.SaveSettingsOnlyAsync());
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(filePath);
            Assert.DoesNotContain(_manager.CompanyData!.Customers, c => c.Name == "Unsaved");
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    [Fact]
    public async Task Save_ImmediatelyAfterOpen_DoesNotDropDeferredReceipts()
    {
        // The critical data-safety case: a save that runs before receipts finish loading
        // (e.g. the auto portal-sync save) must merge them first, not overwrite with empties.
        var filePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(filePath, "Receipts Co");
            _manager.CompanyData!.Receipts.Add(new Receipt { Id = "RCP-1", FileName = "r.jpg", FileData = "QUJD" });
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(filePath);
            // Save right away, WITHOUT an explicit EnsureReceiptsLoadedAsync first.
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            // Reopen: the receipt must still be there.
            await _manager.OpenCompanyAsync(filePath);
            await _manager.EnsureReceiptsLoadedAsync();
            Assert.Single(_manager.CompanyData!.Receipts);
            Assert.Equal("RCP-1", _manager.CompanyData.Receipts[0].Id);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    #endregion

    #region SaveSettingsOnly Tests

    /// <summary>
    /// The open-time repairs change invoices and payments in memory and stamp their markers in the
    /// settings. A settings-only save must not write those markers while the repaired rows stay
    /// unsaved, or the next open skips the repair and the file is never fixed.
    /// </summary>
    [Fact]
    public async Task SaveSettingsOnly_AfterOpenTimeRepair_RepairStillRunsOnNextOpen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            data.Invoices.Add(new Invoice { Id = "INV-1", Total = 100m, OriginalCurrency = "USD" });
            data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-1", Amount = 40m, OriginalCurrency = "USD" });
            data.Revenues.Add(new Revenue { Id = "REV-1", PaymentStatus = RevenuePaymentStatus.Pending });
            data.Payments.Add(new Payment { Id = "PAY-2", RevenueId = "REV-1", Amount = 10m, OriginalCurrency = "USD" });
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            Assert.Equal(40m, _manager.CompanyData!.Invoices[0].AmountPaid);
            _manager.CompanyData.Settings.Notifications.UnsavedChangesReminderMinutes = 17;
            await _manager.SaveSettingsOnlyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            var reopened = _manager.CompanyData!;
            Assert.Equal(40m, reopened.Invoices[0].AmountPaid);
            Assert.DoesNotContain(reopened.Payments, p => p.Id == "PAY-2");
            Assert.Equal(17, reopened.Settings.Notifications.UnsavedChangesReminderMinutes);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// Sales tax registrations, the payroll filing details and the EIN are changed in windows that can be
    /// undone, so a settings-only save leaves them as last saved until the full save.
    /// </summary>
    [Fact]
    public async Task SaveSettingsOnly_AfterUnsavedRegistrationEdit_KeepsTheSavedRegistrations()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var company = _manager.CompanyData!.Settings.Company;
            company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true });
            company.Ein = "12-3456789";
            company.PayrollAccountNumber = "111";
            await _manager.SaveCompanyAsync();

            company.SalesTaxRegistrations.Clear();
            company.Ein = "98-7654321";
            company.PayrollAccountNumber = "222";
            company.UsPayroll = new ArgoBooks.Core.Models.Payroll.Us.UsPayrollSetup();
            _manager.CompanyData.Settings.Notifications.UnsavedChangesReminderMinutes = 17;
            await _manager.SaveSettingsOnlyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            var reopened = _manager.CompanyData!.Settings;
            Assert.Equal("REG-1", Assert.Single(reopened.Company.SalesTaxRegistrations).Id);
            Assert.Equal("12-3456789", reopened.Company.Ein);
            Assert.Equal("111", reopened.Company.PayrollAccountNumber);
            Assert.Null(reopened.Company.UsPayroll);
            Assert.Equal(17, reopened.Notifications.UnsavedChangesReminderMinutes);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A settings change that can't be written on its own yet, because the working copy holds
    /// unsaved records, has to wait for the next save instead of being dropped without a word.
    /// </summary>
    [Fact]
    public async Task SaveSettingsNowOrLater_WhenTheSettingsCannotBeWrittenAlone_MarksTheCompanyChanged()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var backup = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argobk");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            _manager.CompanyData!.Customers.Add(new Customer { Id = "CUS-001", Name = "Unsaved" });
            _manager.MarkAsChanged();
            await _manager.ExportBackupAsync(backup);
            _manager.CompanyData.ChangesMade = false;

            var saved = await _manager.SaveSettingsNowOrLaterAsync();

            Assert.False(saved);
            Assert.True(_manager.HasUnsavedChanges);
            Assert.True(_manager.HasChangesWithoutUndo);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(backup)) File.Delete(backup);
        }
    }

    /// <summary>
    /// What is stored under the file's path, such as the password fingerprint unlock uses, has to
    /// follow it, so the rename says where the file was as well as where it is.
    /// </summary>
    [Fact]
    public async Task SaveThatRenamesTheFile_SaysWhereItWasAndIs()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var renamed = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            CompanyRenamedEventArgs? raised = null;
            _manager.CompanyRenamed += (_, e) => raised = e;
            _manager.SetPendingRename(renamed);

            await _manager.SaveCompanyAsync();

            Assert.NotNull(raised);
            Assert.Equal((path, renamed), (raised.OldFilePath, raised.NewFilePath));
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(renamed)) File.Delete(renamed);
        }
    }

    /// <summary>
    /// A change with no undo entry keeps closing from skipping the save prompt until a save has
    /// written it, and belongs only to the company it was made in.
    /// </summary>
    [Fact]
    public async Task ChangeWithoutUndo_LastsUntilASaveWritesIt()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            Assert.False(_manager.HasChangesWithoutUndo);

            _manager.MarkChangedWithoutUndo();
            Assert.True(_manager.HasChangesWithoutUndo);

            await _manager.SaveCompanyAsync();
            Assert.False(_manager.HasChangesWithoutUndo);

            _manager.MarkChangedWithoutUndo();
            await _manager.CloseCompanyAsync();
            await _manager.OpenCompanyAsync(path);
            Assert.False(_manager.HasChangesWithoutUndo);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// Disconnecting Stripe clears how far its import got and is saved at once. Writing the old
    /// account's progress back made the next account connected resume from where the old one stopped.
    /// </summary>
    [Fact]
    public async Task SaveSettingsOnly_AfterDisconnectingStripe_ClearsItsImportProgress()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var stripe = _manager.CompanyData!.Settings.Integrations.Stripe;
            stripe.ApiKey = "rk_old";
            stripe.Connected = true;
            stripe.LastSyncCursor = "ch_old";
            stripe.LastRefundCursor = "re_old";
            stripe.PendingChargeIds.Add("ch_pending");
            stripe.LastSyncTime = new DateTime(2026, 11, 1);
            await _manager.SaveCompanyAsync();

            stripe.ApiKey = null;
            stripe.Connected = false;
            stripe.LastSyncCursor = null;
            stripe.LastRefundCursor = null;
            stripe.PendingChargeIds.Clear();
            stripe.LastSyncTime = null;
            await _manager.SaveSettingsOnlyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            var reopened = _manager.CompanyData!.Settings.Integrations.Stripe;
            Assert.False(reopened.Connected);
            Assert.Null(reopened.LastSyncCursor);
            Assert.Null(reopened.LastRefundCursor);
            Assert.Empty(reopened.PendingChargeIds);
            Assert.Null(reopened.LastSyncTime);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// While the same account stays connected, its progress belongs with the imported revenue,
    /// which a settings-only save leaves out.
    /// </summary>
    [Fact]
    public async Task SaveSettingsOnly_WhileStripeStaysConnected_KeepsTheSavedProgress()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var stripe = _manager.CompanyData!.Settings.Integrations.Stripe;
            stripe.ApiKey = "rk_live";
            stripe.Connected = true;
            stripe.LastSyncCursor = "ch_saved";
            await _manager.SaveCompanyAsync();

            stripe.LastSyncCursor = "ch_unsaved";
            await _manager.SaveSettingsOnlyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            Assert.Equal("ch_saved", _manager.CompanyData!.Settings.Integrations.Stripe.LastSyncCursor);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A connected Steam account's watermark belongs with the imported revenue, which a settings-only save leaves out.</summary>
    [Fact]
    public async Task SaveSettingsOnly_KeepsSteamProgressAsSaved()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var steam = _manager.CompanyData!.Settings.Integrations.Steam;
            steam.ApiKey = "STEAMKEY";
            steam.Connected = true;
            steam.Highwatermark = "B";
            steam.LastSyncTime = new DateTime(2026, 12, 1);
            await _manager.SaveCompanyAsync();

            steam.Highwatermark = "A";
            steam.LastSyncTime = new DateTime(2026, 12, 20);
            await _manager.SaveSettingsOnlyAsync();
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            var reopened = _manager.CompanyData!.Settings.Integrations.Steam;
            Assert.True(reopened.Connected);
            Assert.Equal("B", reopened.Highwatermark);
            Assert.Equal(new DateTime(2026, 12, 1), reopened.LastSyncTime);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Edit Company can be undone and waits for the full save, so a settings-only save leaves its details as the file has them.</summary>
    [Fact]
    public async Task SaveSettingsOnly_LeavesUnsavedCompanyDetailsOutOfTheFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var company = _manager.CompanyData!.Settings.Company;
            company.Address = "1 Old Street";
            await _manager.SaveCompanyAsync();

            company.Address = "2 New Street";
            company.Email = "owner@example.com";
            Assert.True(await _manager.SaveSettingsOnlyAsync());
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            Assert.Equal("1 Old Street", _manager.CompanyData!.Settings.Company.Address);
            Assert.Equal("owner@example.com", _manager.CompanyData.Settings.Company.Email);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A tag's colour belongs to the customer edit that chose it, which can be undone, so a settings-only save leaves the colours as the file has them.</summary>
    [Fact]
    public async Task SaveSettingsOnly_LeavesUnsavedTagColorsOutOfTheFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var settings = _manager.CompanyData!.Settings;
            CustomerTags.SetColor(settings, "Red Flag", CustomerTagColor.Red);
            await _manager.SaveCompanyAsync();

            CustomerTags.SetColor(settings, "Red Flag", CustomerTagColor.Green);
            CustomerTags.SetColor(settings, "2026", CustomerTagColor.Blue);
            Assert.True(await _manager.SaveSettingsOnlyAsync());
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            var saved = _manager.CompanyData!.Settings.CustomerTagColors;
            Assert.Equal(CustomerTagColor.Red, Assert.Single(saved, c => c.Key == "Red Flag").Value);
            Assert.DoesNotContain("2026", saved.Keys);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A new logo is in the working folder before it is saved, so a settings-only save must not pack the folder into the file.</summary>
    [Fact]
    public async Task SaveSettingsOnly_AfterAnUnsavedLogo_LeavesTheFileAsSaved()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var logo = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(logo, [1, 2, 3]);
            await _manager.CreateCompanyAsync(path, "Acme");
            await _manager.SaveCompanyAsync();

            await _manager.SetCompanyLogoAsync(logo);
            Assert.False(await _manager.SaveSettingsOnlyAsync());
            await _manager.CloseCompanyAsync();

            await _manager.OpenCompanyAsync(path);
            Assert.Null(_manager.CurrentCompanyLogoPath);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { path, logo })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task SaveSettingsOnly_AfterTheLogoIsSaved_WritesTheSettingsAgain()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var logo = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(logo, [1, 2, 3]);
            await _manager.CreateCompanyAsync(path, "Acme");
            await _manager.SetCompanyLogoAsync(logo);
            await _manager.SaveCompanyAsync();

            Assert.True(await _manager.SaveSettingsOnlyAsync());
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { path, logo })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task SaveSettingsOnly_AfterAPictureThatCouldNotBeRead_StillWritesTheSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var notAnImage = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllTextAsync(notAnImage, "not an image");
            await _manager.CreateCompanyAsync(path, "Acme");
            var customer = new Customer { Id = "CUS-001", Name = "Alice" };
            _manager.CompanyData!.Customers.Add(customer);
            await _manager.SaveCompanyAsync();

            await Assert.ThrowsAsync<InvalidOperationException>(() => _manager.SetCustomerAvatarAsync(customer, notAnImage));

            Assert.True(await _manager.SaveSettingsOnlyAsync());
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { path, notAnImage })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    #endregion

    #region ChangePassword Tests

    /// <summary>
    /// A password change rewrites the file without saving. It must not take along a change the
    /// user hasn't saved, such as a removed logo, which quitting without saving would then not undo.
    /// </summary>
    [Fact]
    public async Task ChangePassword_UnsavedLogoRemoval_IsNotWrittenToFile()
    {
        var footerService = new FooterService();
        using var manager = new CompanyManager(
            new FileService(new CompressionService(), footerService, new EncryptionService()),
            new GlobalSettingsService(new MockPlatformService()),
            footerService);
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var logo = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(logo, [1, 2, 3]);
            await manager.CreateCompanyAsync(path, "Acme");
            await manager.SetCompanyLogoAsync(logo);
            await manager.SaveCompanyAsync();

            await manager.RemoveCompanyLogoAsync();
            await manager.ChangePasswordAsync("CorrectHorse#1");
            await manager.CloseCompanyAsync();

            Assert.True(await manager.OpenCompanyAsync(path, "CorrectHorse#1"));
            Assert.NotNull(manager.CurrentCompanyLogoPath);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            foreach (var p in new[] { path, logo })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    #endregion

    #region Opening Another Company Tests

    private static CompanyManager CreateEncryptingManager()
    {
        var footerService = new FooterService();
        return new CompanyManager(
            new FileService(new CompressionService(), footerService, new EncryptionService()),
            new GlobalSettingsService(new MockPlatformService()),
            footerService);
    }

    [Fact]
    public async Task OpenCompany_PasswordPromptCancelled_KeepsTheCurrentCompanyOpen()
    {
        using var manager = CreateEncryptingManager();
        var current = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var locked = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await manager.CreateCompanyAsync(locked, "Locked");
            await manager.ChangePasswordAsync("CorrectHorse#1");
            await manager.CloseCompanyAsync();
            await manager.CreateCompanyAsync(current, "Current");
            var closed = false;
            manager.CompanyClosed += (_, _) => closed = true;
            manager.PasswordRequestCallback = _ => Task.FromResult<string?>(null);

            Assert.False(await manager.OpenCompanyAsync(locked));

            Assert.False(closed);
            Assert.True(manager.IsCompanyOpen);
            Assert.Equal(current, manager.CurrentFilePath);
            await manager.SaveCompanyAsync();
        }
        finally
        {
            await manager.CloseCompanyAsync();
            foreach (var p in new[] { current, locked })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task OpenCompany_WrongPasswordOrUnreadableFile_KeepsTheCurrentCompanyOpen()
    {
        using var manager = CreateEncryptingManager();
        var current = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var locked = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var unreadable = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await File.WriteAllBytesAsync(unreadable, [1, 2, 3, 4]);
            await manager.CreateCompanyAsync(locked, "Locked");
            await manager.ChangePasswordAsync("CorrectHorse#1");
            await manager.CloseCompanyAsync();
            await manager.CreateCompanyAsync(current, "Current");

            await Assert.ThrowsAsync<CompanyPasswordException>(() => manager.OpenCompanyAsync(locked, "wrong"));
            await Assert.ThrowsAnyAsync<Exception>(() => manager.OpenCompanyAsync(unreadable));

            Assert.True(manager.IsCompanyOpen);
            Assert.Equal(current, manager.CurrentFilePath);
            await manager.SaveCompanyAsync();

            Assert.True(await manager.OpenCompanyAsync(locked, "CorrectHorse#1"));
            Assert.Equal(locked, manager.CurrentFilePath);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            foreach (var p in new[] { current, locked, unreadable })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    [Fact]
    public async Task OpenCompany_TakenByAnotherWindowDuringThePasswordPrompt_KeepsTheCurrentCompanyOpen()
    {
        using var manager = CreateEncryptingManager();
        using var other = CreateEncryptingManager();
        var current = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var locked = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await manager.CreateCompanyAsync(locked, "Locked");
            await manager.ChangePasswordAsync("CorrectHorse#1");
            await manager.CloseCompanyAsync();
            await manager.CreateCompanyAsync(current, "Current");
            manager.PasswordRequestCallback = async _ =>
            {
                await other.OpenCompanyAsync(locked, "CorrectHorse#1");
                return "CorrectHorse#1";
            };

            await Assert.ThrowsAsync<CompanyAlreadyOpenException>(() => manager.OpenCompanyAsync(locked));

            Assert.True(manager.IsCompanyOpen);
            Assert.Equal(current, manager.CurrentFilePath);
        }
        finally
        {
            await other.CloseCompanyAsync();
            await manager.CloseCompanyAsync();
            foreach (var p in new[] { current, locked })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    #endregion

    #region Logo Tests

    private static void WriteImage(string path, SkiaSharp.SKColor color, SkiaSharp.SKEncodedImageFormat format)
    {
        using var bitmap = new SkiaSharp.SKBitmap(8, 8);
        bitmap.Erase(color);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    /// <summary>
    /// A logo replaced by one of another file type must not linger, or the thumbnail on the
    /// recent-companies list can show the old one.
    /// </summary>
    [Fact]
    public async Task ReplacingTheLogoWithAnotherFileType_ShowsTheNewLogoInTheThumbnail()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var jpg = Path.Combine(Path.GetTempPath(), $"argo-logo-{Guid.NewGuid():N}.jpg");
        var png = Path.Combine(Path.GetTempPath(), $"argo-logo-{Guid.NewGuid():N}.png");
        try
        {
            WriteImage(jpg, SkiaSharp.SKColors.Red, SkiaSharp.SKEncodedImageFormat.Jpeg);
            WriteImage(png, SkiaSharp.SKColors.Blue, SkiaSharp.SKEncodedImageFormat.Png);
            await _manager.CreateCompanyAsync(path, "Acme");
            await _manager.SetCompanyLogoAsync(jpg);
            await _manager.SaveCompanyAsync();

            await _manager.SetCompanyLogoAsync(png);
            await _manager.SaveCompanyAsync();

            var logos = Directory.GetFiles(Path.GetDirectoryName(_manager.CurrentCompanyLogoPath!)!, "logo.*");
            Assert.Equal("logo.png", Path.GetFileName(Assert.Single(logos)));
            var footer = await new FooterService().ReadFooterAsync(path);
            using var thumbnail = SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(footer!.LogoThumbnail!));
            Assert.Equal(SkiaSharp.SKColors.Blue, thumbnail.GetPixel(0, 0));
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { path, jpg, png })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    #endregion

    #region Payment Sync Save Tests

    /// <summary>
    /// A background sync writes the whole company, so it must write nothing while the user has unsaved
    /// edits, or closing without saving could no longer throw those edits away.
    /// </summary>
    [Fact]
    public async Task SavePaymentSync_WithUnsavedEdits_WritesNothing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            await _manager.SaveCompanyAsync();

            _manager.CompanyData!.Customers.Add(new Customer { Id = "CUS-UNSAVED", Name = "Unsaved edit" });
            _manager.MarkAsChanged();

            Assert.False(await _manager.SavePaymentSyncAsync(_manager.CompanyData));

            await _manager.CloseCompanyAsync();
            Assert.True(await _manager.OpenCompanyAsync(path));
            Assert.DoesNotContain(_manager.CompanyData!.Customers, c => c.Id == "CUS-UNSAVED");
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// With nothing unsaved, the records a sync added are written and survive reopening.
    /// </summary>
    [Fact]
    public async Task SavePaymentSync_WithNoUnsavedEdits_WritesTheSyncedRecords()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            await _manager.SaveCompanyAsync();

            _manager.CompanyData!.Customers.Add(new Customer { Id = "CUS-SYNCED", Name = "From the portal" });

            Assert.True(await _manager.SavePaymentSyncAsync(_manager.CompanyData));

            await _manager.CloseCompanyAsync();
            Assert.True(await _manager.OpenCompanyAsync(path));
            Assert.Contains(_manager.CompanyData!.Customers, c => c.Id == "CUS-SYNCED");
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    #endregion

    #region Company File Name Tests

    /// <summary>
    /// A company name can hold characters a file name can't, such as "/". The file gets a safe
    /// name, and the name the user typed is what the company is still called after reopening.
    /// </summary>
    [Fact]
    public async Task CreateCompany_NameWithSlash_KeepsNameAfterReopen()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, CompanyManager.ToCompanyFileName("Smith/Jones: Books?") + ".argo");
        try
        {
            Assert.DoesNotContain(Path.GetFileName(path), c => "<>:\"/\\|?*".Contains(c));

            await _manager.CreateCompanyAsync(path, "Smith/Jones: Books?");
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            Assert.True(await _manager.OpenCompanyAsync(path));
            Assert.Equal("Smith/Jones: Books?", _manager.CompanyData!.Settings.Company.Name);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("Acme Inc.", "Acme Inc.argo")]
    [InlineData("Acme Inc", "Acme Inc.argo")]
    [InlineData("St. John's", "St. John's.argo")]
    [InlineData("...", "Company.argo")]
    public void FileNameWithExtension_HasOneDotBeforeArgo(string companyName, string expected) =>
        Assert.Equal(expected, CompanyManager.ToCompanyFileNameWithExtension(companyName));

    /// <summary>
    /// "Acme Inc." is saved as "Acme Inc.argo", and the dot the user typed must still be in the
    /// company's name when the file is opened again.
    /// </summary>
    [Fact]
    public async Task CreateCompany_NameEndingInDot_KeepsTheDotAfterReopen()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, CompanyManager.ToCompanyFileNameWithExtension("Acme Inc."));
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme Inc.");
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            Assert.True(await _manager.OpenCompanyAsync(path));
            Assert.Equal("Acme Inc.", _manager.CompanyData!.Settings.Company.Name);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Files saved before the dot was dropped are named "Acme Inc..argo", and opening one must not
    /// change the company's name either.
    /// </summary>
    [Fact]
    public async Task OpenCompany_OlderFileWithTheDotKept_KeepsTheName()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "Acme Inc..argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme Inc.");
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            Assert.True(await _manager.OpenCompanyAsync(path));
            Assert.Equal("Acme Inc.", _manager.CompanyData!.Settings.Company.Name);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// A rename that can't be done must not stop the data being saved, or leave itself pending so
    /// that every later save fails the same way.
    /// </summary>
    [Fact]
    public async Task Save_RenameCannotBeApplied_SavesAtCurrentPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            _manager.SetPendingRename(Path.Combine(path + "-missing", "Acme West.argo"));
            _manager.CompanyData!.Customers.Add(new Customer { Id = "CUST-1", Name = "Kept" });

            await _manager.SaveCompanyAsync();

            Assert.Null(_manager.PendingRenamePath);
            Assert.Equal(path, _manager.CurrentFilePath);
            await _manager.CloseCompanyAsync();
            await _manager.OpenCompanyAsync(path);
            Assert.Single(_manager.CompanyData!.Customers);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    #endregion

    #region Capitalization Rename Tests

    /// <summary>
    /// Changing only the capitalization of the name renames the same file. On Windows and macOS the
    /// new name looks taken, because it finds that very file, so the rename was skipped and the
    /// next open took the old name back from the file.
    /// </summary>
    [Fact]
    public async Task Rename_CapitalizationOnly_RenamesFileAndKeepsName()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var newPath = Path.Combine(dir, "Acme.argo");
        var otherPath = Path.Combine(dir, "Beta.argo");
        try
        {
            await File.WriteAllTextAsync(otherPath, "another company");
            await _manager.CreateCompanyAsync(Path.Combine(dir, "acme.argo"), "acme");
            _manager.CompanyData!.Settings.Company.Name = "Acme";

            Assert.False(_manager.CanRenameTo(otherPath));
            Assert.True(_manager.CanRenameTo(newPath));
            _manager.SetPendingRename(newPath);
            await _manager.SaveCompanyAsync();
            await _manager.CloseCompanyAsync();

            var names = Directory.GetFiles(dir).Select(Path.GetFileName).ToList();
            Assert.Contains("Acme.argo", names);
            Assert.DoesNotContain("acme.argo", names);
            await _manager.OpenCompanyAsync(newPath);
            Assert.Equal("Acme", _manager.CompanyData!.Settings.Company.Name);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            Directory.Delete(dir, recursive: true);
        }
    }

    #endregion

    #region ChangeCustomerId Cascade Tests

    [Fact]
    public async Task ChangeCustomerId_CascadesToRecurringScheduleTemplate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var customer = new Customer { Id = "CUST-1", Name = "Acme Corp" };
            data.Customers.Add(customer);
            data.RecurringInvoices.Add(new RecurringInvoice
            {
                Id = "REC-INV-00001",
                CustomerId = "CUST-1",
                // The generator clones this template per occurrence, so its CustomerId must follow a rename.
                Template = new Invoice { CustomerId = "CUST-1" }
            });

            _manager.ChangeCustomerId(customer, "CUST-2");

            var schedule = data.RecurringInvoices[0];
            Assert.Equal("CUST-2", schedule.CustomerId);
            Assert.Equal("CUST-2", schedule.Template!.CustomerId);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A recurring transaction keeps the same kind of template as a recurring invoice, and every
    /// occurrence is cloned from it, so a counterparty left on the old id would be inherited by
    /// every entry generated from then on.
    /// </summary>
    [Fact]
    public async Task ChangeCustomerId_CascadesToRecurringTransactionTemplate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var customer = new Customer { Id = "CUST-1", Name = "Acme Corp" };
            data.Customers.Add(customer);
            data.RecurringTransactions.Add(new RecurringTransaction
            {
                Id = "REC-TXN-00001",
                Type = CategoryType.Revenue,
                RevenueTemplate = new Revenue { CustomerId = "CUST-1" }
            });

            _manager.ChangeCustomerId(customer, "CUST-2");

            Assert.Equal("CUST-2", data.RecurringTransactions[0].RevenueTemplate!.CustomerId);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A rename's undo renames the customer it held and moves every reference by id. Undoing an import
    /// in between restores the company from a snapshot, and when that swapped the customer for a copy,
    /// the undo renamed the copy and pointed every reference at an id no customer had.
    /// </summary>
    [Fact]
    public async Task UndoingARename_AfterUndoingAnImport_RenamesTheCustomerInTheBooks()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var customer = new Customer { Id = "CUS-001", Name = "Acme Corp" };
            data.Customers.Add(customer);
            data.Invoices.Add(new Invoice { Id = "INV-1", CustomerId = "CUS-001" });

            _manager.ChangeCustomerId(customer, "CUS-100");

            var beforeImport = App.CreateCompanyDataSnapshot(data);
            // A re-import of an exported sheet updates the customer it already has.
            data.Customers.AddOrUpdate(customer, new Customer { Id = "CUS-100", Name = "Acme Corporation" });
            data.Revenues.Add(new Revenue { Id = "REV-1", CustomerId = "CUS-100" });
            App.RestoreCompanyDataFromSnapshot(data, beforeImport);

            _manager.ChangeCustomerId(customer, "CUS-001");

            Assert.Same(customer, Assert.Single(data.Customers));
            Assert.Equal("CUS-001", customer.Id);
            Assert.Equal("Acme Corp", customer.Name);
            Assert.Equal("CUS-001", Assert.Single(data.Invoices).CustomerId);
            Assert.Same(customer, data.GetCustomer("CUS-001"));
            Assert.Empty(data.Revenues);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task ChangeSupplierId_CascadesToRecurringTransactionTemplate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var supplier = new Supplier { Id = "SUP-1", Name = "Landlord" };
            data.Suppliers.Add(supplier);
            data.RecurringTransactions.Add(new RecurringTransaction
            {
                Id = "REC-TXN-00002",
                Type = CategoryType.Expense,
                ExpenseTemplate = new Expense { SupplierId = "SUP-1" }
            });

            _manager.ChangeSupplierId(supplier, "SUP-2");

            Assert.Equal("SUP-2", data.RecurringTransactions[0].ExpenseTemplate!.SupplierId);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A quote names its customer and the products on its lines, so both renames reach it.</summary>
    [Fact]
    public async Task ChangeCustomerAndProductId_CarryQuotes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var customer = new Customer { Id = "CUS-1", Name = "Acme" };
            var product = new Product { Id = "PRD-1", Name = "Chair" };
            data.Customers.Add(customer);
            data.Products.Add(product);
            data.Quotes.Add(new Quote { Id = "QUO-1", CustomerId = "CUS-1", LineItems = [new LineItem { ProductId = "PRD-1" }] });

            _manager.ChangeCustomerId(customer, "CUS-2");
            _manager.ChangeProductId(product, "PRD-2");

            Assert.Equal("CUS-2", data.Quotes[0].CustomerId);
            Assert.Equal("PRD-2", data.Quotes[0].LineItems[0].ProductId);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A GST note names its customer and the products on its lines, and a TCS certificate the customer it was sent to, so the India records follow both renames.</summary>
    [Fact]
    public async Task ChangeCustomerAndProductId_CarryIndiaNotesAndTcsCertificates()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var customer = new Customer { Id = "CUS-1", Name = "Sharma Traders" };
            var product = new Product { Id = "PRD-1", Name = "Teak chair" };
            data.Customers.Add(customer);
            data.Products.Add(product);
            data.CorrectionNotes = [new CorrectionNote { Id = "GSN-1", InvoiceId = "INV-1", CustomerId = "CUS-1", Lines = [new CorrectionNoteLine { ProductId = "PRD-1" }, new CorrectionNoteLine { ProductId = "PRD-10" }] }];
            data.SupplierTds = new SupplierTdsRecords
            {
                TcsCertificates = [new SalesTcsCertificate { TaxYear = 2026, Quarter = 3, CustomerId = "CUS-1", SentOn = new DateTime(2027, 1, 30) }]
            };

            _manager.ChangeCustomerId(customer, "CUS-2");
            _manager.ChangeProductId(product, "PRD-2");

            Assert.Equal("CUS-2", data.CorrectionNotes[0].CustomerId);
            Assert.Equal("CUS-2", data.SupplierTds.TcsCertificates[0].CustomerId);
            Assert.Equal(["PRD-2", "PRD-10"], data.CorrectionNotes[0].Lines.Select(l => l.ProductId));
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A learned bank import rule follows a rename of the product, customer or supplier it names.</summary>
    [Fact]
    public async Task ChangeIds_CarryBankImportRules()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var customer = new Customer { Id = "X-1", Name = "Acme" };
            var supplier = new Supplier { Id = "X-1", Name = "Landlord" };
            var product = new Product { Id = "PRD-1", Name = "Rent" };
            data.Customers.Add(customer);
            data.Suppliers.Add(supplier);
            data.Products.Add(product);
            var revenueRule = new BankCategoryRule { Id = "R1", ProductId = "PRD-1", CounterpartyId = "X-1", TransactionType = BookRecordType.Revenue };
            var expenseRule = new BankCategoryRule { Id = "R2", ProductId = "PRD-1", CounterpartyId = "X-1", TransactionType = BookRecordType.Expense };
            data.Settings.BankCategoryRules.AddRange([revenueRule, expenseRule]);

            _manager.ChangeCustomerId(customer, "CUS-2");
            _manager.ChangeSupplierId(supplier, "SUP-2");
            _manager.ChangeProductId(product, "PRD-2");

            Assert.Equal("CUS-2", revenueRule.CounterpartyId);
            Assert.Equal("SUP-2", expenseRule.CounterpartyId);
            Assert.Equal(["PRD-2", "PRD-2"], data.Settings.BankCategoryRules.Select(r => r.ProductId));
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Line items inside either kind of schedule's template follow a product rename too.</summary>
    [Fact]
    public async Task ChangeProductId_CascadesIntoBothScheduleTemplates()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var product = new Product { Id = "PRD-1", Name = "Rent" };
            data.Products.Add(product);
            data.RecurringInvoices.Add(new RecurringInvoice
            {
                Id = "REC-INV-00002",
                Template = new Invoice { LineItems = [new LineItem { ProductId = "PRD-1" }] }
            });
            data.RecurringTransactions.Add(new RecurringTransaction
            {
                Id = "REC-TXN-00003",
                Type = CategoryType.Expense,
                ExpenseTemplate = new Expense { LineItems = [new LineItem { ProductId = "PRD-1" }] }
            });

            _manager.ChangeProductId(product, "PRD-2");

            Assert.Equal("PRD-2", data.RecurringInvoices[0].Template!.LineItems[0].ProductId);
            Assert.Equal("PRD-2", data.RecurringTransactions[0].ExpenseTemplate!.LineItems[0].ProductId);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    #endregion

    #region Avatar File Tests

    // "CUS/002" and "CUS-002" both sanitise to "CUS-002", so a name derived from the Id alone
    // would let one entity overwrite or delete the other's avatar.

    [Fact]
    public async Task RestoreCustomerAvatar_IdSanitisingToAnotherCustomersFile_KeepsBothAvatars()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var first = new Customer { Id = "CUS-002", Name = "First" };
            var second = new Customer { Id = "CUS/002", Name = "Second" };
            data.Customers.Add(first);
            data.Customers.Add(second);

            _manager.RestoreCustomerAvatar(first, [1, 1, 1]);
            _manager.RestoreCustomerAvatar(second, [2, 2, 2]);

            Assert.NotEqual(first.AvatarFileName, second.AvatarFileName, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(new byte[] { 1, 1, 1 }, _manager.ReadCustomerAvatarBytes(first));
            Assert.Equal(new byte[] { 2, 2, 2 }, _manager.ReadCustomerAvatarBytes(second));
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task ChangeCustomerId_ToIdSanitisingToAnotherCustomersFile_KeepsBothAvatars()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var first = new Customer { Id = "CUS-002", Name = "First" };
            var second = new Customer { Id = "CUS-009", Name = "Second" };
            data.Customers.Add(first);
            data.Customers.Add(second);
            _manager.RestoreCustomerAvatar(first, [1, 1, 1]);
            _manager.RestoreCustomerAvatar(second, [2, 2, 2]);

            _manager.ChangeCustomerId(second, "CUS/002");

            Assert.NotEqual(first.AvatarFileName, second.AvatarFileName, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(new byte[] { 1, 1, 1 }, _manager.ReadCustomerAvatarBytes(first));
            Assert.Equal(new byte[] { 2, 2, 2 }, _manager.ReadCustomerAvatarBytes(second));
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Files written before names were unique can already be shared by two customers.</summary>
    [Fact]
    public async Task SharedAvatarFile_RemovingOrRenamingOne_LeavesTheOthersAvatar()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await _manager.CreateCompanyAsync(path, "Acme");
            var data = _manager.CompanyData!;
            var first = new Customer { Id = "CUS-002", Name = "First" };
            var second = new Customer { Id = "CUS/002", Name = "Second" };
            var third = new Customer { Id = "CUS:002", Name = "Third" };
            data.Customers.Add(first);
            _manager.RestoreCustomerAvatar(first, [1, 1, 1]);
            second.AvatarFileName = first.AvatarFileName;
            third.AvatarFileName = first.AvatarFileName;
            data.Customers.Add(second);
            data.Customers.Add(third);

            await _manager.RemoveCustomerAvatarAsync(second);
            _manager.ChangeCustomerId(third, "CUS-003");

            Assert.Equal(new byte[] { 1, 1, 1 }, _manager.ReadCustomerAvatarBytes(first));
            Assert.Equal(new byte[] { 1, 1, 1 }, _manager.ReadCustomerAvatarBytes(third));
            Assert.NotEqual(first.AvatarFileName, third.AvatarFileName, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            await _manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    #endregion

    #region Cross-Instance Lock Tests

    private static CompanyManager NewManager()
    {
        var platformService = new MockPlatformService();
        var footerService = new FooterService();
        var compressionService = new CompressionService();
        var fileService = new FileService(compressionService, footerService);
        var settingsService = new GlobalSettingsService(platformService);
        return new CompanyManager(fileService, settingsService, footerService);
    }

    [Fact]
    public async Task CreateCompany_TargetOpenInAnotherInstance_Throws()
    {
        var sharedPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var other = NewManager();
        try
        {
            // A second running instance holds the company open (and its cross-instance lock).
            await other.CreateCompanyAsync(sharedPath, "Held");

            // Creating (which overwrites) onto that same held path must be refused, not silently clobber it.
            await Assert.ThrowsAsync<CompanyAlreadyOpenException>(
                () => _manager.CreateCompanyAsync(sharedPath, "Intruder"));
        }
        finally
        {
            await other.CloseCompanyAsync();
            other.Dispose();
            await _manager.CloseCompanyAsync();
            if (File.Exists(sharedPath)) File.Delete(sharedPath);
        }
    }

    [Fact]
    public async Task SaveCompanyAs_TargetOpenInAnotherInstance_Throws()
    {
        var heldPath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var minePath = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var other = NewManager();
        try
        {
            await other.CreateCompanyAsync(heldPath, "Held");
            await _manager.CreateCompanyAsync(minePath, "Mine");

            // Save As onto a path another instance holds open must be refused.
            await Assert.ThrowsAsync<CompanyAlreadyOpenException>(
                () => _manager.SaveCompanyAsAsync(heldPath));

            // And our own company must be left pointing at its original file, untouched.
            Assert.Equal(minePath, _manager.CurrentFilePath);
        }
        finally
        {
            await other.CloseCompanyAsync();
            other.Dispose();
            await _manager.CloseCompanyAsync();
            foreach (var p in new[] { heldPath, minePath })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    #endregion

    #region Background Save Tests

    // The .argo file is written on the thread pool while the app stays usable, so these hold a
    // save at that point and act on the company meanwhile.

    [Fact]
    public async Task SaveCompany_EditWhileFileIsWritten_StaysUnsaved()
    {
        var files = new HoldingFileService();
        using var manager = NewManager(files);
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await manager.CreateCompanyAsync(path, "Acme");
            manager.MarkAsChanged();

            files.HoldNextSave = true;
            var save = manager.SaveCompanyAsync();
            await files.SaveReached.Task.WaitAsync(TimeSpan.FromSeconds(30));
            manager.MarkAsChanged();
            files.ReleaseSave.SetResult();
            await save;

            Assert.True(manager.HasUnsavedChanges);

            await manager.SaveCompanyAsync();
            Assert.False(manager.HasUnsavedChanges);
        }
        finally
        {
            files.ReleaseSave.TrySetResult();
            await manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task SetCompanyLogo_WhileFileIsWritten_WaitsForTheSave()
    {
        var files = new HoldingFileService();
        using var manager = NewManager(files);
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        var logo = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(logo, [1, 2, 3]);
            await manager.CreateCompanyAsync(path, "Acme");

            files.HoldNextSave = true;
            var save = manager.SaveCompanyAsync();
            await files.SaveReached.Task.WaitAsync(TimeSpan.FromSeconds(30));

            var setLogo = manager.SetCompanyLogoAsync(logo);
            Assert.False(setLogo.IsCompleted);
            Assert.Null(manager.CurrentCompanyLogoPath);

            files.ReleaseSave.SetResult();
            await save;
            await setLogo;

            Assert.NotNull(manager.CurrentCompanyLogoPath);
            Assert.True(manager.HasUnsavedChanges);
        }
        finally
        {
            files.ReleaseSave.TrySetResult();
            await manager.CloseCompanyAsync();
            foreach (var p in new[] { path, logo })
                if (File.Exists(p)) File.Delete(p);
        }
    }

    /// <summary>Undo and redo cannot wait, so their avatar writes queue behind the save.</summary>
    [Fact]
    public async Task RestoreCustomerAvatar_WhileFileIsWritten_RunsAfterTheSave()
    {
        var files = new HoldingFileService();
        using var manager = NewManager(files);
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await manager.CreateCompanyAsync(path, "Acme");
            var customer = new Customer { Id = "CUS-001", Name = "First" };
            manager.CompanyData!.Customers.Add(customer);

            files.HoldNextSave = true;
            var save = manager.SaveCompanyAsync();
            await files.SaveReached.Task.WaitAsync(TimeSpan.FromSeconds(30));

            manager.RestoreCustomerAvatar(customer, [1, 2, 3]);
            Assert.Null(customer.AvatarFileName);

            files.ReleaseSave.SetResult();
            await save;
            await manager.WaitForSaveToFinishAsync();

            Assert.Equal(new byte[] { 1, 2, 3 }, manager.ReadCustomerAvatarBytes(customer));
            Assert.True(manager.HasUnsavedChanges);
        }
        finally
        {
            files.ReleaseSave.TrySetResult();
            await manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task CloseCompany_WhileFileIsWritten_WaitsForTheSave()
    {
        var files = new HoldingFileService();
        using var manager = NewManager(files);
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await manager.CreateCompanyAsync(path, "Acme");
            manager.CompanyData!.Customers.Add(new Customer { Id = "CUS-001", Name = "Kept" });
            manager.MarkAsChanged();

            files.HoldNextSave = true;
            var save = manager.SaveCompanyAsync();
            await files.SaveReached.Task.WaitAsync(TimeSpan.FromSeconds(30));

            var close = manager.CloseCompanyAsync();
            Assert.False(close.IsCompleted);
            Assert.True(manager.IsCompanyOpen);

            files.ReleaseSave.SetResult();
            await save;
            await close;
            Assert.False(manager.IsCompanyOpen);

            Assert.True(await manager.OpenCompanyAsync(path));
            Assert.Contains(manager.CompanyData!.Customers, c => c.Name == "Kept");
        }
        finally
        {
            files.ReleaseSave.TrySetResult();
            await manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static CompanyManager NewManager(FileService files) =>
        new(files, new GlobalSettingsService(new MockPlatformService()), new FooterService());

    /// <summary>Stops one save where it starts writing the .argo file, until released.</summary>
    private sealed class HoldingFileService() : FileService(new CompressionService(), new FooterService())
    {
        public volatile bool HoldNextSave;
        public TaskCompletionSource SaveReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task SaveCompanyAsync(
            string filePath, string tempDirectory, string? password = null, CancellationToken cancellationToken = default)
        {
            if (HoldNextSave)
            {
                HoldNextSave = false;
                SaveReached.TrySetResult();
                await ReleaseSave.Task;
            }

            await base.SaveCompanyAsync(filePath, tempDirectory, password, cancellationToken);
        }
    }

    #endregion

    #region Open Failure Tests

    private sealed class CountingErrorLogger : IErrorLogger
    {
        public int ErrorCount { get; private set; }
        public void LogError(Exception exception, ErrorCategory category, string? context = null, string callerFile = "", int callerLine = 0, string callerMember = "") => ErrorCount++;
        public void LogError(string message, ErrorCategory category, string? context = null, string? code = null, string callerFile = "", int callerLine = 0, string callerMember = "") => ErrorCount++;
        public void LogWarning(string message, string? context = null, ErrorCategory category = ErrorCategory.Unknown, string? code = null, string callerFile = "", int callerLine = 0, string callerMember = "") { }
        public void LogInfo(string message) { }
        public void LogDebug(string message) { }
        public IReadOnlyList<ErrorLogEntry> GetRecentErrors(int count = 50) => [];
        public event EventHandler<ErrorLogEntry>? ErrorLogged { add { } remove { } }
    }

    // The app asks the user to update instead, so an older copy opening a newer file is not a fault to report.
    [Fact]
    public async Task Open_FileFromANewerVersion_IsNotLoggedAsAnError()
    {
        var logger = new CountingErrorLogger();
        var footerService = new FooterService();
        using var manager = new CompanyManager(
            new FileService(new CompressionService(), footerService),
            new GlobalSettingsService(new MockPlatformService()),
            footerService,
            logger);
        var path = Path.Combine(Path.GetTempPath(), $"argo-cm-{Guid.NewGuid():N}.argo");
        try
        {
            await using (var stream = File.Create(path))
            {
                await stream.WriteAsync("not readable by this build"u8.ToArray());
                await footerService.WriteFooterAsync(stream, new FileFooter
                {
                    Version = "99.0.0",
                    FormatVersion = FileFormatConstants.FormatVersion + 1,
                    CompanyName = "From The Future"
                });
            }

            await Assert.ThrowsAsync<CompanyFileTooNewException>(() => manager.OpenCompanyAsync(path));
            Assert.Equal(0, logger.ErrorCount);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    #endregion

    #region Mock Classes

    private class MockPlatformService : IPlatformService
    {
        private readonly string _appDataPath = TestTempFolder.New("ArgoBooks_Test_");

        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => _appDataPath;
        public string GetCachePath() => Path.GetTempPath();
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

    #endregion
}
