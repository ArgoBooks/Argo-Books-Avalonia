using System.Runtime.InteropServices;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Central telemetry management service that coordinates all telemetry operations.
/// </summary>
public class TelemetryManager : ITelemetryManager
{
    /// <summary>
    /// How often the session sentinel is stamped. Also the tick that drives the periodic
    /// upload below, so it doubles as the granularity of a recovered session's duration.
    /// </summary>
    private const int HeartbeatIntervalSeconds = 60;

    /// <summary>
    /// Heartbeats between periodic uploads, i.e. one flush every 20 minutes.
    /// <para>
    /// Sized against the server's free-tier ceiling (RL_TELEMETRY_UPLOAD_FREE_MAX on the
    /// website, 30 per hour per device). Each run also flushes on start and on close, so
    /// the ceiling has to leave room for someone who restarts the app several times in an
    /// hour; a 429 is not retried and the events wait for a later flush. Quiet ticks are
    /// free because UploadPendingDataAsync returns without a request when nothing is pending.
    /// </para>
    /// </summary>
    private const int HeartbeatsPerUpload = 20;

    private readonly ITelemetryStorageService _storageService;
    private readonly ITelemetryUploadService _uploadService;
    private readonly IGeoLocationService _geoLocationService;
    private readonly IErrorLogger _errorLogger;
    private readonly IPlatformService _platformService;

    private readonly string _appVersion;
    private readonly string _platform;
    private readonly string _userAgent;

    /// <inheritdoc />
    public void NoteCurrentPage(string? pageName)
    {
        var now = DateTime.UtcNow;
        string? left;
        long activeOnPage;
        long wallOnPage;

        // Shares the activity lock: both are written from the UI thread and read at
        // session end, so a second lock would only add an ordering to get wrong.
        lock (_activityLock)
        {
            // The gap since the last input is split at the page boundary, or the first input on a page opened without a click credits it with earlier time.
            var sinceInput = now - _lastActivityUtc;
            if (sinceInput > TimeSpan.Zero && sinceInput <= IdleThreshold)
            {
                _activeTicks += sinceInput.Ticks;
                _lastActivityUtc = now;
            }

            left = _currentPage;
            // Active time is already idle-aware, so the difference across the visit is too. Deriving it rather than running a second timer means one idle rule, not two that can disagree.
            activeOnPage = ToSeconds(_activeTicks - _pageEnteredActiveTicks);
            wallOnPage = (long)(now - _pageEnteredUtc).TotalSeconds;

            _currentPage = string.IsNullOrWhiteSpace(pageName) ? null : pageName;
            _pageEnteredActiveTicks = _activeTicks;
            _pageEnteredUtc = now;
        }

        if (left != null)
        {
            _ = TrackPageViewAsync(left, activeOnPage, wallOnPage);
        }
    }

    /// <summary>
    /// Closes the page still open, so the last screen of a session is recorded like the rest.
    /// Without this the page someone quit from is the one page never measured, which is the
    /// one most worth seeing.
    /// </summary>
    private void FlushCurrentPage()
    {
        NoteCurrentPage(null);
    }

    /// <inheritdoc />
    public void MarkActivity()
    {
        var now = DateTime.UtcNow;

        lock (_activityLock)
        {
            if (!_isInitialized)
            {
                return;
            }

            // Credit the gap since the previous input, but only if it is short enough to have been someone reading the screen rather than someone who walked away.
            var gap = now - _lastActivityUtc;
            if (gap > TimeSpan.Zero && gap <= IdleThreshold)
            {
                _activeTicks += gap.Ticks;
            }

            _lastActivityUtc = now;
        }
    }

    /// <summary>Ticks to whole seconds, rounded once at the point of reporting.</summary>
    private static long ToSeconds(long ticks) => ticks / TimeSpan.TicksPerSecond;

    /// <summary>
    /// How long a gap between inputs before the user is treated as away. Long enough that
    /// reading a report on screen still counts, short enough that a window left open over
    /// lunch does not.
    /// </summary>
    private static readonly TimeSpan IdleThreshold = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly SemaphoreSlim _switchLock = new(1, 1);
    private volatile bool _enabled = true;
    private readonly object _activityLock = new();
    private DateTime _lastActivityUtc;
    private string? _currentPage;
    private long _pageEnteredActiveTicks;
    private DateTime _pageEnteredUtc;
    private long _activeTicks;
    private DateTime _sessionStartTime;
    private GeoLocationData? _cachedGeoLocation;
    private bool _isInitialized;

    private SessionSentinel? _sentinel;

    /// <summary>Set once this session's SessionEnd is on its way, so a second call is a no-op.</summary>
    private int _sessionEnded;

    // The page on screen when the session ended, which a resumed session goes on timing.
    private string? _pageAtSessionEnd;
    private Timer? _heartbeatTimer;
    private int _heartbeatTicks;
    private int _uploadInFlight;
    private long _peakManagedBytes;
    private long _peakWorkingSetBytes;

    // Company profiles already recorded this session, so reopening or re-saving a company does not record it again.
    private readonly HashSet<string> _reportedCompanyProfiles = [];
    private readonly Lock _profileGate = new();
    private readonly HashSet<string> _reportedCompanyScales = [];

    /// <summary>Reads the app's display language for each session start, since the settings that hold it live in the app project.</summary>
    public Func<string?>? LanguageProvider { get; set; }

    /// <summary>Whether usage data is collected. Set from the saved setting when the app starts, and changed afterwards only through <see cref="SetEnabledAsync"/>.</summary>
    public bool IsEnabled
    {
        get => _enabled;
        init => _enabled = value;
    }

    /// <summary>
    /// Initializes a new instance of the TelemetryManager.
    /// </summary>
    public TelemetryManager(
        ITelemetryStorageService storageService,
        ITelemetryUploadService uploadService,
        IGeoLocationService geoLocationService,
        IErrorLogger errorLogger,
        string? appVersion = null,
        IPlatformService? platformService = null)
    {
        _storageService = storageService;
        _uploadService = uploadService;
        _geoLocationService = geoLocationService;
        _errorLogger = errorLogger;
        _platformService = platformService ?? PlatformServiceFactory.GetPlatformService();

        _appVersion = appVersion ?? AppInfo.VersionNumber;
        _platform = TelemetryPlatform.Name;
        _userAgent = GetUserAgent();

        // Wire up error logger to report errors to telemetry
        if (_errorLogger is ErrorLogger errorLoggerImpl)
        {
            errorLoggerImpl.TelemetryManager = this;
        }
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_isInitialized)
            return;

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_isInitialized)
                return;

            // Off, a launch removes whatever an earlier run or another open copy of the app left behind instead of starting a session.
            if (!_enabled)
            {
                await DeleteStoredDataQuietlyAsync(cancellationToken);
                return;
            }

            _sessionStartTime = DateTime.UtcNow;
            _lastActivityUtc = _sessionStartTime;
            _activeTicks = 0;
            _currentPage = null;
            _isInitialized = true;

            try
            {
                // Prefetch geolocation in background
                _ = Task.Run(async () =>
                {
                    try
                    {
                        _cachedGeoLocation = await _geoLocationService.GetLocationAsync(cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        _errorLogger.LogDebug($"Failed to get geolocation: {ex.Message}");
                    }
                }, cancellationToken);

                // Close out any previous run that died without recording its own end.
                await RecoverUncleanSessionsAsync(cancellationToken);

                _sentinel = SessionSentinel.Begin(_platformService, _sessionStartTime, _appVersion, _errorLogger);

                // Record session start
                var sessionEvent = await CreateEventAsync<SessionEvent>(cancellationToken);
                sessionEvent.Action = SessionAction.SessionStart;
                sessionEvent.Language = LanguageProvider?.Invoke();
                await _storageService.RecordEventAsync(sessionEvent, cancellationToken);

                StartHeartbeat();
            }
            catch (Exception ex)
            {
                _errorLogger.LogError(ex, ErrorCategory.Unknown, "Failed to initialize telemetry");
            }
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task EndSessionAsync(CancellationToken cancellationToken = default)
    {
        if (!_isInitialized || !_enabled)
            return;

        // One session files one SessionEnd, because applying an update ends it before the installer and closing the window ends it too.
        if (Interlocked.Exchange(ref _sessionEnded, 1) != 0)
            return;

        // Stopped first so a heartbeat can't race the sentinel's removal below.
        StopHeartbeat();

        // Before lastPage is read below: this clears _currentPage, so the read has to happen
        // after, and the value it wants is captured here.
        string? finalPage;
        lock (_activityLock)
        {
            finalPage = _currentPage;
        }
        _pageAtSessionEnd = finalPage;
        FlushCurrentPage();

        try
        {
            var duration = (long)(DateTime.UtcNow - _sessionStartTime).TotalSeconds;

            long activeSeconds;
            lock (_activityLock)
            {
                activeSeconds = ToSeconds(_activeTicks);
            }

            // finalPage, not _currentPage: flushing the last page view cleared the latter.
            string? lastPage = finalPage;

            var sessionEvent = await CreateEventAsync<SessionEvent>(cancellationToken);
            sessionEvent.Action = SessionAction.SessionEnd;
            sessionEvent.DurationSeconds = duration;
            sessionEvent.ActiveSeconds = activeSeconds;
            sessionEvent.LastPage = lastPage;
            sessionEvent.Clean = true;
            SampleMemory();
            sessionEvent.PeakManagedMemoryMb = ToMegabytes(Interlocked.Read(ref _peakManagedBytes));
            sessionEvent.PeakWorkingSetMb = ToMegabytes(Interlocked.Read(ref _peakWorkingSetBytes));
            await _storageService.RecordEventAsync(sessionEvent, cancellationToken);

            // Only now is the session provably accounted for.
            _sentinel?.Complete();
            _sentinel = null;

            // Attempt to upload pending data on shutdown - must await to ensure upload completes before app closes
            await _uploadService.UploadPendingDataAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogError(ex, ErrorCategory.Unknown, "Failed to end telemetry session");
        }
        finally
        {
            // Releases the handle without deleting, so a shutdown that never got as far as
            // Complete() is reported as the unclean exit it was.
            _sentinel?.Dispose();
            _sentinel = null;
        }
    }

    /// <inheritdoc />
    public async Task ResumeSessionAsync(CancellationToken cancellationToken = default)
    {
        if (!_isInitialized || !_enabled || Interlocked.CompareExchange(ref _sessionEnded, 0, 1) != 1)
            return;

        _sessionStartTime = DateTime.UtcNow;
        lock (_activityLock)
        {
            _lastActivityUtc = _sessionStartTime;
            _activeTicks = 0;
        }
        NoteCurrentPage(_pageAtSessionEnd);

        try
        {
            _sentinel = SessionSentinel.Begin(_platformService, _sessionStartTime, _appVersion, _errorLogger);
            var sessionEvent = await CreateEventAsync<SessionEvent>(cancellationToken);
            sessionEvent.Action = SessionAction.SessionStart;
            sessionEvent.Language = LanguageProvider?.Invoke();
            await _storageService.RecordEventAsync(sessionEvent, cancellationToken);
            StartHeartbeat();
        }
        catch (Exception ex)
        {
            _errorLogger.LogError(ex, ErrorCategory.Unknown, "Failed to resume telemetry session");
        }
    }

    /// <summary>
    /// Turns sentinels left by runs that never shut down cleanly into the SessionEnd events
    /// those runs could not record for themselves.
    /// </summary>
    private async Task RecoverUncleanSessionsAsync(CancellationToken cancellationToken)
    {
        foreach (var orphan in SessionSentinel.CollectOrphans(_platformService, _errorLogger))
        {
            var sessionEvent = await CreateEventAsync<SessionEvent>(cancellationToken);
            sessionEvent.Timestamp = orphan.LastHeartbeatUtc;
            sessionEvent.Action = SessionAction.SessionEnd;
            sessionEvent.DurationSeconds = orphan.DurationSeconds;
            sessionEvent.ActiveSeconds = orphan.ActiveSeconds;
            sessionEvent.LastPage = orphan.LastPage;
            sessionEvent.IdleSeconds = orphan.IdleSeconds;
            sessionEvent.Clean = false;

            // The dead run may have been an older build, so attribute it to the version
            // that actually ran rather than the one doing the recovering.
            if (!string.IsNullOrEmpty(orphan.AppVersion))
            {
                sessionEvent.AppVersion = orphan.AppVersion;
            }

            await _storageService.RecordEventAsync(sessionEvent, cancellationToken);
        }
    }

    private void StartHeartbeat()
    {
        var period = TimeSpan.FromSeconds(HeartbeatIntervalSeconds);
        _heartbeatTimer = new Timer(OnHeartbeat, null, period, period);
    }

    private void StopHeartbeat()
    {
        var timer = Interlocked.Exchange(ref _heartbeatTimer, null);
        timer?.Dispose();
    }

    /// <summary>
    /// Records the session's high-water memory marks. PeakWorkingSet64 is Windows-only, so the
    /// peak is accumulated from samples rather than read from the OS.
    /// </summary>
    private void SampleMemory()
    {
        try
        {
            Raise(ref _peakManagedBytes, GC.GetTotalMemory(forceFullCollection: false));
            Raise(ref _peakWorkingSetBytes, Environment.WorkingSet);
        }
        catch
        {
            // Diagnostics only. A platform that refuses either reading reports nothing.
        }

        static void Raise(ref long peak, long sample)
        {
            long seen;
            while (sample > (seen = Interlocked.Read(ref peak))
                   && Interlocked.CompareExchange(ref peak, sample, seen) != seen)
            {
            }
        }
    }

    private static int? ToMegabytes(long bytes) =>
        bytes > 0 ? (int)(bytes / (1024 * 1024)) : null;

    /// <summary>
    /// Stamps the sentinel every tick, and every <see cref="HeartbeatsPerUpload"/> ticks
    /// also flushes pending events. The flush is what makes a session that never closes
    /// cleanly still worth something: without it, a user who force-quits and never reopens
    /// the app takes every event on their machine with them.
    /// </summary>
    private void OnHeartbeat(object? state)
    {
        try
        {
            string? page;
            long activeSeconds;
            DateTime lastInputUtc;
            lock (_activityLock)
            {
                page = _currentPage;
                activeSeconds = ToSeconds(_activeTicks);
                lastInputUtc = _lastActivityUtc;
            }
            _sentinel?.Heartbeat(DateTime.UtcNow, page, activeSeconds, lastInputUtc);
            SampleMemory();

            if (Interlocked.Increment(ref _heartbeatTicks) % HeartbeatsPerUpload != 0)
            {
                return;
            }

            // Skip rather than queue when a flush is still running. A slow or retrying
            // upload must not stack requests up behind it and burn the hourly allowance.
            if (!_enabled || Interlocked.CompareExchange(ref _uploadInFlight, 1, 0) != 0)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await _uploadService.UploadPendingDataAsync();
                }
                catch (Exception ex)
                {
                    _errorLogger.LogDebug($"Periodic telemetry upload failed: {ex.Message}");
                }
                finally
                {
                    Interlocked.Exchange(ref _uploadInFlight, 0);
                }
            });
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Telemetry heartbeat failed: {ex.Message}");
        }
    }

    /// <summary>Raised for every feature tracked, so the app can keep its own counts from the same calls.</summary>
    public event EventHandler<FeatureName>? FeatureTracked;

    /// <inheritdoc />
    public async Task TrackFeatureAsync(FeatureName featureName, string? context = null, long? durationMs = null, CancellationToken cancellationToken = default)
    {
        try
        {
            // Raised even with usage data off, since the Premium trial's own counts on this computer come from it.
            FeatureTracked?.Invoke(this, featureName);
            if (!_enabled)
                return;

            var featureEvent = await CreateEventAsync<FeatureUsageEvent>(cancellationToken);
            featureEvent.FeatureName = featureName;
            featureEvent.Context = context;
            featureEvent.DurationMs = durationMs;
            await _storageService.RecordEventAsync(featureEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Failed to track feature: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task TrackPageViewAsync(string pageName, long activeSeconds, long durationSeconds, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return;

        try
        {
            var pageEvent = await CreateEventAsync<PageViewEvent>(cancellationToken);
            pageEvent.PageName = pageName;
            pageEvent.ActiveSeconds = activeSeconds < 0 ? 0 : activeSeconds;
            pageEvent.DurationSeconds = durationSeconds < 0 ? 0 : durationSeconds;
            await _storageService.RecordEventAsync(pageEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Failed to track page view: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task TrackCompanyScaleAsync(CompanyScaleCounts counts, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return;

        try
        {
            // Keyed on the counts themselves rather than the company, so the row is written again only when the file has actually changed size. Repeated saves that add nothing record nothing.
            lock (_profileGate)
            {
                if (!_reportedCompanyScales.Add(counts.ToString()))
                {
                    return;
                }
            }

            var scaleEvent = await CreateEventAsync<CompanyScaleEvent>(cancellationToken);
            scaleEvent.Expenses = counts.Expenses;
            scaleEvent.Revenues = counts.Revenues;
            scaleEvent.Invoices = counts.Invoices;
            scaleEvent.Payments = counts.Payments;
            scaleEvent.Customers = counts.Customers;
            scaleEvent.Suppliers = counts.Suppliers;
            scaleEvent.Products = counts.Products;
            scaleEvent.Categories = counts.Categories;
            scaleEvent.Receipts = counts.Receipts;
            scaleEvent.Employees = counts.Employees;
            scaleEvent.BankLines = counts.BankLines;
            await _storageService.RecordEventAsync(scaleEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Failed to track company scale: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task TrackCompanyProfileAsync(
        string? companyName,
        string? businessType,
        string? industry,
        string? country,
        string? currency,
        string? language,
        CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return;

        try
        {
            // One row per company per session, because callers fire this from the company-opened path, which also runs on every save.
            var key = $"{companyName}|{country}|{currency}|{language}";
            lock (_profileGate)
            {
                if (!_reportedCompanyProfiles.Add(key))
                {
                    return;
                }
            }

            var profileEvent = await CreateEventAsync<CompanyProfileEvent>(cancellationToken);
            profileEvent.CompanyName = companyName;
            profileEvent.BusinessType = businessType;
            profileEvent.Industry = industry;
            profileEvent.Country = country;
            profileEvent.Currency = currency;
            profileEvent.Language = language;
            await _storageService.RecordEventAsync(profileEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Failed to track company profile: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task TrackStartupAsync(
        long? toMainMs,
        long? toFirstPaintMs,
        long? toServicesReadyMs,
        long? toShellViewModelMs,
        long? toViewModelsReadyMs,
        long? toWindowBuiltMs,
        long? toReadyMs,
        bool coldStart,
        CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return;

        try
        {
            var startupEvent = await CreateEventAsync<StartupEvent>(cancellationToken);
            startupEvent.ToMainMs = toMainMs;
            startupEvent.ToFirstPaintMs = toFirstPaintMs;
            startupEvent.ToReadyMs = toReadyMs;
            startupEvent.ToServicesReadyMs = toServicesReadyMs;
            startupEvent.ToShellViewModelMs = toShellViewModelMs;
            startupEvent.ToViewModelsReadyMs = toViewModelsReadyMs;
            startupEvent.ToWindowBuiltMs = toWindowBuiltMs;
            startupEvent.ColdStart = coldStart;
            await _storageService.RecordEventAsync(startupEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Failed to track startup timing: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task TrackExportAsync(ExportType exportType, long durationMs, long fileSize, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return;

        try
        {
            var exportEvent = await CreateEventAsync<ExportEvent>(cancellationToken);
            exportEvent.ExportType = exportType;
            exportEvent.DurationMs = durationMs;
            exportEvent.FileSize = fileSize;
            await _storageService.RecordEventAsync(exportEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Failed to track export: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task TrackApiCallAsync(ApiName apiName, long durationMs, bool success, string? model = null, int? tokensUsed = null, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return;

        try
        {
            var apiEvent = await CreateEventAsync<ApiUsageEvent>(cancellationToken);
            apiEvent.ApiName = apiName;
            apiEvent.DurationMs = durationMs;
            apiEvent.Success = success;
            apiEvent.Model = model;
            apiEvent.TokensUsed = tokensUsed;
            await _storageService.RecordEventAsync(apiEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _errorLogger.LogDebug($"Failed to track API call: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task TrackErrorAsync(ErrorLogEntry errorEntry, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return;

        try
        {
            var errorEvent = await CreateEventAsync<ErrorEvent>(cancellationToken);
            // Anything below Warning never reaches here (see ErrorLogger.AddEntry), so
            // the only values that travel are Warning and Error.
            errorEvent.Severity = errorEntry.Level == LogLevel.Warning ? LogLevel.Warning : LogLevel.Error;
            errorEvent.ErrorCode = errorEntry.ErrorCode ?? "Unknown";
            errorEvent.ErrorCategory = errorEntry.Category;
            errorEvent.Message = errorEntry.Message;
            errorEvent.SourceFile = errorEntry.SourceFile;
            errorEvent.LineNumber = errorEntry.LineNumber;
            errorEvent.MethodName = errorEntry.MethodName;
            errorEvent.Context = errorEntry.Context;
            await _storageService.RecordEventAsync(errorEvent, cancellationToken);
        }
        catch
        {
            // Don't log errors about error tracking to avoid infinite loops
        }
    }

    /// <inheritdoc />
    public async Task<TelemetryUploadResult> UploadPendingDataAsync(CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return new TelemetryUploadResult { Success = false, ErrorMessage = "Usage data is turned off" };

        return await _uploadService.UploadPendingDataAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task ClearAllDataAsync(CancellationToken cancellationToken = default)
    {
        _errorLogger.LogInfo("User requested to clear all telemetry data");
        return DeleteStoredDataAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        await _switchLock.WaitAsync(cancellationToken);
        try
        {
            if (_enabled == enabled)
                return;

            _enabled = enabled;

            if (!enabled)
            {
                await StopAndDeleteAsync(cancellationToken);
                return;
            }

            // The page on screen is timed from now, so no time spent with usage data off is counted.
            string? page;
            lock (_activityLock)
            {
                page = _currentPage;
                _currentPage = null;
            }

            if (_isInitialized)
            {
                _pageAtSessionEnd = page;
                await ResumeSessionAsync(cancellationToken);
            }
            else
            {
                await InitializeAsync(cancellationToken);
                NoteCurrentPage(page);
            }
        }
        finally
        {
            _switchLock.Release();
        }
    }

    /// <summary>Ends the session without recording its end, and deletes everything stored so far.</summary>
    private async Task StopAndDeleteAsync(CancellationToken cancellationToken)
    {
        // Held so a launch still starting its first session either finishes before this stops it, or sees the setting off and never starts.
        await _initLock.WaitAsync(cancellationToken);
        try
        {
            StopHeartbeat();

            // Marked ended so closing the app records nothing, and so turning usage data back on can start a new session.
            if (_isInitialized)
                Interlocked.Exchange(ref _sessionEnded, 1);

            _sentinel?.Complete();
            _sentinel = null;
            _cachedGeoLocation = null;

            // Forgotten so the open company is recorded again if usage data is turned back on, since what was recorded is about to be deleted.
            lock (_profileGate)
            {
                _reportedCompanyProfiles.Clear();
                _reportedCompanyScales.Clear();
            }

            await DeleteStoredDataQuietlyAsync(cancellationToken);
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <summary>Deletes the events waiting to be sent, the copies kept after failed uploads, and the records of earlier runs that closed without ending their session.</summary>
    private async Task DeleteStoredDataAsync(CancellationToken cancellationToken)
    {
        await _storageService.ClearAllDataAsync(cancellationToken);
        SessionSentinel.DeleteOrphans(_platformService);
    }

    private async Task DeleteStoredDataQuietlyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await DeleteStoredDataAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Nothing is sent while usage data is off, and the next launch deletes what is left.
            _errorLogger.LogWarning($"Could not delete the usage data on this computer: {ex.Message}", "Telemetry");
        }
    }

    /// <inheritdoc />
    public Task<TelemetryStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default)
    {
        return _storageService.GetStatisticsAsync(cancellationToken);
    }

    private async Task<T> CreateEventAsync<T>(CancellationToken cancellationToken) where T : TelemetryEvent, new()
    {
        var telemetryEvent = new T
        {
            AppVersion = _appVersion,
            Platform = _platform,
            UserAgent = _userAgent
        };

        // Add geolocation if available
        if (_cachedGeoLocation != null)
        {
            telemetryEvent.GeoLocation = _cachedGeoLocation;
        }
        else
        {
            try
            {
                _cachedGeoLocation = await _geoLocationService.GetLocationAsync(cancellationToken);
                telemetryEvent.GeoLocation = _cachedGeoLocation;
            }
            catch
            {
                // Ignore geolocation failures
            }
        }

        return telemetryEvent;
    }

    private static string GetUserAgent()
    {
        var os = RuntimeInformation.OSDescription;
        var arch = RuntimeInformation.OSArchitecture.ToString();
        return $"{os} ({arch})";
    }
}
