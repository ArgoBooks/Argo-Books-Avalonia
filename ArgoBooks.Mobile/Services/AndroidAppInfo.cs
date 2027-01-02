using System;
using System.IO;
using Android.Content;
using ArgoBooks.Mobile.UI.Platform;
using DeviceInfo = Microsoft.Maui.Devices.DeviceInfo;
using MauiAppInfo = Microsoft.Maui.ApplicationModel.AppInfo;

namespace ArgoBooks.Mobile.Services;

public sealed class AndroidAppInfo(Context context, IPreferences preferences) : IAppInfo
{
    private const string InstallIdKey = "app.install_id";

    public string VersionName => MauiAppInfo.Current.VersionString;

    public string BuildNumber => MauiAppInfo.Current.BuildString;

    public string InstallId { get; } = LoadInstallId(context, preferences);

    public string DeviceName => DeviceInfo.Current.Name;

    public string Platform => "Android";

    public string OsVersion => DeviceInfo.Current.VersionString;

    // Kept in the folder Android never backs up, so a phone restored from a backup gets an id of its own.
    private static string LoadInstallId(Context context, IPreferences preferences)
    {
        var file = Path.Combine(context.NoBackupFilesDir!.AbsolutePath, "install_id");
        try
        {
            if (File.Exists(file) && File.ReadAllText(file).Trim() is { Length: > 0 } saved)
                return saved;
            var id = preferences.GetString(InstallIdKey) is { Length: > 0 } earlier ? earlier : Guid.NewGuid().ToString("N");
            File.WriteAllText(file, id);
            preferences.Remove(InstallIdKey);
            return id;
        }
        catch (IOException)
        {
            return Guid.NewGuid().ToString("N");
        }
    }
}

/// <summary>The app's private folders; Android may empty the cache folder at any time.</summary>
public sealed class AndroidAppStorage : IAppStorage
{
    public string DataPath => Microsoft.Maui.Storage.FileSystem.Current.AppDataDirectory;

    public string CachePath => Microsoft.Maui.Storage.FileSystem.Current.CacheDirectory;
}
