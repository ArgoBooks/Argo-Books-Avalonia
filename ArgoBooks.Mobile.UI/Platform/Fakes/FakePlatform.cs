using ArgoBooks.Shared.Mobile;

namespace ArgoBooks.Mobile.UI.Platform.Fakes;

/// <summary>Stand-ins for the phone's services, used by the screenshot tool and view model tests.</summary>
public static class FakePlatform
{
    public static PlatformServices Create(string? storageRoot = null, bool animations = false)
    {
        var root = storageRoot ?? Path.Combine(Path.GetTempPath(), "argo-mobile-fake");
        return new PlatformServices
        {
            DocumentScanner = new FakeDocumentScanner(),
            QrScanner = new FakeQrScanner(),
            Biometrics = new FakeBiometricUnlock(),
            SecureStore = new FakeSecureStore(),
            Preferences = new FakePreferences(),
            Connectivity = new FakeConnectivity(),
            Haptics = new FakeHaptics(),
            Launcher = new FakeLauncher(),
            FilePicker = new FakeFilePicker(),
            SharedFiles = new FakeSharedFileInbox(),
            AppInfo = new FakeAppInfo(),
            Storage = new FakeAppStorage(root),
            AnimationsEnabled = animations
        };
    }
}

public sealed class FakeDocumentScanner : IDocumentScanner
{
    /// <summary>The result the next scan returns.</summary>
    public ScanResult NextResult { get; set; } = ScanResult.Cancelled;

    public bool IsAvailable { get; set; } = true;

    public List<ScanResult> Recovered { get; } = [];

    public Task<ScanResult> ScanAsync(ScanOptions options, CancellationToken ct = default) => Task.FromResult(NextResult);

    public IReadOnlyList<ScanResult> TakeRecoveredScans()
    {
        var taken = Recovered.ToList();
        Recovered.Clear();
        return taken;
    }
}

public sealed class FakeQrScanner : IQrScanner
{
    public QrResult NextResult { get; set; } = new(QrOutcome.Cancelled, null);

    public Task<QrResult> ScanAsync(CancellationToken ct = default) => Task.FromResult(NextResult);
}

public sealed class FakeBiometricUnlock : IBiometricUnlock
{
    public BiometricAvailability Availability { get; set; } = BiometricAvailability.Available;

    public UnlockKind Kind { get; set; } = UnlockKind.Fingerprint;

    public UnlockOutcome NextOutcome { get; set; } = UnlockOutcome.Unlocked;

    public Task<UnlockOutcome> AuthenticateAsync(string title, string? subtitle = null, CancellationToken ct = default) =>
        Task.FromResult(NextOutcome);
}

public sealed class FakeSecureStore : ISecureStore
{
    private readonly Dictionary<string, string> _values = [];

    public Task SetAsync(string key, string value)
    {
        lock (_values) _values[key] = value;
        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string key)
    {
        lock (_values) return Task.FromResult(_values.TryGetValue(key, out var v) ? v : null);
    }

    public Task RemoveAsync(string key)
    {
        lock (_values) _values.Remove(key);
        return Task.CompletedTask;
    }
}

public sealed class FakePreferences : IPreferences
{
    private readonly Dictionary<string, string> _values = [];

    public string? GetString(string key) => _values.TryGetValue(key, out var v) ? v : null;

    public void SetString(string key, string? value)
    {
        if (value is null) _values.Remove(key);
        else _values[key] = value;
    }

    public bool GetBool(string key, bool fallback) => bool.TryParse(GetString(key), out var v) ? v : fallback;

    public void SetBool(string key, bool value) => SetString(key, value.ToString());

    public int GetInt(string key, int fallback) => int.TryParse(GetString(key), out var v) ? v : fallback;

    public void SetInt(string key, int value) => SetString(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Remove(string key) => _values.Remove(key);
}

public sealed class FakeConnectivity : IConnectivity
{
    private bool _online = true;

    public bool IsOnline
    {
        get => _online;
        set
        {
            _online = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public ConnectionKind Kind => IsOnline ? ConnectionKind.Wifi : ConnectionKind.None;

    public bool IsMetered => false;

    public event EventHandler? Changed;
}

public sealed class FakeHaptics : IHaptics
{
    public List<HapticKind> Performed { get; } = [];

    public void Perform(HapticKind kind) => Performed.Add(kind);
}

public sealed class FakeLauncher : IExternalLauncher
{
    public List<string> Opened { get; } = [];

    public Task<bool> OpenUrlAsync(string url) => Record("url:" + url);
    public Task<bool> DialAsync(string phoneNumber) => Record("tel:" + phoneNumber);
    public Task<bool> EmailAsync(string address, string? subject = null, string? body = null) => Record("mailto:" + address);
    public Task<bool> SmsAsync(string phoneNumber, string? body = null) => Record("sms:" + phoneNumber);
    public Task<bool> OpenMapsAsync(string address) => Record("geo:" + address);
    public Task<bool> ShareFileAsync(string path, string mimeType, string? title = null) => Record("share:" + path);

    private Task<bool> Record(string what)
    {
        Opened.Add(what);
        return Task.FromResult(true);
    }
}

public sealed class FakeFilePicker : IFilePicker
{
    public IReadOnlyList<PickedFile> NextResult { get; set; } = [];

    public Task<IReadOnlyList<PickedFile>> PickAsync(PickRequest request, CancellationToken ct = default) => Task.FromResult(NextResult);
}

public sealed class FakeSharedFileInbox : ISharedFileInbox
{
    private readonly List<SharedFile> _pending = [];

    public IReadOnlyList<SharedFile> Pending => _pending.ToList();

    public event EventHandler? Received;

    public void Add(SharedFile file)
    {
        _pending.Add(file);
        Received?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<SharedFile> TakeAll()
    {
        var taken = _pending.ToList();
        _pending.Clear();
        return taken;
    }
}

public sealed class FakeAppInfo : IAppInfo
{
    public string VersionName { get; set; } = "2.0.28";
    public string BuildNumber { get; set; } = "228";
    public string InstallId { get; set; } = "0f3c9a52-preview";
    public string DeviceName { get; set; } = "Pixel 9a";
    public string Platform { get; set; } = "Android";
    public string OsVersion { get; set; } = "16";
}

public sealed class FakeAppStorage(string root) : IAppStorage
{
    public string DataPath { get; } = Path.Combine(root, "files");
    public string CachePath { get; } = Path.Combine(root, "cache");
}

