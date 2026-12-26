namespace ArgoBooks.Mobile.UI.Platform;

public enum ScanOutcome { Scanned, Cancelled, Unavailable, Failed }

/// <summary>What the scanner should allow; the page limit follows the capture mode (one receipt or several).</summary>
public sealed record ScanOptions(int MaxPages = 10, bool AllowGalleryImport = true, bool WantPdf = false);

/// <summary>The scanned pages, already copied into app storage so they survive the scanner's cache being cleared.</summary>
public sealed record ScanResult(ScanOutcome Outcome, IReadOnlyList<string> PageFiles, string? PdfFile = null, string? Message = null)
{
    public static ScanResult Cancelled { get; } = new(ScanOutcome.Cancelled, []);
}

public interface IDocumentScanner
{
    bool IsAvailable { get; }

    Task<ScanResult> ScanAsync(ScanOptions options, CancellationToken ct = default);

    /// <summary>Scans that finished while Android had killed the app, handed over once after the restart.</summary>
    IReadOnlyList<ScanResult> TakeRecoveredScans();
}

public enum QrOutcome { Scanned, Cancelled, Unavailable }

public sealed record QrResult(QrOutcome Outcome, string? Text);

public interface IQrScanner
{
    Task<QrResult> ScanAsync(CancellationToken ct = default);
}

public enum BiometricAvailability { Available, NotEnrolled, NoHardware }

public enum UnlockOutcome { Unlocked, Cancelled, NotAvailable, LockedOut }

/// <summary>What the phone's own lock asks for, so the app's words and icon name the same thing.</summary>
public enum UnlockKind { Fingerprint, FaceId, TouchId, Passcode }

public interface IBiometricUnlock
{
    BiometricAvailability Availability { get; }

    UnlockKind Kind { get; }

    /// <summary>Shows the system prompt, which falls back to the device PIN or pattern.</summary>
    Task<UnlockOutcome> AuthenticateAsync(string title, string? subtitle = null, CancellationToken ct = default);
}

/// <summary>Small settings kept on the phone, such as hide amounts and the theme.</summary>
public interface IPreferences
{
    string? GetString(string key);
    void SetString(string key, string? value);
    bool GetBool(string key, bool fallback);
    void SetBool(string key, bool value);
    int GetInt(string key, int fallback);
    void SetInt(string key, int value);
    void Remove(string key);
}

public enum ConnectionKind { None, Wifi, Cellular, Other }

public interface IConnectivity
{
    bool IsOnline { get; }
    ConnectionKind Kind { get; }
    bool IsMetered { get; }

    /// <summary>Raised on any thread when the connection comes or goes.</summary>
    event EventHandler? Changed;
}

public enum HapticKind { Tick, Press, LongPress, Confirm, Reject }

public interface IHaptics
{
    void Perform(HapticKind kind);
}

/// <summary>Hands a link, number or address to another app; each returns false when no app can take it.</summary>
public interface IExternalLauncher
{
    Task<bool> OpenUrlAsync(string url);
    Task<bool> DialAsync(string phoneNumber);
    Task<bool> EmailAsync(string address, string? subject = null, string? body = null);
    Task<bool> SmsAsync(string phoneNumber, string? body = null);
    Task<bool> OpenMapsAsync(string address);
    Task<bool> ShareFileAsync(string path, string mimeType, string? title = null);
}

public enum PickKind { Photos, PhotosOrPdf }

public sealed record PickRequest(PickKind Kind, bool AllowMultiple = true);

/// <summary>A picked file, already copied into app storage because content links expire.</summary>
public sealed record PickedFile(string Path, string FileName, string MimeType, long Length);

public interface IFilePicker
{
    Task<IReadOnlyList<PickedFile>> PickAsync(PickRequest request, CancellationToken ct = default);
}

/// <summary>A file another app shared to Argo Books, already copied into app storage.</summary>
public sealed record SharedFile(string Path, string FileName, string MimeType, DateTimeOffset ReceivedAt);

public interface ISharedFileInbox
{
    IReadOnlyList<SharedFile> Pending { get; }

    IReadOnlyList<SharedFile> TakeAll();

    /// <summary>Raised on the UI thread when new files arrive.</summary>
    event EventHandler? Received;
}

public interface IAppInfo
{
    string VersionName { get; }
    string BuildNumber { get; }

    /// <summary>A random id made on first run and kept until the app is uninstalled.</summary>
    string InstallId { get; }

    string DeviceName { get; }
    string Platform { get; }
    string OsVersion { get; }
}

/// <summary>Where the app keeps its files; the cache folder can be cleared by Android at any time.</summary>
public interface IAppStorage
{
    string DataPath { get; }
    string CachePath { get; }
}

public interface IClock
{
    DateTimeOffset Now { get; }
}

public sealed class SystemClock : IClock
{
    public static SystemClock Instance { get; } = new();

    public DateTimeOffset Now => DateTimeOffset.Now;
}

public sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now { get; set; } = now;
}
