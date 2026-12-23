using System;
using ArgoBooks.Mobile.UI.Platform;
using DeviceInfo = Microsoft.Maui.Devices.DeviceInfo;
using MauiAppInfo = Microsoft.Maui.ApplicationModel.AppInfo;

namespace ArgoBooks.Mobile.Services;

public sealed class AndroidAppInfo(IPreferences preferences) : IAppInfo
{
    private const string InstallIdKey = "app.install_id";

    public string VersionName => MauiAppInfo.Current.VersionString;

    public string BuildNumber => MauiAppInfo.Current.BuildString;

    public string InstallId { get; } = LoadInstallId(preferences);

    public string DeviceName => DeviceInfo.Current.Name;

    public string Platform => "Android";

    public string OsVersion => DeviceInfo.Current.VersionString;

    private static string LoadInstallId(IPreferences preferences)
    {
        if (preferences.GetString(InstallIdKey) is { Length: > 0 } existing)
            return existing;
        var id = Guid.NewGuid().ToString("N");
        preferences.SetString(InstallIdKey, id);
        return id;
    }
}

/// <summary>The app's private folders; Android may empty the cache folder at any time.</summary>
public sealed class AndroidAppStorage : IAppStorage
{
    public string DataPath => Microsoft.Maui.Storage.FileSystem.Current.AppDataDirectory;

    public string CachePath => Microsoft.Maui.Storage.FileSystem.Current.CacheDirectory;
}
