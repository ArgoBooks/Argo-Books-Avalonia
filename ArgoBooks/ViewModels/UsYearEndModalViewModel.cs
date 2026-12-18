using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One employee's figures on the W-2s tab.</summary>
public sealed record UsW2Row(
    string Name,
    string Wages,
    string FederalTax,
    string SocialSecurityWages,
    string SocialSecurityTax,
    string MedicareWages,
    string MedicareTax,
    string StateWages);

/// <summary>One line of a form: its number, what it is, and the figure.</summary>
public sealed record UsFormRow(string Number, string Label, string Amount);

/// <summary>A line whose figure moved after the form was filed.</summary>
public sealed record UsChangedRow(string Number, string Label, string Filed, string Now);

/// <summary>One form on the US year end window: its lines, when it was filed, and what changed since.</summary>
public sealed class UsFormBlock
{
    public UsFormBlock(string title, UsFormKind kind, int year, int? quarter, string? jurisdiction,
        IReadOnlyList<UsFormLine> lines, bool showsLines, CompanyData data, Action<UsFormBlock> markFiled,
        UsPayrollRateService? rates = null)
    {
        Title = title;
        Kind = kind;
        Year = year;
        Quarter = quarter;
        Jurisdiction = jurisdiction;
        Lines = lines;
        ShowsLines = showsLines;
        Rows = lines.Select(l => new UsFormRow(NumberOf(l), LabelOf(l), AmountOf(l, l.Amount))).ToList();

        if (UsFormFigures.FindFiled(data, kind, year, quarter, jurisdiction) is { } filed)
        {
            IsFiled = true;
            FiledText = "Filed {0}".TranslateFormat(filed.FiledAt.ToLocalTime().ToString("d MMMM yyyy"));
            Changes = UsFormFigures.ChangedSinceFiled(data, filed, lines, rates)
                .Select(c => new UsChangedRow(NumberOf(c.Filed), LabelOf(c.Filed), AmountOf(c.Filed, c.Filed.Amount),
                    AmountOf(c.Filed, c.Now)))
                .ToList();
        }

        MarkFiledCommand = new RelayCommand(() => markFiled(this));
    }

    public string Title { get; }

    public UsFormKind Kind { get; }

    public int Year { get; }

    public int? Quarter { get; }

    public string? Jurisdiction { get; }

    public IReadOnlyList<UsFormLine> Lines { get; }

    public IReadOnlyList<UsFormRow> Rows { get; }

    /// <summary>False for the W-2s, whose figures are already in the table above the card.</summary>
    public bool ShowsLines { get; }

    public bool IsFiled { get; }

    public string FiledText { get; } = string.Empty;

    public IReadOnlyList<UsChangedRow> Changes { get; } = [];

    public bool HasChanges => Changes.Count > 0;

    public bool ShowsFiledText => IsFiled && !HasChanges;

    /// <summary>A changed form can be marked filed again once the correction has gone in.</summary>
    public bool CanMarkFiled => !IsFiled || HasChanges;

    public IRelayCommand MarkFiledCommand { get; }

    private string NumberOf(UsFormLine line) => Kind switch
    {
        UsFormKind.Form941 or UsFormKind.Form944 => line.Line.Split(' ')[0],
        UsFormKind.Form940 => line.Line,
        _ => string.Empty,
    };

    private string LabelOf(UsFormLine line)
    {
        if (Kind == UsFormKind.W2)
        {
            return "{0}, box {1}".TranslateFormat(line.Label, UsFormFigures.BoxOf(line));
        }

        if (Kind == UsFormKind.Local)
        {
            return line.Line.EndsWith(" tax", StringComparison.Ordinal)
                ? "{0} tax withheld".TranslateFormat(line.Label)
                : "{0} wages".TranslateFormat(line.Label);
        }

        return line.Label.Translate();
    }

    private string AmountOf(UsFormLine line, decimal amount) =>
        Kind == UsFormKind.Form941 && UsFormFigures.IsCount(line)
            ? amount.ToString("0")
            : CurrencyService.Format(amount);
}

/// <summary>One state on the Quarterly tab, with its withholding return and unemployment wage report.</summary>
public sealed record UsStateSection(string Title, IReadOnlyList<UsFormBlock> Blocks);

/// <summary>The US year end window: W-2s, the quarterly 941, state and local figures, and the annual 944 and 940, rebuilt on every open.</summary>
public partial class UsYearEndModalViewModel(UsPayrollRateService? rates = null) : ViewModelBase
{
    private readonly UsPayrollRateService _rates = rates ?? UsPayrollRateService.Shared;

    private IReadOnlyList<UsW2> _w2s = [];

    /// <summary>Set while the year list is refilled, so the ComboBox's passing null does not rebuild.</summary>
    private bool _refilling;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private int? _selectedYear = DateTime.Today.Year;

    public ObservableCollection<int> AvailableYears { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsW2Tab))]
    [NotifyPropertyChangedFor(nameof(IsQuarterlyTab))]
    [NotifyPropertyChangedFor(nameof(IsAnnualTab))]
    private int _selectedTabIndex;

    public bool IsW2Tab => SelectedTabIndex == 0;

    public bool IsQuarterlyTab => SelectedTabIndex == 1;

    public bool IsAnnualTab => SelectedTabIndex == 2;

    public ObservableCollection<string> Quarters { get; } = [];

    [ObservableProperty]
    private int _selectedQuarterIndex;

    public ObservableCollection<UsW2Row> W2Rows { get; } = [];

    [ObservableProperty]
    private bool _hasW2s;

    [ObservableProperty]
    private UsFormBlock? _w2Filing;

    [ObservableProperty]
    private bool _filesForm944;

    [ObservableProperty]
    private UsFormBlock? _form941;

    public ObservableCollection<UsStateSection> StateSections { get; } = [];

    public ObservableCollection<UsFormBlock> LocalBlocks { get; } = [];

    [ObservableProperty]
    private bool _hasLocalBlocks;

    [ObservableProperty]
    private UsFormBlock? _form944;

    [ObservableProperty]
    private UsFormBlock? _form940;

    public ObservableCollection<UsFormBlock> StateYearBlocks { get; } = [];

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    partial void OnSelectedYearChanged(int? value)
    {
        if (value.HasValue && !_refilling)
        {
            Rebuild();
        }
    }

    partial void OnSelectedQuarterIndexChanged(int value)
    {
        if (!_refilling)
        {
            Rebuild();
        }
    }

    public void Open()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            return;
        }

        StatusMessage = string.Empty;
        SelectedTabIndex = 0;

        _refilling = true;
        Quarters.Clear();
        Quarters.Add("January to March".Translate());
        Quarters.Add("April to June".Translate());
        Quarters.Add("July to September".Translate());
        Quarters.Add("October to December".Translate());

        AvailableYears.Clear();
        var years = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft)
            .Select(r => r.PayDate.Year)
            .Concat(data.Employees.Select(e => e.EarlierThisYear?.Year ?? 0).Where(y => y > 0))
            .Distinct()
            .OrderByDescending(y => y);
        foreach (var year in years)
        {
            AvailableYears.Add(year);
        }

        if (AvailableYears.Count == 0)
        {
            AvailableYears.Add(DateTime.Today.Year);
        }

        SelectedYear = null;
        SelectedYear = AvailableYears[0];
        SelectedQuarterIndex = LatestQuarter(data, AvailableYears[0]) - 1;
        _refilling = false;

        Rebuild();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>The last quarter of the year with an approved run, which is the one most likely to be filed next.</summary>
    private static int LatestQuarter(CompanyData data, int year) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId) && r.PayDate.Year == year)
            .Select(r => (r.PayDate.Month - 1) / 3 + 1)
            .DefaultIfEmpty(1)
            .Max();

    private void Rebuild()
    {
        W2Rows.Clear();
        StateSections.Clear();
        LocalBlocks.Clear();
        StateYearBlocks.Clear();

        if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year)
        {
            _w2s = [];
            HasW2s = false;
            HasLocalBlocks = false;
            W2Filing = null;
            Form941 = null;
            Form944 = null;
            Form940 = null;
            return;
        }

        var quarter = Math.Clamp(SelectedQuarterIndex, 0, 3) + 1;

        _w2s = UsFormFigures.W2s(data, year, _rates);
        foreach (var w2 in _w2s)
        {
            W2Rows.Add(new UsW2Row(
                w2.Employee.Name,
                CurrencyService.Format(w2.Box1),
                CurrencyService.Format(w2.Box2),
                CurrencyService.Format(w2.Box3),
                CurrencyService.Format(w2.Box4),
                CurrencyService.Format(w2.Box5),
                CurrencyService.Format(w2.Box6),
                w2.States.Sum(s => s.Wages) is var stateWages && stateWages != 0m ? CurrencyService.Format(stateWages) : string.Empty));
        }

        HasW2s = _w2s.Count > 0;
        W2Filing = Block(data, "W-2s and W-3".Translate(), UsFormKind.W2, year, null, null, UsFormFigures.W2Lines(_w2s), showsLines: false);

        FilesForm944 = data.Settings.Company.UsPayroll?.FilesForm944 == true;
        Form941 = FilesForm944
            ? null
            : Block(data, "Form 941 worksheet".Translate(), UsFormKind.Form941, year, quarter, null, UsFormFigures.Form941(data, year, quarter, _rates));
        Form944 = FilesForm944
            ? Block(data, "Form 944 worksheet".Translate(), UsFormKind.Form944, year, null, null, UsFormFigures.Form944(data, year, _rates))
            : null;

        var filed = data.UsFiledForms?.Where(f => f.Year == year && f.Jurisdiction is { Length: > 0 }).ToList() ?? [];

        // A state or collector that was filed stays listed after a void empties it, so the change shows.
        var states = UsFormFigures.States(data, year, _rates)
            .Union(filed.Where(f => f.Form is UsFormKind.StateWithholding or UsFormKind.StateUnemployment).Select(f => f.Jurisdiction!))
            .Order(StringComparer.Ordinal)
            .ToList();

        foreach (var state in states)
        {
            var blocks = new List<UsFormBlock>();
            if (UsStateForms.For(state).HasIncomeTax)
            {
                blocks.Add(Block(data, "Withholding return".Translate(), UsFormKind.StateWithholding, year, quarter, state,
                    UsFormFigures.StateQuarter(data, state, year, quarter, UsFormKind.StateWithholding, _rates)));
            }

            blocks.Add(Block(data, "Unemployment wage report".Translate(), UsFormKind.StateUnemployment, year, quarter, state,
                UsFormFigures.StateQuarter(data, state, year, quarter, UsFormKind.StateUnemployment, _rates)));
            StateSections.Add(new UsStateSection(UsStates.Name(state), blocks));

            if (UsStateForms.For(state).HasIncomeTax)
            {
                StateYearBlocks.Add(Block(data, "{0} withholding reconciliation".TranslateFormat(UsStates.Name(state)),
                    UsFormKind.StateWithholding, year, null, state, UsFormFigures.StateYear(data, state, year, _rates)));
            }
        }

        var collectors = UsFormFigures.Collectors(data, year, _rates).ToList();
        foreach (var gone in filed.Where(f => f.Form == UsFormKind.Local).Select(f => f.Jurisdiction!).Distinct())
        {
            if (collectors.All(c => c.Id != gone))
            {
                var name = data.Settings.Company.UsPayroll?.LocalAccounts.FirstOrDefault(a => a.CollectorId == gone)?.CollectorName;
                collectors.Add((gone, string.IsNullOrEmpty(name) ? gone : name));
            }
        }

        foreach (var (id, name) in collectors)
        {
            LocalBlocks.Add(Block(data, name, UsFormKind.Local, year, quarter, id, UsFormFigures.LocalQuarter(data, id, year, quarter, _rates)));
        }

        HasLocalBlocks = LocalBlocks.Count > 0;

        Form940 = Block(data, "Form 940 worksheet".Translate(), UsFormKind.Form940, year, null, null, UsFormFigures.Form940(data, year, _rates));
    }

    private UsFormBlock Block(CompanyData data, string title, UsFormKind kind, int year, int? quarter, string? jurisdiction,
        IReadOnlyList<UsFormLine> lines, bool showsLines = true) =>
        new(title, kind, year, quarter, jurisdiction, lines, showsLines, data, MarkFiled, _rates);

    private void MarkFiled(UsFormBlock block)
    {
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            return;
        }

        var before = data.UsFiledForms?.ToList();
        UsFormFigures.MarkFiled(data, block.Kind, block.Year, block.Quarter, block.Jurisdiction, block.Lines);
        var after = data.UsFiledForms?.ToList();
        App.CompanyManager?.MarkAsChanged();

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Mark as filed".Translate(),
            () => Restore(data, before),
            () => Restore(data, after)));

        Rebuild();
    }

    /// <summary>Puts back a list of filed forms; null keeps a file that never filed a US form free of the key.</summary>
    private void Restore(CompanyData data, List<UsFiledForm>? forms)
    {
        data.UsFiledForms = forms?.ToList();
        App.CompanyManager?.MarkAsChanged();

        if (IsOpen)
        {
            Rebuild();
        }
    }

    /// <summary>Saves every employee's W-2 copies and the W-3 as one PDF in a folder of the user's choosing.</summary>
    [RelayCommand]
    private async Task DownloadW2sAsync()
    {
        if (App.CompanyManager?.CompanyData is not { } data || _w2s.Count == 0 || SelectedYear is not { } year)
        {
            return;
        }

        var w2s = _w2s;
        var directory = await PickFolderAsync("Choose where to save the W-2s".Translate());
        if (directory == null)
        {
            return;
        }

        try
        {
            var bytes = await Task.Run(() => W2PdfRenderer.Render(data, w2s));
            await File.WriteAllBytesAsync(UnusedPath.ForFile(Path.Combine(directory, $"W-2-{year}.pdf")), bytes);

            StatusMessage = w2s.Count == 1
                ? "Saved the W-2 and the W-3 summary.".Translate()
                : "Saved {0} W-2s and the W-3 summary.".TranslateFormat(w2s.Count);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Payroll.W2");
            StatusMessage = "Could not save the W-2s: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    private static async Task<string?> PickFolderAsync(string title)
    {
        var topLevel = App.DesktopMainWindow;

        if (topLevel?.StorageProvider == null)
        {
            return null;
        }

        IReadOnlyList<IStorageFolder> folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false });

        return folders.Count == 0 ? null : folders[0].Path.LocalPath;
    }
}
