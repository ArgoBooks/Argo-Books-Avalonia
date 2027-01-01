using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Issues a year's donation receipts, or a US nonprofit's acknowledgment letters, in one go: numbered, signed, and emailed or printed for mail.</summary>
public partial class IssueReceiptsModalViewModel : ViewModelBase
{
    private int _year;
    private List<ReceiptRow> _ready = [];

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    public event EventHandler? Issued;

    public event EventHandler? SetupRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private bool _isUnitedStates;

    [ObservableProperty]
    private string _countText = string.Empty;

    [ObservableProperty]
    private string _countDetail = string.Empty;

    [ObservableProperty]
    private string _eligibleLabel = string.Empty;

    [ObservableProperty]
    private string _eligibleText = string.Empty;

    [ObservableProperty]
    private string _emailText = string.Empty;

    [ObservableProperty]
    private string _mailText = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _issuedOn;

    [ObservableProperty]
    private string _signedBy = string.Empty;

    [ObservableProperty]
    private string _locationText = string.Empty;

    [ObservableProperty]
    private string _emailSubject = string.Empty;

    [ObservableProperty]
    private string _emailMessage = string.Empty;

    [ObservableProperty]
    private List<string> _leftOut = [];

    [ObservableProperty]
    private bool _hasLeftOut;

    [ObservableProperty]
    private string _leftOutTitle = string.Empty;

    [ObservableProperty]
    private string _issueButtonText = string.Empty;

    [ObservableProperty]
    private string _rulesNote = string.Empty;

    public void Open(int year)
    {
        if (Data is not { } data)
            return;
        _year = year;
        var setup = data.Settings.Company.Nonprofit;
        IsUnitedStates = NonprofitPack.CountryOf(data.Settings.Company.Country) == NonprofitCountry.UnitedStates;
        var rows = DonationReceipts.For(data, year);
        _ready = rows.Where(r => r.State == ReceiptState.Ready).ToList();
        var first = setup?.NextReceiptNumber ?? 1;

        Title = IsUnitedStates ? "Send {0} acknowledgments".TranslateFormat(year) : "Issue {0} receipts".TranslateFormat(year);
        CountText = IsUnitedStates
            ? "{0} donors need a letter".TranslateFormat(_ready.Count.ToString("N0", CultureInfo.CurrentCulture))
            : "{0} receipts".TranslateFormat(_ready.Count.ToString("N0", CultureInfo.CurrentCulture));
        CountDetail = IsUnitedStates
            ? "Every donor who gave $250 or more in one gift, or paid over $75 and received something back."
                .Translate()
            : "Numbered {0} to {1}".TranslateFormat(NonprofitDocuments.NumberFor(setup, first), NonprofitDocuments.NumberFor(setup, first + _ready.Count - 1));
        EligibleLabel = IsUnitedStates ? "Deductible in total".Translate() : "Eligible amount in total".Translate();
        EligibleText = CurrencyService.Format(_ready.Sum(r => r.Eligible));
        var byEmail = _ready.Count(r => !string.IsNullOrWhiteSpace(r.Donor.Email));
        EmailText = "{0} by email, as a PDF that can't be changed".TranslateFormat(byEmail.ToString("N0", CultureInfo.CurrentCulture));
        MailText = "{0} to print and mail, in one PDF".TranslateFormat((_ready.Count - byEmail).ToString("N0", CultureInfo.CurrentCulture));
        IssuedOn = new DateTimeOffset(NonprofitPack.Today);
        SignedBy = string.Join(", ", new[] { setup?.SignatoryName, setup?.SignatoryTitle }.Where(s => !string.IsNullOrWhiteSpace(s)));
        LocationText = setup?.ReceiptLocality ?? string.Empty;
        EmailSubject = setup?.EmailSubject ?? string.Empty;
        EmailMessage = setup?.EmailMessage ?? string.Empty;

        var needsAddress = rows.Where(r => r.State == ReceiptState.NeedsAddress).ToList();
        var notAGift = rows.Where(r => r.State == ReceiptState.NotAGift).ToList();
        LeftOut = needsAddress.Select(r => "{0}: needs a home address".TranslateFormat(r.Donor.Name))
            .Concat(notAGift.Select(r => "{0}: received more than 80% of the gift back, so no receipt".TranslateFormat(r.Donor.Name)))
            .ToList();
        HasLeftOut = LeftOut.Count > 0;
        LeftOutTitle = "{0} left out until they're sorted".TranslateFormat(LeftOut.Count);
        IssueButtonText = IsUnitedStates
            ? "Send {0} letters".TranslateFormat(_ready.Count.ToString("N0", CultureInfo.CurrentCulture))
            : "Issue {0} receipts".TranslateFormat(_ready.Count.ToString("N0", CultureInfo.CurrentCulture));
        RulesNote = IsUnitedStates
            ? "Donors need the letter before they file, by April 15. Each letter says whether they received goods or services, and what those were worth."
                .Translate()
            : "Each receipt carries what the CRA requires: your registration number, the eligible amount and an authorized signature. A copy of every receipt is kept with your books."
                .Translate();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void OpenSetup()
    {
        IsOpen = false;
        SetupRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Records each receipt with its number, so the page shows it as issued and the next run starts after it.</summary>
    [RelayCommand]
    private void Issue()
    {
        if (Data is not { } data || _ready.Count == 0)
            return;
        var setup = data.Settings.Company.Nonprofit ??= new NonprofitSetup();
        if (string.IsNullOrWhiteSpace(setup.SignatoryName))
        {
            OpenSetup();
            return;
        }
        var books = NonprofitHubViewModel.BooksOf(data);
        var on = IssuedOn?.Date ?? NonprofitPack.Today;
        foreach (var row in _ready)
        {
            var receipt = NonprofitDocuments.Draft(row, NonprofitDocuments.NumberFor(setup, setup.NextReceiptNumber++), on);
            receipt.SentOn = on;
            books.Receipts.Add(receipt);
        }
        IsOpen = false;
        App.AddNotification("Success".Translate(), (IsUnitedStates ? "{0} letters recorded for {1}." : "{0} receipts issued for {1}.")
            .TranslateFormat(_ready.Count, _year), NotificationType.Success);
        Issued?.Invoke(this, EventArgs.Empty);
    }
}
