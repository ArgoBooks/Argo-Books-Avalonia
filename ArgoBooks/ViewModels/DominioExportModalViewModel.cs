using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Shared.Telemetry;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A month the Domínio file can cover.</summary>
public sealed record DominioMonthOption(DateTime Month, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One account of the books and the contador's código reduzido its entries go to.</summary>
public partial class DominioAccountRow : ObservableObject
{
    private readonly Action<DominioAccountRow> _changed;

    public DominioAccountRow(string key, string name, string code, Action<DominioAccountRow> changed)
    {
        Key = key;
        Name = name;
        _code = code;
        _changed = changed;
    }

    public string Key { get; }

    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMissing))]
    private string _code;

    public bool IsMissing => Code.Trim().Length == 0;

    partial void OnCodeChanged(string value) => _changed(this);
}

/// <summary>Domínio export: a month's NFS-e, receipts, expenses and DAS as one file the contador imports into Domínio with Importação Padrão.</summary>
public partial class DominioExportModalViewModel : ViewModelBase
{
    private const int PreviewLines = 14;
    private readonly Func<DateTime> _today;
    private bool _loading;
    private DominioFile? _file;

    public DominioExportModalViewModel() : this(() => DateTime.Today)
    {
    }

    public DominioExportModalViewModel(Func<DateTime> today)
    {
        _today = today;
    }

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<DominioMonthOption> Months { get; } = [];

    [ObservableProperty]
    private DominioMonthOption? _selectedMonth;

    [ObservableProperty]
    private bool _includeNotes = true;

    [ObservableProperty]
    private bool _includeEntries = true;

    [ObservableProperty]
    private string _species = string.Empty;

    [ObservableProperty]
    private string _accumulator = string.Empty;

    [ObservableProperty]
    private string _accumulatorWithheld = string.Empty;

    [ObservableProperty]
    private string _cfpsSameCity = string.Empty;

    [ObservableProperty]
    private string _cfpsOtherCity = string.Empty;

    [ObservableProperty]
    private string _cfpsOtherState = string.Empty;

    public ObservableCollection<DominioAccountRow> Rows { get; } = [];

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    private string _previewText = string.Empty;

    [ObservableProperty]
    private string _previewCaption = string.Empty;

    [ObservableProperty]
    private string? _noticeMessage;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CloseCommand))]
    private bool _isSaving;

    private static DominioCodes? Codes() =>
        App.CompanyManager?.CompanyData is { } data ? (data.Settings.AccountantExports ??= new AccountantExportSettings()).Dominio ??= new DominioCodes() : null;

    public void Open()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || Codes() is not { } codes)
            return;

        _loading = true;
        var today = _today().Date;
        var last = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
        var first = data.Invoices.Select(i => i.IssueDate).Concat(data.Expenses.Select(e => e.Date)).DefaultIfEmpty(last).Min();
        Months.Clear();
        for (var month = new DateTime(today.Year, today.Month, 1); month >= new DateTime(first.Year, first.Month, 1); month = month.AddMonths(-1))
            Months.Add(new DominioMonthOption(month, month.ToString("MMMM yyyy", CultureInfo.CurrentCulture)));
        SelectedMonth = Months.FirstOrDefault(m => m.Month == last) ?? Months.FirstOrDefault();
        IncludeNotes = codes.Notes;
        IncludeEntries = codes.Entries;
        Species = codes.Species;
        Accumulator = codes.Accumulator;
        AccumulatorWithheld = codes.AccumulatorWithheld;
        CfpsSameCity = codes.CfpsSameCity;
        CfpsOtherCity = codes.CfpsOtherCity;
        CfpsOtherState = codes.CfpsOtherState;
        _loading = false;

        ErrorMessage = null;
        StatusMessage = null;
        Load();
        IsOpen = true;
    }

    partial void OnSelectedMonthChanged(DominioMonthOption? value) => Changed();
    partial void OnIncludeNotesChanged(bool value) => Changed();
    partial void OnIncludeEntriesChanged(bool value) => Changed();
    partial void OnSpeciesChanged(string value) => Changed();
    partial void OnAccumulatorChanged(string value) => Changed();
    partial void OnAccumulatorWithheldChanged(string value) => Changed();
    partial void OnCfpsSameCityChanged(string value) => Changed();
    partial void OnCfpsOtherCityChanged(string value) => Changed();
    partial void OnCfpsOtherStateChanged(string value) => Changed();

    /// <summary>Keeps what the owner typed with the company, so next month's file starts from it, and redraws the preview.</summary>
    private void Changed()
    {
        if (_loading || Codes() is not { } codes)
            return;
        codes.Notes = IncludeNotes;
        codes.Entries = IncludeEntries;
        codes.Species = Species.Trim();
        codes.Accumulator = Accumulator.Trim();
        codes.AccumulatorWithheld = AccumulatorWithheld.Trim();
        codes.CfpsSameCity = CfpsSameCity.Trim();
        codes.CfpsOtherCity = CfpsOtherCity.Trim();
        codes.CfpsOtherState = CfpsOtherState.Trim();
        App.CompanyManager?.MarkAsChanged();
        Load();
    }

    private void OnAccountChanged(DominioAccountRow row)
    {
        if (_loading || Codes() is not { } codes)
            return;
        var code = row.Code.Trim();
        if (code.Length == 0)
            codes.Accounts.Remove(row.Key);
        else
            codes.Accounts[row.Key] = code;
        App.CompanyManager?.MarkAsChanged();
        ShowFile(Build());
    }

    private DominioFile? Build()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || SelectedMonth == null || Codes() is not { } codes)
            return null;
        var month = SelectedMonth.Month;
        return DominioExport.Build(data, month, month.AddMonths(1).AddDays(-1), codes);
    }

    private void Load()
    {
        _loading = true;
        Rows.Clear();
        var file = Build();
        if (file != null)
            foreach (var account in file.Accounts)
                Rows.Add(new DominioAccountRow(account.Key, account.Name, account.Code, OnAccountChanged));
        _loading = false;
        ShowFile(file);
    }

    private void ShowFile(DominioFile? file)
    {
        _file = file;
        NoticeMessage = null;
        SummaryText = string.Empty;
        PreviewText = string.Empty;
        PreviewCaption = string.Empty;
        if (file == null)
            return;

        var currency = App.CompanyManager?.CompanyData?.Settings.Localization.Currency ?? "BRL";
        var parts = new List<string>();
        if (IncludeNotes)
        {
            var notes = file.Notes == 1 ? "1 NFS-e".Translate() : "{0} NFS-e".TranslateFormat(file.Notes);
            parts.Add(file.NotesWithheld > 0
                ? "{0} for {1}, {2} with ISS withheld".TranslateFormat(notes, CurrencyInfo.FormatAmount(file.NotesTotal, currency), file.NotesWithheld)
                : "{0} for {1}".TranslateFormat(notes, CurrencyInfo.FormatAmount(file.NotesTotal, currency)));
            parts.Add(file.Customers == 1 ? "1 customer".Translate() : "{0} customers".TranslateFormat(file.Customers));
        }
        if (IncludeEntries)
            parts.Add(file.Entries == 1 ? "1 accounting entry".Translate() : "{0} accounting entries".TranslateFormat(file.Entries));
        SummaryText = parts.Count == 0 ? string.Empty : string.Join(" · ", parts);

        if (file.Notes == 0 && file.Entries == 0)
            NoticeMessage = "Nothing was recorded in this month, so there is nothing to export. Choose another month.".Translate();
        else if (IncludeNotes && (Accumulator.Trim().Length == 0 || (file.NotesWithheld > 0 && AccumulatorWithheld.Trim().Length == 0)))
            NoticeMessage = "Add the acumuladores your contador uses, or Domínio can't file the notes.".Translate();
        else if (file.MissingCodes > 0)
            NoticeMessage = file.MissingCodes == 1
                ? "1 account has no código reduzido yet. Domínio refuses entries without one.".Translate()
                : "{0} accounts have no código reduzido yet. Domínio refuses entries without one.".TranslateFormat(file.MissingCodes);

        var lines = file.Text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        PreviewText = string.Join("\n", lines.Take(PreviewLines));
        PreviewCaption = lines.Length > PreviewLines
            ? "The first {0} of {1} lines".TranslateFormat(PreviewLines, lines.Length)
            : lines.Length == 1 ? "1 line".Translate() : "{0} lines".TranslateFormat(lines.Length);
    }

    private bool CanRun() => !IsSaving;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private void Close() => IsOpen = false;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        StatusMessage = null;
        if (_file == null || SelectedMonth == null || (_file.Notes == 0 && _file.Entries == 0))
            return;
        if (_file.MissingCodes > 0)
        {
            ErrorMessage = "Add the código reduzido of the accounts marked above.".Translate();
            return;
        }

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        var company = SafeFileName.Create(App.CompanyManager?.CurrentCompanyName, "Company");
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Domínio File".Translate(),
            SuggestedFileName = $"{company} Dominio {SelectedMonth.Month:yyyy-MM}.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType("TXT") { Patterns = ["*.txt"] }]
        });
        if (file == null)
            return;

        IsSaving = true;
        try
        {
            var path = file.Path.LocalPath;
            var text = _file.Text;
            await Task.Run(() => File.WriteAllText(path, text, DominioFile.Encoding));
            StatusMessage = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.AccountantPackSent, "dominio");
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "DominioExport.Save");
            ErrorMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsSaving = false;
        }
    }
}
