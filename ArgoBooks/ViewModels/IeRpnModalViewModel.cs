using System.Collections.ObjectModel;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One employee's row in the RPN table, the PPSN masked.</summary>
public sealed record IeRpnTableRow(string EmployeeId, string Employee, string Ppsn, string Rpn, string Basis, string? Credits, string? CutOff, string? Usc, string? Lpt, string Change);

/// <summary>A card for an employee on emergency tax, saying why and what they do about it.</summary>
public sealed record IeRpnWarning(string Title, string Text);

/// <summary>Revenue Payroll Notifications (IE6): the request files, the upload in ROS, and what the import brought back.</summary>
public partial class IeRpnModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly IeFilingServices _services;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    /// <param name="hasPayroll">Whether the payroll plan is held; the app's own check unless a test gives one.</param>
    /// <param name="files">The save and open dialogs; the app's own unless a test gives others.</param>
    /// <param name="now">Now in Irish time, which the files and imports carry.</param>
    public IeRpnModalViewModel(DateTime? asOf = null, IePayrollRateService? rates = null, Func<bool>? hasPayroll = null, IIeFileDialogs? files = null,
        Func<DateTime>? now = null)
    {
        AsOf = asOf;
        _services = new IeFilingServices(rates, hasPayroll, files, now);
    }

    public DateTime? AsOf { get; set; }

    private DateTime Now => _services.Now(AsOf);

    private DateTime Today => (AsOf ?? Now).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Raised after an import changes employees' RPNs, so the pages and the pay run window refresh.</summary>
    public event EventHandler? RpnsImported;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>The tax year the request files ask for and the import expects.</summary>
    [ObservableProperty]
    private int _taxYear;

    [ObservableProperty]
    private string _existingLine = string.Empty;

    [ObservableProperty]
    private string _newLine = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadLookupCommand))]
    private bool _canDownloadLookup;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadNewCommand))]
    private bool _canDownloadNew;

    [ObservableProperty]
    private string _importedLine = string.Empty;

    /// <summary>The "Get RPNs from ROS" button, for when Argo Books connects to Revenue.</summary>
    public bool ShowsLiveButton => IeLiveConnection.Enabled;

    public ObservableCollection<IeRpnTableRow> Rows { get; } = [];

    /// <summary>What stops a request file being made, each a sentence.</summary>
    public ObservableCollection<string> Problems { get; } = [];

    public bool HasProblems => Problems.Count > 0;

    /// <summary>Employees in neither request file, with why.</summary>
    public ObservableCollection<string> LeftOut { get; } = [];

    public bool HasLeftOut => LeftOut.Count > 0;

    /// <summary>A card for each employee on emergency tax.</summary>
    public ObservableCollection<IeRpnWarning> Warnings { get; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>What the last import said about the file: skipped RPNs, moved PPSNs, Revenue's own messages.</summary>
    public ObservableCollection<string> ImportNotes { get; } = [];

    public bool HasImportNotes => ImportNotes.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    /// <summary>Why the last import stopped without changing anything.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    public void Open()
    {
        if (!_services.Allowed())
            return;
        StatusMessage = string.Empty;
        Error = string.Empty;
        ImportNotes.Clear();
        OnPropertyChanged(nameof(HasImportNotes));
        Refresh();
        IsOpen = true;
    }

    /// <summary>Tells the pages an import happened.</summary>
    protected void RaiseRpnsImported() => RpnsImported?.Invoke(this, EventArgs.Empty);

    /// <summary>Builds the window again from the company as it stands.</summary>
    public void Refresh()
    {
        Rows.Clear();
        Problems.Clear();
        LeftOut.Clear();
        Warnings.Clear();
        if (Data is not { } data)
        {
            Changed();
            return;
        }

        TaxYear = IeRpnFiles.TaxYearFor(Today, NextPayDate(data, Today));
        IeRpnRequest request = Request(data);
        IReadOnlyList<IeRpnFileProblem> problems = IeRpnFiles.Problems(request);

        ExistingLine = "Existing employees: {0}".TranslateFormat(request.Existing.Count);
        NewLine = request.New.Count == 0
            ? "New employees: {0}".TranslateFormat(0)
            : "New employees: {0}, {1}".TranslateFormat(request.New.Count, string.Join(", ", request.New.Select(NewName)));
        CanDownloadLookup = request.Existing.Count > 0 && !problems.Any(p => p.File is null or IeRpnFileKind.Lookup);
        CanDownloadNew = request.New.Count > 0 && !problems.Any(p => p.File is null or IeRpnFileKind.New);

        foreach (IeRpnFileProblem problem in problems)
            Problems.Add(IeRpnFiles.Sentence(problem).TranslateFormat(problem.Detail));
        foreach (IeRpnLeftOut person in request.Neither)
            LeftOut.Add("{0} isn't in either file. {1}".TranslateFormat(person.Name, IeRpnFiles.Sentence(person).Translate()));

        ImportedLine = IeRpnImporter.LastImport(data) is { } last
            ? "Imported {0} at {1}".TranslateFormat(IeEmployeeText.CardDate(last.ImportedAt), last.ImportedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture))
            : "No RPNs imported yet".Translate();

        foreach (IeRpnRow row in IeRpnImporter.Rows(data, TaxYear, Today))
        {
            Rows.Add(TableRow(row));
            if (row.EmergencyReason is { } reason)
            {
                string title = reason == IeEmergencyReason.EmergencyRpn ? "Emergency tax for {0}" : "No RPN for {0}";
                Warnings.Add(new IeRpnWarning(title.TranslateFormat(row.Name), IeRpnImporter.Sentence(reason).TranslateFormat(row.Name)));
            }
        }

        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasLeftOut));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(HasImportNotes));
    }

    private static IeRpnTableRow TableRow(IeRpnRow row)
    {
        string change = string.Join(", ", row.Changes.Select(c => IeRpnImporter.Label(c).Translate()));
        if (row.Rpn is not { } rpn)
            return new IeRpnTableRow(row.EmployeeId, row.Name, IeIds.MaskPpsn(row.Ppsn), "–", "Not found".Translate(), null, null, null, null, change);

        string basis = rpn.ExclusionOrder ? "Exclusion order".Translate() : rpn.Basis switch
        {
            IeTaxBasis.Week1 => "Week 1".Translate(),
            IeTaxBasis.Emergency => "Emergency".Translate(),
            _ => "Cumulative".Translate(),
        };
        string usc = rpn.UscStatus switch
        {
            IeUscStatus.Reduced => "Reduced".Translate(),
            IeUscStatus.Exempt => "Exempt".Translate(),
            _ => "Ordinary".Translate(),
        };
        return new IeRpnTableRow(row.EmployeeId, row.Name, IeIds.MaskPpsn(row.Ppsn), rpn.RpnNumber, basis,
            IeEmployeeText.Amount(rpn.YearlyTaxCredits), IeEmployeeText.Amount(rpn.YearlyStandardRateCutOff), usc, IeEmployeeText.Amount(rpn.LptToDeduct), change);
    }

    private static string NewName(IeRpnRequestEmployee person) =>
        person.StartDate is { } start ? "{0} (started {1})".TranslateFormat(person.Name, IeEmployeeText.CardDate(start)) : person.Name;

    private IeRpnRequest Request(CompanyData data) => IeRpnFiles.For(data, TaxYear, Now, IeFilingServices.Version);

    /// <summary>The earliest pay day after each frequency's last run, which decides whether December asks for next year's RPNs.</summary>
    private static DateTime? NextPayDate(CompanyData data, DateTime today)
    {
        var next = new List<DateTime>();
        foreach (IePayDays days in data.Settings.Company.IePayroll?.PayDays.Where(d => d.On) ?? [])
        {
            PayRun? last = data.PayRuns
                .Where(r => IePayrollService.Stands(r) && r.Lines.Any(l => l.Ie?.Frequency == days.Frequency))
                .MaxBy(r => r.PayDate);
            if (last == null)
                continue;
            next.Add(days.Frequency == PayFrequency.Monthly
                ? last.PayDate.Date.AddMonths(1)
                : last.PayDate.Date.AddDays(7 * IePeriods.UnitsPerPeriod(days.Frequency)));
        }
        return next.Where(d => d >= today).Select(d => (DateTime?)d).DefaultIfEmpty().Min();
    }

    [RelayCommand(CanExecute = nameof(CanDownloadLookup))]
    private async Task DownloadLookup()
    {
        if (!_services.Allowed() || Data is not { } data)
            return;
        IeRpnRequest request = Request(data);
        if (Blocked(request, IeRpnFileKind.Lookup) || request.Existing.Count == 0)
            return;

        IeSavedFile saved = await _services.Files.SaveJsonAsync("Save the RPN request file".Translate(), IeRpnFiles.LookupFileName(request),
            Bytes(IeRpnFiles.WriteLookup(request)));
        StatusMessage = saved.Message ?? string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanDownloadNew))]
    private async Task DownloadNew()
    {
        if (!_services.Allowed() || Data is not { } data)
            return;
        IeRpnRequest request = Request(data);
        if (Blocked(request, IeRpnFileKind.New))
            return;

        for (int file = 1; file <= IeRpnFiles.NewFileCount(request); file++)
        {
            IeSavedFile saved = await _services.Files.SaveJsonAsync("Save the new employee file".Translate(), IeRpnFiles.NewFileName(request, file),
                Bytes(IeRpnFiles.WriteNew(request, file)));
            StatusMessage = saved.Message ?? string.Empty;
            if (!saved.Written)
                return;
        }
    }

    // The company can change between opening the window and pressing the button, so the problems are checked again.
    private bool Blocked(IeRpnRequest request, IeRpnFileKind file)
    {
        if (!IeRpnFiles.Problems(request).Any(p => p.File == null || p.File == file))
            return false;
        Refresh();
        return true;
    }

    private static byte[] Bytes(string json) => new UTF8Encoding(false).GetBytes(json);

    /// <summary>Reads the RPN files ROS sent back and puts the RPNs on the employees as one undo step.</summary>
    [RelayCommand]
    private async Task Import()
    {
        if (!_services.Allowed() || Data is not { } data)
            return;
        StatusMessage = string.Empty;
        Error = string.Empty;

        IeChosenFiles chosen = await _services.Files.OpenAsync("Choose the RPN file from ROS".Translate(), "RPN file".Translate(), ["*.json", "*.csv"], many: true);
        if (chosen.Error != null)
        {
            Error = chosen.Error;
            return;
        }
        if (chosen.Files.Count == 0)
            return;

        var applied = new List<IeRpnImportApplied>();
        var notes = new List<string>();
        int matched = 0;
        foreach (IeChosenFile file in chosen.Files)
        {
            IeRpnImportResult result = IeRpnImporter.Read(data, file.Name, file.Text, TaxYear, Now);
            if (result.Stop is { } stop)
            {
                foreach (IeRpnImportApplied done in Enumerable.Reverse(applied))
                    done.Undo();
                Error = chosen.Files.Count > 1
                    ? "{0}: {1}".TranslateFormat(file.Name, IeFilingText.Sentence(stop.Sentence, stop.Args))
                    : IeFilingText.Sentence(stop.Sentence, stop.Args);
                Refresh();
                return;
            }

            applied.Add(IeRpnImporter.Apply(data, result));
            matched += result.Matched;
            notes.AddRange(result.Notes.Select(n => IeFilingText.Sentence(n.Sentence, n.Args)));
        }

        void Show()
        {
            App.CompanyManager?.MarkAsChanged();
            if (IsOpen)
                Refresh();
            RaiseRpnsImported();
        }

        App.UndoRedoManager.RecordAction(new DelegateAction("Import RPNs".Translate(),
            () =>
            {
                foreach (IeRpnImportApplied done in Enumerable.Reverse(applied))
                    done.Undo();
                Show();
            },
            () =>
            {
                foreach (IeRpnImportApplied done in applied)
                    done.Redo();
                Show();
            }));

        ImportNotes.Clear();
        foreach (string note in notes)
            ImportNotes.Add(note);
        StatusMessage = "{0} RPNs imported.".TranslateFormat(matched);
        Show();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        StatusMessage = string.Empty;
        Error = string.Empty;
        ImportNotes.Clear();
    }
}
