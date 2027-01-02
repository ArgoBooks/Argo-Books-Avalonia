using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Efw2;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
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

/// <summary>An employee whose W-2 changed after it was filed, the boxes that moved, and the command that saves their W-2c.</summary>
public sealed record UsW2cRow(string Name, string Boxes, IAsyncRelayCommand CreateCommand, IRelayCommand MarkSentCommand);

/// <summary>One form on the US year end window: its lines, when it was filed, and what changed since.</summary>
public sealed class UsFormBlock
{
    public UsFormBlock(string title, UsFormKind kind, int year, int? quarter, string? jurisdiction,
        IReadOnlyList<UsFormLine> lines, bool showsLines, CompanyData data, Action<UsFormBlock> markFiled,
        UsPayrollRateService? rates = null, string note = "")
    {
        _employees = data.Employees;
        Title = title;
        Kind = kind;
        Year = year;
        Quarter = quarter;
        Jurisdiction = jurisdiction;
        Lines = lines;
        ShowsLines = showsLines;
        Note = note;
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

    /// <summary>Something on the worksheet worth checking before filing, or empty.</summary>
    public string Note { get; } = string.Empty;

    public bool HasNote => Note.Length > 0;

    public bool HasChanges => Changes.Count > 0;

    public bool ShowsFiledText => IsFiled && !HasChanges;

    /// <summary>A changed form can be marked filed again once the correction has gone in.</summary>
    public bool CanMarkFiled => !IsFiled || HasChanges;

    public IRelayCommand MarkFiledCommand { get; }

    private const string ScheduleAPrefix = "A ";
    private const string ScheduleBPrefix = "B ";
    private const string Form945APrefix = "945-A ";
    private const string WagesSuffix = " wages";
    private const string ProgramPrefix = "program:";
    private const string Box13Prefix = "13 ";
    private const string Box14bPrefix = "14b ";
    private const char EmployeeSeparator = '|';

    private readonly IReadOnlyList<Employee> _employees;

    private string NumberOf(UsFormLine line) => Kind switch
    {
        UsFormKind.Form941 or UsFormKind.Form944 => line.Line.Split(' ')[0],
        UsFormKind.Form940 => line.Line.StartsWith(ScheduleAPrefix, StringComparison.Ordinal) ? ScheduleAPrefix.Trim() : line.Line,
        _ => string.Empty,
    };

    private string LabelOf(UsFormLine line)
    {
        if (Kind == UsFormKind.Form941 && line.Line.StartsWith(ScheduleBPrefix, StringComparison.Ordinal))
        {
            return ScheduleBLabel(line.Line[ScheduleBPrefix.Length..]);
        }

        if (Kind == UsFormKind.Form944 && line.Line.StartsWith(Form945APrefix, StringComparison.Ordinal))
        {
            return Form945ALabel(line.Line[Form945APrefix.Length..]);
        }

        if (Kind == UsFormKind.Form940 && line.Line.StartsWith(ScheduleAPrefix, StringComparison.Ordinal))
        {
            var state = line.Line[ScheduleAPrefix.Length..];
            return state.EndsWith(WagesSuffix, StringComparison.Ordinal)
                ? "Schedule A: FUTA taxable wages paid in {0}".TranslateFormat(UsStates.Name(state[..^WagesSuffix.Length]))
                : "Schedule A: credit reduction for {0}".TranslateFormat(UsStates.Name(state));
        }

        if (Kind == UsFormKind.W2)
        {
            return "{0}, box {1}".TranslateFormat(line.Label, UsFormFigures.BoxOf(line));
        }

        if (Kind is UsFormKind.StateWithholding or UsFormKind.StateUnemployment)
        {
            if (line.Line.IndexOf(EmployeeSeparator) is var at and > 0)
            {
                return "{0}: {1}".TranslateFormat(EmployeeOf(line.Line[..at]), line.Label.Translate());
            }

            if (line.Line.StartsWith(ProgramPrefix, StringComparison.Ordinal))
            {
                return line.Line.EndsWith(" employee", StringComparison.Ordinal) ? "{0}: withheld from pay".TranslateFormat(line.Label)
                    : line.Line.EndsWith(" employer", StringComparison.Ordinal) ? "{0}: employer share".TranslateFormat(line.Label)
                    : "{0}: taxable wages".TranslateFormat(line.Label);
            }
        }

        if (Kind == UsFormKind.Local)
        {
            return line.Line.EndsWith(" tax", StringComparison.Ordinal) ? "{0} tax withheld".TranslateFormat(line.Label)
                : line.Line.EndsWith(" employer", StringComparison.Ordinal) ? "{0}: employer share".TranslateFormat(line.Label)
                : "{0} wages".TranslateFormat(line.Label);
        }

        return line.Label.Translate();
    }

    /// <summary>The employee's name and the last four digits of their SSN, as the pay stub shows them.</summary>
    private string EmployeeOf(string id)
    {
        var employee = _employees.FirstOrDefault(e => e.Id == id);
        var ssn = new string((employee?.Us?.Ssn ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        var name = employee?.Name ?? id;
        return ssn.Length >= 4 ? "{0}, SSN ending {1}".TranslateFormat(name, ssn[^4..]) : name;
    }

    /// <summary>A Schedule B line, keyed by its pay date, its month of the quarter, or "total".</summary>
    private string ScheduleBLabel(string key)
    {
        if (key == "total")
        {
            return "Schedule B: total liability for the quarter".Translate();
        }

        if (key.StartsWith("month ", StringComparison.Ordinal) && int.TryParse(key["month ".Length..], out var month))
        {
            var monthOfYear = ((Quarter ?? 1) - 1) * 3 + month;
            return "Schedule B: tax liability for {0}".TranslateFormat(CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(monthOfYear));
        }

        return DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? "Schedule B: tax liability for wages paid {0}".TranslateFormat(day.ToString("d MMMM yyyy"))
            : key;
    }

    /// <summary>A Form 945-A line, keyed by its pay date, its month of the year, or "total".</summary>
    private static string Form945ALabel(string key)
    {
        if (key == "total")
        {
            return "Form 945-A: total liability for the year".Translate();
        }

        if (key.StartsWith("month ", StringComparison.Ordinal) && int.TryParse(key["month ".Length..], out var month))
        {
            return "Form 945-A: tax liability for {0}".TranslateFormat(CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(month));
        }

        return DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? "Form 945-A: tax liability for wages paid {0}".TranslateFormat(day.ToString("d MMMM yyyy"))
            : key;
    }

    private string AmountOf(UsFormLine line, decimal amount) =>
        Kind is UsFormKind.Form941 or UsFormKind.StateWithholding && UsFormFigures.IsCount(line)
            ? amount.ToString("0")
            : Kind == UsFormKind.W2 && UsFormFigures.BoxOf(line).StartsWith(Box13Prefix, StringComparison.Ordinal)
                ? amount != 0m ? "Ticked".Translate() : "Not ticked".Translate()
                : Kind == UsFormKind.W2 && UsFormFigures.BoxOf(line).StartsWith(Box14bPrefix, StringComparison.Ordinal)
                    ? amount != 0m ? "Shown".Translate() : "Not shown".Translate()
                    : CurrencyService.Format(amount);
}

/// <summary>One state on the Quarterly tab, with its withholding return and unemployment wage report.</summary>
public sealed record UsStateSection(string Title, IReadOnlyList<UsFormBlock> Blocks);

/// <summary>The US year end window: W-2s, the quarterly 941, state and local figures, and the annual 944 and 940, rebuilt on every open.</summary>
public partial class UsYearEndModalViewModel(UsPayrollRateService? rates = null) : ViewModelBase
{
    private readonly UsPayrollRateService _rates = rates ?? UsPayrollRateService.Shared;

    private IReadOnlyList<UsW2> _w2s = [];

    /// <summary>The year's W-2s the SSA does not have yet, which are all the SSA file may hold.</summary>
    private IReadOnlyList<UsW2> _unsentW2s = [];

    /// <summary>The unsent W-2s whose employee has a valid SSN, which are what the next SSA file holds.</summary>
    private IReadOnlyList<UsW2> _sendableW2s = [];

    /// <summary>The year's corrections that change a figure the SSA holds, which go in the EFW2C file.</summary>
    private IReadOnlyList<UsW2Correction> _ssaCorrections = [];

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

    public ObservableCollection<UsW2cRow> W2Corrections { get; } = [];

    [ObservableProperty]
    private bool _hasW2Corrections;

    [ObservableProperty]
    private string _bsoUserId = string.Empty;

    [ObservableProperty]
    private string _ssaContactName = string.Empty;

    [ObservableProperty]
    private string _ssaContactPhone = string.Empty;

    [ObservableProperty]
    private string _ssaContactEmail = string.Empty;

    /// <summary>Why the SSA file cannot be made yet, or empty when it can.</summary>
    [ObservableProperty]
    private string _ssaFileProblem = string.Empty;

    /// <summary>Which W-2s the SSA file holds when the others were sent before, and who it leaves out for want of an SSN, or empty.</summary>
    [ObservableProperty]
    private string _ssaFileNote = string.Empty;

    /// <summary>The employees whose W-2 shows "Applied For" for want of a valid SSN, or empty.</summary>
    [ObservableProperty]
    private string _w2Problem = string.Empty;

    [ObservableProperty]
    private bool _canDownloadW2s;

    [ObservableProperty]
    private bool _canCreateSsaFile;

    /// <summary>Whether the W-2s were last filed by an SSA file that can be taken back because the SSA did not process it.</summary>
    [ObservableProperty]
    private bool _canTakeBackSsaFile;

    /// <summary>Why the SSA correction file cannot be made yet, or empty when it can.</summary>
    [ObservableProperty]
    private string _ssaCorrectionProblem = string.Empty;

    [ObservableProperty]
    private bool _canCreateSsaCorrectionFile;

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

    partial void OnBsoUserIdChanged(string value) => UpdateSsaProblems();

    partial void OnSsaContactNameChanged(string value) => UpdateSsaProblems();

    partial void OnSsaContactPhoneChanged(string value) => UpdateSsaProblems();

    partial void OnSsaContactEmailChanged(string value) => UpdateSsaProblems();

    public void Open()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            return;
        }

        StatusMessage = string.Empty;
        SelectedTabIndex = 0;

        _refilling = true;
        var company = data.Settings.Company;
        BsoUserId = company.UsPayroll?.BsoUserId ?? string.Empty;
        SsaContactName = company.PayrollContactName ?? string.Empty;
        SsaContactPhone = company.PayrollContactPhone ?? company.Phone ?? string.Empty;
        SsaContactEmail = company.PayrollContactEmail ?? company.Email ?? string.Empty;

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
        W2Corrections.Clear();
        StateSections.Clear();
        LocalBlocks.Clear();
        StateYearBlocks.Clear();

        if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year)
        {
            _w2s = [];
            _unsentW2s = [];
            _sendableW2s = [];
            _ssaCorrections = [];
            HasW2s = false;
            HasW2Corrections = false;
            UpdateSsaProblems();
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
                // Each state's W-2 box counts the same wages, so someone taxed by two states shows a line for each rather than a doubled total.
                string.Join("\n", w2.States.Where(s => s.Wages != 0m).Select(s => $"{s.State} {CurrencyService.Format(s.Wages)}"))));
        }

        HasW2s = _w2s.Count > 0;
        _unsentW2s = UsFormFigures.UnsentW2s(data, year, _rates);
        _sendableW2s = _unsentW2s.Where(w => Efw2Writer.IsValidSsn(w.Employee.Us?.Ssn)).ToList();
        W2Filing = Block(data, "W-2s and W-3".Translate(), UsFormKind.W2, year, null, null, UsFormFigures.W2Lines(_w2s), showsLines: false);

        var corrections = UsFormFigures.W2Corrections(data, year, _rates);
        foreach (var correction in corrections)
        {
            var boxes = W2cPdfRenderer.ChangedBoxes(correction).Select(b => b.Box).ToList();
            if (correction.SsnChanged)
            {
                boxes.Add("Social Security number".Translate());
            }

            if (correction.NameChanged)
            {
                boxes.Add("name".Translate());
            }

            W2Corrections.Add(new UsW2cRow(
                correction.Correct.Employee.Name,
                "Boxes changed: {0}".TranslateFormat(string.Join(", ", boxes)),
                new AsyncRelayCommand(() => CreateW2cAsync(correction)),
                new RelayCommand(() => MarkW2cSent(correction))));
        }

        HasW2Corrections = W2Corrections.Count > 0;
        _ssaCorrections = corrections.Where(Efw2cWriter.ChangesSsaFigures).ToList();
        UpdateSsaProblems();

        FilesForm944 = data.Settings.Company.UsPayroll?.FilesForm944 == true;
        if (FilesForm944)
        {
            var form944 = UsFormFigures.Form944(data, year, _rates);
            Form941 = null;
            Form944 = Block(data, "Form 944 worksheet".Translate(), UsFormKind.Form944, year, null, null, form944,
                note: Notes(FractionsOfCentsNote(data, year, null, form944, "6"), TipHeldBackNote(data, year, null)));
        }
        else
        {
            var form941 = UsFormFigures.Form941(data, year, quarter, _rates);
            Form941 = Block(data, "Form 941 worksheet".Translate(), UsFormKind.Form941, year, quarter, null, form941,
                note: Notes(FractionsOfCentsNote(data, year, quarter, form941, "7"), TipHeldBackNote(data, year, quarter)));
            Form944 = null;
        }

        var filed = data.UsFiledForms?.Where(f => f.Year == year && f.Jurisdiction is { Length: > 0 }).ToList() ?? [];

        // A state or collector that was filed stays listed after a void empties it, so the change shows.
        var states = UsFormFigures.States(data, year, _rates)
            .Union(filed.Where(f => f.Form is UsFormKind.StateWithholding or UsFormKind.StateUnemployment).Select(f => f.Jurisdiction!))
            .Order(StringComparer.Ordinal)
            .ToList();

        // The year's latest edition says which states tax income, and a state it lacks has no withholding return to show.
        var yearEnd = new DateTime(year, 12, 31);
        var edition = _rates.GetAll().Where(t => t.EffectiveFrom.Year == year).OrderByDescending(t => t.EffectiveFrom).FirstOrDefault();

        foreach (var state in states)
        {
            var hasIncomeTax = edition?.StateFor(state, yearEnd)?.HasIncomeTax == true;
            var blocks = new List<UsFormBlock>();
            if (hasIncomeTax)
            {
                blocks.Add(Block(data, "Withholding return".Translate(), UsFormKind.StateWithholding, year, quarter, state,
                    UsFormFigures.StateQuarter(data, state, year, quarter, UsFormKind.StateWithholding, _rates)));
            }

            blocks.Add(Block(data, "Unemployment wage report".Translate(), UsFormKind.StateUnemployment, year, quarter, state,
                UsFormFigures.StateQuarter(data, state, year, quarter, UsFormKind.StateUnemployment, _rates)));
            StateSections.Add(new UsStateSection(UsStates.Name(state), blocks));

            if (hasIncomeTax)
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
        IReadOnlyList<UsFormLine> lines, bool showsLines = true, string note = "") =>
        new(title, kind, year, quarter, jurisdiction, lines, showsLines, data, MarkFiled, _rates, note);

    /// <summary>A check note when the fractions-of-cents line is more than rounding explains, which usually means a mistyped amount.</summary>
    private string FractionsOfCentsNote(CompanyData data, int year, int? quarter, IReadOnlyList<UsFormLine> lines, string line) =>
        lines.FirstOrDefault(l => l.Line == line) is { } adjustment
        && UsFormFigures.FractionsOfCentsLookOff(data, year, quarter, adjustment.Amount, _rates)
            ? "Line {0} is more than rounding to the cent explains. Check the Social Security and Medicare withheld on pay runs and under Earlier this year.".TranslateFormat(line)
            : string.Empty;

    /// <summary>A note when uncollected tip tax is more than the return's tax, since the return cannot go below zero and the rest needs a correction.</summary>
    private string TipHeldBackNote(CompanyData data, int year, int? quarter)
    {
        var heldBack = UsFormFigures.TipAdjustmentHeldBack(data, year, quarter, _rates);
        if (heldBack <= 0m)
        {
            return string.Empty;
        }

        return quarter == null
            ? "This year's tax is less than the {0} of uncollected Social Security and Medicare on tips, so it is left off. Correct the return it belongs to with Form 944-X.".TranslateFormat(CurrencyService.Format(heldBack))
            : "This quarter's tax is less than the {0} of uncollected Social Security and Medicare on tips, so it is left off. Correct the earlier quarter with Form 941-X.".TranslateFormat(CurrencyService.Format(heldBack));
    }

    private static string Notes(params string[] notes) => string.Join(" ", notes.Where(n => n.Length > 0));

    private void MarkFiled(UsFormBlock block)
    {
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            return;
        }

        MarkFiled(data, block.Kind, block.Year, block.Quarter, block.Jurisdiction, block.Lines);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.UsFormMarkedFiled, block.Kind.ToString());
    }

    /// <summary>Keeps <paramref name="lines"/> as the form's filed figures, as one step the user can undo.</summary>
    private void MarkFiled(CompanyData data, UsFormKind kind, int year, int? quarter, string? jurisdiction, IReadOnlyList<UsFormLine> lines) =>
        RecordFiling(data, "Mark as filed".Translate(), () => UsFormFigures.MarkFiled(data, kind, year, quarter, jurisdiction, lines));

    /// <summary>Makes a change to the filed forms as one step the user can undo.</summary>
    private void RecordFiling(CompanyData data, string name, Action change)
    {
        var before = data.UsFiledForms?.ToList();
        var history = HistoryFields.UsCaptureFilings(data);
        change();
        var after = data.UsFiledForms?.ToList();
        App.CompanyManager?.MarkAsChanged();

        HistoryFields.Note(HistoryFields.UsFilingChanges(history, data));
        App.UndoRedoManager.RecordAction(new DelegateAction(name, () => Restore(data, before), () => Restore(data, after)));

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
        if (App.CompanyManager?.CompanyData is not { } data || !CanDownloadW2s || SelectedYear is not { } year)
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
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.W2sGenerated, "w2");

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

    /// <summary>Saves the EFW2 file of the year's W-2s for upload to the SSA, and marks the W-2s filed.</summary>
    [RelayCommand]
    private async Task CreateSsaFileAsync()
    {
        if (!CanCreateSsaFile || SelectedYear is not { } year)
        {
            return;
        }

        var path = await PickSaveFileAsync("Save the SSA file".Translate(), $"EFW2-{year}.txt", "txt", "Text file".Translate());
        if (path == null)
        {
            return;
        }

        try
        {
            WriteSsaFile(path);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Payroll.Efw2");
            StatusMessage = "Could not save the SSA file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    /// <summary>Saves the EFW2C file of the W-2s that changed since filing, and keeps their corrected figures as filed.</summary>
    [RelayCommand]
    private async Task CreateSsaCorrectionFileAsync()
    {
        if (!CanCreateSsaCorrectionFile || SelectedYear is not { } year)
        {
            return;
        }

        var path = await PickSaveFileAsync("Save the SSA correction file".Translate(), $"EFW2C-{year}.txt", "txt", "Text file".Translate());
        if (path == null)
        {
            return;
        }

        try
        {
            WriteSsaCorrectionFile(path);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Payroll.Efw2c");
            StatusMessage = "Could not save the SSA correction file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    internal void WriteSsaFile(string path)
    {
        if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year || !CanCreateSsaFile)
        {
            return;
        }

        var sent = _sendableW2s;
        var late = UsFormFigures.FindFiled(data, UsFormKind.W2, year, null, null) != null;
        var bytes = Efw2Writer.Write(data, year, KeepSubmitter(data), _rates);
        File.WriteAllBytes(path, bytes);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.Efw2FileGenerated, "efw2");

        RecordFiling(data, "Mark as filed".Translate(), () => UsFormFigures.MarkSentToSsa(data, year, sent));
        StatusMessage = late
            ? "Saved the SSA file with the W-2s for {0}, which were not sent before. Upload it through Business Services Online.".TranslateFormat(Names(sent.Select(w => w.Employee)))
            : "Saved the SSA file. Upload it through Business Services Online.".Translate();
    }

    /// <summary>Asks before taking back the last SSA file, since sending its wages again when the SSA did process it reports them twice.</summary>
    [RelayCommand]
    private async Task TakeBackSsaFileAsync()
    {
        if (!CanTakeBackSsaFile || App.ConfirmationDialog == null)
        {
            return;
        }

        var answer = await App.ConfirmationDialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = "The SSA did not process this file".Translate(),
            Message = "The next SSA file will send the wages in this one again. Only do this if the SSA rejected this file or did not process it, or the wages will be reported twice."
                .Translate(),
            PrimaryButtonText = "Mark as not sent".Translate(),
            CancelButtonText = "Cancel".Translate(),
            IsPrimaryDestructive = true,
        });

        if (answer == ConfirmationResult.Primary)
        {
            TakeBackSsaFile();
        }
    }

    /// <summary>Takes back the last SSA file after the SSA did not process it, so the same W-2s can be sent again whole.</summary>
    internal void TakeBackSsaFile()
    {
        if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year || !CanTakeBackSsaFile)
        {
            return;
        }

        RecordFiling(data, "The SSA did not process this file".Translate(), () => UsFormFigures.TakeBackSsaFile(data, year));
        StatusMessage = "The W-2s in that file count as not sent. Fix what the SSA asked about, then create the SSA file again.".Translate();
    }

    internal void WriteSsaCorrectionFile(string path)
    {
        if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year || !CanCreateSsaCorrectionFile)
        {
            return;
        }

        var corrections = _ssaCorrections;
        var bytes = Efw2cWriter.Write(data, year, KeepSubmitter(data), _rates);
        File.WriteAllBytes(path, bytes);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.Efw2FileGenerated, "efw2c");

        // The corrected figures, SSNs and names become the ones reported, so a later change is corrected from them.
        RecordFiling(data, "Mark as filed".Translate(), () => UsFormFigures.MarkCorrectionsSent(data, year, corrections));
        StatusMessage = "Saved the SSA correction file. Upload it through Business Services Online.".Translate();
    }

    /// <summary>Takes one W-2c off the list once it was sent on paper or only to the state, so its figures, SSN and name count as reported.</summary>
    private void MarkW2cSent(UsW2Correction correction)
    {
        if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year)
        {
            return;
        }

        var name = correction.Correct.Employee.Name;
        RecordFiling(data, "Mark as sent".Translate(), () => UsFormFigures.MarkCorrectionsSent(data, year, [correction]));
        StatusMessage = "Marked the W-2c for {0} as sent.".TranslateFormat(name);
    }

    /// <summary>Saves one employee's W-2c copies as a PDF.</summary>
    private async Task CreateW2cAsync(UsW2Correction correction)
    {
        if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year)
        {
            return;
        }

        var name = correction.Correct.Employee.Name;
        var fileName = string.Concat($"W-2c-{year}-{name}.pdf".Split(Path.GetInvalidFileNameChars()));
        var path = await PickSaveFileAsync("Save the W-2c".Translate(), fileName, "pdf", "PDF");
        if (path == null)
        {
            return;
        }

        try
        {
            var bytes = await Task.Run(() => W2cPdfRenderer.Render(data, [correction]));
            await File.WriteAllBytesAsync(path, bytes);
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.W2sGenerated, "w2c");
            StatusMessage = "Saved the W-2c for {0}.".TranslateFormat(name);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Payroll.W2c");
            StatusMessage = "Could not save the W-2c: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    /// <summary>The submitter typed on the W-2s tab, kept with the company so it is typed only once.</summary>
    private Efw2Submitter KeepSubmitter(CompanyData data)
    {
        var company = data.Settings.Company;
        var userId = BsoUserId.Trim().ToUpperInvariant();
        var name = SsaContactName.Trim();
        var phone = SsaContactPhone.Trim();
        var email = SsaContactEmail.Trim();

        if (company.UsPayroll?.BsoUserId != userId || company.PayrollContactName != name
            || company.PayrollContactPhone != phone || company.PayrollContactEmail != email)
        {
            (company.UsPayroll ??= new UsPayrollSetup()).BsoUserId = userId;
            company.PayrollContactName = name;
            company.PayrollContactPhone = phone;
            company.PayrollContactEmail = email;
            App.CompanyManager?.MarkChangedWithoutUndo();
        }

        return new Efw2Submitter(userId, name, phone, email);
    }

    private void UpdateSsaProblems()
    {
        var data = App.CompanyManager?.CompanyData;
        var problem = data != null && SelectedYear is { } year ? SsaProblem(data, year) : string.Empty;
        var sentBefore = _unsentW2s.Count < _w2s.Count;

        W2Problem = AppliedForNote(_w2s.Select(w => w.Employee));
        CanDownloadW2s = HasW2s;

        var fileProblem = problem.Length > 0 ? problem : AddressProblem(_sendableW2s.Select(w => w.Employee));
        SsaFileProblem = fileProblem.Length > 0 || _unsentW2s.Count > 0 || !HasW2s ? fileProblem
            : HasW2Corrections ? "These W-2s were filed and have changed since. Send the changes as W-2c corrections below.".Translate()
            : "These W-2s are already in an SSA file. A later change to one goes in as a W-2c correction.".Translate();
        var heldBack = _unsentW2s.Except(_sendableW2s).Select(w => w.Employee).ToList();
        var notes = new List<string>();
        if (SsaFileProblem.Length == 0 && sentBefore && _sendableW2s.Count > 0)
        {
            notes.Add("Only the W-2s for {0} go in this file, since the SSA already has this year's other W-2s.".TranslateFormat(
                Names(_sendableW2s.Select(w => w.Employee))));

            // A W-2 given out before the SSA has it is corrected with a new copy marked CORRECTED (General Instructions for Forms W-2 and W-3, Corrections).
            notes.Add(_sendableW2s.Count == 1
                ? "If you gave {0} a W-2 showing “Applied For”, download their W-2 again, write “CORRECTED” on the new copies and give those to them."
                    .TranslateFormat(_sendableW2s[0].Employee.Name)
                : "If you gave any of them a W-2 showing “Applied For”, download their W-2s again, write “CORRECTED” on the new copies and give those to them."
                    .Translate());
        }

        if (SsaFileProblem.Length == 0 && heldBack.Count > 0)
        {
            notes.Add(heldBack.Count == 1
                ? "The SSA file leaves out {0} until a valid Social Security number is added in their employee details; their W-2 goes in a later SSA file.".TranslateFormat(heldBack[0].Name)
                : "The SSA file leaves out {0} until valid Social Security numbers are added in their employee details; their W-2s go in a later SSA file.".TranslateFormat(Names(heldBack)));
        }

        SsaFileNote = string.Join(" ", notes);
        SsaCorrectionProblem = problem.Length > 0 ? problem
            : HasW2Corrections && _ssaCorrections.Count == 0
                ? "Only state or local figures changed, so the SSA needs no correction file. Give each employee their W-2c and send it to the state or locality.".Translate()
                : SsnProblem(_ssaCorrections.Select(c => c.Correct.Employee)) is { Length: > 0 } ssn ? ssn
                : AddressProblem(_ssaCorrections.Select(c => c.Correct.Employee));

        CanCreateSsaFile = _sendableW2s.Count > 0 && SsaFileProblem.Length == 0;
        CanTakeBackSsaFile = data != null && SelectedYear is { } shown && UsFormFigures.CanTakeBackSsaFile(data, shown);
        CanCreateSsaCorrectionFile = _ssaCorrections.Count > 0 && SsaCorrectionProblem.Length == 0;
    }

    /// <summary>Names the employees without a valid SSN and says where to add it, or empty when every one has one.</summary>
    private static string SsnProblem(IEnumerable<Employee> employees)
    {
        var missing = employees.Where(e => !Efw2Writer.IsValidSsn(e.Us?.Ssn)).ToList();
        return missing.Count switch
        {
            0 => string.Empty,
            1 => "{0} has no valid Social Security number. Add it in their employee details, then try again.".TranslateFormat(missing[0].Name),
            _ => "{0} have no valid Social Security numbers. Add them in their employee details, then try again.".TranslateFormat(Names(missing)),
        };
    }

    /// <summary>Names the first employee whose home address the SSA would reject and says what to fix, or empty when every address will do.</summary>
    private static string AddressProblem(IEnumerable<Employee> employees)
    {
        foreach (var employee in employees)
        {
            var address = employee.Address;
            switch (Efw2Input.AddressProblem(address.Street, address.City, address.State, address.ZipCode, address.Country))
            {
                case Efw2AddressProblem.State:
                    return "{0}'s home address needs a US state, such as OH or Ohio. Fix it in their employee details, then try again.".TranslateFormat(employee.Name);
                case Efw2AddressProblem.Zip:
                    return "{0}'s home address needs a ZIP code of five digits, or five and four. Fix it in their employee details, then try again.".TranslateFormat(employee.Name);
                case Efw2AddressProblem.Country:
                    return "{0}'s home country isn't one the SSA lists. Pick it from the list in their employee details, then try again.".TranslateFormat(employee.Name);
            }
        }

        return string.Empty;
    }

    /// <summary>Names the employees whose W-2 shows "Applied For" in box a for want of a valid SSN, or empty when every one has one.</summary>
    private static string AppliedForNote(IEnumerable<Employee> employees)
    {
        var waiting = employees.Where(e => !Efw2Writer.IsValidSsn(e.Us?.Ssn)).ToList();
        return waiting.Count switch
        {
            0 => string.Empty,
            1 => "{0} has no valid Social Security number yet, so their W-2 shows “Applied For” in box a.".TranslateFormat(waiting[0].Name),
            _ => "{0} have no valid Social Security numbers yet, so their W-2s show “Applied For” in box a.".TranslateFormat(Names(waiting)),
        };
    }

    private static string Names(IEnumerable<Employee> employees) => string.Join(", ", employees.Select(e => e.Name));

    /// <summary>What the SSA's files need that is still missing, checked here so the writers' own checks never fail on the user.</summary>
    private string SsaProblem(CompanyData data, int year)
    {
        static int Digits(string? value) => (value ?? string.Empty).Count(char.IsAsciiDigit);

        if (!Efw2Writer.Supports(year))
        {
            return "The SSA has not published its file format for {0} yet. The file can be made once it does.".TranslateFormat(year);
        }

        var company = data.Settings.Company;
        if (Digits(company.Ein) != 9)
        {
            return "Add the company's nine-digit EIN in US payroll setup first.".Translate();
        }

        if (!Efw2Input.IsValidEin(company.Ein))
        {
            return "The company's EIN starts with {0}, which the IRS never gives out. Check it against the IRS letter and fix it in US payroll setup.".TranslateFormat(Efw2Input.EinPrefix(company.Ein));
        }

        if (string.IsNullOrWhiteSpace(company.Address) || string.IsNullOrWhiteSpace(company.City))
        {
            return "Add the company's street address and city first.".Translate();
        }

        switch (Efw2Input.AddressProblem(company.Address, company.City, company.ProvinceState, company.PostalCode, company.Country, required: true))
        {
            case Efw2AddressProblem.State:
                return "The company's address needs a US state, such as OH or Ohio. Fix it in company settings first.".Translate();
            case Efw2AddressProblem.Zip:
                return "The company's ZIP code needs five digits, or five and four. Fix it in company settings first.".Translate();
            case Efw2AddressProblem.Country:
                return "The company's country isn't one the SSA lists. Pick it from the list in company settings first.".Translate();
        }

        if (BsoUserId.Trim().Length != 8)
        {
            return "Enter the eight-character BSO user ID of the person who uploads the file.".Translate();
        }

        if (string.IsNullOrWhiteSpace(SsaContactName) || !Efw2Input.IsValidPhone(SsaContactPhone) || !Efw2Input.IsValidEmail(SsaContactEmail))
        {
            return "Enter who the SSA should contact about the file: a name, a phone number with area code, and an email address.".Translate();
        }

        return string.Empty;
    }

    private static async Task<string?> PickSaveFileAsync(string title, string fileName, string extension, string typeName)
    {
        var topLevel = App.DesktopMainWindow;

        if (topLevel?.StorageProvider == null)
        {
            return null;
        }

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = fileName,
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = [$"*.{extension}"] }],
        });

        return file?.Path.LocalPath;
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
