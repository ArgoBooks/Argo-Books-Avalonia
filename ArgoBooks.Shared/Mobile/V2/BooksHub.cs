using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Mobile.V2.Storage;
using ArgoBooks.Shared.Sync;

namespace ArgoBooks.Shared.Mobile.V2;

// The phone's engine: every paired company, the one shown, pairing, and the triggers that start syncs. Create one per app process.
public sealed partial class BooksHub : IBooksHub, IDisposable
{
    public const string InstallIdKey = "phone_install_id";

    private const string PairedCompaniesKey = "paired_companies";
    private const string UnreadablePairingsKey = "paired_companies.unreadable";
    private const string ActiveCompanyKey = "active_company_uid";

    // Removing a company waits this long at most for the server, so a slow connection never keeps it on the phone.
    private static readonly TimeSpan UnpairWait = TimeSpan.FromSeconds(10);

    private readonly PhoneEngineOptions _options;
    private readonly IMobileSyncTransport _transport;
    private readonly PairedCompanyStore _pairings;
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _initSync = new();
    private readonly object _timerSync = new();

    private Task? _init;
    private Task _startup = Task.CompletedTask;
    private LocalVault? _vault;
    private EngineContext? _engine;
    private ITimer? _timer;
    private volatile IReadOnlyList<CompanyBooks> _companies = [];
    private volatile CompanyBooks? _current;
    private volatile bool _initialized;
    private volatile bool _foreground = true;
    private volatile bool _disposed;

    public BooksHub(PhoneEngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DataDirectory);
        ArgumentNullException.ThrowIfNull(options.SecureStore);
        _options = options;
        _transport = options.Transport ?? new MobileSyncClientV2(options.Http, options.ServerBaseUrl);
        _pairings = new PairedCompanyStore(options.SecureStore);
        _root = Path.Combine(options.DataDirectory, PhoneEngineOptions.EngineFolder);
    }

    public IReadOnlyList<IBooks> Companies => _companies;

    public IBooks? Current => _current;

    public bool IsInitialized => _initialized;

    public event EventHandler? Changed;

    // How often the typed-code pairing asks for the key and how long it waits, shortened by tests.
    internal TimeSpan PairingPollInterval { get; init; } = TimeSpan.FromSeconds(2);

    internal TimeSpan PairingPollTimeout { get; init; } = TimeSpan.FromMinutes(2);

    // Pins the jitter in tests.
    internal Func<double>? Random { get; init; }

    public Task InitializeAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Task task;
        lock (_initSync)
        {
            if (_init == null || _init.IsFaulted || _init.IsCanceled)
                _init = Task.Run(InitializeCoreAsync);
            task = _init;
        }

        return task.WaitAsync(ct);
    }

    public async Task SwitchToAsync(string companyUid, CancellationToken ct = default)
    {
        await InitializeAsync(ct).ConfigureAwait(false);
        var company = _companies.FirstOrDefault(c => c.CompanyUid == companyUid)
            ?? throw new ArgumentException("That company isn't paired with this phone.", nameof(companyUid));
        await company.LoadAsync(ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _pairings.SetActiveAsync(company.CompanyUid).ConfigureAwait(false);
            _current = company;
        }
        finally
        {
            _gate.Release();
        }

        RaiseChanged();
        _ = company.RequestRun(RunRequest.Everything);
    }

    public async Task<PairingOutcome> PairFromQrAsync(string qrPayload, string deviceLabel, CancellationToken ct = default)
    {
        await InitializeAsync(ct).ConfigureAwait(false);
        var (outcome, record) = await Pairing().FromQrAsync(qrPayload, deviceLabel, ct).ConfigureAwait(false);
        if (record != null)
            await AdoptAsync(record).ConfigureAwait(false);
        return outcome;
    }

    public async Task<PairingOutcome> PairFromCodeAsync(string code, string deviceLabel, CancellationToken ct = default)
    {
        await InitializeAsync(ct).ConfigureAwait(false);
        var (outcome, record) = await Pairing().FromCodeAsync(code, deviceLabel, ct).ConfigureAwait(false);
        if (record != null)
            await AdoptAsync(record).ConfigureAwait(false);
        return outcome;
    }

    public async Task UnpairAsync(string companyUid, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(companyUid);
        await InitializeAsync(ct).ConfigureAwait(false);

        // The server forgets this phone too, so its token stops working; offline, the phone still lets the company go.
        if (_companies.FirstOrDefault(c => c.CompanyUid == companyUid)?.Credentials is { IsComplete: true } credentials)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(UnpairWait);
            try
            {
                await _transport.UnpairDeviceAsync(credentials.DeviceToken, limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var company = _companies.FirstOrDefault(c => c.CompanyUid == companyUid);
            await _pairings.RemoveAsync(companyUid).ConfigureAwait(false);
            if (company != null)
                _companies = _companies.Where(c => !ReferenceEquals(c, company)).ToList();
            if (_current == null || ReferenceEquals(_current, company))
            {
                _current = _companies.FirstOrDefault();
                if (_current != null)
                    await _pairings.SetActiveAsync(_current.CompanyUid).ConfigureAwait(false);
            }

            RaiseChanged();

            // Done before letting go, so pairing the same company again can't start in a folder that is being deleted.
            if (company != null)
            {
                await company.CloseAsync(removing: true).ConfigureAwait(false);
                await Task.Run(() => DeleteFolder(company.Folder), CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void OnForegrounded()
    {
        _foreground = true;
        if (!_initialized || _disposed)
            return;
        StartTimer();
        RunAll(RunRequest.Everything);
    }

    public void OnBackgrounded()
    {
        _foreground = false;
        StopTimer();
    }

    public void OnConnectivityChanged(bool online)
    {
        if (!_initialized || _disposed)
            return;
        if (!online)
        {
            foreach (var company in _companies)
                company.ReportOffline();
            return;
        }

        RunAll(RunRequest.Everything);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        StopTimer();
        foreach (var company in _companies)
            _ = company.CloseAsync();
    }

    // Waits until the start-up refreshes have begun and no company has a run going or queued, for tests and the background runner.
    internal async Task WhenIdleAsync()
    {
        await _startup.ConfigureAwait(false);
        foreach (var company in _companies)
            await company.WhenIdleAsync().ConfigureAwait(false);
    }

    internal string CompanyFolder(string companyUid) => Path.Combine(_root, "companies", FolderName(companyUid));

    private async Task InitializeCoreAsync()
    {
        Directory.CreateDirectory(_root);
        var store = _options.SecureStore;
        _vault = await LocalVault.OpenAsync(store).ConfigureAwait(false);
        var installId = await InstallIdAsync(store).ConfigureAwait(false);
        _engine = new EngineContext(_options.Time, _options.AppVersion, installId, _options.RefreshInterval)
        {
            HoldPhotos = _options.HoldPhotos ?? (() => false)
        };
        if (Random != null)
            _engine = _engine with { Random = Random };

        var records = await ReadPairingsAsync(store).ConfigureAwait(false);
        var active = await store.GetAsync(ActiveCompanyKey).ConfigureAwait(false);
        ImportLegacy(records, active);

        var companies = records.Where(r => !string.IsNullOrWhiteSpace(r.CompanyUid))
            .GroupBy(r => r.CompanyUid, StringComparer.Ordinal)
            .Select(g => NewCompany(g.Last()))
            .ToList();
        var current = companies.FirstOrDefault(c => c.CompanyUid == active) ?? companies.FirstOrDefault();
        if (current != null && current.CompanyUid != active)
            await _pairings.SetActiveAsync(current.CompanyUid).ConfigureAwait(false);

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _companies = companies;
            _current = current;
        }
        finally
        {
            _gate.Release();
        }

        if (current != null)
            await current.LoadAsync().ConfigureAwait(false);
        _initialized = true;
        RaiseChanged();

        // The cache is on screen by now, so the refreshes start behind it.
        _startup = Task.Run(async () =>
        {
            foreach (var company in companies)
            {
                try
                {
                    await company.LoadAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Its runs try loading again, and report what stands in the way.
                }
            }

            RunAll(RunRequest.Everything);
        });
        if (_foreground)
            StartTimer();
    }

    private async Task AdoptAsync(PairedCompanyRecord record)
    {
        CompanyBooks company;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _pairings.SaveAsync(record).ConfigureAwait(false);
            await _pairings.SetActiveAsync(record.CompanyUid).ConfigureAwait(false);
            var existing = _companies.FirstOrDefault(c => c.CompanyUid == record.CompanyUid);
            if (existing != null)
            {
                await existing.UpdateCredentialsAsync(CompanyCredentials.From(record)).ConfigureAwait(false);
                company = existing;
            }
            else
            {
                // Pending scans the previous app kept for this company come back with it, before anything can read its folder.
                var all = await _pairings.GetAllAsync().ConfigureAwait(false);
                await Task.Run(() => ImportLegacy(all, record.CompanyUid)).ConfigureAwait(false);
                company = NewCompany(record);
                _companies = [.. _companies, company];
            }

            _current = company;
        }
        finally
        {
            _gate.Release();
        }

        RaiseChanged();
        await company.LoadAsync().ConfigureAwait(false);
        _ = company.RequestRun(RunRequest.Everything);
    }

    private CompanyBooks NewCompany(PairedCompanyRecord record) =>
        new(CompanyFolder(record.CompanyUid), _vault!, CompanyCredentials.From(record), _transport, _engine!);

    private PhonePairing Pairing() => new(_transport, _options.Time)
    {
        PollInterval = PairingPollInterval,
        PollTimeout = PairingPollTimeout
    };

    private void ImportLegacy(IReadOnlyList<PairedCompanyRecord> records, string? active)
    {
        try
        {
            var paired = records.Select(r => r.CompanyUid).Where(uid => !string.IsNullOrWhiteSpace(uid)).ToHashSet(StringComparer.Ordinal);
            LegacyOutboxImporter.Import(_options.LegacyDataDirectory ?? _options.DataDirectory, paired, active,
                uid => new OpStore(Path.Combine(CompanyFolder(uid), "ops"), _vault!, uid), _options.Time.GetUtcNow().UtcDateTime,
                _engine!.InstallId, _engine.AppVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The old files stay where they are and the next start tries again.
        }
    }

    // Reads the paired companies, keeping a copy of a stored list that can't be read before anything writes over it.
    private async Task<List<PairedCompanyRecord>> ReadPairingsAsync(ISecureStore store)
    {
        var raw = await store.GetAsync(PairedCompaniesKey).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                using (JsonDocument.Parse(raw))
                {
                }
            }
            catch (JsonException)
            {
                var kept = await store.GetAsync(UnreadablePairingsKey).ConfigureAwait(false);
                if (string.IsNullOrEmpty(kept))
                    await store.SetAsync(UnreadablePairingsKey, raw).ConfigureAwait(false);
            }
        }

        return await _pairings.GetAllAsync().ConfigureAwait(false);
    }

    private static async Task<string> InstallIdAsync(ISecureStore store)
    {
        var id = await store.GetAsync(InstallIdKey).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(id))
            return id;
        id = Guid.NewGuid().ToString("N");
        await store.SetAsync(InstallIdKey, id).ConfigureAwait(false);
        return id;
    }

    private void RunAll(RunRequest request)
    {
        var current = _current;
        if (current != null)
            _ = current.RequestRun(request);
        foreach (var company in _companies)
        {
            if (!ReferenceEquals(company, current))
                _ = company.RequestRun(request);
        }
    }

    private void StartTimer()
    {
        lock (_timerSync)
        {
            if (_disposed || !_foreground || _timer != null)
                return;
            _timer = _options.Time.CreateTimer(_ => OnTick(), null, _options.RefreshInterval, _options.RefreshInterval);
        }
    }

    private void StopTimer()
    {
        lock (_timerSync)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    // Every minute in front: the company shown, plus any other with items the computer hasn't settled.
    private void OnTick()
    {
        if (!_foreground || _disposed)
            return;
        var current = _current;
        foreach (var company in _companies)
        {
            if (ReferenceEquals(company, current) || company.HasUnfinishedWork)
                _ = company.RequestRun(RunRequest.WhenDue);
        }
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception)
        {
            // A screen's handler going wrong must not stop pairing or switching part way.
        }
    }

    // A uid that is safe as a folder name is used as it is; anything else is hashed.
    private static string FolderName(string companyUid) =>
        SafeName().IsMatch(companyUid)
            ? companyUid
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(companyUid)))[..40].ToLowerInvariant();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,100}$")]
    private static partial Regex SafeName();
}
