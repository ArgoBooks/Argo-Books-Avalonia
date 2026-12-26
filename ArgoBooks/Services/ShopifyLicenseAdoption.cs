using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;
using Avalonia.Threading;

namespace ArgoBooks.Services;

/// <summary>Takes up the Premium key and plan a paid Shopify plan carries, unless the computer already has a key that still works; <c>adopted</c> is told whether the key itself is new.</summary>
public class ShopifyLicenseAdoption(
    Func<string?> storedKey,
    Func<PlanTier> storedTier,
    Func<Task<LicenseValidationStatus>> validateStored,
    Func<string, string?, Task> save,
    Action<PlanTier, bool> adopted)
{
    /// <summary>Saves and applies the plan's key and plan; false when there is no key, nothing changed, or a stored key that may still work is kept.</summary>
    public async Task<bool> AdoptAsync(string? key, string? plan)
    {
        if (string.IsNullOrWhiteSpace(key) || plan == "free")
            return false;

        var tier = PlanTiers.FromServer(plan);
        // The plan is stored in the website's own spelling, so the Shopify handle and a later licence check agree.
        var serverPlan = PlanTiers.ToServer(tier);

        var stored = storedKey();
        if (string.Equals(stored, key, StringComparison.OrdinalIgnoreCase))
        {
            if (storedTier() == tier)
                return false;

            await save(key, serverPlan);
            adopted(tier, false);
            return true;
        }

        // A key bought elsewhere, such as through Stripe, is kept while it may still be good, unless the merchant now pays Shopify for payroll it lacks.
        if (!string.IsNullOrEmpty(stored)
            && !AddsPayroll(tier, storedTier())
            && await validateStored() is LicenseValidationStatus.Valid or LicenseValidationStatus.NetworkError or LicenseValidationStatus.RateLimited)
            return false;

        await save(key, serverPlan);
        adopted(tier, true);
        return true;
    }

    private static bool AddsPayroll(PlanTier shopify, PlanTier stored) =>
        shopify == PlanTier.PremiumPayroll && stored is PlanTier.Premium or PlanTier.PremiumPayrollCanada;

    /// <summary>The adoption wired to this computer's licence, the plan on every screen and the notification panel.</summary>
    public static ShopifyLicenseAdoption ForApp() => new(
        () => App.LicenseService?.GetLicenseKey(),
        () => App.LicenseService?.LoadPlanTier() ?? PlanTier.Free,
        async () => App.LicenseService is { } licence
            ? (await licence.ValidateLicenseOnlineAsync()).Status
            : LicenseValidationStatus.NetworkError,
        (key, plan) => App.LicenseService?.SaveLicenseAsync(true, key, plan) ?? Task.CompletedTask,
        (tier, newKey) => Dispatcher.UIThread.Post(() =>
        {
            App.SetPlanStatus(tier);
            if (!newKey)
                return;

            App.AddNotification(
                "Premium unlocked".Translate(),
                "Your Shopify plan unlocked Argo Books Premium.".Translate(),
                NotificationType.Success);
        }));
}
