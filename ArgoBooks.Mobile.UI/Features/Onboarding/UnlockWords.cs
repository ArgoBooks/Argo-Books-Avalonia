using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Mobile.UI.Platform;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

/// <summary>The app lock's words and icon: Face ID or Touch ID and the passcode on an iPhone, the fingerprint and PIN on Android.</summary>
public static class UnlockWords
{
    public static string UnlockButton(IBiometricUnlock biometrics) => biometrics.Kind switch
    {
        UnlockKind.FaceId => "Unlock with Face ID".Translate(),
        UnlockKind.TouchId => "Unlock with Touch ID".Translate(),
        UnlockKind.Passcode => "Unlock with your passcode".Translate(),
        _ => biometrics.Availability == BiometricAvailability.Available
            ? "Unlock with your fingerprint".Translate()
            : "Unlock with your phone's PIN".Translate(),
    };

    /// <summary>The line under App lock in Settings.</summary>
    public static string SettingSubtitle(IBiometricUnlock biometrics) => biometrics.Kind switch
    {
        UnlockKind.FaceId => "Face ID or passcode to open".Translate(),
        UnlockKind.TouchId => "Touch ID or passcode to open".Translate(),
        UnlockKind.Passcode => "Passcode to open".Translate(),
        _ => "Fingerprint or PIN to open".Translate(),
    };

    /// <summary>The line the phone's own prompt shows when the lock is turned on or off.</summary>
    public static string PromptSubtitle(IBiometricUnlock biometrics) => biometrics.Kind switch
    {
        UnlockKind.FaceId => "Use Face ID or your passcode".Translate(),
        UnlockKind.TouchId => "Use Touch ID or your passcode".Translate(),
        UnlockKind.Passcode => "Use your passcode".Translate(),
        _ => "Use your fingerprint or your phone's PIN".Translate(),
    };

    /// <summary>The Privacy page's note on what keeps this phone's copy safe.</summary>
    public static string PrivacyNote(IBiometricUnlock biometrics) => biometrics.Kind switch
    {
        UnlockKind.FaceId => WithLockSentence("App lock adds Face ID or your passcode.".Translate()),
        UnlockKind.TouchId => WithLockSentence("App lock adds Touch ID or your passcode.".Translate()),
        UnlockKind.Passcode => WithLockSentence("App lock adds your passcode.".Translate()),
        _ => "What this phone keeps is locked with a key in the phone's secure storage, so a copied file or backup shows nothing. App lock adds your fingerprint or PIN.".Translate(),
    };

    // The language files tell long texts apart by their first fifty letters, so the iPhone's note is two texts joined here.
    private static string WithLockSentence(string lockSentence)
    {
        var first = "What the app keeps on this phone is locked with a key in the phone's secure storage, so a copied file or backup shows nothing.".Translate();
        return first.EndsWith('。') ? first + lockSentence : first + " " + lockSentence;
    }

    public static Geometry Icon(IBiometricUnlock biometrics) => biometrics.Kind switch
    {
        UnlockKind.FaceId => Icons.Face,
        UnlockKind.Passcode => Icons.Lock,
        _ => Icons.Fingerprint,
    };
}
