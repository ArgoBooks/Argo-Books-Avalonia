using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Sync;

namespace ArgoBooks.Shared.Mobile.V2;

// What the engine needs from the app: where to keep its files, the secure store and the server.
public sealed class PhoneEngineOptions
{
    // The folder everything lives under, in the app's private storage; Android backups should leave it out.
    public const string EngineFolder = "argo-sync";

    // The app's private data folder; the engine keeps its files in the argo-sync folder inside it.
    public required string DataDirectory { get; init; }

    public required ISecureStore SecureStore { get; init; }

    public string ServerBaseUrl { get; init; } = ApiConfig.BaseUrl;

    // This app's version, written into every op.
    public string AppVersion { get; init; } = "0.0.0";

    // Where the previous version of the app kept its pending scans and caches, carried over once; DataDirectory when null.
    public string? LegacyDataDirectory { get; init; }

    // A shared client whose Timeout is infinite, or null for one of the engine's own.
    public HttpClient? Http { get; init; }

    // Stands in for the server in tests.
    public IMobileSyncTransport? Transport { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    // True while items with photos should wait, such as on mobile data when the person has turned photos off there.
    public Func<bool>? HoldPhotos { get; init; }

    // How often the books are checked while the app is in front.
    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromSeconds(60);
}
