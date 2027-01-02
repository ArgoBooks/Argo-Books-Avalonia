using System.Text;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace ArgoBooks;

/// <summary>Brings statement files downloaded from Wise into Bank Matching, one account per currency balance.</summary>
public partial class App
{
    private static readonly FilePickerFileType WiseStatementFileType = new("Wise statements")
    {
        Patterns = [.. WiseStatementReader.Extensions.Select(e => "*" + e)]
    };

    /// <summary>Asks for Wise statement files, brings each currency into its own Wise balance in Bank Matching as one undo step, and says what came in.</summary>
    internal static async Task ImportWiseStatementAsync()
    {
        if (!FeedsRelease.Ready || CompanyManager is not { CompanyData: { } data, IsSampleCompany: false })
            return;
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
            return;

        var picked = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a Wise statement".Translate(),
            AllowMultiple = true,
            FileTypeFilter = [WiseStatementFileType]
        });
        if (picked.Count == 0)
            return;

        var files = new List<WiseStatementFile>();
        var unopened = new List<string>();
        foreach (var path in picked.Select(p => p.Path.LocalPath))
        {
            try
            {
                files.Add(new WiseStatementFile(Path.GetFileName(path), await Task.Run(() => TextFileDecoder.ReadAllBytes(path))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unopened.Add(Path.GetFileName(path));
            }
        }

        var read = await Task.Run(() => WiseStatementReader.Read(files));
        var problems = WiseFileProblems(read, unopened);
        if (read.Statements.Count == 0)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "wise-statement:not-wise");
            await ShowInfoDialogAsync("Import a Wise statement".Translate(), problems);
            return;
        }

        var result = WiseStatementImport.Import(data, read.Statements);
        if (result.Changed)
        {
            UndoRedoManager.RecordAction(new DelegateAction(
                "Import Wise statement".Translate(),
                () =>
                {
                    result.Undo(data);
                    AfterWiseStatementChange();
                },
                () =>
                {
                    result.Redo(data);
                    AfterWiseStatementChange();
                }));
        }
        AfterWiseStatementChange();

        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.DataImported, $"wise-statement:{result.LinesAdded}");
        if (result.LinesAdded > 0)
            TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.ImportData);

        await ShowInfoDialogAsync("Import a Wise statement".Translate(), WiseImportSummary(result) + (problems.Length > 0 ? "\n\n" + problems : ""));
    }

    private static void AfterWiseStatementChange()
    {
        CompanyManager?.MarkAsChanged();
        _bankMatchingPageViewModel?.Reload();
    }

    /// <summary>What came in from each balance, what matched, and what was left out because it was already there.</summary>
    private static string WiseImportSummary(WiseStatementImportResult result)
    {
        var text = new StringBuilder();
        text.Append(result.LinesAdded == 0
            ? "Every line in this statement is already in Bank Matching.".Translate()
            : "Brought in {0} from Wise.".TranslateFormat(WisePlural(result.LinesAdded, "1 new line", "{0} new lines")));

        text.AppendLine();
        foreach (var balance in result.Balances)
        {
            text.AppendLine();
            text.Append("{0}: {1}, balance {2}".TranslateFormat(balance.Name, WisePlural(balance.Added, "1 new line", "{0} new lines"),
                CurrencyInfo.GetByCode(balance.Currency).Format(balance.Balance)));
        }

        var notes = new List<string>();
        if (result.Matched > 0)
            notes.Add(WisePlural(result.Matched, "1 line matched a record in your books.", "{0} lines matched a record in your books."));
        if (result.Conversions > 0 && CompanyManager?.CompanyData?.Settings.Integrations.Wise.ConversionsAsTransfers == true)
            notes.Add(WisePlural(result.Conversions, "1 conversion between your balances was set aside as a transfer.",
                "{0} conversions between your balances were set aside as transfers."));
        if (result.FeeLines > 0)
            notes.Add(WisePlural(result.FeeLines, "1 line is a Wise fee.", "{0} lines are Wise fees."));
        if (result.LinesAdded > 0 && result.LinesSkipped > 0)
            notes.Add(WisePlural(result.LinesSkipped, "1 line was already in Bank Matching and was left out.",
                "{0} lines were already in Bank Matching and were left out."));
        if (notes.Count > 0)
            text.AppendLine().AppendLine().Append(string.Join(" ", notes));
        return text.ToString();
    }

    /// <summary>Why files could not be read, with where to get a statement Argo Books can read when none could.</summary>
    private static string WiseFileProblems(WiseStatementReadResult read, List<string> unopened)
    {
        var lines = new List<string>();
        if (read.Statements.Count == 0 && read.NotWise.Count > 1)
            lines.Add("None of these files is a Wise statement.".Translate());
        else
            lines.AddRange(read.NotWise.Select(name => read.Statements.Count == 0
                ? "{0} is not a Wise statement.".TranslateFormat(name)
                : "{0} is not a Wise statement, so it was left out.".TranslateFormat(name)));
        lines.AddRange(unopened.Select(name => "{0} could not be opened. Close it in any other program and try again.".TranslateFormat(name)));
        if (read.Statements.Count == 0)
            lines.Add("In Wise, open Statements and reports, choose Statements, pick the currencies and download them as CAMT.053 or CSV.".Translate());
        return string.Join("\n\n", lines);
    }

    private static string WisePlural(int count, string one, string many) =>
        count == 1 ? one.Translate() : many.TranslateFormat(count);
}
