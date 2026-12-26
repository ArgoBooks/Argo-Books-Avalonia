using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>The phone's own settings beside the display ones: the app lock and sending photos over mobile data.</summary>
public sealed class PhoneSettings(IPreferences preferences)
{
    public const string LockEnabledKey = "applock.enabled";
    public const string LockAfterKey = "applock.after_seconds";
    public const string PhotosOnMobileDataKey = "sync.photos_on_mobile_data";
    public const int DefaultLockAfterSeconds = 60;

    /// <summary>The "Lock after" choices in seconds: immediately, then 1, 5 and 15 minutes.</summary>
    public static IReadOnlyList<int> LockAfterChoices { get; } = [0, 60, 300, 900];

    public static PhoneSettings Current => new(MobileApp.Preferences);

    /// <summary>Whether receipt photos may go over mobile data; when false they wait for Wi-Fi.</summary>
    public static bool PhotosAllowedOnMobileData => !MobileApp.HasPlatform || Current.SendPhotosOnMobileData;

    // The lock starts on because the books hold private figures, as the earlier phone app did.
    public bool LockEnabled
    {
        get => preferences.GetBool(LockEnabledKey, true);
        set => preferences.SetBool(LockEnabledKey, value);
    }

    public int LockAfterSeconds
    {
        get
        {
            var seconds = preferences.GetInt(LockAfterKey, DefaultLockAfterSeconds);
            return LockAfterChoices.Contains(seconds) ? seconds : DefaultLockAfterSeconds;
        }
        set => preferences.SetInt(LockAfterKey, LockAfterChoices.Contains(value) ? value : DefaultLockAfterSeconds);
    }

    public TimeSpan LockAfter => TimeSpan.FromSeconds(LockAfterSeconds);

    public bool SendPhotosOnMobileData
    {
        get => preferences.GetBool(PhotosOnMobileDataKey, true);
        set => preferences.SetBool(PhotosOnMobileDataKey, value);
    }

    /// <summary>The words after "Lock after": "Immediately", "1 minute", "5 minutes" or "15 minutes".</summary>
    public static string LockAfterText(int seconds) => seconds switch
    {
        0 => "Immediately".Translate(),
        60 => "1 minute".Translate(),
        300 => "5 minutes".Translate(),
        _ => "15 minutes".Translate()
    };
}
