using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace ArgoBooks;

public partial class App
{
    public const string FranchiseUpgradeSource = "franchise";

    private static IFranchiseNotifier? _franchiseNotifier;
    private static IFranchiseNotifier FranchiseNotifier => _franchiseNotifier ??= new FranchiseNotifier();

    private static FranchiseMonthGuard? _franchiseMonthGuard;
    private static bool _fetchingReports;

    private static void WireFranchise(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel is not { } shell || _mainWindowViewModel is not { } main)
            return;
        var hub = shell.FranchiseHub;
        FranchiseSteps.Refresh = () =>
        {
            _appShellViewModel?.ApplyFeatureVisibility(CompanyManager?.CompanyData?.Settings);
            hub.RaiseChanged();
            if (hub.Report.IsOpen)
                hub.Report.Reload();
        };
        _franchiseMonthGuard = new FranchiseMonthGuard(UndoRedoManager, () => CompanyManager?.CompanyData,
            month => _ = ShowInfoDialogAsync("Month sent to head office".Translate(),
                "{0}'s report has gone to head office, so its records stay as they were sent. To change one, open the month's statement on the Royalties page and choose Correct this month."
                    .TranslateFormat(FranchiseText.Month(month))),
            ex => ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Franchise month guard"));
        if (CompanyManager != null)
            CompanyManager.CompanyOpened += (_, _) => _franchiseMonthGuard.Rebaseline();

        hub.Statement.PrintRequested += (_, report) => RunFranchiseStep(SaveStatementPdfAsync(desktop, report), "Saving a royalty statement");
        hub.Statement.ReopenRequested += (_, month) => RunFranchiseStep(ReopenMonthAsync(hub, month), "Opening a month for a correction");
        hub.Send.SendRequested += (_, request) => RunFranchiseStep(SendReportAsync(hub, request), "Sending a monthly report");
        hub.Report.PrintRequested += (_, received) => RunFranchiseStep(SaveReceivedPdfAsync(desktop, received), "Saving a location's statement");
        hub.Report.DebitRequested += (_, received) => RecordDebit(received);
        hub.Report.ReturnedRequested += (_, received) => RunFranchiseStep(MarkReturnedAsync(received), "Marking a returned debit");
        hub.HandOut.SendRequested += (_, request) => RunFranchiseStep(HandOutAsync(hub, request), "Handing out the template");
        hub.RollUpPdfRequested += (_, month) => RunFranchiseStep(SaveRollUpPdfAsync(desktop, month), "Saving the royalty roll-up");
        hub.ReportFileRequested += (_, _) => RunFranchiseStep(AddReportFileAsync(desktop, hub), "Adding a location's report file");
        hub.ReminderRequested += (_, e) => RunFranchiseStep(RemindAsync(e.Location, e.Month), "Reminding a location");
        hub.FetchRequested += (_, _) => RunFranchiseStep(FetchReportsAsync(), "Picking up reports sent through Argo");
        hub.BrandFund.PdfRequested += (_, report) => RunFranchiseStep(SaveBrandFundPdfAsync(desktop, report), "Saving the brand fund report");
        hub.BrandFund.SendRequested += (_, report) => RunFranchiseStep(SendBrandFundAsync(hub, report), "Sending the brand fund report");
        if (_welcomeScreenViewModel != null)
            _welcomeScreenViewModel.StartFromTemplateRequested += (_, _) => RunFranchiseStep(PickTemplateAsync(desktop, main), "Opening a franchise template");
        main.StartFromTemplate.StartRequested += (_, e) => RunFranchiseStep(StartFromTemplateAsync(desktop, main, e), "Starting a company from a franchise template");
    }

    private static async void RunFranchiseStep(Task step, string what)
    {
        try
        {
            await step;
        }
        catch (FranchiseFileException ex)
        {
            await ShowErrorDialogAsync("Franchise file".Translate(), ex.Message.Translate());
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Unknown, what);
            await ShowErrorDialogAsync("Something went wrong".Translate(), "{0} didn't finish. Nothing was changed.".TranslateFormat(what.Translate()));
        }
    }

    /// <summary>Whether the reports and roll-up can be used, opening the upgrade window when they can't.</summary>
    private static bool FranchisePremium()
    {
        if (HasPremiumFeatures)
            return true;
        OpenUpgradeModal(FranchiseUpgradeSource);
        return false;
    }

    private static string? LicenceKey() => LicenseService?.GetLicenseKey() is { Length: > 0 } key ? key : null;

    private static string TransferProblem(AccountantTransferException ex) =>
        ex.ServerMessage is { Length: > 0 } server ? server.Translate() : ConnectivityMessage.ServerUnreachable.Translate();

    private static async Task PickTemplateAsync(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel main)
    {
        var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Franchise template".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.FranchiseTemplateFileType]
        });
        if (files.Count == 0)
            return;
        var path = files[0].Path.LocalPath;
        main.StartFromTemplate.Open(FranchiseFiles.ReadTemplate(path), Path.GetFileName(path), FranchisePack.Today);
    }

    private static async Task StartFromTemplateAsync(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel main, StartFromTemplateEventArgs e)
    {
        var file = await ShowSaveFileDialogAsync(desktop, e.OperatingAs.Length > 0 ? e.OperatingAs : e.LegalName);
        if (file == null || CompanyManager == null)
            return;
        main.StartFromTemplate.IsOpen = false;
        var location = e.HandOut.Location;
        var info = new CompanyInfo
        {
            Name = e.LegalName,
            BusinessType = CompanyInfo.Corporation,
            Country = "Canada",
            ProvinceState = FranchiseText.ProvinceName(location.Province),
            Address = e.Address,
            City = e.City,
            PostalCode = e.PostalCode,
            Email = e.Email,
            Phone = e.Phone
        };
        _mainWindowViewModel?.ShowLoading("Creating company...".Translate());
        try
        {
            await CompanyManager.CreateCompanyAsync(file.Path.LocalPath, e.LegalName, e.Password, info, "CAD", null,
                SettingsService?.GlobalSettings.Ui.Language);
            if (CompanyManager.CompanyData is { } data)
                FranchiseCompanyBuilder.Apply(data, e.HandOut, e.BooksStart, e.OperatingAs);
            await CompanyManager.SaveCompanyAsync(kind: "created");
            _appShellViewModel?.ApplyFeatureVisibility(CompanyManager.CompanyData?.Settings);
            await LoadRecentCompaniesAsync();
        }
        finally
        {
            _mainWindowViewModel?.HideLoading();
        }
    }

    /// <summary>Brings the open company onto a template file: a newer version of its own, or a first template for a company already running.</summary>
    public static async Task ApplyFranchiseTemplateAsync()
    {
        if (CompanyManager?.CompanyData is not { } data || DesktopMainWindow?.StorageProvider is not { } storage)
            return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Franchise template".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.FranchiseTemplateFileType]
        });
        if (files.Count == 0)
            return;
        try
        {
            var handOut = FranchiseFiles.ReadTemplate(files[0].Path.LocalPath);
            var applied = FranchiseSteps.Run(data, "Apply the franchise template".Translate(),
                d => FranchiseCompanyBuilder.ApplyToExisting(d, handOut, FranchisePack.Today));
            _appShellViewModel?.ApplyFeatureVisibility(data.Settings);
            _franchiseMonthGuard?.Rebaseline();
            var message = "{0}, version {1}: {2} categories added, {3} kept and given their account numbers, {4} menu items added and {5} prices head office sets updated."
                .TranslateFormat(handOut.Template.SystemName, handOut.Template.Version, applied.CategoriesAdded, applied.CategoriesMatched,
                    applied.ProductsAdded, applied.ProductsRepriced);
            var unmapped = FranchiseCompanyBuilder.UnmappedCategories(data);
            if (unmapped.Count > 0)
                message += "\n\n" + "These categories have no account in the template, so their sales can't be reported: {0}. Move their menu items into one of the template's categories before sending a report."
                    .TranslateFormat(string.Join(", ", unmapped));
            await ShowInfoDialogAsync("Template applied".Translate(), message);
        }
        catch (FranchiseFileException ex)
        {
            await ShowErrorDialogAsync("Franchise file".Translate(), ex.Message.Translate());
        }
    }

    private static string CompanyCurrency() => CompanyManager?.CompanyData?.Settings.Localization.Currency ?? "CAD";

    private static async Task SaveStatementPdfAsync(IClassicDesktopStyleApplicationLifetime desktop, MonthlyReport report)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.LinkOf(data) is not { } link)
            return;
        var company = data.Settings.Company;
        var franchisee = new StatementFranchisee(company.Name, link.OperatingAs, AddressLines(company.Address, company.City, company.ProvinceState, company.PostalCode));
        await SavePdfAsync(desktop, RoyaltyStatementPdf.FileName(report),
            RoyaltyStatementPdf.Render(link.Template, report, link.Agreement, franchisee, CompanyCurrency(), LanguageServiceTranslationProvider.Instance));
    }

    private static async Task ReopenMonthAsync(FranchiseHubViewModel hub, DateTime month)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.LinkOf(data) == null)
            return;
        var name = FranchiseText.Month(month);
        if (!await ConfirmDialogAsync("Correct {0}?".TranslateFormat(name),
                "{0}'s records open so you can change them. Head office keeps the report it has until you send the corrected one, which replaces it.".TranslateFormat(name),
                "Correct this month".Translate(), "Cancel".Translate()))
            return;
        FranchiseSteps.Run(data, "Open {0} for a correction".TranslateFormat(name), d => FranchiseLocationBooks.Reopen(d.Settings.Company.Franchise!, month));
        _franchiseMonthGuard?.Rebaseline();
        hub.Statement.Open(month);
    }

    /// <summary>Locks the month's report with the location's key and sends it through Argo or saves it, then books the fee payment and locks the month.</summary>
    private static async Task SendReportAsync(FranchiseHubViewModel hub, ReportSendRequest request)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.LinkOf(data) is not { } link || !FranchisePremium())
            return;
        var report = request.Report;
        var head = link.Template.HeadOffice;
        var unmapped = MonthlyReportBuilder.UnmappedSales(data, link, report.Month);
        if (unmapped.Count > 0)
        {
            await ShowErrorDialogAsync("Report not sent".Translate(),
                "{0} has sales in {1}, which have no account in the {2} template, so they would be left out of gross sales. Move those menu items into one of the template's categories, then send the report."
                    .TranslateFormat(FranchiseText.Month(report.Month), string.Join(", ", unmapped.Select(n => n == "No category" ? n.Translate() : n)), link.Template.SystemName));
            return;
        }
        report.SentBy = data.Settings.Company.PayrollContactName is { Length: > 0 } contact ? contact : data.Settings.Company.Name;
        report.SentAt = DateTime.Now;
        var sealedReport = FranchiseFiles.SealReport(report, link.ReportKey);
        var delivery = ReportDelivery.File;
        hub.Send.IsSending = true;
        try
        {
            if (request.ThroughArgo && head.CompanyId.Length > 0)
            {
                var folder = Path.Combine(AppPaths.Temp, "FranchiseReports");
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, FranchiseFiles.ReportFileName(report));
                await File.WriteAllBytesAsync(path, sealedReport);
                try
                {
                    if (LicenceKey() is not { } key)
                        throw new AccountantTransferException("Sending through Argo needs a licence on this computer.", "UNAUTHORIZED");
                    await AccountantTransfers.UploadAsync(new TransferUpload
                    {
                        Kind = TransferKind.Report,
                        FilePath = path,
                        CompanyId = head.CompanyId,
                        CompanyName = link.Template.SystemName,
                        OwnerName = report.SentBy,
                        CopyId = $"{report.Location}-{report.Month:yyyy-MM}-{report.Correction}",
                        DividingDate = report.Month,
                        AccountantEmail = head.ReportsEmail,
                        ClientEmail = data.Settings.Company.Email
                    }, key, LicenseService!.GetDeviceId());
                    delivery = ReportDelivery.ThroughArgo;
                }
                catch (AccountantTransferException ex)
                {
                    ErrorLogger?.LogWarning($"Sending a franchise report through Argo failed: {ex.Message}", category: ErrorCategory.Network);
                    await ShowWarningDialogAsync("Not sent through Argo".Translate(),
                        "The report could not be sent through Argo. Save it and email it to {0}. {1}".TranslateFormat(head.ReportsEmail, TransferProblem(ex)));
                }
                finally
                {
                    TryDeleteFile(path);
                }
            }

            if (delivery == ReportDelivery.File)
            {
                if (await PickSavePathAsync("Save the monthly report".Translate(), FranchiseFiles.ReportFileName(report), FranchiseFiles.ReportExtension) is not { } chosen)
                    return;
                await File.WriteAllBytesAsync(chosen, sealedReport);
            }

            FranchiseSteps.Run(data, "Send {0}'s report to head office".TranslateFormat(FranchiseText.Month(report.Month)),
                d => FranchiseLocationBooks.RecordSent(d, d.Settings.Company.Franchise!, report, delivery, DateTime.Now));
            _franchiseMonthGuard?.Rebaseline();
            hub.Send.Finish();
            AddNotification("Report sent".Translate(), delivery == ReportDelivery.ThroughArgo
                ? "{0}'s report went to {1} through Argo.".TranslateFormat(FranchiseText.Month(report.Month), head.LegalName)
                : "{0}'s report is saved. Email the file to {1}.".TranslateFormat(FranchiseText.Month(report.Month), head.ReportsEmail), NotificationType.Success);
        }
        finally
        {
            hub.Send.IsSending = false;
        }
    }

    private static async Task SaveReceivedPdfAsync(IClassicDesktopStyleApplicationLifetime desktop, ReceivedReport received)
    {
        if (FranchiseHubViewModel.BooksOf(CompanyManager?.CompanyData) is not { } books)
            return;
        var location = books.Locations.First(l => l.Number == received.Report.Location);
        var franchisee = new StatementFranchisee(location.LegalName, received.Report.LocationName, AddressLines(location.Address, location.City, location.Province, null));
        await SavePdfAsync(desktop, RoyaltyStatementPdf.FileName(received.Report),
            RoyaltyStatementPdf.Render(books.Template, received.Report, location.Agreement, franchisee, CompanyCurrency(), LanguageServiceTranslationProvider.Instance));
    }

    private static void RecordDebit(ReceivedReport received)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.BooksOf(data) == null || !FranchisePremium())
            return;
        var location = received.Report.Location;
        var month = received.Report.Month;
        FranchiseSteps.Run(data, "Record location {0}'s debit".TranslateFormat(location), d =>
        {
            var held = d.Franchise!.ReportFor(location, month)!;
            var date = FranchisePack.Today.Date < held.Report.PaymentDate.Date ? FranchisePack.Today : held.Report.PaymentDate;
            HeadOfficeBooks.RecordDebit(d, held, date);
        });
    }

    private static async Task MarkReturnedAsync(ReceivedReport received)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.BooksOf(data) == null || !FranchisePremium())
            return;
        var location = received.Report.Location;
        if (!await ConfirmDialogAsync("Debit came back?".Translate(),
                "The payment comes off invoice {0}, which is owed again, and the roll-up shows the debit as returned.".TranslateFormat(received.InvoiceId ?? "-"),
                "Debit came back".Translate(), "Cancel".Translate()))
            return;
        var month = received.Report.Month;
        FranchiseSteps.Run(data, "Mark location {0}'s debit returned".TranslateFormat(location),
            d => HeadOfficeBooks.MarkReturned(d, d.Franchise!.ReportFor(location, month)!, FranchisePack.Today));
    }

    /// <summary>Writes the location's template file and sends it through Argo or saves it, then records the version the location holds.</summary>
    private static async Task HandOutAsync(FranchiseHubViewModel hub, HandOutRequest request)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.BooksOf(data) is not { } books)
            return;
        var location = request.Location;
        if (location.ReportKey.Length == 0)
            FranchiseSteps.Run(data, "Give location {0} its key".TranslateFormat(location.Number), d =>
                d.Franchise!.Locations.First(l => l.Number == location.Number).ReportKey = FranchiseFiles.NewReportKey());
        location = data.Franchise!.Locations.First(l => l.Number == request.Location.Number);
        HeadOfficeBooks.FillHeadOffice(books.Template, data);
        var handOut = new TemplateHandOut { Template = data.Franchise.Template, Location = location, HandedOut = FranchisePack.Today };
        var fileName = FranchiseFiles.TemplateFileName(handOut.Template, location);
        var sent = false;
        if (request.ThroughArgo)
        {
            if (!FranchisePremium())
                return;
            var folder = Path.Combine(AppPaths.Temp, "FranchiseTemplates");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, fileName);
            FranchiseFiles.WriteTemplate(path, handOut);
            try
            {
                if (LicenceKey() is not { } key)
                    throw new AccountantTransferException("Sending through Argo needs a licence on this computer.", "UNAUTHORIZED");
                await AccountantTransfers.UploadAsync(new TransferUpload
                {
                    Kind = TransferKind.Template,
                    FilePath = path,
                    CompanyId = handOut.Template.HeadOffice.CompanyId,
                    CompanyName = handOut.Template.SystemName,
                    OwnerName = handOut.Template.HeadOffice.LegalName,
                    CopyId = $"{location.Number}-v{handOut.Template.Version}",
                    ClientEmail = location.Email,
                    AccountantEmail = handOut.Template.HeadOffice.ReportsEmail
                }, key, LicenseService!.GetDeviceId());
                sent = true;
            }
            catch (AccountantTransferException ex)
            {
                ErrorLogger?.LogWarning($"Sending a franchise template through Argo failed: {ex.Message}", category: ErrorCategory.Network);
                await ShowWarningDialogAsync("Not sent through Argo".Translate(),
                    "The template could not be sent through Argo. Save it and email it to {0}. {1}".TranslateFormat(location.Email, TransferProblem(ex)));
            }
            finally
            {
                TryDeleteFile(path);
            }
        }
        if (!sent)
        {
            if (await PickSavePathAsync("Save the template file".Translate(), fileName, FranchiseFiles.TemplateExtension) is not { } chosen)
                return;
            FranchiseFiles.WriteTemplate(chosen, handOut);
        }

        var number = location.Number;
        var version = handOut.Template.Version;
        FranchiseSteps.Run(data, "Hand out the template to location {0}".TranslateFormat(number), d =>
        {
            var held = d.Franchise!.Locations.First(l => l.Number == number);
            held.TemplateVersion = version;
            held.TemplateHandedOut = FranchisePack.Today;
        });
        hub.HandOut.IsOpen = false;
        AddNotification("Template handed out".Translate(), sent
            ? "Argo emailed {0} a link to version {1}.".TranslateFormat(location.Email, version)
            : "Version {0} is saved. Send the file to {1}.".TranslateFormat(version, location.Email), NotificationType.Success);
    }

    private static async Task SaveRollUpPdfAsync(IClassicDesktopStyleApplicationLifetime desktop, DateTime month)
    {
        if (FranchiseHubViewModel.BooksOf(CompanyManager?.CompanyData) is not { } books || !FranchisePremium())
            return;
        await SavePdfAsync(desktop, RollUpPdf.FileName(month),
            RollUpPdf.Render(books, month, FranchisePack.Today, CompanyCurrency(), LanguageServiceTranslationProvider.Instance));
    }

    private static async Task AddReportFileAsync(IClassicDesktopStyleApplicationLifetime desktop, FranchiseHubViewModel hub)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.BooksOf(data) is not { } books || !FranchisePremium())
            return;
        var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Monthly report".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.FranchiseReportFileType]
        });
        if (files.Count == 0)
            return;
        var bytes = await File.ReadAllBytesAsync(files[0].Path.LocalPath);
        var (_, text) = ReceiveReport(data, books, bytes, ReportDelivery.File, null);
        await ShowInfoDialogAsync("Monthly report".Translate(), text);
    }

    /// <summary>Opens a report with its location's key and adds it, as one step; returns what happened, in words.</summary>
    private static (ReceiveOutcome Outcome, string Text) ReceiveReport(Core.Data.CompanyData data, FranchiseBooks books, byte[] bytes, ReportDelivery delivery, string? transferId)
    {
        var header = FranchiseFiles.PeekReport(bytes);
        if (header.TemplateId != books.Template.Id)
            throw new FranchiseFileException("This report is from another franchise system.");
        var location = books.Locations.FirstOrDefault(l => l.Number == header.Location)
                       ?? throw new FranchiseFileException("This report is from a location head office doesn't have.");
        var report = FranchiseFiles.OpenReport(bytes, location.ReportKey);
        var outcome = FranchiseSteps.Run(data, "Add location {0}'s report".TranslateFormat(location.Number),
            d => HeadOfficeBooks.Receive(d, d.Franchise!, report, delivery, DateTime.Now, transferId));
        var month = FranchiseText.Month(report.Month);
        return (outcome, outcome switch
        {
            ReceiveOutcome.Replaced => "{0}'s corrected {1} report replaced the earlier one.".TranslateFormat(location.Title, month),
            ReceiveOutcome.AlreadyHeld => "{0}'s {1} report is already here.".TranslateFormat(location.Title, month),
            ReceiveOutcome.Older => "A newer {1} report from {0} is already here, so this one was left out.".TranslateFormat(location.Title, month),
            _ => "{0}'s {1} report is in, and its invoice is made.".TranslateFormat(location.Title, month)
        });
    }

    /// <summary>Picks up the reports locations sent through Argo since head office last looked.</summary>
    private static async Task FetchReportsAsync()
    {
        if (_fetchingReports || CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.BooksOf(data) is not { } books
            || !HasPremiumFeatures || LicenceKey() is not { } key || books.Template.HeadOffice.CompanyId.Length == 0)
            return;
        _fetchingReports = true;
        try
        {
            var deviceId = LicenseService!.GetDeviceId();
            var transfers = await AccountantTransfers.ListForCompanyAsync(key, deviceId, books.Template.HeadOffice.CompanyId);
            var waiting = (transfers ?? []).Where(t => t is { Kind: TransferKind.Report, State: "ready", DownloadUrl: not null }
                                                       && !books.HandledTransfers.Contains(t.TransferId)
                                                       && books.Reports.All(r => r.TransferId != t.TransferId)).ToList();
            var arrived = new List<string>();
            foreach (var transfer in waiting)
            {
                var path = Path.Combine(AppPaths.Temp, "FranchiseReports", transfer.TransferId + FranchiseFiles.ReportExtension);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                try
                {
                    await AccountantTransfers.DownloadAsync(transfer.DownloadUrl!, path);
                    var added = false;
                    try
                    {
                        var (outcome, text) = ReceiveReport(data, books, await File.ReadAllBytesAsync(path), ReportDelivery.ThroughArgo, transfer.TransferId);
                        added = outcome is ReceiveOutcome.Added or ReceiveOutcome.Replaced;
                        if (added)
                            arrived.Add(text);
                    }
                    catch (FranchiseFileException ex)
                    {
                        ErrorLogger?.LogWarning($"A franchise report sent through Argo could not be opened: {ex.Message}", category: ErrorCategory.FileSystem);
                    }
                    if (!added)
                        MarkTransferHandled(data, transfer.TransferId);
                    await AccountantTransfers.MarkAcceptedAsync(key, deviceId, books.Template.HeadOffice.CompanyId, transfer.TransferId, books.Template.HeadOffice.LegalName);
                }
                catch (AccountantTransferException ex)
                {
                    ErrorLogger?.LogWarning($"A franchise report sent through Argo could not be picked up: {ex.Message}", category: ErrorCategory.Network);
                }
                finally
                {
                    TryDeleteFile(path);
                }
            }
            if (arrived.Count > 0)
                AddNotification("Reports arrived".Translate(), string.Join(" ", arrived), NotificationType.Success);
        }
        finally
        {
            _fetchingReports = false;
        }
    }

    /// <summary>Remembers a transfer that added nothing, outside the undo steps, so it isn't downloaded again on every fetch.</summary>
    private static void MarkTransferHandled(Core.Data.CompanyData data, string transferId)
    {
        if (data.Franchise is not { } books || books.HandledTransfers.Contains(transferId))
            return;
        books.HandledTransfers.Add(transferId);
        data.MarkAsModified();
    }

    private static async Task RemindAsync(FranchiseLocation location, DateTime month)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.BooksOf(data) is not { } books || !FranchisePremium())
            return;
        if (LicenceKey() is not { } key)
        {
            await ShowWarningDialogAsync("Reminder not sent".Translate(), "Sending a reminder through Argo needs a licence on this computer.".Translate());
            return;
        }
        try
        {
            await FranchiseNotifier.RemindAsync(key, LicenseService!.GetDeviceId(), books.Template, location, month, RoyaltyCalculator.ReportDue(books.Template, month));
        }
        catch (AccountantTransferException ex)
        {
            ErrorLogger?.LogWarning($"A franchise reminder failed: {ex.Message}", category: ErrorCategory.Network);
            await ShowWarningDialogAsync("Reminder not sent".Translate(), TransferProblem(ex));
            return;
        }
        var number = location.Number;
        FranchiseSteps.Run(data, "Remind location {0}".TranslateFormat(number),
            d => d.Franchise!.Reminders.Add(new ReportReminder { Location = number, Month = month, SentAt = DateTime.Now }));
        AddNotification("Reminder sent".Translate(), "{0} got an email that {1}'s report hasn't arrived.".TranslateFormat(location.Title, FranchiseText.Month(month)),
            NotificationType.Success);
    }

    private static async Task SaveBrandFundPdfAsync(IClassicDesktopStyleApplicationLifetime desktop, BrandFundReport report)
    {
        if (FranchiseHubViewModel.BooksOf(CompanyManager?.CompanyData) is not { } books || !FranchisePremium())
            return;
        await SavePdfAsync(desktop, BrandFund.FileName(report.Year),
            BrandFund.Render(books, report, FranchisePack.Today, CompanyCurrency(), LanguageServiceTranslationProvider.Instance));
    }

    private static async Task SendBrandFundAsync(FranchiseHubViewModel hub, BrandFundReport report)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.BooksOf(data) is not { } books || !FranchisePremium())
            return;
        if (LicenceKey() is not { } key)
        {
            await ShowWarningDialogAsync("Not sent".Translate(), "Emailing through Argo needs a licence on this computer.".Translate());
            return;
        }
        var year = BrandFund.YearOf(books, report);
        var notices = books.Locations.Where(l => l.Email.Length > 0)
            .Select(l => new BrandFundNotice(l.Email, l.Title, year.ByLocation.GetValueOrDefault(l.Number))).ToList();
        int count;
        try
        {
            count = await FranchiseNotifier.SendBrandFundAsync(key, LicenseService!.GetDeviceId(), books.Template, report, year, notices);
        }
        catch (AccountantTransferException ex)
        {
            ErrorLogger?.LogWarning($"Sending the brand fund report failed: {ex.Message}", category: ErrorCategory.Network);
            await ShowWarningDialogAsync("Not sent".Translate(), TransferProblem(ex));
            return;
        }
        var when = DateTime.Now;
        var yearNumber = report.Year;
        FranchiseSteps.Run(data, "Send the brand fund report for {0}".TranslateFormat(yearNumber), d => BrandFund.ReportFor(d.Franchise!, yearNumber).SentAt = when);
        hub.BrandFund.MarkSent(when);
        AddNotification("Brand fund report sent".Translate(), "{0} locations got the {1} report by email.".TranslateFormat(count, yearNumber), NotificationType.Success);
    }

    private static List<string> AddressLines(string? street, string? city, string? province, string? postalCode)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(street))
            lines.Add(street);
        var place = string.Join(" ", new[] { string.Join(", ", new[] { city, province }.Where(s => !string.IsNullOrWhiteSpace(s))), postalCode }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        if (place.Length > 0)
            lines.Add(place);
        return lines;
    }

    private static async Task SavePdfAsync(IClassicDesktopStyleApplicationLifetime desktop, string fileName, byte[] pdf)
    {
        var file = await desktop.MainWindow!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = fileName,
            DefaultExtension = "pdf",
            FileTypeChoices = [Utilities.FilePickerTypes.PdfFileType]
        });
        if (file == null)
            return;
        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(pdf);
    }
}
