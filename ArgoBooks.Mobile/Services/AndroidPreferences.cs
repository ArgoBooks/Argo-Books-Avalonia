using ArgoBooks.Mobile.UI.Platform;
using MauiPreferences = Microsoft.Maui.Storage.Preferences;

namespace ArgoBooks.Mobile.Services;

/// <summary>Small settings in Android's shared preferences; nothing secret goes here.</summary>
public sealed class AndroidPreferences : IPreferences
{
    public string? GetString(string key) => MauiPreferences.Default.Get<string?>(key, null);

    public void SetString(string key, string? value)
    {
        if (value is null)
            MauiPreferences.Default.Remove(key);
        else
            MauiPreferences.Default.Set(key, value);
    }

    public bool GetBool(string key, bool fallback) => MauiPreferences.Default.Get(key, fallback);

    public void SetBool(string key, bool value) => MauiPreferences.Default.Set(key, value);

    public int GetInt(string key, int fallback) => MauiPreferences.Default.Get(key, fallback);

    public void SetInt(string key, int value) => MauiPreferences.Default.Set(key, value);

    public void Remove(string key) => MauiPreferences.Default.Remove(key);
}
