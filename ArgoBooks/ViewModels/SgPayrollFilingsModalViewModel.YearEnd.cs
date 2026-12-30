using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SgLeaving = ArgoBooks.Core.Services.Payroll.Sg.SgLeaving;

namespace ArgoBooks.ViewModels;

/// <summary>The Year end tab: the year's IR8A for every employee, IRAS's import file, the printed forms, Appendix 8A and marking the IR8A as submitted.</summary>
public partial class SgPayrollFilingsModalViewModel
{
    public ObservableCollection<SgIr8aTableRow> Ir8aRows { get; } = [];

    public ObservableCollection<string> Ir8aProblems { get; } = [];

    public bool HasIr8aProblems => Ir8aProblems.Count > 0;

    /// <summary>The IR8A's year, due date and whether it goes through the Auto-Inclusion Scheme.</summary>
    [ObservableProperty]
    private string _ir8aHeading = string.Empty;

    [ObservableProperty]
    private string _ir8aTotals = string.Empty;

    /// <summary>Who is left out because an IR21 reports the year, and any CPF paid on too much of a bonus.</summary>
    public ObservableCollection<string> Ir8aNotes { get; } = [];

    public bool HasIr8aNotes => Ir8aNotes.Count > 0;

    [ObservableProperty]
    private string _ir8aHowToSubmit = string.Empty;

    [ObservableProperty]
    private string _ir8aSubmittedText = string.Empty;

    [ObservableProperty]
    private bool _isIr8aSubmitted;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateImportFileCommand), nameof(PrintIr8aFormsCommand))]
    private bool _canCreateImportFile;

    public bool ShowsYearEnd => IsYearEndTab && !IsBenefitsOpen;

    private void FillYearEnd(CompanyData data, int year)
    {
        Ir8aRows.Clear();
        Ir8aProblems.Clear();
        Ir8aNotes.Clear();
        SgPayrollSetup setup = data.Settings.Company.SgPayroll ?? new SgPayrollSetup();
        SgPayrollRateTable? table = _rates.GetForDate(new DateTime(year, 12, 1));
        if (table == null)
        {
            Ir8aHeading = "The Singapore payroll rates don't cover {0}.".TranslateFormat(year);
            Ir8aTotals = string.Empty;
            Ir8aHowToSubmit = string.Empty;
            CanCreateImportFile = false;
            FinishYearEnd();
            return;
        }

        string due = LongDate(SgDueDays.Ir8aDue(table.Ir8a, year));
        Ir8aHeading = setup.AisRegistered
            ? "IR8A for {0} · due {1} · Auto-Inclusion Scheme".TranslateFormat(year, due)
            : "IR8A for {0} · due {1}".TranslateFormat(year, due);
        Ir8aHowToSubmit = setup.AisRegistered
            ? "On myTax Portal, open Submit Employment Income Records, choose Import file, upload the file, check the totals the portal shows, and submit. Keep a copy of the file.".Translate()
            : "Give each employee their IR8A by {0}.".TranslateFormat(SgDueDays.Ir8aDue(table.Ir8a, year).ToString("d MMMM", CultureInfo.InvariantCulture));

        IReadOnlyList<SgIr8aFigures> figures = SgIr8a.For(data, year);
        foreach (SgIr8aFigures row in figures)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == row.EmployeeId);
            if (row.OnIr21)
            {
                Ir8aNotes.Add("{0} is left out: the IR21 already reports their pay for {1}.".TranslateFormat(row.Name, year));
                continue;
            }

            SgIr8aFigures r = row.Rounded();
            Ir8aRows.Add(new SgIr8aTableRow(r.Name, SgIds.Mask(r.IdNumber), Whole(r.Salary), Whole(r.Bonus),
                Whole(r.TotalPay - r.Salary - r.Bonus - r.DirectorFees), Whole(r.EmployeeCpf), Whole(r.Donations), Whole(r.MosqueBuildingFund),
                employee == null ? string.Empty : LeavingNote(employee, year)));
        }

        foreach (string note in ExcessNotes(data, year))
            Ir8aNotes.Add(note);

        (decimal pay, decimal notTaxable) = PayInYear(data, year);
        decimal inBoxes = figures.Sum(f => f.Salary + f.Bonus + f.DirectorFees + f.Allowances + f.Commission + f.LumpSum + f.LossOfOffice + f.Pension);
        Ir8aTotals = "Pay in {0}: {1} · in IR8A boxes: {2} · not taxable: {3}".TranslateFormat(year, Dollars(pay), Dollars(inBoxes), Dollars(notTaxable));

        foreach (SgIr8aProblem problem in SgIr8a.Problems(data, year))
            Ir8aProblems.Add(ProblemText(data, problem));

        CanCreateImportFile = Ir8aProblems.Count == 0 && Ir8aRows.Count > 0;
        FinishYearEnd();
    }

    private void FinishYearEnd()
    {
        PayrollFiledReturn? submitted = Ir8aReturn(Data, Year);
        IsIr8aSubmitted = submitted != null;
        Ir8aSubmittedText = submitted == null ? string.Empty : "Submitted {0}".TranslateFormat(ShortDate(submitted.FiledOn));
        OnPropertyChanged(nameof(HasIr8aProblems));
        OnPropertyChanged(nameof(HasIr8aNotes));
        FillBenefits();
    }

    private static PayrollFiledReturn? Ir8aReturn(CompanyData? data, int year) =>
        data?.SgPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == SgFilingKinds.Ir8a && r.Key == year.ToString(CultureInfo.InvariantCulture));

    // Someone leaving after the year whose IR21 isn't filed yet still goes in the IR8A, unless the IR21 that reports the year is filed first.
    private static string LeavingNote(Employee employee, int year)
    {
        if (employee.Sg is not { Leaving: { } leaving } sg || !SgLeaving.NeedsIr21(sg) || leaving.LastDay.Year <= year)
            return string.Empty;

        string last = leaving.LastDay.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return sg.Sex == SgSex.Male
            ? "Leaving {0}. If his IR21 is filed before you submit this, put {1} on the IR21 and Argo Books leaves him out here.".TranslateFormat(last, year)
            : "Leaving {0}. If her IR21 is filed before you submit this, put {1} on the IR21 and Argo Books leaves her out here.".TranslateFormat(last, year);
    }

    private static IEnumerable<string> ExcessNotes(CompanyData data, int year) =>
        data.PayRuns
            .Where(SgPayrollService.Stands)
            .SelectMany(r => r.Lines.Where(l => l.Sg is { ExcessCpf: > 0m } && SgRemittances.WageMonthOf(r, l).Year == year))
            .GroupBy(l => l.EmployeeId)
            .Select(g => "Too much CPF on {0}'s bonus: {1}. Claim it back from CPF Board.".TranslateFormat(
                data.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? g.First().EmployeeName, Dollars(g.Sum(l => l.Sg!.ExcessCpf))));

    /// <summary>Gross pay from every pay run and earlier month of the year, and the part of it that isn't taxable.</summary>
    private static (decimal Pay, decimal NotTaxable) PayInYear(CompanyData data, int year)
    {
        decimal pay = 0m, notTaxable = 0m;
        foreach (Employee employee in data.Employees.Where(e => e.Sg != null))
        {
            List<(PayRunLine Line, DateTime Month)> lines = [.. data.PayRuns
                .Where(SgPayrollService.Stands)
                .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.Sg != null).Select(l => (l, SgRemittances.WageMonthOf(r, l))))
                .Where(p => p.Item2.Year == year)];
            pay += lines.Sum(p => p.Line.GrossPay);
            notTaxable += lines.Sum(p => p.Line.Sg!.Earnings.Where(e => e.Ir8aBox == SgIr8aBox.NotTaxable).Sum(e => e.Amount));

            // A month typed in and also run counts once, from its pay run, as the IR8A counts it.
            HashSet<int> run = [.. lines.Select(p => p.Month.Month)];
            pay += employee.Sg!.EarlierMonths.Where(m => m.Month.Year == year && !run.Contains(m.Month.Month)).Sum(m => m.Ow + m.Aw);
        }

        return (pay, notTaxable);
    }

    private static string ProblemText(CompanyData data, SgIr8aProblem problem)
    {
        string name = data.Employees.FirstOrDefault(e => e.Id == problem.EmployeeId)?.Name ?? string.Empty;
        return problem.Kind switch
        {
            SgIr8a.NoDateOfBirth => "{0} has no date of birth. Add it in their employee details.".TranslateFormat(name),
            SgIr8a.NoIr8aBox when name.Length == 0 => "A pay item has no IR8A box. Choose one in Pay items.".Translate(),
            SgIr8a.NoIr8aBox => "{0} was paid an item with no IR8A box. Choose one in Pay items.".TranslateFormat(name),
            SgIr8a.DuplicateId => "{0} has the same ID number as another employee.".TranslateFormat(name),
            _ => "{0}'s address needs a 6-digit postal code.".TranslateFormat(name),
        };
    }

    #region Files

    /// <summary>IRAS's import template filled with the year's IR8A, split into files of the edition's size; null with the message to show when the template can't be had.</summary>
    internal async Task<(IReadOnlyList<(string Name, byte[] Bytes)>? Files, string? Message)> BuildImportFilesAsync()
    {
        int year = Year;
        if (Data is not { } data || _rates.GetForDate(new DateTime(year, 12, 1)) is not { } table)
            return (null, null);

        string unavailable = "IRAS has changed its import file. Argo Books will be updated for it soon; until then, type the figures in on myTax Portal from the printed IR8A forms."
            .Translate();
        try
        {
            byte[]? template = await SgIr8aTemplate.GetAsync(table.Ir8a, _rates.CacheDirectory, _templateHandler);
            if (template == null)
                return (null, unavailable);
            if (SgIr8aTemplate.LayoutProblem(template, table.Ir8a) is { } problem)
            {
                App.ErrorLogger?.LogError($"IR8A import template layout changed: {problem}", Core.Models.Telemetry.ErrorCategory.Export, "Payroll.SgIr8aTemplate");
                return (null, unavailable);
            }

            IReadOnlyList<byte[]> parts = SgIr8aTemplate.Fill(template, SgIr8a.For(data, year), table.Ir8a, SgIr8a.Benefits(data, year));
            List<(string, byte[])> files = [.. parts.Select((bytes, i) => (parts.Count == 1
                ? $"IR8A {year}.xlsx"
                : "IR8A {0} part {1} of {2}".TranslateFormat(year, i + 1, parts.Count) + ".xlsx", bytes))];
            return (files, null);
        }
        catch (SgPayrollNotSupportedException ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Payroll.SgIr8aTemplate");
            return (null, unavailable);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCreateImportFile))]
    private async Task CreateImportFileAsync()
    {
        StatusMessage = string.Empty;
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return;
        }

        (IReadOnlyList<(string Name, byte[] Bytes)>? files, string? message) = await BuildImportFilesAsync();
        StatusMessage = files == null ? message ?? string.Empty : await SgPayrollFiles.SaveIr8aAsync(files) ?? string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanCreateImportFile))]
    private async Task PrintIr8aFormsAsync()
    {
        StatusMessage = string.Empty;
        if (Data is not { } data)
            return;
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return;
        }

        int year = Year;
        DateTime declaredOn = Today;
        List<SgIr8aFigures> rows = [.. SgIr8a.For(data, year).Where(r => !r.OnIr21)];
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the IR8A forms".Translate(), "IR8A forms {0}.pdf".TranslateFormat(year),
            () => SgIr8aPdfRenderer.Render(data, rows, year, LanguageServiceTranslationProvider.Instance, declaredOn), "Payroll.SgIr8aForms") ?? string.Empty;
    }

    #endregion

    #region Marking the IR8A submitted

    [ObservableProperty]
    private bool _isMarkingIr8aSubmitted;

    [ObservableProperty]
    private DateTimeOffset? _ir8aSubmittedOn;

    [ObservableProperty]
    private string _ir8aReference = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIr8aSubmittedError))]
    private string? _ir8aSubmittedError;

    public bool HasIr8aSubmittedError => !string.IsNullOrEmpty(Ir8aSubmittedError);

    [RelayCommand]
    private void StartIr8aSubmitted()
    {
        Ir8aSubmittedOn = new DateTimeOffset(Today);
        Ir8aReference = string.Empty;
        Ir8aSubmittedError = null;
        IsMarkingIr8aSubmitted = true;
    }

    [RelayCommand]
    private void SaveIr8aSubmitted()
    {
        Ir8aSubmittedError = null;
        int year = Year;
        if (Ir8aSubmittedOn is not { } submittedOn)
            Ir8aSubmittedError = "Choose the day you submitted.".Translate();
        else if (submittedOn.Date > Today)
            Ir8aSubmittedError = "The day you submitted can't be after today.".Translate();
        else if (Ir8aReturn(Data, year) != null)
            Ir8aSubmittedError = "The IR8A for {0} is already marked as submitted.".TranslateFormat(year);
        if (Ir8aSubmittedError != null || Ir8aSubmittedOn is not { } day)
            return;

        string? reference = string.IsNullOrWhiteSpace(Ir8aReference) ? null : Ir8aReference.Trim();
        Change("Mark the IR8A for {0} as submitted".TranslateFormat(year), d => (d.SgPayrollFilings ??= new SgPayrollFilingRecords()).Returns.Add(new PayrollFiledReturn
        {
            Kind = SgFilingKinds.Ir8a,
            Key = year.ToString(CultureInfo.InvariantCulture),
            FiledOn = day.Date,
            Reference = reference,
        }));
        CancelIr8aSubmitted();
    }

    [RelayCommand]
    private void UnmarkIr8aSubmitted()
    {
        int year = Year;
        Change("Undo the IR8A submission for {0}".TranslateFormat(year), d =>
        {
            if (Ir8aReturn(d, year) is { } submitted)
                d.SgPayrollFilings!.Returns.Remove(submitted);
        });
    }

    [RelayCommand]
    private void CancelIr8aSubmitted()
    {
        IsMarkingIr8aSubmitted = false;
        Ir8aSubmittedError = null;
    }

    #endregion

    #region Appendix 8A

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsYearEnd), nameof(ShowsBenefits))]
    private bool _isBenefitsOpen;

    public bool ShowsBenefits => IsYearEndTab && IsBenefitsOpen;

    public ObservableCollection<SgBenefitsPersonRow> BenefitsPeople { get; } = [];

    public bool HasNoBenefits => BenefitsPeople.All(p => !p.HasBenefits);

    [ObservableProperty]
    private string _benefitsTitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingBenefits))]
    private SgBenefitsEditor? _benefitsEditor;

    public bool IsEditingBenefits => BenefitsEditor != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBenefitsError))]
    private string? _benefitsError;

    public bool HasBenefitsError => !string.IsNullOrEmpty(BenefitsError);

    [RelayCommand]
    private void OpenBenefits()
    {
        StatusMessage = string.Empty;
        BenefitsEditor = null;
        BenefitsError = null;
        IsBenefitsOpen = true;
        FillBenefits();
    }

    [RelayCommand]
    private void CloseBenefits()
    {
        IsBenefitsOpen = false;
        BenefitsEditor = null;
        BenefitsError = null;
    }

    private void FillBenefits()
    {
        BenefitsPeople.Clear();
        int year = Year;
        BenefitsTitle = "Appendix 8A for {0}: benefits in kind".TranslateFormat(year);
        if (Data is { } data)
        {
            foreach (SgIr8aFigures row in SgIr8a.For(data, year))
            {
                if (data.Employees.FirstOrDefault(e => e.Id == row.EmployeeId) is not { Sg: { } sg } employee)
                    continue;
                decimal total = sg.Benefits.FirstOrDefault(b => b.Year == year)?.Total ?? 0m;
                string id = employee.Id;
                BenefitsPeople.Add(new SgBenefitsPersonRow(id, employee.Name, total == 0m ? string.Empty : Amount(total), total != 0m, () => EditBenefits(id)));
            }
        }

        OnPropertyChanged(nameof(HasNoBenefits));
    }

    private void EditBenefits(string employeeId)
    {
        if (Data?.Employees.FirstOrDefault(e => e.Id == employeeId) is not { Sg: { } sg } employee)
            return;
        BenefitsError = null;
        BenefitsEditor = SgBenefitsEditor.From(employee, sg.Benefits.FirstOrDefault(b => b.Year == Year));
    }

    [RelayCommand]
    private void CancelBenefits()
    {
        BenefitsEditor = null;
        BenefitsError = null;
    }

    /// <summary>Saves the open employee's benefits for the year as one undo step; benefits of nothing remove the year's entry.</summary>
    [RelayCommand]
    private void SaveBenefits()
    {
        if (BenefitsEditor is not { } editor || Data?.Employees.FirstOrDefault(e => e.Id == editor.EmployeeId) is not { Sg: { } sg } employee)
            return;

        int year = Year;
        if (!editor.TryBuild(year, out SgYearBenefits? benefits, out string error))
        {
            BenefitsError = error;
            return;
        }

        List<SgYearBenefits> before = Clone(sg.Benefits);
        sg.Benefits.RemoveAll(b => b.Year == year);
        if (benefits is { } entered && (entered.Total != 0m || entered.Accommodation.Count > 0))
            sg.Benefits.Add(entered);
        List<SgYearBenefits> after = Clone(sg.Benefits);

        // The employee window replaces an employee's Singapore details when it saves, so undo looks them up again.
        void Apply(List<SgYearBenefits> state)
        {
            if (employee.Sg is { } current)
                current.Benefits = Clone(state);
            Changed();
        }

        App.UndoRedoManager.RecordAction(new DelegateAction("Benefits in kind for {0}".TranslateFormat(employee.Name), () => Apply(before), () => Apply(after)));
        BenefitsEditor = null;
        BenefitsError = null;
        Changed();
    }

    [RelayCommand]
    private async Task PrintAppendix8aAsync()
    {
        StatusMessage = string.Empty;
        if (Data is not { } data)
            return;
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return;
        }

        int year = Year;
        DateTime declaredOn = Today;
        IReadOnlyDictionary<string, SgYearBenefits> benefits = SgIr8a.Benefits(data, year);
        List<(Employee, SgYearBenefits)> rows = [.. data.Employees.Where(e => benefits.ContainsKey(e.Id)).Select(e => (e, benefits[e.Id]))];
        if (rows.Count == 0)
        {
            StatusMessage = "No one has benefits in kind this year.".Translate();
            return;
        }

        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save Appendix 8A".Translate(), "Appendix 8A {0}.pdf".TranslateFormat(year),
            () => SgAppendix8aPdfRenderer.Render(data, rows, year, LanguageServiceTranslationProvider.Instance, declaredOn), "Payroll.SgAppendix8a") ?? string.Empty;
    }

    private static List<SgYearBenefits> Clone(List<SgYearBenefits> benefits) =>
        JsonSerializer.Deserialize<List<SgYearBenefits>>(JsonSerializer.Serialize(benefits)) ?? [];

    #endregion
}

/// <summary>One employee's row in the Year end tab's IR8A table, with the figures rounded as IRAS takes them and the ID masked.</summary>
public sealed record SgIr8aTableRow(string Name, string Id, string Salary, string Bonus, string Other, string EmployeeCpf, string Donations, string MosqueBuildingFund,
    string Note)
{
    public bool HasNote => Note.Length > 0;
}
