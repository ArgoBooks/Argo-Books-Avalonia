using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Revenue page's banner for a connected Salla store with orders waiting.</summary>
public partial class RevenuePageViewModel
{
    [ObservableProperty]
    private bool _sallaBannerVisible;

    [ObservableProperty]
    private string _sallaBannerText = string.Empty;

    [ObservableProperty]
    private bool _isSyncingSalla;

    [ObservableProperty]
    private string _sallaSyncStatus = string.Empty;

    /// <summary>Shows the banner when the store has anything waiting; a store that can't be reached leaves the banner as it was.</summary>
    private async Task CheckSallaPendingAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (!SallaSync.IsConnected(data))
        {
            SallaBannerVisible = false;
            return;
        }
        try
        {
            if (await SallaSync.CountsAsync(data, App.SharedHttpClient) is not { } counts)
                return;
            SallaBannerText = SallaSync.BannerText(counts.Orders, counts.Refunds);
            SallaBannerVisible = counts.Orders + counts.Refunds > 0;
        }
        catch (Exception ex) when (ex is SallaApiException or HttpRequestException or TaskCanceledException)
        {
            if (SallaSync.TryEnd(data!, ex) != null)
            {
                SallaBannerVisible = false;
                App.SettingsModalViewModel?.ShowSallaState(data!.Settings.Integrations.Salla);
            }
            else
                App.ErrorLogger?.LogWarning("Checking Salla for new orders failed", ex.Message, ErrorCategory.Api);
        }
    }

    [RelayCommand]
    private async Task SyncSallaFromBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (IsSyncingSalla || !SallaSync.IsConnected(data) || App.SharedHttpClient == null)
            return;

        IsSyncingSalla = true;
        try
        {
            await IntegrationImportFlow.RunSallaAsync(data!, App.SharedHttpClient, new IntegrationImportFlow.Host
            {
                SetStatus = v => SallaSyncStatus = v,
                SetBusy = busy => IsSyncingSalla = busy,
                Inform = Notify,
                AfterChange = LoadRevenue,
                AfterQueueChange = CheckSallaPendingAsync
            });
        }
        finally
        {
            IsSyncingSalla = false;
            SallaSyncStatus = string.Empty;
            // An ended connection is reconnected from Settings, so the banner has nothing more to offer.
            if (!SallaSync.IsConnected(data))
                SallaBannerVisible = false;
        }
    }

    [RelayCommand]
    private void DismissSallaBanner() => SallaBannerVisible = false;
}
