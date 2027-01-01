using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Issues a year's donation receipts, or whatever the country's donor document is, in one go: numbered, signed, and emailed or printed for mail.</summary>
public partial class IssueReceiptsModalViewModel : ViewModelBase
{
    private int _year;
    private List<ReceiptRow> _ready = [];
    private string _issuedNotice = string.Empty;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    public event EventHandler? Issued;

    public event EventHandler? SetupRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private bool _showsLocation;

    [ObservableProperty]
    private string _languageText = string.Empty;

    [ObservableProperty]
    private bool _hasLanguageText;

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
        var company = data.Settings.Company;
        var setup = company.Nonprofit;
        var t = LanguageServiceTranslationProvider.Instance;
        var rules = NonprofitCountries.For(data);
        var text = rules.Text(t);
        _issuedNotice = text.IssuedNoticeFormat;
        var rows = DonationReceipts.For(data, year, t);
        _ready = rows.Where(r => r.State == ReceiptState.Ready).ToList();
        var first = setup?.NextReceiptNumber ?? 1;
        var count = _ready.Count.ToString("N0", CultureInfo.CurrentCulture);

        Title = string.Format(text.IssueTitleFormat, year);
        CountText = string.Format(text.IssueCountFormat, count);
        CountDetail = rules.IssueCountDetail(NonprofitDocuments.NumberFor(setup, first), NonprofitDocuments.NumberFor(setup, first + _ready.Count - 1), _ready.Count, t);
        EligibleLabel = text.IssueTotalLabel;
        EligibleText = CurrencyService.Format(_ready.Sum(r => r.Eligible));
        ShowsLocation = rules.Sections.LocationIssued;
        var language = rules.ReceiptLanguageOf(company);
        LanguageText = rules.ReceiptLanguages(t).FirstOrDefault(l => l.Code == language) is { } choice
            ? "Printed in: {0}".TranslateFormat(choice.Name)
            : string.Empty;
        // Only a receipt that doesn't print in English says so, which keeps the everyday case uncluttered.
        HasLanguageText = LanguageText.Length > 0 && language != ReceiptLanguage.English;
        var byEmail = _ready.Count(r => !string.IsNullOrWhiteSpace(r.Donor.Email));
        EmailText = "{0} by email, as a PDF that can't be changed".TranslateFormat(byEmail.ToString("N0", CultureInfo.CurrentCulture));
        MailText = "{0} to print and mail, in one PDF".TranslateFormat((_ready.Count - byEmail).ToString("N0", CultureInfo.CurrentCulture));
        IssuedOn = new DateTimeOffset(NonprofitPack.Today);
        SignedBy = string.Join(", ", new[] { setup?.SignatoryName, setup?.SignatoryTitle }.Where(s => !string.IsNullOrWhiteSpace(s)));
        LocationText = setup?.ReceiptLocality ?? string.Empty;
        var email = rules.DefaultEmail(language, ReceiptIssuer.From(data.Settings, null).Name, year, t);
        EmailSubject = setup?.EmailSubject ?? email.Subject;
        EmailMessage = setup?.EmailMessage ?? email.Message;

        LeftOut = rows.Where(r => r.State == ReceiptState.MissingDetail).Concat(rows.Where(r => r.State == ReceiptState.NotAllowed))
            .Where(r => r.Problem != null)
            .Select(r => string.Format(r.Problem!.LeftOut, r.Donor.Name))
            .ToList();
        HasLeftOut = LeftOut.Count > 0;
        LeftOutTitle = "{0} left out until they're sorted".TranslateFormat(LeftOut.Count);
        IssueButtonText = string.Format(text.IssueConfirmFormat, count);
        RulesNote = text.RulesNote;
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
        App.AddNotification("Success".Translate(), string.Format(_issuedNotice, _ready.Count, _year), NotificationType.Success);
        Issued?.Invoke(this, EventArgs.Empty);
    }
}
