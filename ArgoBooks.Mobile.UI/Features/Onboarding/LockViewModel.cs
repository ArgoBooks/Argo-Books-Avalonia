using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Platform;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

/// <summary>The lock screen: asks for the phone's own lock, such as a fingerprint, Face ID or the PIN, before any figures show.</summary>
public sealed partial class LockViewModel : ObservableObject
{
    public static string LockedOutText => "Too many tries. Wait a moment, then try again.".Translate();

    private readonly IBiometricUnlock _biometrics;
    private readonly Action _unlock;

    public LockViewModel(IBiometricUnlock? biometrics = null, Action? unlock = null)
    {
        _biometrics = biometrics ?? MobileApp.Biometrics;
        _unlock = unlock ?? DefaultUnlock;
        UnlockText = UnlockWords.UnlockButton(_biometrics);
        UnlockIcon = UnlockWords.Icon(_biometrics);
    }

    public string UnlockText { get; }

    public Geometry UnlockIcon { get; }

    [ObservableProperty]
    public partial bool IsAuthenticating { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    public bool IsUnlocked { get; private set; }

    /// <summary>Asks as soon as the lock shows, so most unlocks take a single touch.</summary>
    public Task PromptAsync() => UnlockAsync();

    [RelayCommand]
    private async Task UnlockAsync()
    {
        if (IsAuthenticating || IsUnlocked)
            return;
        IsAuthenticating = true;
        Message = null;
        try
        {
            var outcome = await _biometrics.AuthenticateAsync("Unlock Argo Books".Translate());
            switch (outcome)
            {
                // A phone with no screen lock has nothing to check against, so the app opens rather than shutting the owner out.
                case UnlockOutcome.Unlocked or UnlockOutcome.NotAvailable:
                    IsUnlocked = true;
                    _unlock();
                    break;
                case UnlockOutcome.LockedOut:
                    Message = LockedOutText;
                    break;
            }
        }
        finally
        {
            IsAuthenticating = false;
        }
    }

    private static void DefaultUnlock()
    {
        AppLock.Current?.RecordUnlocked();
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Unlock();
    }
}
