using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Dashboard;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the GlobalSettingsService class.
/// </summary>
public class GlobalSettingsServiceTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly MockPlatformService _platformService;
    private readonly GlobalSettingsService _settingsService;

    public GlobalSettingsServiceTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"GlobalSettingsTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDirectory);
        _platformService = new MockPlatformService(_testDirectory);
        _settingsService = new GlobalSettingsService(_platformService);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            try
            {
                Directory.Delete(_testDirectory, recursive: true);
            }
            catch
            {
                // Ignore cleanup errors
            }
        }
    }

    #region Two Open Copies

    // Two copies of the app can be open at once, and each writes its whole settings file.
    [Fact]
    public async Task Save_KeepsALicenceAnotherOpenCopyActivated()
    {
        var first = new GlobalSettingsService(_platformService);
        var second = new GlobalSettingsService(_platformService);
        first.LoadGlobalSettings();
        second.LoadGlobalSettings();

        SetLicence(first, "premium");
        await first.SaveGlobalSettingsAsync();
        second.GlobalSettings.Ui.Theme = "Light";
        await second.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();
        Assert.Equal(("premium", "premium-salt", "premium-iv"), Licence(reopened));
        Assert.Equal("Light", reopened.GlobalSettings.Ui.Theme);
    }

    [Fact]
    public async Task Save_KeepsTheLicenceThisCopyEntered()
    {
        var first = new GlobalSettingsService(_platformService);
        var second = new GlobalSettingsService(_platformService);
        first.LoadGlobalSettings();
        second.LoadGlobalSettings();

        SetLicence(first, "older");
        await first.SaveGlobalSettingsAsync();
        SetLicence(second, "newer");
        await second.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();
        Assert.Equal(("newer", "newer-salt", "newer-iv"), Licence(reopened));
    }

    [Fact]
    public async Task Save_KeepsCompaniesAnotherOpenCopyOpened()
    {
        var first = new GlobalSettingsService(_platformService);
        var second = new GlobalSettingsService(_platformService);
        first.LoadGlobalSettings();
        second.LoadGlobalSettings();
        var older = Path.Combine(_testDirectory, "Older.argo");
        var fromFirst = Path.Combine(_testDirectory, "First.argo");
        var fromSecond = Path.Combine(_testDirectory, "Second.argo");

        first.AddRecentCompany(older);
        await first.SaveGlobalSettingsAsync();
        second.LoadGlobalSettings();
        first.AddRecentCompany(fromFirst);
        await first.SaveGlobalSettingsAsync();
        second.RemoveRecentCompany(older);
        second.AddRecentCompany(fromSecond);
        await second.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();
        Assert.Equal(
            [_platformService.NormalizePath(fromSecond), _platformService.NormalizePath(fromFirst)],
            reopened.GlobalSettings.RecentCompanies);
    }

    [Fact]
    public async Task Save_KeepsACompanyAnotherOpenCopyRemovedOffTheList()
    {
        var first = new GlobalSettingsService(_platformService);
        var kept = Path.Combine(_testDirectory, "Kept.argo");
        var removed = Path.Combine(_testDirectory, "Removed.argo");
        first.LoadGlobalSettings();
        first.AddRecentCompany(removed);
        first.AddRecentCompany(kept);
        await first.SaveGlobalSettingsAsync();
        var second = new GlobalSettingsService(_platformService);
        second.LoadGlobalSettings();

        second.RemoveRecentCompany(removed);
        await second.SaveGlobalSettingsAsync();
        first.GlobalSettings.Ui.Theme = "Light";
        await first.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();
        Assert.Equal([_platformService.NormalizePath(kept)], reopened.GlobalSettings.RecentCompanies);
    }

    [Fact]
    public async Task Save_KeepsTheRecentListAnotherOpenCopyCleared()
    {
        var first = new GlobalSettingsService(_platformService);
        first.LoadGlobalSettings();
        first.AddRecentCompany(Path.Combine(_testDirectory, "Company.argo"));
        await first.SaveGlobalSettingsAsync();
        var second = new GlobalSettingsService(_platformService);
        second.LoadGlobalSettings();

        second.ClearRecentCompanies();
        await second.SaveGlobalSettingsAsync();
        first.GlobalSettings.Ui.Theme = "Light";
        await first.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();
        Assert.Empty(reopened.GlobalSettings.RecentCompanies);
    }

    [Fact]
    public async Task Save_KeepsBackupSettingsAnotherOpenCopyChanged()
    {
        var first = new GlobalSettingsService(_platformService);
        var second = new GlobalSettingsService(_platformService);
        first.LoadGlobalSettings();
        second.LoadGlobalSettings();

        first.GlobalSettings.Backups.Enabled = true;
        first.GlobalSettings.Backups.CopiesToKeep = 10;
        await first.SaveGlobalSettingsAsync();
        second.GlobalSettings.Ui.Theme = "Light";
        await second.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();
        Assert.True(reopened.GlobalSettings.Backups.Enabled);
        Assert.Equal(10, reopened.GlobalSettings.Backups.CopiesToKeep);
        Assert.Equal("Light", reopened.GlobalSettings.Ui.Theme);
    }

    [Fact]
    public async Task ASettingsFileLockedAtLaunch_IsNeverSavedOver()
    {
        var settingsPath = await SaveThemeAsync("Light");
        var service = new GlobalSettingsService(_platformService);
        using (new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(service.LoadGlobalSettings);

        await service.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();
        Assert.Equal("Light", reopened.GlobalSettings.Ui.Theme);
    }

    [Fact]
    public async Task ASettingsFileLockedForAMoment_IsReadOnceItIsFree()
    {
        var settingsPath = await SaveThemeAsync("Light");
        var service = new GlobalSettingsService(_platformService);
        var scanner = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.None);
        _ = Task.Delay(20).ContinueWith(_ => scanner.Dispose());

        service.LoadGlobalSettings();

        Assert.Equal("Light", service.GlobalSettings.Ui.Theme);
    }

    [Fact]
    public async Task ASettingsFileAnotherCopyIsSwappingIn_IsWaitedFor()
    {
        var settingsPath = await SaveThemeAsync("Light");
        var otherCopysFile = $"{settingsPath}.99999.tmp";
        File.Move(settingsPath, otherCopysFile);
        _ = Task.Delay(20).ContinueWith(_ => File.Move(otherCopysFile, settingsPath));

        var service = new GlobalSettingsService(_platformService);
        service.LoadGlobalSettings();

        Assert.False(service.IsFirstRun);
        Assert.Equal("Light", service.GlobalSettings.Ui.Theme);
    }

    private async Task<string> SaveThemeAsync(string theme)
    {
        var writer = new GlobalSettingsService(_platformService);
        writer.GlobalSettings.Ui.Theme = theme;
        await writer.SaveGlobalSettingsAsync();
        return Path.Combine(_testDirectory, "settings.json");
    }

    private static void SetLicence(GlobalSettingsService service, string data)
    {
        service.GlobalSettings.License.LicenseData = data;
        service.GlobalSettings.License.Salt = $"{data}-salt";
        service.GlobalSettings.License.Iv = $"{data}-iv";
    }

    private static (string?, string?, string?) Licence(GlobalSettingsService service) =>
        (service.GlobalSettings.License.LicenseData, service.GlobalSettings.License.Salt, service.GlobalSettings.License.Iv);

    #endregion

    #region Company Path Moves

    // The dashboard layout and chart choices are kept under the company file's path.
    [Fact]
    public void RenamingACompany_MovesItsDashboardAndCharts()
    {
        var ui = _settingsService.GlobalSettings.Ui;
        var layout = DashboardLayout.CreateDefault();
        var charts = new CompanyChartPreferences { ChartType = "Area" };
        ui.CompanyDashboardLayouts["C:/Books/Old.argo"] = layout;
        ui.CompanyChartSettings["C:/Books/Old.argo"] = charts;

        _settingsService.CarryCompanySettings("C:/Books/Old.argo", "C:/Books/New.argo", keepOld: false);

        Assert.Same(layout, ui.CompanyDashboardLayouts["C:/Books/New.argo"]);
        Assert.Same(charts, ui.CompanyChartSettings["C:/Books/New.argo"]);
        Assert.False(ui.CompanyDashboardLayouts.ContainsKey("C:/Books/Old.argo"));
        Assert.False(ui.CompanyChartSettings.ContainsKey("C:/Books/Old.argo"));
    }

    [Fact]
    public void SaveAs_GivesTheCopyTheSameDashboardAndCharts()
    {
        var ui = _settingsService.GlobalSettings.Ui;
        ui.CompanyDashboardLayouts["C:/Books/Old.argo"] = DashboardLayout.CreateDefault();
        ui.CompanyChartSettings["C:/Books/Old.argo"] = new CompanyChartPreferences { ChartType = "Area" };

        _settingsService.CarryCompanySettings("C:/Books/Old.argo", "C:/Books/Copy.argo", keepOld: true);

        Assert.Equal("Area", ui.CompanyChartSettings["C:/Books/Copy.argo"].ChartType);
        Assert.True(ui.CompanyDashboardLayouts.ContainsKey("C:/Books/Copy.argo"));
        Assert.True(ui.CompanyChartSettings.ContainsKey("C:/Books/Old.argo"));
        Assert.True(ui.CompanyDashboardLayouts.ContainsKey("C:/Books/Old.argo"));
    }

    #endregion

    #region Time Zone

    [Fact]
    public void ANewInstall_ShowsTimesInTheComputersTimeZone()
    {
        _settingsService.LoadGlobalSettings();

        Assert.Equal(TimeZoneInfo.Local.Id, _settingsService.GlobalSettings.Ui.TimeZone);
    }

    [Fact]
    public async Task SettingsHoldingTheUtcDefault_MoveToTheComputersTimeZone()
    {
        await File.WriteAllTextAsync(Path.Combine(_testDirectory, "settings.json"), """{ "ui": { "timeZone": "UTC" } }""");

        _settingsService.LoadGlobalSettings();

        Assert.Equal(TimeZoneInfo.Local.Id, _settingsService.GlobalSettings.Ui.TimeZone);
    }

    [Fact]
    public async Task UtcPickedAfterTheMove_IsKept()
    {
        _settingsService.LoadGlobalSettings();
        _settingsService.GlobalSettings.Ui.TimeZone = "UTC";
        await _settingsService.SaveGlobalSettingsAsync();

        var reopened = new GlobalSettingsService(_platformService);
        reopened.LoadGlobalSettings();

        Assert.Equal("UTC", reopened.GlobalSettings.Ui.TimeZone);
    }

    #endregion

    #region LoadAsync Tests

    [Fact]
    public async Task LoadAsync_WhenNoFileExists_ReturnsDefaultSettings()
    {
        IGlobalSettingsService globalService = _settingsService;

        var settings = await globalService.LoadAsync();

        Assert.NotNull(settings);
        Assert.Empty(settings.RecentCompanies);
    }

    [Fact]
    public async Task LoadAsync_WhenFileExists_ReturnsPersistedSettings()
    {
        // Arrange: save settings first
        var original = new GlobalSettings();
        original.RecentCompanies.Add("/path/to/company.argo");
        original.Ui.Theme = "Light";

        IGlobalSettingsService globalService = _settingsService;
        await globalService.SaveAsync(original);

        // Act: create a new service instance and load
        var newService = new GlobalSettingsService(_platformService);
        IGlobalSettingsService newGlobalService = newService;
        var loaded = await newGlobalService.LoadAsync();

        Assert.NotNull(loaded);
        Assert.Single(loaded.RecentCompanies);
        Assert.Equal("/path/to/company.argo", loaded.RecentCompanies[0]);
        Assert.Equal("Light", loaded.Ui.Theme);
    }

    [Fact]
    public async Task LoadAsync_WithCorruptedFile_ReturnsDefaultSettings()
    {
        // Arrange: write invalid JSON to the settings file
        var settingsPath = Path.Combine(_testDirectory, "settings.json");
        await File.WriteAllTextAsync(settingsPath, "{ this is not valid json }}}");

        IGlobalSettingsService globalService = _settingsService;
        var settings = await globalService.LoadAsync();

        Assert.NotNull(settings);
        Assert.Empty(settings.RecentCompanies);
    }

    // IsFirstRun is what decides whether the machine's own language is adopted, so it has to mean
    // "this install has never run", not "the settings didn't load".
    [Fact]
    public void IsFirstRun_WithNoSettingsFile_IsTrue()
    {
        _settingsService.LoadGlobalSettings();

        Assert.True(_settingsService.IsFirstRun);
    }

    [Fact]
    public async Task IsFirstRun_AfterSettingsHaveBeenSavedOnce_IsFalse()
    {
        IGlobalSettingsService globalService = _settingsService;
        await globalService.SaveAsync(new GlobalSettings());

        _settingsService.LoadGlobalSettings();

        Assert.False(_settingsService.IsFirstRun);
    }

    [Fact]
    public async Task IsFirstRun_WithACorruptedFile_IsFalse()
    {
        var settingsPath = Path.Combine(_testDirectory, "settings.json");
        await File.WriteAllTextAsync(settingsPath, "{ this is not valid json }}}");

        _settingsService.LoadGlobalSettings();

        Assert.False(_settingsService.IsFirstRun);
    }

    #endregion

    #region SaveAsync Tests

    [Fact]
    public async Task SaveAsync_PersistsSettingsToDisk()
    {
        var settings = new GlobalSettings();
        settings.Ui.Theme = "Light";
        settings.RecentCompanies.Add("/test/path.argo");

        IGlobalSettingsService globalService = _settingsService;
        await globalService.SaveAsync(settings);

        // Verify file was created
        var settingsPath = Path.Combine(_testDirectory, "settings.json");
        Assert.True(File.Exists(settingsPath));

        // Verify content
        var json = await File.ReadAllTextAsync(settingsPath);
        Assert.Contains("Light", json);
    }

    [Fact]
    public async Task SaveAsync_NullSettings_ThrowsArgumentNullException()
    {
        IGlobalSettingsService globalService = _settingsService;

        await Assert.ThrowsAsync<ArgumentNullException>(() => globalService.SaveAsync(null!));
    }

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTrip_RestoresSettings()
    {
        var original = new GlobalSettings();
        original.Ui.Theme = "Dark";
        original.Ui.AccentColor = "Red";

        IGlobalSettingsService globalService = _settingsService;
        await globalService.SaveAsync(original);

        var newService = new GlobalSettingsService(_platformService);
        IGlobalSettingsService newGlobalService = newService;
        var loaded = await newGlobalService.LoadAsync();

        Assert.Equal("Dark", loaded.Ui.Theme);
        Assert.Equal("Red", loaded.Ui.AccentColor);
    }

    [Fact]
    public async Task SaveGlobalSettingsAsync_WhenCancelled_Propagates()
    {
        // The best-effort save handler swallows transient filesystem errors, but a
        // cancellation must still surface rather than being silently swallowed.
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _settingsService.SaveGlobalSettingsAsync(cts.Token));
    }

    #endregion

    #region AddRecentCompany Tests

    [Fact]
    public void AddRecentCompany_AddsToFront()
    {
        _settingsService.AddRecentCompany("/path/first.argo");
        _settingsService.AddRecentCompany("/path/second.argo");

        var settings = _settingsService.GlobalSettings;

        Assert.Equal(2, settings.RecentCompanies.Count);
        Assert.Equal("/path/second.argo", settings.RecentCompanies[0]);
        Assert.Equal("/path/first.argo", settings.RecentCompanies[1]);
    }

    [Fact]
    public void AddRecentCompany_PreventsDuplicates_MovesToFront()
    {
        _settingsService.AddRecentCompany("/path/first.argo");
        _settingsService.AddRecentCompany("/path/second.argo");
        _settingsService.AddRecentCompany("/path/first.argo");

        var settings = _settingsService.GlobalSettings;

        Assert.Equal(2, settings.RecentCompanies.Count);
        Assert.Equal("/path/first.argo", settings.RecentCompanies[0]);
        Assert.Equal("/path/second.argo", settings.RecentCompanies[1]);
    }

    [Fact]
    public void AddRecentCompany_TrimsToMaxSize()
    {
        // MockPlatformService.MaxRecentCompanies is 10
        for (var i = 0; i < 15; i++)
        {
            _settingsService.AddRecentCompany($"/path/company{i}.argo");
        }

        var settings = _settingsService.GlobalSettings;

        Assert.Equal(_platformService.MaxRecentCompanies, settings.RecentCompanies.Count);
    }

    [Fact]
    public void AddRecentCompany_EmptyPath_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => _settingsService.AddRecentCompany(string.Empty));
    }

    #endregion

    #region RemoveRecentCompany Tests

    [Fact]
    public void RemoveRecentCompany_RemovesByPath()
    {
        _settingsService.AddRecentCompany("/path/first.argo");
        _settingsService.AddRecentCompany("/path/second.argo");

        _settingsService.RemoveRecentCompany("/path/first.argo");

        var settings = _settingsService.GlobalSettings;

        Assert.Single(settings.RecentCompanies);
        Assert.Equal("/path/second.argo", settings.RecentCompanies[0]);
    }

    [Fact]
    public void RemoveRecentCompany_NonexistentPath_DoesNothing()
    {
        _settingsService.AddRecentCompany("/path/first.argo");

        _settingsService.RemoveRecentCompany("/path/nonexistent.argo");

        var settings = _settingsService.GlobalSettings;
        Assert.Single(settings.RecentCompanies);
    }

    [Fact]
    public void RemoveRecentCompany_EmptyPath_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => _settingsService.RemoveRecentCompany(string.Empty));
    }

    #endregion

    #region GetSettings Tests

    [Fact]
    public void GetSettings_ReturnsCurrentSettings()
    {
        IGlobalSettingsService globalService = _settingsService;

        var settings = globalService.GetSettings();

        Assert.NotNull(settings);
    }

    [Fact]
    public void GetSettings_AfterSaveSettings_ReturnsUpdatedSettings()
    {
        IGlobalSettingsService globalService = _settingsService;

        var newSettings = new GlobalSettings();
        newSettings.Ui.Theme = "Custom";
        globalService.SaveSettings(newSettings);

        var retrieved = globalService.GetSettings();

        Assert.NotNull(retrieved);
        Assert.Equal("Custom", retrieved.Ui.Theme);
    }

    #endregion

    #region Mock Classes

    private class MockPlatformService(string appDataPath) : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => appDataPath;
        public string GetCachePath() => Path.Combine(appDataPath, "cache");

        public void EnsureDirectoryExists(string path)
        {
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
        }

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
