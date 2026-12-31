using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.LedgerImport;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.ViewModels;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace ArgoBooks;

/// <summary>Imports QuickBooks Desktop and Reckon IIF files and Tally XML exports, read as they are and previewed before anything is written.</summary>
public partial class App
{
    /// <summary>Asks for the Tally masters and Day Book, then previews and imports them.</summary>
    private static async Task ImportTallyAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportOpened, "tally");
        var choice = await ChooseImportFileAsync(new ImportFilePromptOptions
        {
            Key = "tally",
            Title = "Import from Tally".Translate(),
            Description = "Export your masters and your vouchers from Tally as XML, then choose both files together.".Translate(),
            Points =
            [
                "TallyPrime: press Alt+E and choose Masters, press C, choose all masters and XML (Data Interchange) as the file format, then press E.".Translate(),
                "Then press Alt+E and choose Transactions, press C, choose All Vouchers for the whole period you are bringing across, then press E.".Translate(),
                "Tally.ERP 9: open Display, then List of Accounts, and press E to export it as XML. Do the same from Display, then Day Book, after pressing F2 to choose the period.".Translate(),
                "Nothing is saved until you have looked over what was found.".Translate()
            ],
            ChooseButtonText = "Choose Tally files".Translate()
        });
        if (choice != ImportFileChoice.ChooseFile)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "tally:prompt");
            return;
        }

        var picked = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose Tally files".Translate(),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Tally XML") { Patterns = ["*.xml"] }]
        });
        if (picked.Count == 0)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "tally:file-picker");
            return;
        }

        var files = new List<(string Text, string FileName)>();
        foreach (var path in picked.Select(f => f.Path.LocalPath))
        {
            var text = TallyXmlReader.Decode(await File.ReadAllBytesAsync(path));
            if (!TallyXmlReader.IsTally(text))
            {
                await ShowErrorDialogAsync("Import Failed".Translate(),
                    "{0} is not an XML export from Tally. Export it again with XML (Data Interchange) as the file format.".TranslateFormat(Path.GetFileName(path)));
                return;
            }
            files.Add((text, path));
        }

        await ImportLedgerFileAsync(t => TallyXmlReader.Read(files, t), "tally");
    }

    /// <summary>Previews and imports the IIF files chosen in the QuickBooks window, returning false when the person stops at the preview.</summary>
    private static async Task<bool> ImportIifFilesAsync(List<string> paths)
    {
        var files = new List<(string Text, string FileName)>();
        foreach (var path in paths)
        {
            var text = TextFileDecoder.Decode(await File.ReadAllBytesAsync(path));
            if (!IifReader.IsIif(text))
            {
                await ShowImportFailureAsync(DialogIcon.Warning, "Import Failed".Translate(),
                    "{0} is not an IIF file Argo Books can read. Export it again with File, then Utilities, then Export, then Lists to IIF Files.".TranslateFormat(Path.GetFileName(path)));
                return false;
            }
            files.Add((text, path));
        }

        return await ImportLedgerFileAsync(t => IifReader.Read(files, t), "iif");
    }

    /// <summary>Shows the preview and, once the person agrees, writes the file into the company as one step that undo takes back.</summary>
    private static async Task<bool> ImportLedgerFileAsync(Func<LedgerText, LedgerFile> read, string telemetry)
    {
        if (CompanyManager?.CompanyData is not { } data || _appShellViewModel == null)
            return false;

        var text = LedgerText.For(data, LanguageServiceTranslationProvider.Instance);
        LedgerImportPlan plan;
        try
        {
            plan = LedgerImporter.Plan(data, read(text), text);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Import, $"Could not read a {telemetry} file");
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, telemetry + ":read");
            await ShowImportFailureAsync(DialogIcon.Error, "Import Failed".Translate(), "Failed to import data:\n\n{0}".TranslateFormat(ErrorText.For(ex)));
            return false;
        }

        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportPreviewShown, telemetry);
        if (!await _appShellViewModel.LedgerImportPreviewModalViewModel.ShowAsync(plan, text))
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, telemetry + ":preview");
            return false;
        }

        await BackUpBeforeRiskyChangeAsync();
        if (!await EnsureImportRatesAsync(plan.Dates, telemetry))
            return false;

        var before = CreateCompanyDataSnapshot(data);
        LedgerImportResult result;
        try
        {
            result = LedgerImporter.Import(data, plan, text);
        }
        catch (Exception ex)
        {
            RollBackUnfinishedImport(data, before);
            ErrorLogger?.LogError(ex, ErrorCategory.Import, $"Failed to import a {telemetry} file");
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, telemetry + ":write");
            await ShowImportFailureAsync(DialogIcon.Error, "Import Failed".Translate(), "Failed to import data:\n\n{0}".TranslateFormat(ErrorText.For(ex)));
            return false;
        }

        FinishImport(data, before);
        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.DataImported, telemetry);
        if (result.Added > 0)
            TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.ImportData);

        await _appShellViewModel.ImportResultDialogViewModel.ShowAsync(
            string.Join(", ", plan.File.FileNames.Select(Path.GetFileName)),
            ResultSheets(result, text),
            result.Added, 0, result.LeftOut.Count,
            [], result.Warnings, result.Added > 0,
            result.LeftOut.Select(l => new UnimportedRow { Sheet = l.What, Reason = l.Reason }).ToList());

        Avalonia.Threading.Dispatcher.UIThread.Post(
            () => NavigationService?.RefreshCurrentPage(),
            Avalonia.Threading.DispatcherPriority.Background);
        return true;
    }

    private static List<SheetImportResult> ResultSheets(LedgerImportResult result, LedgerText t)
    {
        var sheets = new List<SheetImportResult>();
        void Add(string name, int added)
        {
            if (added > 0)
                sheets.Add(new SheetImportResult { SheetName = name, EntityType = name, Inserted = added });
        }

        Add(t.Tr("Categories"), result.Categories);
        Add(t.Tr("Customers"), result.Customers);
        Add(t.Tr("Suppliers"), result.Suppliers);
        Add(t.Tr("Products and services"), result.Products);
        Add(t.Tr("Invoices"), result.Invoices);
        Add(t.Tr("Credit notes"), result.Notes);
        Add(t.Tr("Customer payments"), result.Payments);
        Add(t.Tr("Sales paid on the spot"), result.Revenues);
        Add(t.Tr("Bills"), result.Bills);
        Add(t.Tr("Expenses"), result.Expenses);
        Add(t.Tr("Supplier credits"), result.SupplierCredits);
        return sheets;
    }
}
