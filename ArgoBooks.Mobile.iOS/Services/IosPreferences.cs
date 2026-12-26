using ArgoBooks.Mobile.UI.Platform;
using Foundation;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Small settings in the app's user defaults; nothing secret goes here.</summary>
public sealed class IosPreferences : IPreferences
{
    private static NSUserDefaults Defaults => NSUserDefaults.StandardUserDefaults;

    public string? GetString(string key) => Defaults.StringForKey(key);

    public void SetString(string key, string? value)
    {
        if (value is null)
            Defaults.RemoveObject(key);
        else
            Defaults.SetString(value, key);
    }

    public bool GetBool(string key, bool fallback) => Defaults[key] is null ? fallback : Defaults.BoolForKey(key);

    public void SetBool(string key, bool value) => Defaults.SetBool(value, key);

    public int GetInt(string key, int fallback) => Defaults[key] is null ? fallback : (int)Defaults.IntForKey(key);

    public void SetInt(string key, int value) => Defaults.SetInt(value, key);

    public void Remove(string key) => Defaults.RemoveObject(key);
}
