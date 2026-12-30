using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Yearly tab: each employee's salary and tax statement, and each state's Professional Tax and Labour Welfare Fund returns.</summary>
public partial class IndiaPayrollFilingsModalViewModel
{
    private (IndiaPayrollReturnKind Kind, string Key, string Label)? _filingReturn;
    private Func<IReadOnlyList<IndiaWorksheet>>? _worksheetSource;
    private string _worksheetFileName = string.Empty;

    public ObservableCollection<IndiaYearlyFilingRow> YearlyFilings { get; } = [];

    private void FillYearly(CompanyData data, int year)
    {
        YearlyFilings.Clear();
        if (_rates.GetForDate(new DateTime(year, 4, 1)) is not { } table)
            return;

        var start = new DateTime(year, 4, 1);
        int people = IndiaSalaryTdsReturns.LinesIn(data, start, start.AddYears(1).AddDays(-1)).Select(p => p.Line.EmployeeId).Distinct().Count();
        if (people > 0)
        {
            bool final = IndiaSalaryStatements.MarchPaid(data, year);
            YearlyFilings.Add(new IndiaYearlyFilingRow(() => ViewStatements(year), null, null)
            {
                Title = "Salary and tax statements (Form 130 Part C)".Translate(),
                Detail = final
                    ? "{0} employees · give them by {1}".TranslateFormat(people, DocumentDate(IndiaSalaryStatements.Due(year)))
                    : "Ready after March's pay run".Translate(),
                Note = "Parts A and B come from TRACES after you file the January–March return. Download them there and give each employee all three parts by {0}."
                    .TranslateFormat(DocumentDate(IndiaSalaryStatements.Due(year))),
                Status = final ? "Ready".Translate() : "Open".Translate(),
                Tone = final ? IndiaTone.Info : IndiaTone.Neutral,
            });
        }

        foreach (IndiaStateReturn ret in IndiaStateReturns.For(data, table, year, Today))
        {
            if (ret.Current is not { } current)
                continue;

            bool ended = current.HasEnded(Today);
            bool late = current.IsLate(Today) && ended;
            string period = IndiaStateReturns.Period(current, LanguageServiceTranslationProvider.Instance);
            var notes = ret.Periods.Where(p => p != current).Select(p => p.Filed is { } done
                    ? "{0} · filed {1}".TranslateFormat(IndiaStateReturns.Period(p, LanguageServiceTranslationProvider.Instance), DocumentDate(done.FiledOn))
                    : "{0} · due {1}".TranslateFormat(IndiaStateReturns.Period(p, LanguageServiceTranslationProvider.Instance), DocumentDate(p.Due)))
                .ToList();
            if (ret.BusinessTax is { } own)
                notes.Add("The business's own {0}: {1}, due {2}.".TranslateFormat(own.Name, Rupees(own.Amount), DocumentDate(own.Due)));
            if (!ret.DueChecked)
                notes.Add("Check the due date with the state: nobody has confirmed it on an official page yet.".Translate());

            IndiaStateReturn kept = ret;
            IndiaStateReturnPeriod shown = current;
            string title = IndiaStateReturns.Title(ret, LanguageServiceTranslationProvider.Instance);
            YearlyFilings.Add(new IndiaYearlyFilingRow(
                () => ViewReturn(kept, shown, title),
                () => StartReturnFiled(kept.Kind, shown.Key, $"{title}, {period}"),
                () => UnmarkReturnFiled(kept.Kind, shown.Key, $"{title}, {period}"))
            {
                Title = title,
                Detail = current.Filed is { } filed
                    ? "{0} · {1} · filed {2}".TranslateFormat(period, Rupees(current.Total), DocumentDate(filed.FiledOn))
                    : "{0} · due {1} · {2}".TranslateFormat(period, DocumentDate(current.Due), Rupees(current.Total)),
                Note = string.Join("\n", notes),
                Status = current.Filed != null ? "Filed".Translate()
                    : !ended ? "Open".Translate()
                    : late ? "Overdue".Translate()
                    : "Ready".Translate(),
                Tone = current.Filed != null ? IndiaTone.Good : !ended ? IndiaTone.Neutral : late ? IndiaTone.Danger : IndiaTone.Info,
                CanMarkFiled = ended && current.Filed == null,
                IsFiled = current.Filed != null,
            });
        }
    }

    #region Worksheets

    [ObservableProperty]
    private bool _isWorksheetOpen;

    [ObservableProperty]
    private string _worksheetTitle = string.Empty;

    public ObservableCollection<IndiaWorksheet> Worksheets { get; } = [];

    /// <summary>The Yearly tab's cards, hidden while a worksheet is open in their place.</summary>
    public bool ShowsYearlyFilings => IsFilingsYearlyTab && !IsWorksheetOpen;

    public bool ShowsWorksheet => IsFilingsYearlyTab && IsWorksheetOpen;

    partial void OnIsWorksheetOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsYearlyFilings));
        OnPropertyChanged(nameof(ShowsWorksheet));
    }

    private void ViewStatements(int year)
    {
        if (_company() is not { } data || _rates.GetForDate(new DateTime(year, 4, 1)) is not { } table)
            return;

        OpenWorksheet("Salary and tax statements (Form 130 Part C)".Translate(), $"Form 130 Part C {Core.Services.Tds.TdsStatementWriter.TaxYearLabel(year)}.pdf",
            () => IndiaSalaryStatements.For(data, table, year)
                .Select(s => IndiaSalaryStatements.Worksheet(data, s, LanguageServiceTranslationProvider.Instance))
                .ToList());
    }

    private void ViewReturn(IndiaStateReturn ret, IndiaStateReturnPeriod period, string title)
    {
        if (_company() is not { } data)
            return;

        string name = $"{ret.State} {ret.Form} {period.End:yyyy-MM}.pdf";
        OpenWorksheet(title, name, () => [IndiaStateReturns.Worksheet(data, ret, period, LanguageServiceTranslationProvider.Instance)]);
    }

    private void OpenWorksheet(string title, string fileName, Func<IReadOnlyList<IndiaWorksheet>> source)
    {
        _worksheetSource = source;
        _worksheetFileName = SafeFileName.Create(Path.GetFileNameWithoutExtension(fileName), "worksheet") + ".pdf";
        WorksheetTitle = title;
        Worksheets.Clear();
        foreach (IndiaWorksheet sheet in source())
            Worksheets.Add(sheet);
        StatusMessage = string.Empty;
        IsWorksheetOpen = true;
    }

    [RelayCommand]
    private void CloseWorksheet()
    {
        IsWorksheetOpen = false;
        Worksheets.Clear();
        _worksheetSource = null;
    }

    /// <summary>Saves what the open worksheet shows as a PDF, one page for each worksheet.</summary>
    [RelayCommand]
    private async Task DownloadWorksheetAsync()
    {
        StatusMessage = string.Empty;
        if (!_hasPremium())
        {
            App.OpenUpgradeModal("india-payroll-file");
            return;
        }
        if (_worksheetSource is not { } source)
            return;

        IReadOnlyList<IndiaWorksheet> sheets = Worksheets.ToList();
        await SaveAsync("Save the worksheet".Translate(), _worksheetFileName, "pdf", "PDF file".Translate(),
            () => IndiaWorksheetPdfRenderer.Render(sheets.Count > 0 ? sheets : source()), "Payroll.FilingWorksheet");
    }

    #endregion

    #region Marking returns filed

    [ObservableProperty]
    private bool _isMarkingReturnFiled;

    [ObservableProperty]
    private string _markingReturnTitle = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _returnFiledOn;

    [ObservableProperty]
    private string _returnReference = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReturnFilingError))]
    private string? _returnFilingError;

    public bool HasReturnFilingError => !string.IsNullOrEmpty(ReturnFilingError);

    private void StartReturnFiled(IndiaPayrollReturnKind kind, string key, string label)
    {
        _filingReturn = (kind, key, label);
        MarkingReturnTitle = "Mark {0} as filed".TranslateFormat(label);
        ReturnFiledOn = new DateTimeOffset(Today);
        ReturnReference = string.Empty;
        ReturnFilingError = null;
        IsMarkingReturnFiled = true;
    }

    [RelayCommand]
    private void SaveReturnFiled()
    {
        ReturnFilingError = null;
        if (_filingReturn is not { } filing)
            return;
        if (ReturnFiledOn is not { } filedOn)
            ReturnFilingError = "Choose the day you filed.".Translate();
        else if (filedOn.Date > Today)
            ReturnFilingError = "The day you filed can't be after today.".Translate();
        if (ReturnFilingError != null || ReturnFiledOn is not { } day)
            return;

        string reference = ReturnReference;
        Change("Mark {0} as filed".TranslateFormat(filing.Label), data => IndiaStateReturns.MarkFiled(data, filing.Kind, filing.Key, day.Date, reference));
        CancelReturnFiled();
    }

    [RelayCommand]
    private void CancelReturnFiled()
    {
        IsMarkingReturnFiled = false;
        _filingReturn = null;
        ReturnFilingError = null;
    }

    private void UnmarkReturnFiled(IndiaPayrollReturnKind kind, string key, string label) =>
        Change("Undo filing of {0}".TranslateFormat(label), data => IndiaStateReturns.UnmarkFiled(data, kind, key));

    #endregion
}

/// <summary>A yearly statement or state return on the Yearly tab, with what can be done with it.</summary>
public sealed partial class IndiaYearlyFilingRow(Action viewWorksheet, Action? markFiled, Action? unmarkFiled) : ObservableObject
{
    public required string Title { get; init; }

    public required string Detail { get; init; }

    public string Note { get; init; } = string.Empty;

    public bool HasNote => Note.Length > 0;

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    public bool CanMarkFiled { get; init; }

    public bool IsFiled { get; init; }

    [RelayCommand]
    private void ViewWorksheet() => viewWorksheet();

    [RelayCommand]
    private void MarkFiled() => markFiled?.Invoke();

    [RelayCommand]
    private void UnmarkFiled() => unmarkFiled?.Invoke();
}
