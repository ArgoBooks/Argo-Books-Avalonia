using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One person's line of the UIF declaration window.</summary>
public sealed record ZaUifRow(string Name, string IdNumber, string TaxablePay, string PayForUif, string Uif, string Status);

/// <summary>A month's UIF declaration for the Department of Employment and Labour: the figures, saving the file, and marking it sent.</summary>
public partial class ZaUifDeclarationModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly bool _ownBooks;
    private DateTime _month;

    public ZaUifDeclarationModalViewModel() : this(null, null)
    {
    }

    /// <param name="company">The books to show, which tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for, which a sent file is dated; null is today.</param>
    public ZaUifDeclarationModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    public ObservableCollection<ZaUifRow> Rows { get; } = [];

    [ObservableProperty]
    private string _totalTaxablePay = string.Empty;

    [ObservableProperty]
    private string _totalPayForUif = string.Empty;

    [ObservableProperty]
    private string _totalUif = string.Empty;

    /// <summary>One sentence for each person the emailed file can't take, who is declared on uFiling instead.</summary>
    public ObservableCollection<string> NoIdLines { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MarkSentCommand))]
    private string _fileName = string.Empty;

    [ObservableProperty]
    private string _howToSend = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string _errorMessage = string.Empty;

    public bool HasErrorMessage => ErrorMessage.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MarkSentCommand))]
    private bool _test;

    [ObservableProperty]
    private bool _isSent;

    [ObservableProperty]
    private string _sentText = string.Empty;

    /// <summary>For a month already sent: true replaces the file sent under the same name, false sends a correction under the next name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCorrection))]
    private bool _isReplace = true;

    public bool IsCorrection
    {
        get => !IsReplace;
        set => IsReplace = !value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    /// <summary>Raised after the month is marked sent, and when that is undone or redone, so the filings window and the payroll pages refresh.</summary>
    public event EventHandler? Sent;

    partial void OnIsReplaceChanged(bool value)
    {
        if (_company() is { } data)
            ShowFileName(data);
    }

    /// <summary>Opens on the month's declaration.</summary>
    /// <param name="month">Any day of the month of the runs' pay dates.</param>
    public void Open(DateTime month)
    {
        if (_company() is not { } data || !CraFormat.IsSouthAfrica(data.Settings.Company.Country))
            return;

        _month = new DateTime(month.Year, month.Month, 1);
        Test = false;
        IsReplace = true;
        StatusMessage = string.Empty;
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        Rows.Clear();
        NoIdLines.Clear();
        FileName = string.Empty;
        StatusMessage = string.Empty;
        Test = false;
        IsSent = false;
    }

    [RelayCommand]
    private async Task Save()
    {
        if (_company() is { } data && await ZaPayrollFiles.SaveUifFileAsync(data, _month, Test, IsSent && IsReplace) is { } message)
            StatusMessage = message;
    }

    /// <summary>A test file isn't stored by the Department, so only a real one can be marked sent.</summary>
    private bool CanMarkSent => !Test && FileName.Length > 0 && Rows.Count > 0;

    [RelayCommand(CanExecute = nameof(CanMarkSent))]
    private void MarkSent()
    {
        if (_company() is not { } data)
            return;

        int number = ZaPayrollFiles.UifFileNumber(data, _month, IsSent && IsReplace);
        string name = FileName;
        DateTime month = _month;
        DateTime on = _today().Date;
        Change("Mark the UIF declaration for {0} as sent".TranslateFormat(ZaRemittanceModalViewModel.MonthText(month)), books =>
        {
            ZaPayrollFilingRecords records = books.ZaPayrollFilings ??= new ZaPayrollFilingRecords();
            string key = ZaEmp201.Key(month);
            records.Returns.RemoveAll(r => r.Kind == ZaReturnKinds.Uif && r.Key == key);
            records.Returns.Add(new PayrollFiledReturn { Kind = ZaReturnKinds.Uif, Key = key, FiledOn = on, Reference = name });
            records.NextUifFile = Math.Max(records.NextUifFile, number + 1);
        });
        IsReplace = true;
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
            Sent?.Invoke(this, EventArgs.Empty);
        }

        App.UndoRedoManager.RecordAction(new DelegateAction(description, () => Apply(before), () => Apply(after)));
        Show();
    }

    private void Refresh()
    {
        Rows.Clear();
        NoIdLines.Clear();
        ErrorMessage = string.Empty;
        Title = "UIF declaration for {0}".TranslateFormat(ZaRemittanceModalViewModel.MonthText(_month));
        if (_company() is not { } data)
            return;

        IReadOnlyList<ZaUifDeclarationRow> rows = ZaUifDeclarationFile.Rows(data, _month);
        foreach (ZaUifDeclarationRow row in rows)
        {
            Rows.Add(new ZaUifRow(row.Employee.Name, row.IdNumber ?? row.OtherNumber ?? string.Empty, Amount(row.GrossTaxable),
                Amount(row.UifRemuneration), Amount(row.Contribution), StatusName(row.Status)));
            if (row.IdNumber == null)
                NoIdLines.Add("{0} has no South African ID, so declare them on uFiling. The email address takes SA IDs only.".TranslateFormat(row.Employee.Name));
        }

        TotalTaxablePay = Amount(rows.Sum(r => r.GrossTaxable));
        TotalPayForUif = Amount(rows.Sum(r => r.UifRemuneration));
        TotalUif = Amount(rows.Sum(r => r.Contribution));

        PayrollFiledReturn? sent = ZaPayrollFiles.SentUif(data, _month);
        IsSent = sent != null;
        SentText = sent != null ? "Sent {0}".TranslateFormat(sent.Reference ?? string.Empty) : string.Empty;
        ShowFileName(data);
        MarkSentCommand.NotifyCanExecuteChanged();
    }

    private void ShowFileName(CompanyData data)
    {
        string? reference = data.Settings.Company.ZaPayroll?.LabourUifReference;
        if (!ZaIdNumbers.IsValidLabourUifReference(reference))
        {
            FileName = string.Empty;
            HowToSend = string.Empty;
            ErrorMessage = "Add the business's Department of Labour UIF reference in payroll setup.".Translate();
            return;
        }

        FileName = ZaIdNumbers.LabourUifFileName(reference!, ZaPayrollFiles.UifFileNumber(data, _month, IsSent && IsReplace));
        HowToSend = "File name {0}. Email it to declarations@labour.gov.za with the subject \"Declaration\", or upload the same figures on uFiling.".TranslateFormat(FileName);
    }

    private static string StatusName(string status) => status == ZaUifDeclarationFile.Employed
        ? "Employed".Translate()
        : ZaUi19.ReasonName(status)?.Translate() ?? status;

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "ZAR");
}
