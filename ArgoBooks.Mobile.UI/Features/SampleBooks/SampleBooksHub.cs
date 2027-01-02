using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.SampleBooks;

/// <summary>The paired companies, or the sample books while someone explores the app without a computer; the two never share anything.</summary>
public sealed class SampleBooksHub : IBooksHub
{
    public const string FolderName = "sample-books";
    public const string StateFile = "state.json";

    private readonly IBooksHub _real;
    private readonly string _folder;
    private readonly Func<string, Task>? _alsoDelete;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile SampleCompanyBooks? _sample;
    private bool _restored;

    /// <summary>Wraps the real engine; alsoDelete removes what other parts of the app kept for the sample company, such as receipt reads.</summary>
    public SampleBooksHub(IBooksHub real, string dataDirectory, Func<string, Task>? alsoDelete = null)
    {
        ArgumentNullException.ThrowIfNull(real);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _real = real;
        _folder = Path.Combine(dataDirectory, FolderName);
        _alsoDelete = alsoDelete;
        real.Changed += (_, e) => Changed?.Invoke(this, e);
    }

    /// <summary>How long each pretend sending step takes.</summary>
    public TimeSpan Step { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>The engine for paired companies, which background sending and the widget follow.</summary>
    public IBooksHub Real => _real;

    public bool IsSampleActive => _sample is not null;

    public SampleCompanyBooks? Sample => _sample;

    /// <summary>True when no company is paired, so the sample books may open.</summary>
    public bool CanExploreSample => _sample is null && _real.Companies.Count == 0;

    public IReadOnlyList<IBooks> Companies => _sample is { } sample ? [sample] : _real.Companies;

    public IBooks? Current => _sample ?? _real.Current;

    public bool IsInitialized => _restored && _real.IsInitialized;

    public event EventHandler? Changed;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _real.InitializeAsync(ct).ConfigureAwait(false);
        if (_restored)
            return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_restored)
                return;
            if (ReadShift() is { } shift)
            {
                // A paired company always wins, so sample books left behind never show beside real ones.
                if (_real.Companies.Count > 0)
                    await DeleteAsync().ConfigureAwait(false);
                else
                    Open(new SampleClock(shift), SampleCompanyBooks.ReadPending(_folder));
            }
            _restored = true;
        }
        finally
        {
            _gate.Release();
        }
        if (_sample is not null)
            RaiseChanged();
    }

    /// <summary>Opens the sample books when no company is paired; false when one is, or the books couldn't be opened.</summary>
    public async Task<bool> EnterSampleAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_sample is not null)
                return true;
            if (_real.Companies.Count > 0)
                return false;
            var snapshot = SampleCompanyBooks.LoadSnapshot();
            var clock = new SampleClock(SampleClock.ShiftTo(snapshot.Today));
            Directory.CreateDirectory(_folder);
            await File.WriteAllBytesAsync(Path.Combine(_folder, StateFile), SyncJson.Serialize(new SampleState { ShiftDays = clock.ShiftDays }), ct)
                .ConfigureAwait(false);
            Open(clock, [], snapshot);
        }
        finally
        {
            _gate.Release();
        }
        RaiseChanged();
        return true;
    }

    /// <summary>Closes the sample books and deletes everything they kept on this phone.</summary>
    public async Task LeaveSampleAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_sample is { } sample)
            {
                _sample = null;
                await sample.StopAsync().ConfigureAwait(false);
            }
            await DeleteAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
        if (MobileApp.Clock is SampleClock)
            MobileApp.Clock = SystemClock.Instance;
        RaiseChanged();
    }

    public async Task SwitchToAsync(string companyUid, CancellationToken ct = default)
    {
        if (_sample is { } sample && sample.CompanyUid == companyUid)
            return;
        await _real.SwitchToAsync(companyUid, ct).ConfigureAwait(false);
    }

    public async Task<PairingOutcome> PairFromQrAsync(string qrPayload, string deviceLabel, CancellationToken ct = default)
    {
        await LeaveBeforePairingAsync().ConfigureAwait(false);
        return await _real.PairFromQrAsync(qrPayload, deviceLabel, ct).ConfigureAwait(false);
    }

    public async Task<PairingOutcome> PairFromCodeAsync(string code, string deviceLabel, CancellationToken ct = default)
    {
        await LeaveBeforePairingAsync().ConfigureAwait(false);
        return await _real.PairFromCodeAsync(code, deviceLabel, ct).ConfigureAwait(false);
    }

    public async Task UnpairAsync(string companyUid, CancellationToken ct = default)
    {
        if (companyUid == SampleCompanyBooks.Uid)
        {
            await LeaveSampleAsync().ConfigureAwait(false);
            return;
        }
        await _real.UnpairAsync(companyUid, ct).ConfigureAwait(false);
    }

    public void OnForegrounded()
    {
        _sample?.Freshen();
        _real.OnForegrounded();
    }

    public void OnBackgrounded() => _real.OnBackgrounded();

    public void OnConnectivityChanged(bool online) => _real.OnConnectivityChanged(online);

    private async Task LeaveBeforePairingAsync()
    {
        if (_sample is not null)
            await LeaveSampleAsync().ConfigureAwait(false);
    }

    private void Open(SampleClock clock, IReadOnlyList<PendingItem> restored, PhoneSnapshot? snapshot = null)
    {
        _sample = new SampleCompanyBooks(snapshot ?? SampleCompanyBooks.LoadSnapshot(), _folder, clock, Step, restored);
        MobileApp.Clock = clock;
    }

    private int? ReadShift()
    {
        var path = Path.Combine(_folder, StateFile);
        if (!File.Exists(path))
            return null;
        try
        {
            return SyncJson.Deserialize<SampleState>(File.ReadAllBytes(path)).ShiftDays;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"The sample books couldn't be reopened: {ex.Message}");
            return null;
        }
    }

    private async Task DeleteAsync()
    {
        try
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
            if (_alsoDelete is not null)
                await _alsoDelete(SampleCompanyBooks.Uid).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"The sample books couldn't be deleted: {ex.Message}");
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private sealed class SampleState
    {
        public int ShiftDays { get; set; }
    }
}
