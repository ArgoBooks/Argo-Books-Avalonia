using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One month of the EMP501 window, or the total under them.</summary>
public sealed record ZaEmp501MonthRow(string Month, string Paye, string Sdl, string Uif, string Eti, string Paid);

/// <summary>One certificate the reconciliation sends to SARS.</summary>
/// <param name="Note">Why an IT3(a) has no tax, or empty.</param>
public sealed record ZaEmp501CertificateRow(string Name, string Kind, string Number, string Note);

/// <summary>An EMP501 reconciliation: the months' EMP201s and payments against the certificates, the e@syFile file, and marking it submitted, which issues the certificates.</summary>
public partial class ZaEmp501ModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly Func<DateTime, ZaPayrollRateTable?> _editionFor;
    private readonly bool _ownBooks;
    private IReadOnlyList<ZaCertificate> _certificates = [];

    public ZaEmp501ModalViewModel() : this(null, null, null)
    {
    }

    /// <param name="company">The books to show, which tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for, which a submission is dated; null is today.</param>
    /// <param name="editionFor">The rates edition for a day; null uses the app's.</param>
    public ZaEmp501ModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, Func<DateTime, ZaPayrollRateTable?>? editionFor)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _editionFor = editionFor ?? ZaPayrollRateService.Shared.GetForDate;
    }

    public int TaxYear { get; private set; }

    /// <summary>"08" for the interim reconciliation, "02" for the annual one.</summary>
    public string Period { get; private set; } = ZaEmp501.Interim;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    public ObservableCollection<ZaEmp501MonthRow> Months { get; } = [];

    [ObservableProperty]
    private ZaEmp501MonthRow? _total;

    [ObservableProperty]
    private string _certificateTotals = string.Empty;

    /// <summary>Each difference between the certificates, the EMP201s and the payments, shown in red.</summary>
    public ObservableCollection<string> Differences { get; } = [];

    [ObservableProperty]
    private bool _matches;

    public ObservableCollection<ZaEmp501CertificateRow> Certificates { get; } = [];

    /// <summary>What a certificate still needs before SARS takes it, each sentence once.</summary>
    public ObservableCollection<string> Missing { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string _errorMessage = string.Empty;

    public bool HasErrorMessage => ErrorMessage.Length > 0;

    [ObservableProperty]
    private bool _test;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMarkSubmitted))]
    [NotifyCanExecuteChangedFor(nameof(MarkSubmittedCommand))]
    private bool _isSubmitted;

    [ObservableProperty]
    private string _submittedText = string.Empty;

    /// <summary>Interim certificates go to SARS only, so only the annual reconciliation prints them.</summary>
    public bool CanPrint => Period == ZaEmp501.Annual;

    public bool CanMarkSubmitted => !IsSubmitted && _certificates.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    /// <summary>Raised after the reconciliation is marked submitted, and when that is undone or redone, so the filings window refreshes.</summary>
    public event EventHandler? Submitted;

    /// <summary>Opens on a reconciliation.</summary>
    /// <param name="taxYear">The year the tax year ends, such as 2027 for 2026/27.</param>
    /// <param name="period">"08" for March to August, "02" for March to February.</param>
    public void Open(int taxYear, string period)
    {
        if (_company() is not { } data || !CraFormat.IsSouthAfrica(data.Settings.Company.Country))
            return;

        TaxYear = taxYear;
        Period = period == ZaEmp501.Annual ? ZaEmp501.Annual : ZaEmp501.Interim;
        Test = false;
        StatusMessage = string.Empty;
        OnPropertyChanged(nameof(CanPrint));
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _certificates = [];
        Months.Clear();
        Differences.Clear();
        Certificates.Clear();
        Missing.Clear();
        Total = null;
        Test = false;
        StatusMessage = string.Empty;
        IsSubmitted = false;
    }

    [RelayCommand]
    private async Task SaveFile()
    {
        if (_company() is { } data && await ZaPayrollFiles.SaveEasyFileAsync(data, TaxYear, Period, Test) is { } message)
            StatusMessage = message;
    }

    [RelayCommand]
    private async Task Print()
    {
        if (!CanPrint || _company() is not { } data || _certificates.Count == 0)
            return;

        if (await ZaPayrollFiles.SaveCertificatesPdfAsync(data, _certificates, copy: !IsSubmitted) is { } message)
            StatusMessage = message;
    }

    [RelayCommand(CanExecute = nameof(CanMarkSubmitted))]
    private void MarkSubmitted()
    {
        IReadOnlyList<ZaCertificate> certificates = _certificates;
        string kind = Kind(Period);
        string key = TaxYear.ToString(CultureInfo.InvariantCulture);
        DateTime on = _today().Date;
        string description = Period == ZaEmp501.Interim
            ? "Mark the EMP501 interim for {0} as submitted".TranslateFormat(ZaTaxYear.Label(TaxYear))
            : "Mark the EMP501 annual for {0} as submitted".TranslateFormat(ZaTaxYear.Label(TaxYear));
        Change(description, data =>
        {
            ZaCertificates.Issue(data, certificates, on);
            ZaPayrollFilingRecords records = data.ZaPayrollFilings ??= new ZaPayrollFilingRecords();
            records.Returns.RemoveAll(r => r.Kind == kind && r.Key == key);
            records.Returns.Add(new PayrollFiledReturn { Kind = kind, Key = key, FiledOn = on });
        });
    }

    /// <summary>Changes the filing records with one undo step that puts back the records as they were, as India's filings window does.</summary>
    private void Change(string description, Action<CompanyData> change)
    {
        if (_company() is not { } data)
            return;

        ZaPayrollFilingRecords? before = data.ZaPayrollFilings?.Copy();
        change(data);
        ZaPayrollFilingRecords? after = data.ZaPayrollFilings?.Copy();

        void Apply(ZaPayrollFilingRecords? state)
        {
            data.ZaPayrollFilings = state?.Copy();
            Show();
        }

        void Show()
        {
            if (!_ownBooks)
                App.CompanyManager?.MarkAsChanged();
            if (IsOpen)
                Refresh();
            Submitted?.Invoke(this, EventArgs.Empty);
        }

        HistoryFields.Note(HistoryFields.ZaFilingChanges(before, after));
        App.UndoRedoManager.RecordAction(new DelegateAction(description, () => Apply(before), () => Apply(after)));
        Show();
    }

    private void Refresh()
    {
        Months.Clear();
        Differences.Clear();
        Certificates.Clear();
        Missing.Clear();
        ErrorMessage = string.Empty;
        CertificateTotals = string.Empty;
        Total = null;
        Matches = false;
        _certificates = [];

        string label = ZaTaxYear.Label(TaxYear);
        string from = (TaxYear - 1).ToString(CultureInfo.InvariantCulture);
        Title = Period == ZaEmp501.Interim
            ? "EMP501 interim {0} (March to August {1})".TranslateFormat(label, from)
            : "EMP501 annual {0} (March {1} to February {2})".TranslateFormat(label, from, TaxYear.ToString(CultureInfo.InvariantCulture));

        if (_company() is not { } data)
            return;

        PayrollFiledReturn? filed = data.ZaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == Kind(Period) && r.Key == TaxYear.ToString(CultureInfo.InvariantCulture));
        IsSubmitted = filed != null;

        DateTime end = Period == ZaEmp501.Interim ? new DateTime(TaxYear - 1, 8, 31) : ZaTaxYear.End(TaxYear);
        try
        {
            if (_editionFor(end) is not { } edition)
                throw new ZaPayrollNotSupportedException(label);
            _certificates = ZaCertificates.Build(data, TaxYear, Period, edition);
            Fill(ZaEmp501.Summary(data, TaxYear, Period, _editionFor, _certificates, LanguageServiceTranslationProvider.Instance));
        }
        catch (ZaPayrollNotSupportedException)
        {
            ErrorMessage = "Argo Books doesn't have the South African payroll rates for {0}.".TranslateFormat(label);
        }

        foreach (ZaCertificate certificate in _certificates)
        {
            Certificates.Add(new ZaEmp501CertificateRow(PersonName(data, certificate), ZaPayrollFiles.KindName(certificate.Kind), certificate.Number,
                certificate.Kind == ZaCertificateKind.It3a ? ReasonText(certificate.ReasonNoTax) : string.Empty));
        }

        foreach (string line in ZaPayrollFiles.MissingText(_certificates))
            Missing.Add(line);

        SubmittedText = filed == null ? string.Empty
            : _certificates.Count == 1 ? "Submitted {0} · 1 certificate".TranslateFormat(DateFormats.Format(filed.FiledOn, data.Settings.Localization.DateFormat))
            : "Submitted {0} · {1} certificates".TranslateFormat(DateFormats.Format(filed.FiledOn, data.Settings.Localization.DateFormat),
                _certificates.Count.ToString(CultureInfo.InvariantCulture));
        OnPropertyChanged(nameof(CanMarkSubmitted));
        MarkSubmittedCommand.NotifyCanExecuteChanged();
    }

    private void Fill(ZaEmp501Summary summary)
    {
        foreach (ZaEmp501Month month in summary.Months)
        {
            Months.Add(new ZaEmp501MonthRow($"{ZaPayText.ShortMonth(month.Month)} {month.Month.Year}", Amount(month.Paye), Amount(month.Sdl),
                Amount(month.Uif), Amount(month.Eti), Amount(month.Paid)));
        }

        Total = new ZaEmp501MonthRow("Total".Translate(), Amount(summary.Months.Sum(m => m.Paye)), Amount(summary.Months.Sum(m => m.Sdl)),
            Amount(summary.Months.Sum(m => m.Uif)), Amount(summary.Months.Sum(m => m.Eti)), Amount(summary.Months.Sum(m => m.Paid)));
        CertificateTotals = "On certificates: PAYE {0} · SDL {1} · UIF {2}.".TranslateFormat(
            Amount(summary.CertificatePaye), Amount(summary.CertificateSdl), Amount(summary.CertificateUif));
        foreach (string difference in summary.Differences)
            Differences.Add(difference);
        Matches = summary.Differences.Count == 0;
    }

    private static string PersonName(CompanyData data, ZaCertificate certificate) =>
        data.Employees.FirstOrDefault(e => e.Id == certificate.EmployeeId)?.Name ?? $"{certificate.FirstNames} {certificate.Surname}".Trim();

    private static string ReasonText(string? reason) => reason switch
    {
        "02" => "Reason 02: below the tax threshold".Translate(),
        "04" => "Reason 04: non-taxable income only".Translate(),
        "08" => "Reason 08: the medical tax credits cover the tax".Translate(),
        null or "" => string.Empty,
        { } other => "Reason {0}".TranslateFormat(other),
    };

    private static string Kind(string period) => period == ZaEmp501.Interim ? ZaReturnKinds.Emp501Interim : ZaReturnKinds.Emp501Annual;

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "ZAR");
}
