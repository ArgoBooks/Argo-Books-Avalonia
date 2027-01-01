using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Integrations tab's Salla page: pairing the store with a code from the Argo Books app in Salla, and syncing its orders, refunds and fees.</summary>
public partial class SettingsModalViewModel
{
    private static readonly string[] SallaCountries = ["SA", "AE", "KW", "BH", "QA", "OM"];

    /// <summary>Salla sells to stores in the Gulf, so the tab shows for a company there.</summary>
    public bool IsSallaTabVisible =>
        Core.Data.Countries.Find(App.CompanyManager?.CompanyData?.Settings.Company.Country)?.Code is { } code && SallaCountries.Contains(code);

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

    [RelayCommand]
    private void ConnectSalla()
    {
        if (!CanConnectSalla)
            return;
        SallaError = "Argo Books can't reach Salla yet. Try again after the next update.".Translate();
    }

    /// <summary>Shows what the store has waiting and brings it in when the merchant chooses Import.</summary>
    [RelayCommand]
    private async Task SyncSalla()
    {
        var data = App.CompanyManager?.CompanyData;
        if (IsSyncingSalla || data?.Settings.Integrations.Salla is not { Connected: true } salla)
            return;

        IsSyncingSalla = true;
        SallaError = null;
        SallaSyncStatus = "Checking Salla for new orders...".Translate();
        try
        {
            if (await SallaSync.PendingAsync(data) is not { } page || page.Orders.Count + page.Refunds.Count == 0)
            {
                await App.ShowInfoDialogAsync("Salla".Translate(), "Nothing new to bring in.".Translate());
                return;
            }
            var preview = SallaSyncPreview.From(page.Orders, page.Refunds);
            var subtitle = salla.LastSyncTime is { } last
                ? "Since your last sync on {0}. Nothing is saved until you choose Import.".TranslateFormat(DateFormatService.Format(last))
                : "Nothing is saved until you choose Import.".Translate();
            SallaSyncStatus = string.Empty;
            if (App.ShopifyImportPreview is { } window)
                await window.ShowAsync(SallaSync.Rows(preview), subtitle, "Bring in from Salla".Translate());
        }
        finally
        {
            IsSyncingSalla = false;
            SallaSyncStatus = string.Empty;
            ShowSallaState(salla);
        }
    }

    [RelayCommand]
    private async Task DisconnectSalla()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
            return;
        var salla = data.Settings.Integrations.Salla;
        salla.Connected = false;
        salla.ConnectionToken = null;
        data.MarkAsModified();
        ShowSallaState(salla);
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
        SallaEndedText = SallaConnected || salla?.EndedReason == null ? null : "Argo Books was removed from your Salla store, so the connection ended.".Translate();
        OnPropertyChanged(nameof(IsSallaTabVisible));
    }

    private void LoadSallaState()
    {
        SallaCodeInput = string.Empty;
        SallaError = null;
        ShowSallaState(App.CompanyManager?.CompanyData?.Settings.Integrations.Salla);
    }
}
