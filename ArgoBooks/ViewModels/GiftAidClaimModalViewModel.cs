using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A Gift Aid claim: the gifts it can include, HMRC's schedule spreadsheet for them, and marking them claimed once it is sent.</summary>
public partial class GiftAidClaimModalViewModel(NonprofitChanges changes) : ViewModelBase
{
    private List<GiftAidDonation> _included = [];
    private bool _scheduleSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private DateTimeOffset? _upTo;

    partial void OnUpToChanged(DateTimeOffset? value)
    {
        if (IsOpen)
            Fill();
    }

    [ObservableProperty]
    private string _countText = string.Empty;

    [ObservableProperty]
    private string _countDetail = string.Empty;

    [ObservableProperty]
    private string _taxText = string.Empty;

    [ObservableProperty]
    private string _donationsText = string.Empty;

    [ObservableProperty]
    private bool _hasDonations;

    [ObservableProperty]
    private string _overLimitNote = string.Empty;

    public ObservableCollection<string> LeftOut { get; } = [];

    [ObservableProperty]
    private bool _hasLeftOut;

    [ObservableProperty]
    private string _leftOutTitle = string.Empty;

    [ObservableProperty]
    private List<GiftAidClaimRow> _claims = [];

    [ObservableProperty]
    private bool _hasClaims;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMarkClaimed))]
    private bool _isScheduleSaved;

    public bool CanMarkClaimed => IsScheduleSaved && HasDonations;

    public void Open()
    {
        UpTo = new DateTimeOffset(NonprofitPack.Today);
        IsOpen = true;
        Fill();
    }

    private void Fill()
    {
        if (Data is not { } data)
            return;
        var today = NonprofitPack.Today;
        var upTo = UpTo?.Date ?? today;
        var books = data.Nonprofit ?? new NonprofitBooks();
        var unclaimed = GiftAid.Unclaimed(data, upTo);
        var withAddress = unclaimed.Where(d => GiftAidSchedule.HasScheduleAddress(d.Donor)).ToList();
        _included = withAddress.Take(GiftAid.ScheduleRows).ToList();
        _scheduleSaved = false;
        IsScheduleSaved = false;

        HasDonations = _included.Count > 0;
        CountText = "{0} donations".TranslateFormat(_included.Count.ToString("N0", CultureInfo.CurrentCulture));
        CountDetail = _included.Count == 0
            ? "Nothing to claim up to this date".Translate()
            : "From {0} donors, {1} to {2}".TranslateFormat(_included.Select(d => d.Donor.Id).Distinct().Count().ToString("N0", CultureInfo.CurrentCulture),
                DateFormatService.Format(_included.Min(d => d.Revenue.Date)), DateFormatService.Format(_included.Max(d => d.Revenue.Date)));
        DonationsText = CurrencyService.Format(_included.Sum(d => d.Amount));
        TaxText = CurrencyService.Format(_included.Sum(d => d.Tax));
        OverLimitNote = withAddress.Count > GiftAid.ScheduleRows
            ? "HMRC takes up to {0} donations in one schedule. The oldest {0} are in this one; claim again for the other {1}.".TranslateFormat(
                GiftAid.ScheduleRows.ToString("N0", CultureInfo.CurrentCulture), (withAddress.Count - GiftAid.ScheduleRows).ToString("N0", CultureInfo.CurrentCulture))
            : string.Empty;

        LeftOut.Clear();
        foreach (var donor in unclaimed.Except(withAddress).Select(d => d.Donor).DistinctBy(d => d.Id))
            LeftOut.Add("{0}: needs a house number and postcode".TranslateFormat(donor.Name));
        foreach (var row in GiftAid.Donors(data, today).Where(r => r.Gifts.Any(g => g.Date.Date <= upTo)))
        {
            if (row.Block == GiftAidBlock.AwaitingConfirmation)
                LeftOut.Add("{0}: the oral declaration's confirmation hasn't been sent".TranslateFormat(row.Donor.Name));
            else if (row.Block == GiftAidBlock.NoDeclaration)
                LeftOut.Add("{0}: no declaration".TranslateFormat(row.Donor.Name));
        }
        HasLeftOut = LeftOut.Count > 0;
        LeftOutTitle = "{0} donors left out until they're sorted".TranslateFormat(LeftOut.Count);

        Claims = books.GiftAidClaims.OrderByDescending(c => c.MadeOn).Take(5).Select(c => new GiftAidClaimRow(DateFormatService.Format(c.MadeOn),
            "{0} donations".TranslateFormat(c.RevenueIds.Count.ToString("N0", CultureInfo.CurrentCulture)), CurrencyService.Format(c.Donations),
            CurrencyService.Format(GiftAid.TaxOn(c.Donations)))).ToList();
        HasClaims = Claims.Count > 0;
    }

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (_scheduleSaved && !await App.ConfirmDialogAsync("Close without marking them claimed?".Translate(),
                "If you've sent the schedule to HMRC, mark the donations claimed so they aren't claimed again.".Translate(),
                "Close".Translate(), "Go back".Translate()))
            return;
        IsOpen = false;
    }

    /// <summary>Saves HMRC's schedule spreadsheet with the donations filled in, to upload with the claim in Charities Online.</summary>
    [RelayCommand]
    private async Task SaveScheduleAsync()
    {
        if (_included.Count == 0 || !NonprofitPlan.Allows() || App.DesktopMainWindow?.StorageProvider is not { } storage)
            return;
        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the Gift Aid schedule".Translate(),
                SuggestedFileName = GiftAidSchedule.FileName(NonprofitPack.Today),
                DefaultExtension = "ods",
                FileTypeChoices = [new FilePickerFileType("OpenDocument spreadsheet") { Patterns = ["*.ods"] }],
            });
            if (file == null)
                return;
            var donations = _included;
            var bytes = await Task.Run(() => GiftAidSchedule.Write(donations));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            _scheduleSaved = true;
            IsScheduleSaved = true;
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.GiftAidSchedule");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the schedule: {0}".TranslateFormat(ErrorText.For(ex)));
        }
    }

    /// <summary>Records the claim, so its donations are never put on another one.</summary>
    [RelayCommand]
    private void MarkClaimed()
    {
        if (Data is not { } data || _included.Count == 0)
            return;
        var donations = _included;
        var on = NonprofitPack.Today;
        changes.Record($"Gift Aid claim of {donations.Count} donations", NonprofitPart.Claims,
            () => GiftAid.Record(NonprofitHubViewModel.BooksOf(data), donations, on));
        _scheduleSaved = false;
        IsOpen = false;
        App.AddNotification("Success".Translate(), "{0} donations marked claimed.".TranslateFormat(donations.Count.ToString("N0", CultureInfo.CurrentCulture)),
            NotificationType.Success);
    }
}

public record GiftAidClaimRow(string DateText, string CountText, string DonationsText, string TaxText);
