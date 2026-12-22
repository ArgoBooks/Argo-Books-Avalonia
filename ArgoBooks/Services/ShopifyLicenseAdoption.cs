using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;
using Avalonia.Threading;

namespace ArgoBooks.Services;

/// <summary>Takes up the Premium key a paid Shopify plan carries, unless the computer already has a key that still works.</summary>
public class ShopifyLicenseAdoption(
    Func<string?> storedKey,
    Func<Task<LicenseValidationStatus>> validateStored,
    Func<string, Task> save,
    Action adopted)
{
    /// <summary>Saves the plan's key and turns Premium on; false when there is no key, it is already stored, or the stored key still works or can't be checked.</summary>
    public async Task<bool> AdoptAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        var stored = storedKey();
        if (string.Equals(stored, key, StringComparison.OrdinalIgnoreCase))
            return false;

        // A key bought elsewhere, such as through Stripe, is never replaced while it may still be good.
        if (!string.IsNullOrEmpty(stored)
            && await validateStored() is LicenseValidationStatus.Valid or LicenseValidationStatus.NetworkError or LicenseValidationStatus.RateLimited)
            return false;

        await save(key);
        adopted();
        return true;
    }

    /// <summary>The adoption wired to this computer's licence, the plan on every screen and the notification panel.</summary>
    public static ShopifyLicenseAdoption ForApp() => new(
        () => App.LicenseService?.GetLicenseKey(),
        async () => App.LicenseService is { } licence
            ? (await licence.ValidateLicenseOnlineAsync()).Status
            : LicenseValidationStatus.NetworkError,
        key => App.LicenseService?.SaveLicenseAsync(true, key) ?? Task.CompletedTask,
        () => Dispatcher.UIThread.Post(() =>
        {
            App.SetPlanStatus(true);
            App.AddNotification(
                "Premium unlocked".Translate(),
                "Your Shopify plan unlocked Argo Books Premium.".Translate(),
                NotificationType.Success);
        }));
}
