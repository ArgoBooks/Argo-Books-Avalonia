using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Helpers;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Issues a year's donation receipts, or whatever the country's donor document is, in one go: numbered, signed, and emailed or printed for mail.</summary>
public partial class IssueReceiptsModalViewModel : ViewModelBase
{
    private int _year;
    private List<ReceiptRow> _ready = [];
    private string _issuedNotice = string.Empty;
    private byte[]? _printBatch;
    private List<DonationReceipt> _mailed = [];
    private CancellationTokenSource? _stopEmailing;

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

    /// <summary>What setup still needs before anything can be issued, such as a registration number the country requires.</summary>
    [ObservableProperty]
    private List<string> _setupMissing = [];

    [ObservableProperty]
    private bool _hasSetupMissing;

    [ObservableProperty]
    private bool _canIssue;

    [ObservableProperty]
    private string _rulesNote = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsForm))]
    private bool _isIssuing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsForm))]
    private bool _isDone;

    public bool IsForm => !IsIssuing && !IsDone;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private double _progressMaximum = 1;

    [ObservableProperty]
    private bool _isEmailing;

    [ObservableProperty]
    private string _resultTitle = string.Empty;

    public ObservableCollection<string> ResultLines { get; } = [];

    public ObservableCollection<string> Failures { get; } = [];

    [ObservableProperty]
    private bool _hasFailures;

    [ObservableProperty]
    private string _failuresTitle = string.Empty;

    [ObservableProperty]
    private bool _hasPrintBatch;

    [ObservableProperty]
    private string _printText = string.Empty;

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
        var rows = DonationReceipts.For(data, year, t, amount => CurrencyService.Format(amount));
        _ready = rows.Where(r => r.State == ReceiptState.Ready).ToList();
        var first = NonprofitIssuing.NextFree(setup ?? new NonprofitSetup(), NonprofitHubViewModel.BooksOf(data));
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
        SetupMissing = rules.MissingForIssue(setup, t);
        HasSetupMissing = SetupMissing.Count > 0;
        CanIssue = _ready.Count > 0 && !HasSetupMissing;
        IsIssuing = IsDone = false;
        _printBatch = null;
        HasPrintBatch = false;
        IsOpen = true;
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        if (IsIssuing)
            return;
        if (HasPrintBatch && !await App.ConfirmDialogAsync("Close without the print file?".Translate(),
                "The ones going by post are issued and kept with your books. You can save each from the page later.".Translate(),
                "Close".Translate(), "Go back".Translate()))
            return;
        IsOpen = false;
    }

    /// <summary>Stops emailing after the one being sent; receipts not emailed stay on the page to email again.</summary>
    [RelayCommand]
    private void StopEmailing() => _stopEmailing?.Cancel();

    [RelayCommand]
    private void OpenSetup()
    {
        IsOpen = false;
        SetupRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Numbers and prints every receipt, keeps a copy of each with the books, emails the ones with an address and gathers the rest into one PDF to print.</summary>
    [RelayCommand]
    private async Task IssueAsync()
    {
        if (Data is not { } data || !CanIssue || !NonprofitPlan.Allows() || App.CompanyManager is not { } manager)
            return;
        if (string.IsNullOrWhiteSpace(data.Settings.Company.Nonprofit?.SignatoryName))
        {
            OpenSetup();
            return;
        }
        if (!ReceiptIssuing.TryStart())
            return;
        try
        {
            await IssueAllAsync(data, manager);
        }
        finally
        {
            ReceiptIssuing.Finish();
        }
    }

    private async Task IssueAllAsync(CompanyData data, Core.Services.CompanyManager manager)
    {
        var on = IssuedOn?.Date ?? NonprofitPack.Today;
        var email = new EmailText(EmailSubject, EmailMessage);
        var t = LanguageServiceTranslationProvider.Instance;
        IsIssuing = true;
        IsEmailing = false;
        ProgressMaximum = _ready.Count;
        ProgressValue = 0;
        ProgressText = "Preparing {0} of {1}".TranslateFormat(1, _ready.Count);
        List<IssuedDocument> documents;
        try
        {
            var signature = NonprofitSignature.Load(data);
            var rows = _ready;
            var progress = new Progress<int>(done =>
            {
                ProgressValue = done;
                ProgressText = "Preparing {0} of {1}".TranslateFormat(Math.Min(done + 1, rows.Count), rows.Count);
            });
            documents = await Task.Run(() => NonprofitIssuing.Prepare(data, rows, _year, on, signature, t, progress));
            await manager.WriteCompanyFilesAsync(documents.Select(d => (NonprofitIssuing.StoredName(d.Receipt.Number), d.Pdf)).ToList(), NonprofitIssuing.Folder);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.IssueReceipts");
            IsIssuing = false;
            await App.ShowErrorDialogAsync("Error".Translate(), "Nothing was issued: {0}".TranslateFormat(ErrorText.For(ex)));
            return;
        }

        // From here the numbers are taken: the receipts are recorded and saved before any goes out, and can be emailed again from the page.
        NonprofitIssuing.Record(data, documents);
        manager.MarkChangedWithoutUndo();
        Issued?.Invoke(this, EventArgs.Empty);
        var saved = await NonprofitReceiptFiles.SaveBooksAsync();

        var byEmail = documents.Where(d => d.Receipt.Delivery == ReceiptDelivery.Email).ToList();
        var byMail = documents.Where(d => d.Receipt.Delivery == ReceiptDelivery.Mail).ToList();
        Failures.Clear();
        var emailed = 0;
        if (byEmail.Count > 0)
        {
            IsEmailing = true;
            ProgressMaximum = byEmail.Count;
            ProgressValue = 0;
            _stopEmailing = new CancellationTokenSource();
            using var client = NonprofitReceiptFiles.NewClient();
            var stoppedBy = saved ? null : "Not sent until the company file is saved".Translate();
            foreach (var document in byEmail)
            {
                ProgressText = "Emailing {0} of {1}".TranslateFormat(ProgressValue + 1, byEmail.Count);
                string? error;
                if (stoppedBy != null)
                    error = stoppedBy;
                else if (_stopEmailing.IsCancellationRequested)
                    error = stoppedBy = "Stopped before it was sent".Translate();
                else
                {
                    bool stops;
                    (error, stops) = await NonprofitReceiptFiles.EmailAsync(client, data, document.Row, document.Receipt, document.Pdf, document.FileName, email,
                        _stopEmailing.Token);
                    if (stops)
                        stoppedBy = error;
                }
                if (error == null)
                {
                    document.Receipt.SentOn = NonprofitPack.Today;
                    emailed++;
                }
                else
                    Failures.Add("{0}: {1}".TranslateFormat(document.Row.Donor.Name, error));
                ProgressValue++;
            }
            _stopEmailing.Dispose();
            _stopEmailing = null;
            IsEmailing = false;
            manager.MarkChangedWithoutUndo();
            Issued?.Invoke(this, EventArgs.Empty);
        }

        _mailed = byMail.Select(d => d.Receipt).ToList();
        _printBatch = null;
        if (byMail.Count > 0)
        {
            try
            {
                ProgressText = "Putting the receipts to print in one file".Translate();
                _printBatch = await Task.Run(() => NonprofitIssuing.PrintBatch(byMail.Select(d => d.Pdf).ToList()));
            }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.PrintBatch");
                Failures.Add("The receipts going by post could not be put in one file. Save each one from the page to print it.".Translate());
            }
        }

        ResultTitle = string.Format(_issuedNotice, documents.Count, _year);
        ResultLines.Clear();
        if (byEmail.Count > 0)
            ResultLines.Add("{0} of {1} emailed".TranslateFormat(emailed.ToString("N0", CultureInfo.CurrentCulture), byEmail.Count.ToString("N0", CultureInfo.CurrentCulture)));
        if (byMail.Count > 0)
            ResultLines.Add("{0} to print and mail".TranslateFormat(byMail.Count.ToString("N0", CultureInfo.CurrentCulture)));
        ResultLines.Add("A copy of each is kept with your books".Translate());
        HasFailures = Failures.Count > 0;
        var notEmailed = byEmail.Count - emailed;
        FailuresTitle = notEmailed > 0
            ? "{0} not emailed. They stay on the page as Not sent, to email again once this is sorted.".TranslateFormat(notEmailed.ToString("N0", CultureInfo.CurrentCulture))
            : "The file to print could not be made.".Translate();
        HasPrintBatch = _printBatch != null;
        PrintText = "{0} going by post, in one PDF to print in one go.".TranslateFormat(byMail.Count.ToString("N0", CultureInfo.CurrentCulture));
        IsIssuing = false;
        IsDone = true;
        App.AddNotification("Success".Translate(), ResultTitle, NotificationType.Success);
    }

    /// <summary>Saves the receipts going by post in one PDF, and counts them as sent once it is saved.</summary>
    [RelayCommand]
    private async Task SavePrintAsync()
    {
        if (_printBatch == null || App.DesktopMainWindow?.StorageProvider is not { } storage)
            return;
        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the file to print".Translate(),
                SuggestedFileName = $"Receipts-to-mail-{_year}.pdf",
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file == null)
                return;
            await File.WriteAllBytesAsync(file.Path.LocalPath, _printBatch);
            foreach (var receipt in _mailed)
                receipt.SentOn ??= NonprofitPack.Today;
            App.CompanyManager?.MarkChangedWithoutUndo();
            Issued?.Invoke(this, EventArgs.Empty);
            _printBatch = null;
            HasPrintBatch = false;
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.PrintBatch");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex)));
        }
    }
}

/// <summary>Lets one issue, or one cancel and replace, run at a time, since each takes the next receipt numbers.</summary>
public static class ReceiptIssuing
{
    public static bool IsBusy { get; private set; }

    public static bool TryStart()
    {
        if (IsBusy)
            return false;
        IsBusy = true;
        return true;
    }

    public static void Finish() => IsBusy = false;
}
