using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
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

    private async Task CheckSallaPendingAsync()
    {
        var page = await SallaSync.PendingAsync(App.CompanyManager?.CompanyData);
        var orders = page?.Orders.Count ?? 0;
        var refunds = page?.Refunds.Count ?? 0;
        SallaBannerText = SallaSync.BannerText(orders, refunds);
        SallaBannerVisible = orders + refunds > 0;
    }

    [RelayCommand]
    private async Task SyncSallaFromBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (IsSyncingSalla || data?.Settings.Integrations.Salla is not { Connected: true } salla)
            return;

        IsSyncingSalla = true;
        try
        {
            if (await SallaSync.PendingAsync(data) is not { } page || page.Orders.Count + page.Refunds.Count == 0)
                return;
            var subtitle = salla.LastSyncTime is { } last
                ? "Since your last sync on {0}. Nothing is saved until you choose Import.".TranslateFormat(DateFormatService.Format(last))
                : "Nothing is saved until you choose Import.".Translate();
            if (App.ShopifyImportPreview is { } window)
                await window.ShowAsync(SallaSync.Rows(SallaSyncPreview.From(page.Orders, page.Refunds)), subtitle, "Bring in from Salla".Translate());
        }
        finally
        {
            IsSyncingSalla = false;
        }
    }

    [RelayCommand]
    private void DismissSallaBanner() => SallaBannerVisible = false;
}
