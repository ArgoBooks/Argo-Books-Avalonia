using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>The period sheet: the six periods with their dates and profit; picking one closes the sheet with its key.</summary>
public sealed partial class PeriodSheetViewModel : ObservableObject
{
    public PeriodSheetViewModel(PhoneSnapshot? books, string? selected)
    {
        var today = DateOnly.FromDateTime(MobileApp.Clock.Now.LocalDateTime);
        Rows = books is null ? [] : HomeFigures.PeriodRows(books, selected ?? SnapPeriodKeys.ThisMonth, today, DisplaySettings.Current.DayFirst);
    }

    public IReadOnlyList<PeriodRow> Rows { get; }

    /// <summary>The key picked; the sheet also closes with it, and Home shows that period.</summary>
    public string? Picked { get; private set; }

    [RelayCommand]
    private void Pick(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;
        Picked = key;
        if (MobileApp.HasRoot)
            MobileApp.Sheets.Close(key);
    }
}

/// <summary>The company switcher: every paired company with how fresh its books are, and pairing another.</summary>
public sealed partial class CompanySheetViewModel : ObservableObject
{
    private readonly IBooksHub? _hub;
    private bool _switching;

    public CompanySheetViewModel(IBooksHub? hub = null)
    {
        _hub = hub ?? MobileApp.Hub;
        Rows = _hub is null ? [] : HomeFigures.Companies(_hub, MobileApp.Clock.Now);
    }

    public IReadOnlyList<CompanyRow> Rows { get; }

    [RelayCommand]
    private async Task SwitchAsync(CompanyRow? row)
    {
        if (row is null || _hub is null || _switching)
            return;
        if (MobileApp.HasRoot)
            MobileApp.Sheets.Close();
        if (row.IsCurrent)
            return;
        _switching = true;
        try
        {
            await _hub.SwitchToAsync(row.Uid);
        }
        finally
        {
            _switching = false;
        }
    }

    [RelayCommand]
    private void AddCompany()
    {
        if (!MobileApp.HasRoot)
            return;
        MobileApp.Sheets.Close();
        MobileApp.Navigator.Open("settings/pair");
    }
}
