using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Core.Validation;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// Send to accountant: books to work on, a locked copy the accountant changes and sends back, or a pack
/// to read, the year's statements, transactions and receipts emailed or saved as a zip. Each pack carries
/// a link to Argo Books, which is how accountants who receive one hear about the app.
/// </summary>
public partial class SendToAccountantModalViewModel : ViewModelBase
{
    private static string CustomRange => "Custom range".Translate();

    private bool _receiptsReady;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>"Books to work on", which needs Premium.</summary>
    public SendBooksToAccountantViewModel Books { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPackChosen))]
    private bool _isBooksChosen;

    public bool IsPackChosen => !IsBooksChosen;

    public ObservableCollection<string> Periods { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomRange))]
    private string? _selectedPeriod;

    public bool IsCustomRange => SelectedPeriod == CustomRange;

    [ObservableProperty]
    private DateTimeOffset? _customStart;

    [ObservableProperty]
    private DateTimeOffset? _customEnd;

    [ObservableProperty]
    private bool _includeReports = true;

    [ObservableProperty]
    private bool _includeTransactions = true;

    [ObservableProperty]
    private bool _includeReceipts = true;

    [ObservableProperty]
    private bool _includeCompanyFile;

    [ObservableProperty]
    private string _accountantName = string.Empty;

    [ObservableProperty]
    private string _accountantEmail = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private string _sizeText = string.Empty;

    [ObservableProperty]
    private string? _emailError;

    [ObservableProperty]
    private string? _periodError;

    [ObservableProperty]
    private string? _rangeError;

    [ObservableProperty]
    private string? _includeError;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EmailToAccountantCommand), nameof(SaveAsZipCommand), nameof(CloseCommand), nameof(SendBooksCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyText = string.Empty;

    partial void OnSelectedPeriodChanged(string? value) => UpdateSize();
    partial void OnCustomStartChanged(DateTimeOffset? value) => UpdateSize();
    partial void OnCustomEndChanged(DateTimeOffset? value) => UpdateSize();
    partial void OnIncludeReceiptsChanged(bool value) => UpdateSize();
    partial void OnAccountantEmailChanged(string value) => EmailError = null;

    public void Open()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
            return;

        // An accountant's copy goes back as changes, not as another copy or pack.
        if (Core.Services.Accountant.AccountantCopyMode.IsActive)
        {
            App.OpenSendChangesBack();
            return;
        }

        var thisYear = DateTime.Today.Year;
        var earliest = data.GetEarliestDate().Year;
        var firstYear = earliest > 1900 && earliest <= thisYear ? Math.Max(earliest, thisYear - 15) : thisYear;

        Periods.Clear();
        for (var year = thisYear; year >= firstYear; year--)
            Periods.Add(year.ToString(CultureInfo.InvariantCulture));
        Periods.Add(CustomRange);

        // Books go to the accountant after the year closes, so last year comes first when there is one.
        var lastYear = (thisYear - 1).ToString(CultureInfo.InvariantCulture);
        SelectedPeriod = Periods.Contains(lastYear) ? lastYear : Periods[0];
        CustomStart = new DateTimeOffset(new DateTime(thisYear, 1, 1));
        CustomEnd = new DateTimeOffset(DateTime.Today);

        IncludeReports = true;
        IncludeTransactions = true;
        IncludeReceipts = true;
        IncludeCompanyFile = false;
        AccountantName = data.Settings.Company.AccountantName ?? string.Empty;
        AccountantEmail = data.Settings.Company.AccountantEmail ?? string.Empty;
        Note = string.Empty;
        EmailError = null;
        PeriodError = null;
        RangeError = null;
        IncludeError = null;
        ErrorMessage = null;
        StatusMessage = null;

        Books.Load(data, DateTime.Today);
        IsBooksChosen = App.HasAccountantCopyPremium && App.CompanyManager?.IsSampleCompany != true;

        IsOpen = true;
        _ = LoadReceiptsAsync();
    }

    private bool CanRun() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private void Close()
    {
        Books.ClearPasswords();
        IsOpen = false;
    }

    /// <summary>Books to work on are Premium, so a free client is shown the upgrade, with their accountant's offer when one is linked.</summary>
    [RelayCommand]
    private void ChooseBooks()
    {
        ErrorMessage = null;
        StatusMessage = null;
        if (!App.HasAccountantCopyPremium)
        {
            Close();
            App.OpenUpgradeModalForAccountant(App.CompanyManager?.CompanyData?.Settings.Company.AccountantCode);
            return;
        }
        IsBooksChosen = true;
    }

    [RelayCommand]
    private void ChoosePack()
    {
        ErrorMessage = null;
        StatusMessage = null;
        IsBooksChosen = false;
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SendBooksAsync()
    {
        ErrorMessage = null;
        StatusMessage = null;
        if (App.CompanyManager?.CompanyData is not { } data || Books.Collect(data.Settings.Company.AccountantEmail) is not { } request)
            return;

        IsBusy = true;
        try
        {
            if (await App.SendBooksToAccountantAsync(request, new Progress<string>(text => BusyText = text)))
            {
                Books.ClearPasswords();
                IsOpen = false;
            }
        }
        catch (Core.Services.Accountant.AccountantFileException ex)
        {
            ErrorMessage = ex.Error == Core.Services.Accountant.AccountantFileError.CannotCopy
                ? "Only your own company's books can be sent to work on, not the sample company.".Translate()
                : "The copy could not be made: {0}".TranslateFormat(ErrorText.For(ex));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "SendToAccountant.Books");
            ErrorMessage = "The copy could not be made: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    private async Task LoadReceiptsAsync()
    {
        _receiptsReady = false;
        UpdateSize();
        try
        {
            if (App.CompanyManager != null)
                await App.CompanyManager.EnsureReceiptsLoadedAsync();
            _receiptsReady = true;
            if (App.CompanyManager?.CompanyData is { } data)
            {
                var pictures = data.Receipts.Where(r => !string.IsNullOrEmpty(r.FileData)).ToList();
                Books.ShowReceipts(pictures.Count, pictures.Sum(r => AccountantPack.DecodedSize(r.FileData!)));
            }
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "SendToAccountant.LoadReceipts");
        }
        UpdateSize();
    }

    private (DateTime Start, DateTime End)? Range()
    {
        if (IsCustomRange)
        {
            if (CustomStart is not { } start || CustomEnd is not { } end || end.Date < start.Date)
                return null;
            return (start.Date, end.Date);
        }

        return int.TryParse(SelectedPeriod, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            ? (new DateTime(year, 1, 1), new DateTime(year, 12, 31))
            : null;
    }

    private void UpdateSize()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || Range() is not { } range)
        {
            SizeText = string.Empty;
            return;
        }

        if (!AccountantPack.HasDataInRange(data, range.Start, range.End))
        {
            SizeText = "Nothing was recorded in this period.".Translate();
            return;
        }

        if (!IncludeReceipts)
        {
            SizeText = string.Empty;
            return;
        }

        if (!_receiptsReady)
        {
            SizeText = "Counting receipts...".Translate();
            return;
        }

        var receipts = AccountantPack.ReceiptsInRange(data, range.Start, range.End);
        if (receipts.Count == 0)
        {
            SizeText = "No receipts in this period.".Translate();
            return;
        }

        var bytes = receipts.Sum(r => AccountantPack.DecodedSize(r.Receipt.FileData!));
        SizeText = bytes > AccountantPack.MaxEmailBytes
            ? "{0} receipts, {1}. That is over the {2} an email can carry, so they go in the zip only.".TranslateFormat(
                receipts.Count, Utilities.FileSizeText.Format(bytes), Utilities.FileSizeText.Format(AccountantPack.MaxEmailBytes))
            : "{0} receipts, {1}.".TranslateFormat(receipts.Count, Utilities.FileSizeText.Format(bytes));
    }

    private bool TryGetRange(out (DateTime Start, DateTime End) range)
    {
        PeriodError = null;
        RangeError = null;
        IncludeError = null;
        ErrorMessage = null;
        StatusMessage = null;
        range = default;

        if (Range() is not { } chosen)
        {
            RangeError = "Choose a start date on or before the end date.".Translate();
            return false;
        }
        if (!IncludeReports && !IncludeTransactions && !IncludeReceipts && !IncludeCompanyFile)
        {
            IncludeError = "Choose at least one thing to include.".Translate();
            return false;
        }

        if (App.CompanyManager?.CompanyData is { } data && !AccountantPack.HasDataInRange(data, chosen.Start, chosen.End))
        {
            PeriodError = "Nothing was recorded in {0}, so there is nothing to send. Choose another period."
                .TranslateFormat(AccountantPack.PeriodLabel(chosen.Start, chosen.End));
            return false;
        }

        range = chosen;
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SaveAsZipAsync()
    {
        if (!TryGetRange(out var range))
            return;

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        var period = AccountantPack.PeriodLabel(range.Start, range.End);
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save accountant pack".Translate(),
            SuggestedFileName = $"{SafeFileName.Create(App.CompanyManager?.CurrentCompanyName, "Company")} books {period}.zip",
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"] }]
        });
        if (file == null)
            return;

        await RunAsync(async () =>
        {
            var pack = await BuildAsync(range.Start, range.End);
            if (pack == null)
                return;

            try
            {
                BusyText = "Creating zip...".Translate();
                var path = file.Path.LocalPath;
                var readme = AccountantPack.Readme(pack.CompanyName, pack.Period, pack.HasReports, pack.HasTransactions,
                    pack.Receipts.Count, pack.CompanyFile);
                await Task.Run(() =>
                {
                    using var stream = File.Create(path);
                    AccountantPack.WriteZip(stream, pack.Files, pack.Receipts, readme, pack.CompanyFile);
                });

                RememberAccountant();
                StatusMessage = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.AccountantPackSent, "zip");
            }
            finally
            {
                DeleteStaging(pack);
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task EmailToAccountantAsync()
    {
        if (!TryGetRange(out var range))
            return;

        var email = AccountantEmail.Trim();
        var storedEmail = App.CompanyManager?.CompanyData?.Settings.Company.AccountantEmail;
        if (email.Length == 0 || !DataValidator.IsValidOrUnchangedEmail(email, storedEmail))
        {
            EmailError = "Enter your accountant's email address.".Translate();
            return;
        }

        await RunAsync(async () =>
        {
            var pack = await BuildAsync(range.Start, range.End);
            if (pack == null)
                return;

            try
            {
                BusyText = "Sending...".Translate();

                var attachments = new List<AccountantPackAttachment>();
                long total = 0;
                foreach (var (entryName, path) in pack.Files)
                {
                    var bytes = await File.ReadAllBytesAsync(path);
                    total += bytes.Length;
                    attachments.Add(Attachment(Path.GetFileName(entryName), bytes));
                }

                if (total > AccountantPack.MaxEmailBytes)
                {
                    ErrorMessage = "The reports and spreadsheet come to {0}, over the {1} an email can carry. Use Save as Zip instead and share it another way."
                        .TranslateFormat(Utilities.FileSizeText.Format(total), Utilities.FileSizeText.Format(AccountantPack.MaxEmailBytes));
                    return;
                }

                if (pack.CompanyFile != null)
                {
                    using var companyZip = new MemoryStream();
                    var note = AccountantPack.CompanyFileReadme(pack.CompanyName, pack.CompanyFile);
                    await Task.Run(() => AccountantPack.WriteZip(companyZip, [], [], note, pack.CompanyFile));
                    total += companyZip.Length;
                    if (total > AccountantPack.MaxEmailBytes)
                    {
                        ErrorMessage = "With the company file the email comes to {0}, over the {1} an email can carry. Use Save as Zip instead and share it another way."
                            .TranslateFormat(Utilities.FileSizeText.Format(total), Utilities.FileSizeText.Format(AccountantPack.MaxEmailBytes));
                        return;
                    }
                    attachments.Add(Attachment(AccountantPack.CompanyFileZipName, companyZip.ToArray()));
                }

                // Receipts ride along as one zip when they fit, and are left out rather than failing the send when they don't.
                var receiptsOmitted = false;
                if (pack.Receipts.Count > 0)
                {
                    using var receiptsZip = new MemoryStream();
                    await Task.Run(() => AccountantPack.WriteZip(receiptsZip, [], pack.Receipts, null));
                    if (total + receiptsZip.Length <= AccountantPack.MaxEmailBytes)
                        attachments.Add(Attachment("Receipts.zip", receiptsZip.ToArray()));
                    else
                        receiptsOmitted = true;
                }

                var company = App.CompanyManager!.CompanyData!.Settings.Company;
                using var service = new AccountantPackEmailService();
                var response = await service.SendAsync(new AccountantPackEmailRequest
                {
                    To = email,
                    ToName = string.IsNullOrWhiteSpace(AccountantName) ? null : AccountantName.Trim(),
                    ReplyTo = string.IsNullOrWhiteSpace(company.Email) ? null : company.Email.Trim(),
                    CompanyName = pack.CompanyName,
                    Period = pack.Period,
                    Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
                    ReceiptsOmitted = receiptsOmitted,
                    Attachments = attachments
                });

                if (!response.Success)
                {
                    SendFailure.Report(App.ErrorLogger, response.ErrorCode, response.Message, "AccountantPack.Send");
                    ErrorMessage = response.Message.Translate();
                    return;
                }

                RememberAccountant();
                StatusMessage = receiptsOmitted
                    ? "Sent to {0}, without the receipts: they are over the {1} an email can carry. Use Save as Zip to share those."
                        .TranslateFormat(email, Utilities.FileSizeText.Format(AccountantPack.MaxEmailBytes))
                    : "Sent to {0}.".TranslateFormat(email);
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.AccountantPackSent, "email");
            }
            finally
            {
                DeleteStaging(pack);
            }
        });
    }

    private sealed record Pack(
        string StagingDirectory,
        string CompanyName,
        string Period,
        List<(string EntryName, string FilePath)> Files,
        List<(string EntryName, Receipt Receipt)> Receipts,
        AccountantPack.CompanyFileCopy? CompanyFile)
    {
        public bool HasReports => Files.Any(f => f.EntryName.StartsWith("Reports/", StringComparison.Ordinal));
        public bool HasTransactions => Files.Any(f => f.EntryName == AccountantPack.TransactionsFileName);
    }

    private async Task<Pack?> BuildAsync(DateTime start, DateTime end)
    {
        var manager = App.CompanyManager;
        var data = manager?.CompanyData;
        if (manager == null || data == null)
            return null;

        var staging = Path.Combine(Core.Services.AppPaths.Temp, "AccountantPack", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var pack = await BuildInAsync(staging, manager, data, start, end);
            if (pack == null)
                DeleteStaging(staging);
            return pack;
        }
        catch
        {
            DeleteStaging(staging);
            throw;
        }
    }

    private async Task<Pack?> BuildInAsync(string staging, CompanyManager manager, Core.Data.CompanyData data, DateTime start, DateTime end)
    {
        var files = new List<(string EntryName, string FilePath)>();

        if (IncludeReports)
        {
            BusyText = "Creating reports...".Translate();
            var logo = manager.CurrentCompanyLogoPath;
            var use24Hour = TimeZoneService.Is24HourFormat;

            foreach (var (templateName, fileName) in AccountantPack.Reports)
            {
                var config = ReportTemplateFactory.CreateFromTemplate(templateName);
                config.Filters.DatePresetName = DatePresetNames.Custom;
                config.Filters.StartDate = start;
                config.Filters.EndDate = end;
                config.Use24HourFormat = use24Hour;
                config.CompanyLogoPath = logo;

                var path = Path.Combine(staging, fileName);
                var rendered = await Task.Run(async () =>
                {
                    using var renderer = new ReportRenderer(config, data, PageDimensions.RenderScale,
                        LanguageServiceTranslationProvider.Instance, App.ErrorLogger, Data.Regions.NameFor);
                    return await renderer.ExportToPdfAsync(path);
                });
                // The accountant is told the pack holds every statement, so one that could not be made stops it.
                if (!rendered)
                {
                    ErrorMessage = "Could not create the {0}, so the pack was not made. Please try again."
                        .TranslateFormat(Path.GetFileNameWithoutExtension(fileName).Translate());
                    return null;
                }
                files.Add(($"Reports/{fileName}", path));
            }
        }

        if (IncludeTransactions)
        {
            BusyText = "Exporting transactions...".Translate();
            var path = Path.Combine(staging, AccountantPack.TransactionsFileName);
            await new SpreadsheetExportService().ExportToExcelAsync(path, data, [.. AccountantPack.TransactionSheets], start, end);
            files.Add((AccountantPack.TransactionsFileName, path));
        }

        List<(string EntryName, Receipt Receipt)> receipts = [];
        if (IncludeReceipts)
        {
            BusyText = "Gathering receipts...".Translate();
            await manager.EnsureReceiptsLoadedAsync();
            receipts = AccountantPack.ReceiptsInRange(data, start, end);
        }

        AccountantPack.CompanyFileCopy? companyFile = null;
        if (IncludeCompanyFile)
        {
            BusyText = "Copying the company file...".Translate();
            companyFile = await AccountantPack.WriteCompanyFileAsync(manager, staging);
        }

        return new Pack(staging, data.Settings.Company.Name, AccountantPack.PeriodLabel(start, end), files, receipts, companyFile);
    }

    private async Task RunAsync(Func<Task> work)
    {
        IsBusy = true;
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "SendToAccountant");
            ErrorMessage = "Could not create the pack: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    private void RememberAccountant()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;

        var name = AccountantName.Trim() is { Length: > 0 } n ? n : null;
        var email = AccountantEmail.Trim() is { Length: > 0 } e ? e : null;
        var company = data.Settings.Company;
        if (company.AccountantName == name && company.AccountantEmail == email)
            return;

        company.AccountantName = name;
        company.AccountantEmail = email;
        _ = App.SaveSettingChangeAsync("the accountant's details");
    }

    private static AccountantPackAttachment Attachment(string fileName, byte[] bytes) => new()
    {
        Filename = fileName,
        ContentType = Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            _ => "application/zip"
        },
        Data = Convert.ToBase64String(bytes)
    };

    private static void DeleteStaging(Pack pack) => DeleteStaging(pack.StagingDirectory);

    private static void DeleteStaging(string stagingDirectory)
    {
        try
        {
            Directory.Delete(stagingDirectory, recursive: true);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogWarning($"Could not delete accountant pack staging folder: {ex.Message}", "SendToAccountant");
        }
    }
}
