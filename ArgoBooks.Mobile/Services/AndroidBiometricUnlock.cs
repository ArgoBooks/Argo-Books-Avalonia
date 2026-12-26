using System;
using System.Threading;
using System.Threading.Tasks;
using AndroidX.Biometric;
using AndroidX.Core.Content;
using AndroidX.Fragment.App;
using ArgoBooks.Mobile.UI.Platform;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Android's lock prompt, which also takes the phone's PIN, pattern or password so the lock works with no fingerprint enrolled.</summary>
public sealed class AndroidBiometricUnlock : IBiometricUnlock
{
    // Android 9 and 10 cannot pair a strong biometric with the PIN, so they accept any enrolled biometric.
    private static int Authenticators => OperatingSystem.IsAndroidVersionAtLeast(30)
        ? BiometricManager.Authenticators.BiometricStrong | BiometricManager.Authenticators.DeviceCredential
        : BiometricManager.Authenticators.BiometricWeak | BiometricManager.Authenticators.DeviceCredential;

    public BiometricAvailability Availability
    {
        get
        {
            var result = BiometricManager.From(Android.App.Application.Context).CanAuthenticate(Authenticators);
            if (result == BiometricManager.BiometricSuccess)
                return BiometricAvailability.Available;
            return result == BiometricManager.BiometricErrorNoneEnrolled
                ? BiometricAvailability.NotEnrolled
                : BiometricAvailability.NoHardware;
        }
    }

    public UnlockKind Kind => UnlockKind.Fingerprint;

    public Task<UnlockOutcome> AuthenticateAsync(string title, string? subtitle = null, CancellationToken ct = default)
    {
        if (MauiPlatform.CurrentActivity is not FragmentActivity activity || Availability != BiometricAvailability.Available)
            return Task.FromResult(UnlockOutcome.NotAvailable);

        var tcs = new TaskCompletionSource<UnlockOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.RunOnUiThread(() =>
        {
            var prompt = new BiometricPrompt(activity, ContextCompat.GetMainExecutor(activity)!, new Callback(tcs));
            var builder = new BiometricPrompt.PromptInfo.Builder()
                .SetTitle(title)
                .SetAllowedAuthenticators(Authenticators);
            if (subtitle is not null)
                builder.SetSubtitle(subtitle);
            prompt.Authenticate(builder.Build());
            ct.Register(() => activity.RunOnUiThread(prompt.CancelAuthentication));
        });
        return tcs.Task;
    }

    private sealed class Callback(TaskCompletionSource<UnlockOutcome> tcs) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult result) =>
            tcs.TrySetResult(UnlockOutcome.Unlocked);

        public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence errString) =>
            tcs.TrySetResult(errorCode switch
            {
                BiometricPrompt.ErrorLockout or BiometricPrompt.ErrorLockoutPermanent => UnlockOutcome.LockedOut,
                BiometricPrompt.ErrorNoBiometrics or BiometricPrompt.ErrorHwNotPresent or BiometricPrompt.ErrorNoDeviceCredential => UnlockOutcome.NotAvailable,
                _ => UnlockOutcome.Cancelled,
            });

        // A wrong fingerprint keeps the prompt open for another try, so nothing is resolved here.
        public override void OnAuthenticationFailed()
        {
        }
    }
}
