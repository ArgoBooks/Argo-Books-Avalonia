using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Integrations tab's Salla page: pairing the store with a code from the Argo Books app in Salla, and syncing its orders, refunds and fees.</summary>
public partial class SettingsModalViewModel
{
    /// <summary>Salla publishes its payment fees for Saudi stores only, and the sync works them out from those rates, so the tab shows for a Saudi company.</summary>
    public bool IsSallaTabVisible => Core.Services.Gulf.SaudiRelease.IsOn(App.CompanyManager?.CompanyData);

    [ObservableProperty]
    private bool _sallaConnected;

    [ObservableProperty]
    private string? _sallaStoreName;

    [ObservableProperty]
    private string? _sallaStoreDomain;

    [ObservableProperty]
    private string? _sallaLastSyncText;

    [ObservableProperty]
    private string? _sallaImportFromText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnectSalla))]
    private string _sallaCodeInput = string.Empty;

    [ObservableProperty]
    private string? _sallaError;

    [ObservableProperty]
    private string? _sallaEndedText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnectSalla))]
    private bool _isConnectingSalla;

    [ObservableProperty]
    private bool _isSyncingSalla;

    [ObservableProperty]
    private string _sallaSyncStatus = string.Empty;

    public bool CanConnectSalla => !IsConnectingSalla && ShopifyApiClient.NormalizeCode(SallaCodeInput).Length == ShopifyApiClient.CodeLength;

    /// <summary>Claims the typed code for this company and stores the connection to the store behind it.</summary>
    public async Task<bool> TryConnectSallaAsync(SallaApiClient client, CompanyData data)
    {
        IsConnectingSalla = true;
        SallaError = null;
        SallaPairResult result;
        string uid;
        try
        {
            // Every integration names the company with one id, so the server sees the same books behind each.
            var api = data.Settings.Integrations.ArgoApi;
            uid = api.CompanyUid ?? data.Settings.Integrations.SallaIfUsed?.CompanyUid ?? data.Settings.Integrations.Shopify.CompanyUid ?? data.Settings.MobileSync.CompanyUid ?? Guid.NewGuid().ToString("N");
            api.CompanyUid = uid;
            result = await client.ClaimCodeAsync(SallaCodeInput, uid, data.Settings.Company.Name,
                LicenseAuthHelper.GetDeviceId() ?? string.Empty, LicenseAuthHelper.GetLicenseKey());
        }
        catch (Exception ex) when (ex is SallaApiException or HttpRequestException or TaskCanceledException)
        {
            SallaError = ex is SallaApiException { Code: "INVALID_CODE" or "CODE_EXPIRED" }
                ? "That code didn't work. Open the Argo Books app in Salla for a new one.".Translate()
                : ErrorText.For(ex);
            return false;
        }
        finally
        {
            IsConnectingSalla = false;
        }

        var salla = data.Settings.Integrations.Salla;
        salla.CompanyUid = uid;
        salla.Connected = true;
        salla.ConnectionToken = result.ConnectionToken;
        salla.StoreId = result.StoreId;
        salla.StoreName = result.StoreName;
        salla.StoreDomain = result.StoreDomain;
        salla.ImportFrom = DateTime.TryParse(result.ImportFrom, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var from) ? from.Date : null;
        salla.EndedReason = null;
        data.MarkAsModified();

        SallaCodeInput = string.Empty;
        ShowSallaState(salla);
        return true;
    }

    [RelayCommand]
    private async Task ConnectSalla()
    {
        if (!CanConnectSalla)
            return;
        var data = App.CompanyManager?.CompanyData;
        if (data == null || !Core.Services.Gulf.SaudiRelease.IsOn(data) || App.SharedHttpClient == null)
            return;
        if (!await TryConnectSallaAsync(new SallaApiClient(App.SharedHttpClient), data))
            return;
        await SaveIntegrationChangeAsync();
        await SyncSallaCommand.ExecuteAsync(null);
    }

    /// <summary>Shows what the store has waiting and brings it in when the merchant chooses Import, through the flow the Revenue page shares.</summary>
    [RelayCommand]
    private async Task SyncSalla()
    {
        var data = App.CompanyManager?.CompanyData;
        if (IsSyncingSalla || !SallaSync.IsConnected(data) || App.SharedHttpClient == null)
            return;
        var salla = data!.Settings.Integrations.Salla;

        IsSyncingSalla = true;
        SallaError = null;
        try
        {
            await IntegrationImportFlow.RunSallaAsync(data, App.SharedHttpClient, new IntegrationImportFlow.Host
            {
                SetStatus = v => SallaSyncStatus = v,
                SetBusy = busy => IsSyncingSalla = busy,
                // A message box, not a notification: this modal sits over where notifications appear.
                Inform = App.ShowInfoDialogAsync,
                AfterChange = () => ShowSallaState(salla)
            });
        }
        finally
        {
            IsSyncingSalla = false;
            SallaSyncStatus = string.Empty;
            ShowSallaState(salla);
        }
    }

    /// <summary>Ends the connection and forgets its token, keeping what was imported and the Salla balance for payout matching.</summary>
    public async Task DisconnectSallaAsync(SallaSyncService service, CompanyData data)
    {
        await service.DisconnectAsync(data);
        SallaSync.Disconnect(data, "disconnected");
        SallaError = null;
        ShowSallaState(data.Settings.Integrations.Salla);
    }

    [RelayCommand]
    private async Task DisconnectSalla()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || App.SharedHttpClient == null)
            return;
        await DisconnectSallaAsync(SallaSync.Service(App.SharedHttpClient), data);
        await SaveIntegrationChangeAsync();
    }

    [RelayCommand]
    private void OpenSallaAppStore() => UrlHelper.SafeOpenUrl(WebsiteUrls.SallaAppStore);

    [RelayCommand]
    private void OpenSallaGuide() => UrlHelper.SafeOpenUrl(WebsiteUrls.SallaGuide);

    public void ShowSallaState(SallaIntegrationSettings? salla)
    {
        SallaConnected = salla?.Connected ?? false;
        SallaStoreName = string.IsNullOrWhiteSpace(salla?.StoreName) ? salla?.StoreDomain : salla.StoreName;
        SallaStoreDomain = SallaConnected ? salla?.StoreDomain : null;
        SallaLastSyncText = salla?.LastSyncTime is { } t ? "Last synced {0}".TranslateFormat(DateFormatService.Format(t) + " " + t.ToString("h:mm tt")) : null;
        SallaImportFromText = salla?.ImportFrom is { } from ? "Orders from {0} on".TranslateFormat(DateFormatService.Format(from)) : null;
        SallaEndedText = SallaConnected ? null : SallaSync.EndedText(salla?.EndedReason);
        OnPropertyChanged(nameof(IsSallaTabVisible));
    }

    private void LoadSallaState()
    {
        SallaCodeInput = string.Empty;
        SallaError = null;
        ShowSallaState(App.CompanyManager?.CompanyData?.Settings.Integrations.SallaIfUsed);
    }
}
