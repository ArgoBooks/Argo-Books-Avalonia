using ArgoBooks.Mobile.UI.Platform;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>The app's private folders: Application Support for the books, Caches for what iOS may clear at any time.</summary>
public sealed class IosAppStorage : IAppStorage
{
    public IosAppStorage()
    {
        var library = NSSearchPath.GetDirectories(NSSearchPathDirectory.LibraryDirectory, NSSearchPathDomain.User)[0];
        DataPath = Path.Combine(library, "Application Support", "ArgoBooks");
        CachePath = NSSearchPath.GetDirectories(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User)[0];
        Directory.CreateDirectory(DataPath);
        Directory.CreateDirectory(CachePath);

        // A restored copy would hold keys for a pairing that no longer exists, so the books stay out of iCloud and computer backups.
        NSUrl.FromFilename(DataPath).SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true), out _);

        var marker = Path.Combine(DataPath, "install_id");
        IsFreshInstall = !File.Exists(marker);
        try
        {
            if (IsFreshInstall)
                File.WriteAllText(marker, Guid.NewGuid().ToString("N"));
            InstallId = File.ReadAllText(marker).Trim();
        }
        catch (IOException)
        {
            InstallId = Guid.NewGuid().ToString("N");
        }
    }

    public string DataPath { get; }

    public string CachePath { get; }

    /// <summary>True on the first launch after the app was installed, or after its data was removed.</summary>
    public bool IsFreshInstall { get; }

    /// <summary>Made on first run and kept in the folder backups leave out, so a restored phone gets an id of its own.</summary>
    public string InstallId { get; }
}

public sealed class IosAppInfo(IosAppStorage storage) : IAppInfo
{
    public string VersionName => Bundle("CFBundleShortVersionString") ?? "0.0.0";

    public string BuildNumber => Bundle("CFBundleVersion") ?? "0";

    public string InstallId => storage.InstallId;

    public string DeviceName => UIDevice.CurrentDevice.Name;

    public string Platform => "iOS";

    public string OsVersion => UIDevice.CurrentDevice.SystemVersion;

    private static string? Bundle(string key) => NSBundle.MainBundle.ObjectForInfoDictionary(key)?.ToString();
}
