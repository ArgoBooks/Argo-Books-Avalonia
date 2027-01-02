using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The franchise rows under Features: making the company head office of a franchise system, and applying a template head office handed out.</summary>
public partial class SettingsModalViewModel
{
    private bool _originalFranchiseHeadOffice;
    private string _originalFranchiseGstNumber = string.Empty;

    [ObservableProperty]
    private bool _isFranchiseOffered;

    [ObservableProperty]
    private bool _isFranchiseLocation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFranchiseGstNumber))]
    private bool _isFranchiseHeadOffice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FranchiseGstNumberProblem), nameof(HasFranchiseGstNumberProblem))]
    private string _franchiseGstNumber = string.Empty;

    public bool ShowFranchiseGstNumber => IsFranchiseHeadOffice && !IsFranchiseLocation;

    public string FranchiseGstNumberProblem =>
        FranchiseGstNumber.Trim().Length == 0 || FranchiseTax.IsGstNumber(FranchiseGstNumber)
            ? string.Empty
            : "Write it as the nine-digit business number, RT and four digits, such as 123456789 RT0001.".Translate();

    public bool HasFranchiseGstNumberProblem => FranchiseGstNumberProblem.Length > 0;

    public string FranchiseLocationText { get; private set; } = string.Empty;

    private void LoadFranchiseSettings(CompanyData? data)
    {
        IsFranchiseOffered = FranchiseRelease.Ready && data != null && !IsSampleCompany;
        IsFranchiseLocation = data?.Settings.Company.Franchise != null;
        IsFranchiseHeadOffice = data?.Franchise is { Off: false };
        FranchiseGstNumber = data?.Franchise?.Template.HeadOffice.GstNumber ?? string.Empty;
        FranchiseLocationText = data?.Settings.Company.Franchise is { } link
            ? "Location {0} {1} of {2}, on version {3} of its template.".TranslateFormat(link.Location, link.LocationName, link.Template.SystemName, link.Template.Version)
            : "Bring this company onto a template file head office sent: its accounts become categories and its menu becomes products.".Translate();
        OnPropertyChanged(nameof(FranchiseLocationText));
        _originalFranchiseHeadOffice = IsFranchiseHeadOffice;
        _originalFranchiseGstNumber = FranchiseGstNumber;
    }

    private bool FranchiseSettingsChanged =>
        IsFranchiseOffered && (IsFranchiseHeadOffice != _originalFranchiseHeadOffice || FranchiseGstNumber.Trim() != _originalFranchiseGstNumber.Trim());

    private void RevertFranchiseSettings()
    {
        IsFranchiseHeadOffice = _originalFranchiseHeadOffice;
        FranchiseGstNumber = _originalFranchiseGstNumber;
    }

    private void SaveFranchiseSettings(CompanyData? data)
    {
        if (data == null || !FranchiseSettingsChanged || IsFranchiseLocation)
            return;
        var on = IsFranchiseHeadOffice;
        var number = FranchiseGstNumber.Trim();
        var description = on == _originalFranchiseHeadOffice
            ? "Change the GST/HST number on royalty statements".Translate()
            : on ? "Make this company a franchise head office".Translate() : "Turn off franchise head office".Translate();
        Services.FranchiseSteps.Run(data, description, d =>
        {
            if (!on)
            {
                HeadOfficeBooks.Stop(d);
                return;
            }
            var books = HeadOfficeBooks.Start(d, FranchiseHubViewModel.Today);
            books.Template.HeadOffice.GstNumber = number.Length == 0 ? null : FranchiseTax.FormatGstNumber(number);
        });
        _originalFranchiseHeadOffice = on;
        _originalFranchiseGstNumber = FranchiseGstNumber;
    }

    [RelayCommand]
    private void ApplyFranchiseTemplate() => _ = App.ApplyFranchiseTemplateAsync();
}
