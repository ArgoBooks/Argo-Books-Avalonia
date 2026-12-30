using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Service for managing global settings.
/// </summary>
public class GlobalSettingsService : IGlobalSettingsService
{
    private const string GlobalSettingsFileName = "settings.json";

    private readonly IPlatformService _platformService;
    private readonly IErrorLogger? _errorLogger;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    /// <summary>The licence as this copy last read or wrote it, to tell its own changes from another open copy's.</summary>
    private (string? Data, string? Salt, string? Iv) _licenceOnDisk;

    /// <summary>Companies this copy opened or took off the recent list since it last read or wrote the file.</summary>
    private readonly List<string> _openedSinceRead = [];
    private readonly List<string> _removedSinceRead = [];
    private bool _recentClearedSinceRead;

    /// <summary>The backup settings as this copy last read or wrote them.</summary>
    private string _backupsOnDisk = string.Empty;

    /// <summary>The usage data choice as this copy last read or wrote it.</summary>
    private bool _sendUsageDataOnDisk = true;

    /// <summary>
    /// Initializes a new instance of the GlobalSettingsService.
    /// </summary>
    /// <param name="errorLogger">Optional logger for best-effort save failures.</param>
    public GlobalSettingsService(IErrorLogger? errorLogger = null)
        : this(PlatformServiceFactory.GetPlatformService(), errorLogger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the GlobalSettingsService with a specific platform service.
    /// </summary>
    /// <param name="platformService">Platform service for file paths.</param>
    /// <param name="errorLogger">Optional logger for best-effort save failures.</param>
    public GlobalSettingsService(IPlatformService platformService, IErrorLogger? errorLogger = null)
    {
        _platformService = platformService ?? throw new ArgumentNullException(nameof(platformService));
        _errorLogger = errorLogger;

        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };
    }

    public GlobalSettings GlobalSettings { get; private set; } = new();

    /// <summary>
    /// Whether this install had no settings file when it loaded, i.e. it has never run before.
    /// A file that fails to parse does not count: those settings are someone's, just unreadable.
    /// </summary>
    public bool IsFirstRun { get; private set; }

    /// <summary>Set when the settings file exists but could not be read, so saving would replace settings this copy never saw with defaults.</summary>
    private bool _couldNotRead;

    public Task LoadGlobalSettingsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LoadGlobalSettings();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Synchronously loads global settings from disk. Intended for use on the UI thread
    /// during startup, where the sidebar/theme/language read settings before the first
    /// window is shown. The settings file is small, so a sync read avoids the thread-pool
    /// marshaling overhead of sync-over-async.
    /// </summary>
    public void LoadGlobalSettings()
    {
        var settingsPath = GetGlobalSettingsPath();
        _couldNotRead = false;

        IsFirstRun = HasNoSettingsFile(settingsPath);
        if (IsFirstRun)
        {
            GlobalSettings = new GlobalSettings();
            RememberWhatIsOnDisk();
            MoveUtcDefaultToComputerTimeZone(GlobalSettings.Ui);
            return;
        }

        try
        {
            var bytes = ReadSettingsFile(settingsPath);
            var settings = JsonSerializer.Deserialize<GlobalSettings>(bytes, _jsonOptions);
            GlobalSettings = settings ?? new GlobalSettings();
        }
        catch (JsonException)
        {
            // Corrupted settings file, use defaults
            GlobalSettings = new GlobalSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _couldNotRead = true;
            // Unread settings cannot say whether the user turned usage data off, so this run sends none.
            GlobalSettings.SendUsageData = false;
            throw;
        }
        RememberWhatIsOnDisk();
        MoveUtcDefaultToComputerTimeZone(GlobalSettings.Ui);
    }

    /// <summary>Sets a "UTC" time zone nobody picked to the computer's own, since UTC shows stock adjustment times hours off.</summary>
    private static void MoveUtcDefaultToComputerTimeZone(UiSettings ui)
    {
        if (ui.TimeZoneDefaultMoved)
            return;
        if (ui.TimeZone == "UTC")
            ui.TimeZone = TimeZoneInfo.Local.Id;
        ui.TimeZoneDefaultMoved = true;
    }

    /// <summary>Whether there is no settings file, waiting while another open copy of the app is swapping its new one in.</summary>
    private static bool HasNoSettingsFile(string settingsPath)
    {
        for (var attempt = 1; attempt < ReadAttempts; attempt++)
        {
            if (File.Exists(settingsPath) || !AnotherCopyIsSaving(settingsPath))
                return !File.Exists(settingsPath);
            Thread.Sleep(50 * attempt);
        }
        return !File.Exists(settingsPath);
    }

    private static bool AnotherCopyIsSaving(string settingsPath)
    {
        var directory = Path.GetDirectoryName(settingsPath);
        var prefix = Path.GetFileName(settingsPath) + ".";
        return Directory.Exists(directory) && Directory.EnumerateFiles(directory)
            .Select(Path.GetFileName)
            .Any(f => f!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Reads the file, retrying while a virus scanner holds it or another open copy of the app is swapping it.</summary>
    private static byte[] ReadSettingsFile(string settingsPath)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(settingsPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < ReadAttempts)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }

    private const int ReadAttempts = 4;

    public async Task SaveGlobalSettingsAsync(CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            if (_couldNotRead)
            {
                _errorLogger?.LogWarning("Settings were not saved because the settings file could not be read at launch", "Settings");
                return;
            }

            var settingsPath = GetGlobalSettingsPath();
            var directory = Path.GetDirectoryName(settingsPath);

            if (!string.IsNullOrEmpty(directory))
            {
                _platformService.EnsureDirectoryExists(directory);
            }

            KeepChangesFromAnotherCopy(settingsPath);

            // Write atomically: write to temp, then move. A crash mid-write would otherwise leave a truncated settings.json and lose recent companies, theme, and language on next launch.
            var tempPath = AtomicFile.TempPathFor(settingsPath);
            var replacing = File.Exists(settingsPath);
            try
            {
                await using (var fileStream = new FileStream(
                    tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await JsonSerializer.SerializeAsync(
                        fileStream,
                        GlobalSettings,
                        _jsonOptions,
                        cancellationToken);
                }
                await AtomicFile.ReplaceAsync(tempPath, settingsPath, overwrite: true, cancellationToken);
                RememberWhatIsOnDisk();
            }
            catch (Exception ex)
            {
                AtomicFile.TryDeleteTemp(tempPath, settingsPath, replacing);

                // Only transient filesystem interference is treated as best-effort.
                if (ex is not IOException and not UnauthorizedAccessException)
                    throw;

                // The next save reattempts with the latest in-memory settings.
                _errorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to save global settings");
            }
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private void RememberWhatIsOnDisk()
    {
        _licenceOnDisk = LicenceOf(GlobalSettings);
        _openedSinceRead.Clear();
        _removedSinceRead.Clear();
        _recentClearedSinceRead = false;
        _backupsOnDisk = BackupsOf(GlobalSettings);
        _sendUsageDataOnDisk = GlobalSettings.SendUsageData;
    }

    /// <summary>Takes in what another open copy saved since this one read the file, so this copy's older licence, recent list, backup settings and usage data choice do not overwrite it.</summary>
    private void KeepChangesFromAnotherCopy(string settingsPath)
    {
        GlobalSettings? onDisk;
        try
        {
            if (!File.Exists(settingsPath))
                return;
            onDisk = JsonSerializer.Deserialize<GlobalSettings>(File.ReadAllBytes(settingsPath), _jsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }
        if (onDisk == null)
            return;

        if (LicenceOf(GlobalSettings) == _licenceOnDisk && onDisk.License != null)
        {
            GlobalSettings.License.LicenseData = onDisk.License.LicenseData;
            GlobalSettings.License.Salt = onDisk.License.Salt;
            GlobalSettings.License.Iv = onDisk.License.Iv;
        }

        if (onDisk.Backups != null && BackupsOf(GlobalSettings) == _backupsOnDisk)
        {
            var backups = GlobalSettings.Backups;
            backups.Enabled = onDisk.Backups.Enabled;
            backups.Frequency = onDisk.Backups.Frequency;
            backups.CopiesToKeep = onDisk.Backups.CopiesToKeep;
            backups.BeforeImports = onDisk.Backups.BeforeImports;
            backups.Folder = onDisk.Backups.Folder;
        }

        if (GlobalSettings.SendUsageData == _sendUsageDataOnDisk)
            GlobalSettings.SendUsageData = onDisk.SendUsageData;

        if (onDisk.RecentCompanies != null)
            MergeRecentCompanies(onDisk.RecentCompanies);
    }

    /// <summary>
    /// Puts the companies this copy opened since it last read the file first, then the list as the
    /// file has it, leaving out any this copy took off the list.
    /// </summary>
    private void MergeRecentCompanies(List<string> onDisk)
    {
        var comparer = _platformService.PathComparer;
        var mine = GlobalSettings.RecentCompanies;

        var merged = new List<string>();
        List<string> fromDisk = _recentClearedSinceRead ? [] : onDisk;
        foreach (var path in mine.Where(p => _openedSinceRead.Contains(p, comparer)).Concat(fromDisk))
        {
            if (!merged.Contains(path, comparer) && !_removedSinceRead.Contains(path, comparer))
                merged.Add(path);
        }

        var maxRecent = _platformService.MaxRecentCompanies;
        if (merged.Count > maxRecent)
            merged.RemoveRange(maxRecent, merged.Count - maxRecent);

        // A new list rather than an edit, so code reading the old one meanwhile is not disturbed.
        if (!merged.SequenceEqual(mine, comparer))
            GlobalSettings.RecentCompanies = merged;
    }

    private static (string?, string?, string?) LicenceOf(GlobalSettings settings) =>
        (settings.License.LicenseData, settings.License.Salt, settings.License.Iv);

    private string BackupsOf(GlobalSettings settings) =>
        JsonSerializer.Serialize(settings.Backups, _jsonOptions);

    /// <summary>Moves a company's dashboard layout and chart choices to its new path after a rename, and copies them after a Save As, which keeps the old file.</summary>
    public void CarryCompanySettings(string oldPath, string newPath, bool keepOld)
    {
        if (oldPath == newPath)
            return;
        Carry(GlobalSettings.Ui.CompanyDashboardLayouts, oldPath, newPath, keepOld);
        Carry(GlobalSettings.Ui.CompanyChartSettings, oldPath, newPath, keepOld);
    }

    private static void Carry<T>(Dictionary<string, T> byPath, string oldPath, string newPath, bool keepOld)
    {
        if (!byPath.TryGetValue(oldPath, out var value))
            return;
        byPath[newPath] = value;
        if (!keepOld)
            byPath.Remove(oldPath);
    }

    /// <inheritdoc cref="IGlobalSettingsService.AddRecentCompany"/>
    public void AddRecentCompany(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        // Don't add sample company to recent list
        var samplePath = SampleCompanyService.GetSampleCompanyPath();
        if (string.Equals(filePath, samplePath, StringComparison.OrdinalIgnoreCase))
            return;

        var normalizedPath = _platformService.NormalizePath(filePath);
        var recentCompanies = GlobalSettings.RecentCompanies;

        // Remove existing entry if present (using platform-appropriate comparison)
        var existingIndex = recentCompanies.FindIndex(p =>
            _platformService.PathComparer.Equals(p, normalizedPath));
        if (existingIndex >= 0)
        {
            recentCompanies.RemoveAt(existingIndex);
        }

        // Add to the beginning
        recentCompanies.Insert(0, normalizedPath);
        _openedSinceRead.Add(normalizedPath);
        _removedSinceRead.RemoveAll(p => _platformService.PathComparer.Equals(p, normalizedPath));

        // Trim to max size
        var maxRecent = _platformService.MaxRecentCompanies;
        while (recentCompanies.Count > maxRecent)
        {
            recentCompanies.RemoveAt(recentCompanies.Count - 1);
        }
    }

    /// <inheritdoc cref="IGlobalSettingsService.RemoveRecentCompany"/>
    public void RemoveRecentCompany(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        var normalizedPath = _platformService.NormalizePath(filePath);
        var recentCompanies = GlobalSettings.RecentCompanies;

        // Remove using platform-appropriate comparison
        var existingIndex = recentCompanies.FindIndex(p =>
            _platformService.PathComparer.Equals(p, normalizedPath));
        if (existingIndex >= 0)
        {
            recentCompanies.RemoveAt(existingIndex);
        }
        _removedSinceRead.Add(normalizedPath);
        _openedSinceRead.RemoveAll(p => _platformService.PathComparer.Equals(p, normalizedPath));
    }

    /// <summary>Empties the recent list, including companies another open copy added to it.</summary>
    public void ClearRecentCompanies()
    {
        GlobalSettings.RecentCompanies.Clear();
        _openedSinceRead.Clear();
        _removedSinceRead.Clear();
        _recentClearedSinceRead = true;
    }

    /// <summary>
    /// Gets all recent company paths that still exist.
    /// </summary>
    /// <returns>List of valid recent company paths.</returns>
    public IReadOnlyList<string> GetValidRecentCompanies() => GetValidRecentCompanies(GlobalSettings.RecentCompanies);

    /// <summary>
    /// The same filtering over a list the caller passes in: a copy taken on the UI thread, which
    /// edits the real list, lets the file checks run on another thread.
    /// </summary>
    public IReadOnlyList<string> GetValidRecentCompanies(IReadOnlyList<string> recentCompanies)
    {
        // Get sample company path to filter it out
        var samplePath = SampleCompanyService.GetSampleCompanyPath();

        if (!_platformService.SupportsFileSystem)
        {
            // Browser platform - return all without file existence check, but exclude sample company
            return recentCompanies
                .Where(p => !string.Equals(p, samplePath, StringComparison.OrdinalIgnoreCase))
                .ToList()
                .AsReadOnly();
        }

        // Filter to existing files, exclude sample company, and deduplicate using platform-appropriate comparison
        // (handles case-insensitive duplicates on Windows)
        return recentCompanies
            .Where(p => File.Exists(p) && !string.Equals(p, samplePath, StringComparison.OrdinalIgnoreCase))
            .Distinct(_platformService.PathComparer)
            .ToList()
            .AsReadOnly();
    }

    private string GetGlobalSettingsPath()
    {
        return _platformService.CombinePaths(_platformService.GetAppDataPath(), GlobalSettingsFileName);
    }

    #region IGlobalSettingsService Implementation

    /// <inheritdoc />
    GlobalSettings IGlobalSettingsService.GetSettings() => GlobalSettings;

    /// <inheritdoc />
    void IGlobalSettingsService.SaveSettings(GlobalSettings settings)
    {
        GlobalSettings = settings ?? throw new ArgumentNullException(nameof(settings));
        _ = SaveGlobalSettingsAsync();
    }

    /// <inheritdoc />
    async Task<GlobalSettings> IGlobalSettingsService.LoadAsync()
    {
        await LoadGlobalSettingsAsync();
        return GlobalSettings;
    }

    /// <inheritdoc />
    Task IGlobalSettingsService.SaveAsync(GlobalSettings settings)
    {
        GlobalSettings = settings ?? throw new ArgumentNullException(nameof(settings));
        return SaveGlobalSettingsAsync();
    }

    /// <inheritdoc />
    IReadOnlyList<string> IGlobalSettingsService.GetRecentCompanies() => GetValidRecentCompanies();

    #endregion
}
