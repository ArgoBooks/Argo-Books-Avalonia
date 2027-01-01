using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace ArgoBooks;

public partial class App
{
    private static void WireFranchise(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel is not { } shell || _mainWindowViewModel is not { } main)
            return;
        var hub = shell.FranchiseHub;
        hub.Statement.PrintRequested += (_, report) => RunFranchiseStep(SaveStatementPdfAsync(desktop, report), "Saving a royalty statement");
        hub.Report.PrintRequested += (_, received) => RunFranchiseStep(SaveReceivedPdfAsync(desktop, received), "Saving a location's statement");
        hub.RollUpPdfRequested += (_, month) => RunFranchiseStep(SaveRollUpPdfAsync(desktop, month), "Saving the royalty roll-up");
        hub.ReportFileRequested += (_, _) => RunFranchiseStep(AddReportFileAsync(desktop, hub), "Adding a location's report file");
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
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Unknown, what);
        }
    }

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
        main.StartFromTemplate.Open(FranchiseFiles.ReadTemplate(path), Path.GetFileName(path), DateTime.Today);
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

    private static string CompanyCurrency() => App.CompanyManager?.CompanyData?.Settings.Localization.Currency ?? "CAD";

    private static async Task SaveStatementPdfAsync(IClassicDesktopStyleApplicationLifetime desktop, MonthlyReport report)
    {
        if (CompanyManager?.CompanyData is not { } data || FranchiseHubViewModel.LinkOf(data) is not { } link)
            return;
        var company = data.Settings.Company;
        var franchisee = new StatementFranchisee(company.Name, link.OperatingAs, AddressLines(company.Address, company.City, company.ProvinceState, company.PostalCode));
        await SavePdfAsync(desktop, RoyaltyStatementPdf.FileName(report),
            RoyaltyStatementPdf.Render(link.Template, report, link.Agreement, franchisee, CompanyCurrency(), LanguageServiceTranslationProvider.Instance));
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

    private static async Task SaveRollUpPdfAsync(IClassicDesktopStyleApplicationLifetime desktop, DateTime month)
    {
        if (FranchiseHubViewModel.BooksOf(CompanyManager?.CompanyData) is not { } books)
            return;
        await SavePdfAsync(desktop, RollUpPdf.FileName(month),
            RollUpPdf.Render(books, month, DateTime.Today, CompanyCurrency(), LanguageServiceTranslationProvider.Instance));
    }

    private static async Task AddReportFileAsync(IClassicDesktopStyleApplicationLifetime desktop, FranchiseHubViewModel hub)
    {
        if (FranchiseHubViewModel.BooksOf(CompanyManager?.CompanyData) is not { } books)
            return;
        var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Monthly report".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.FranchiseReportFileType]
        });
        if (files.Count == 0)
            return;
        var report = FranchiseFiles.ReadReport(files[0].Path.LocalPath);
        books.Reports.RemoveAll(r => r.Report.Location == report.Location && r.Report.Month == report.Month);
        books.Reports.Add(new ReceivedReport { Report = report, ReceivedAt = DateTime.Now, Delivery = ReportDelivery.File });
        hub.RaiseChanged();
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
