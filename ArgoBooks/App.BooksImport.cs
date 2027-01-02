using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.BooksImport;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>Moving books over from Xero or MYOB AccountRight: the files are read without AI, summed up for the person to approve, then written through the spreadsheet import.</summary>
public partial class App
{
    /// <summary>Opens the Xero or MYOB window for an import format chosen in the Import window, and says whether the format was one of them.</summary>
    private static bool OpenBooksImport(string format)
    {
        BooksSource? source = format.ToUpperInvariant() switch
        {
            "XERO" => BooksSource.Xero,
            "MYOB" => BooksSource.Myob,
            _ => null
        };
        if (source is not { } chosen || _appShellViewModel == null)
            return false;

        _appShellViewModel.BooksImportModalViewModel.Open(chosen);
        return true;
    }

    private static void WireBooksImportEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var books = _appShellViewModel.BooksImportModalViewModel;

        books.FilesRequested += async (_, _) =>
        {
            var source = books.Source;
            var patterns = BooksImportModalViewModel.Extensions(source)
                .Concat(source == BooksSource.Myob ? BooksImportModalViewModel.MyobCompanyExtensions : [])
                .Select(e => "*" + e)
                .ToList();
            var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add {0} exports".TranslateFormat(BooksImportRows.ShortName(source)),
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType(BooksImportRows.SourceName(source)) { Patterns = patterns }]
            });

            await books.AddFilesAsync(files.Select(file => file.Path.LocalPath));
        };

        books.ImportRequested += async (_, _) =>
        {
            var source = books.Source;
            var paths = books.Files.Where(f => f.IsReadable).Select(f => f.Path).ToList();
            books.CloseCommand.Execute(null);
            if (paths.Count > 0)
                await RunBooksImportAsync(source, paths);
        };
    }

    private static async Task RunBooksImportAsync(BooksSource source, List<string> paths)
    {
        if (_appShellViewModel == null || CompanyManager?.CompanyData is not { } companyData)
        {
            await ShowErrorDialogAsync("Error".Translate(), "No company is currently open.".Translate());
            return;
        }

        var context = source == BooksSource.Xero ? BooksImporter.XeroSource : BooksImporter.MyobSource;
        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportOpened, $"{context}:{paths.Count}");

        string? rollbackSnapshot = null;
        try
        {
            _mainWindowViewModel?.ShowLoading("Reading your files...".Translate());
            await Task.Yield();
            // Number-only dates read day first, as Xero and MYOB write them outside the United States.
            var dayFirst = Countries.Find(companyData.Settings.Company.Country)?.Code != "US";
            var (export, summary) = await Task.Run(() =>
            {
                var read = source == BooksSource.Xero ? XeroExportReader.Read(paths, dayFirst) : MyobExportReader.Read(paths, dayFirst);
                return (read, BooksImporter.Summarize(companyData, read));
            });
            _mainWindowViewModel?.HideLoading();

            var rows = BooksImportRows.Build(summary, companyData);
            if (!await _appShellViewModel.BooksImportSummaryViewModel.ShowAsync(source, rows, summary.HasAnything))
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, context + ":summary");
                return;
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var snapshot = CreateCompanyDataSnapshot(companyData);
            rollbackSnapshot = snapshot;
            var plan = BooksImporter.Plan(companyData, export);
            var service = new SpreadsheetImportService(ErrorLogger, TelemetryManager, null);
            var options = BooksImporter.Options(source);

            var filedRows = service.CountFiledPeriodRows(companyData, plan.Chunks);
            if (filedRows > 0 && !await ConfirmFiledRowsAsync(filedRows))
            {
                RollBackUnfinishedImport(companyData, rollbackSnapshot);
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, $"{context}:filed:{filedRows}");
                return;
            }

            // Amounts convert at each transaction's own date, so those rates are fetched before anything is written.
            var currencies = export.Documents.Select(d => d.Currency).Concat(export.Money.Select(m => m.Currency))
                .Append(companyData.Settings.Localization.Currency);
            if (currencies.Any(c => !string.IsNullOrWhiteSpace(c) && !UsdConversion.IsUsd(c))
                && !await EnsureImportRatesAsync(BooksImporter.TransactionDates(companyData, export), context))
            {
                RollBackUnfinishedImport(companyData, rollbackSnapshot);
                return;
            }

            await BackUpBeforeRiskyChangeAsync();
            _mainWindowViewModel?.ShowLoading("Importing data...".Translate());
            await Task.Yield();

            BooksImportOutcome outcome;
            var label = BooksImportRows.SourceName(source);
            using (PendingConversionService is { } conversions ? await conversions.SuspendAsync() : null)
                outcome = BooksImporter.Run(companyData, plan, service, options, _ => label);

            await Task.Yield();
            _mainWindowViewModel?.HideLoading();

            FinishImport(companyData, snapshot);
            rollbackSnapshot = null;

            var results = outcome.Results;
            var imported = results.Sum(r => r.Inserted);
            var updated = results.Sum(r => r.Updated);
            var skipped = results.Sum(r => r.Skipped);
            var changed = imported + updated > 0 || outcome.OpeningBalanceSet;
            stopwatch.Stop();
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.DataImported, context, stopwatch.ElapsedMilliseconds);
            if (changed)
                TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.ImportData);

            var skipReasons = results
                .SelectMany(r => r.SkipReasons)
                .GroupBy(r => r)
                .Select(g => g.Count() > 1 ? $"{g.Key} (\u00d7{g.Count()})" : g.Key)
                .ToList();
            await _appShellViewModel.ImportResultDialogViewModel.ShowAsync(
                label,
                results,
                imported, updated, skipped,
                skipReasons,
                results.SelectMany(r => r.Warnings).Distinct().ToList(),
                changed,
                results.SelectMany(r => r.UnimportedRows).ToList());

            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => NavigationService?.RefreshCurrentPage(),
                Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (OperationCanceledException)
        {
            _mainWindowViewModel?.HideLoading();
            RollBackUnfinishedImport(companyData, rollbackSnapshot);
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, context + ":cancelled");
        }
        catch (Exception ex)
        {
            _mainWindowViewModel?.HideLoading();
            RollBackUnfinishedImport(companyData, rollbackSnapshot);
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, context + ":exception");
            ErrorLogger?.LogError(ex, ErrorCategory.Import, $"Failed to import from {context}");
            await ShowImportFailureAsync(
                DialogIcon.Error,
                "Import Failed".Translate(),
                "Failed to import data:\n\n{0}".TranslateFormat(ErrorText.For(ex)));
        }
    }
}
