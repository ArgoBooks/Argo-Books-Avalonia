using ArgoBooks.Mobile.UI.Platform;
using Foundation;
using LocalAuthentication;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Face ID or Touch ID, falling back to the phone's passcode, so the lock works with no face or finger enrolled.</summary>
public sealed class IosBiometricUnlock : IBiometricUnlock
{
    public BiometricAvailability Availability
    {
        get
        {
            using var context = new LAContext();
            if (context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthentication, out var error))
                return BiometricAvailability.Available;
            return error?.Code == (long)LAStatus.PasscodeNotSet ? BiometricAvailability.NotEnrolled : BiometricAvailability.NoHardware;
        }
    }

    public async Task<UnlockOutcome> AuthenticateAsync(string title, string? subtitle = null, CancellationToken ct = default)
    {
        if (Availability != BiometricAvailability.Available)
            return UnlockOutcome.NotAvailable;

        using var context = new LAContext();
        using var registration = ct.Register(() => context.Invalidate());
        var (unlocked, error) = await context.EvaluatePolicyAsync(LAPolicy.DeviceOwnerAuthentication, subtitle ?? title);
        if (unlocked)
            return UnlockOutcome.Unlocked;
        return (LAStatus)(error?.Code ?? (long)LAStatus.UserCancel) switch
        {
            LAStatus.BiometryLockout => UnlockOutcome.LockedOut,
            LAStatus.PasscodeNotSet or LAStatus.BiometryNotAvailable or LAStatus.BiometryNotEnrolled => UnlockOutcome.NotAvailable,
            _ => UnlockOutcome.Cancelled,
        };
    }
}
