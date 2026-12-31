using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;
using Avalonia.Threading;

namespace ArgoBooks.Services;

/// <summary>Switches Premium on in a free copy when friends it referred have earned it free months, and notices when those months run out.</summary>
public static class ReferFriendMonths
{
    /// <summary>Asks the website for this copy's link and friends, sending the licence key when there is one.</summary>
    public static async Task<ReferStatus?> FetchAsync(CancellationToken cancellationToken = default)
    {
        if (App.SharedHttpClient is not { } client)
            return null;

        try
        {
            return await ReferFriendService.FetchAsync(client, LicenseAuthHelper.GetDeviceId(), LicenseAuthHelper.GetLicenseKey(), cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            NetworkFailure.Report(App.ErrorLogger, ex, "Refer a friend check failed");
            return null;
        }
    }

    /// <summary>Keeps the link's code, and switches Premium on when the answer carries the key for this copy's free months.</summary>
    public static async Task ApplyAsync(ReferStatus status)
    {
        if (App.SettingsService is { } settingsService && settingsService.GlobalSettings.ReferLinkCode != status.Code)
        {
            settingsService.GlobalSettings.ReferLinkCode = status.Code;
            await settingsService.SaveGlobalSettingsAsync();
        }

        if (string.IsNullOrWhiteSpace(status.LicenseKey) || App.LicenseService is not { } licenseService
            || !string.IsNullOrEmpty(licenseService.GetLicenseKey()))
            return;

        await licenseService.SaveLicenseAsync(true, status.LicenseKey, status.Plan);
        if (App.SettingsService is { } settings)
        {
            settings.GlobalSettings.ReferFreeMonthsKey = ReferFriendService.KeyFingerprint(status.LicenseKey);
            await settings.SaveGlobalSettingsAsync();
        }

        var until = ReferFriendService.ParseDate(status.Months?.PremiumUntil);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            App.SetPlanStatus(PlanTiers.FromServer(status.Plan));
            App.AddNotification("Premium is on".Translate(),
                until is { } end
                    ? "Friends you referred earned you free months. Premium is on until {0}.".TranslateFormat(PayrollDateText.ShortDate(end))
                    : "Friends you referred earned you free months, so Premium is on.".Translate(),
                NotificationType.Success);
        });
    }

    /// <summary>At startup, a free copy that has shown its link asks once whether friends have earned it free months.</summary>
    public static async Task PickUpAsync()
    {
        try
        {
            if (App.SettingsService?.GlobalSettings.ReferLinkCode is not { Length: > 0 }
                || !string.IsNullOrEmpty(App.LicenseService?.GetLicenseKey()))
                return;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (await FetchAsync(timeout.Token) is { } status)
                await ApplyAsync(status);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.License, "Refer a friend startup check failed");
        }
    }

    /// <summary>Whether the licence key the app holds is the one its free months switched on.</summary>
    public static bool HoldsFreeMonthsKey(string? key) =>
        ReferFriendService.IsFreeMonthsKey(key, App.SettingsService?.GlobalSettings.ReferFreeMonthsKey);

    /// <summary>Says the free months have run out, with nothing to cancel, then checks whether more have been earned since.</summary>
    public static async Task EndedAsync()
    {
        if (App.SettingsService is { } settingsService)
        {
            settingsService.GlobalSettings.ReferFreeMonthsKey = null;
            await settingsService.SaveGlobalSettingsAsync();
        }

        App.AddNotification("Your free months have ended".Translate(),
            "You're back on the Free plan. There's nothing to cancel.".Translate());
        await PickUpAsync();
    }
}
