using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Singapore payroll setup (P2): the UEN and CPF Submission Number, the work week and pay day, Community Chest, AIS and who declares the IR8A.</summary>
public partial class SgPayrollSetupModalViewModel : ViewModelBase
{
    /// <summary>CPF Board's payment type for employers' contributions and the first serial, which most employers have.</summary>
    public const string FirstSubmissionSuffix = "PTE01";

    private static readonly DayOfWeek[] RestDays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    private readonly SgPayrollRateService _rates;
    private bool _loading;
    private string _snapshot = string.Empty;
    private string _filledCsn = string.Empty;
    private int _openRequests;
    private int _staff;

    public SgPayrollSetupModalViewModel(SgPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? SgPayrollRateService.Shared;
        AsOf = asOf;
        Missing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasMissing));
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    /// <summary>The income year whose IR8A is due next: the year just ended, until its due date passes.</summary>
    private int Ir8aYear => Rates?.Ir8a is { } ir8a && Today <= SgDueDays.Ir8aDue(ir8a, Today.Year - 1) ? Today.Year - 1 : Today.Year;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Raised after a save or its undo, so the pages showing payroll can refresh.</summary>
    public event EventHandler? SetupSaved;

    /// <summary>Raised by the Pay items button; the hub opens the pay items window over this one.</summary>
    public event EventHandler? PayItemsRequested;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private SgPayrollRateTable? Rates =>
        _rates.IsLoaded ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault() : null;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoadingRates;

    [ObservableProperty]
    private string _uen = string.Empty;

    [ObservableProperty]
    private string _uenError = string.Empty;

    [ObservableProperty]
    private string _cpfSubmissionNumber = string.Empty;

    [ObservableProperty]
    private string _csnError = string.Empty;

    public IReadOnlyList<string> WorkWeekChoices { get; } =
        ["5 days, Monday to Friday".Translate(), "5½ days (Saturday half)".Translate(), "6 days, Monday to Saturday".Translate()];

    [ObservableProperty]
    private int _workWeekIndex;

    public IReadOnlyList<string> RestDayChoices { get; } =
    [
        "Monday".Translate(), "Tuesday".Translate(), "Wednesday".Translate(), "Thursday".Translate(), "Friday".Translate(),
        "Saturday".Translate(), "Sunday".Translate(),
    ];

    [ObservableProperty]
    private int _restDayIndex = Array.IndexOf(RestDays, DayOfWeek.Sunday);

    public IReadOnlyList<string> PayDayChoices { get; } = ["Last working day of the month".Translate(), "Last day of the month".Translate()];

    [ObservableProperty]
    private int _payDayIndex;

    [ObservableProperty]
    private string _cpfNote = string.Empty;

    [ObservableProperty]
    private bool _communityChest;

    [ObservableProperty]
    private bool _aisRegistered;

    [ObservableProperty]
    private string _aisNote = string.Empty;

    [ObservableProperty]
    private string _declarantName = string.Empty;

    [ObservableProperty]
    private string _declarantDesignation = string.Empty;

    [ObservableProperty]
    private string _declarantPhone = string.Empty;

    [ObservableProperty]
    private string _declarantEmail = string.Empty;

    [ObservableProperty]
    private string _emailError = string.Empty;

    public ObservableCollection<string> Missing { get; } = [];

    public bool HasMissing => Missing.Count > 0;

    public bool HasChanges => FormSnapshot() != _snapshot;

    public void Open()
    {
        int request = ++_openRequests;
        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            Load();
            IsOpen = true;
            return;
        }

        IsLoadingRates = true;
        IsOpen = true;
        RatesLoaded = LoadOnceReadAsync(request);
    }

    private async Task LoadOnceReadAsync(int request)
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadSgRates");
        }

        if (request != _openRequests)
            return;
        IsLoadingRates = false;
        if (IsOpen)
            Load();
    }

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (!IsLoadingRates && HasChanges && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void OpenPayItems() => PayItemsRequested?.Invoke(this, EventArgs.Empty);

    #region Loading

    private void Load()
    {
        _loading = true;
        try
        {
            CompanyData? data = Data;
            SgPayrollSetup setup = data?.Settings.Company.SgPayroll ?? new SgPayrollSetup();
            Uen = setup.Uen;
            CpfSubmissionNumber = setup.CpfSubmissionNumber;
            _filledCsn = string.Empty;
            WorkWeekIndex = Math.Clamp((int)setup.WorkWeek, 0, WorkWeekChoices.Count - 1);
            RestDayIndex = Math.Max(0, Array.IndexOf(RestDays, setup.RestDay));
            PayDayIndex = Math.Clamp((int)setup.PayDay, 0, PayDayChoices.Count - 1);
            CommunityChest = setup.CommunityChest;
            AisRegistered = setup.AisRegistered;
            DeclarantName = setup.DeclarantName;
            DeclarantDesignation = setup.DeclarantDesignation;
            DeclarantPhone = setup.DeclarantPhone;
            DeclarantEmail = setup.DeclarantEmail;
            UenError = CsnError = EmailError = string.Empty;
            _staff = StaffIn(data, Ir8aYear);
            CpfNote = Rates is { } rates
                ? "Citizens and permanent residents earning over {0} a month.".TranslateFormat(MoneyFormat.Format(rates.Cpf.NoCpfUpTo, "SGD", "S$", 0))
                : string.Empty;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
        _snapshot = FormSnapshot();
    }

    /// <summary>Everyone with Singapore details employed on any day of the year or paid for it, leavers included, as IRAS counts staff for AIS.</summary>
    private static int StaffIn(CompanyData? data, int year)
    {
        if (data == null)
            return 0;
        var first = new DateTime(year, 1, 1);
        var last = new DateTime(year, 12, 31);
        IEnumerable<string> employed = data.Employees
            .Where(e => e.Sg != null && (e.StartDate ?? DateTime.MinValue).Date <= last
                && (e.EndDate ?? (e.IsArchived ? DateTime.MinValue : DateTime.MaxValue)).Date >= first)
            .Select(e => e.Id);
        IEnumerable<string> paid = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId))
            .SelectMany(r => r.Lines.Where(l => l.Sg != null && (l.Sg.WageMonth.Year > 1 ? l.Sg.WageMonth : r.PeriodEnd).Year == year))
            .Select(l => l.EmployeeId);
        return employed.Concat(paid).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    private void Refresh()
    {
        if (_loading)
            return;

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(Uen))
            missing.Add("Add your UEN.".Translate());
        if (string.IsNullOrWhiteSpace(CpfSubmissionNumber))
            missing.Add("Add your CPF Submission Number.".Translate());
        if (!missing.SequenceEqual(Missing))
        {
            Missing.Clear();
            foreach (string line in missing)
                Missing.Add(line);
        }

        AisNote = AisLine(Rates?.Ir8a);
    }

    /// <summary>Whether AIS is required, from the staff in the year whose IR8A is due next against IRAS's threshold, and the date its IR8A figures are due.</summary>
    private string AisLine(SgIr8aRules? ir8a)
    {
        if (ir8a == null)
            return string.Empty;
        bool required = _staff >= ir8a.AisThreshold;
        int year = Ir8aYear;
        string due = SgEmployeeText.DayFullMonth(SgDueDays.Ir8aDue(ir8a, year));
        if (AisRegistered)
            return required
                ? "You had {0} employees in {1}, so AIS is required.".TranslateFormat(_staff, year)
                : "Below {0} employees, AIS is your choice.".TranslateFormat(ir8a.AisThreshold);
        return required
            ? "You had {0} employees in {1}, so AIS is required. Register on myTax Portal by {2}.".TranslateFormat(_staff, year, due)
            : "Below {0} employees, AIS is your choice. Without it, give each employee their IR8A by {1}.".TranslateFormat(ir8a.AisThreshold, due);
    }

    partial void OnUenChanged(string value)
    {
        if (_loading)
            return;
        // The number follows the UEN until it is typed over, since most employers have the first PTE serial.
        if (CpfSubmissionNumber.Length == 0 || CpfSubmissionNumber == _filledCsn)
        {
            string uen = SgIds.Normalize(value);
            _filledCsn = SgIds.IsUen(uen) ? uen + FirstSubmissionSuffix : string.Empty;
            CpfSubmissionNumber = _filledCsn;
        }

        Refresh();
    }

    partial void OnCpfSubmissionNumberChanged(string value) => Refresh();

    partial void OnAisRegisteredChanged(bool value) => Refresh();

    private string FormSnapshot() => string.Join('\u001f',
        Uen, CpfSubmissionNumber, WorkWeekIndex, RestDayIndex, PayDayIndex, CommunityChest, AisRegistered,
        DeclarantName, DeclarantDesignation, DeclarantPhone, DeclarantEmail);

    #endregion

    #region Saving

    private bool Validate()
    {
        string uen = SgIds.Normalize(Uen);
        string csn = SgIds.Normalize(CpfSubmissionNumber);
        string email = DeclarantEmail.Trim();
        UenError = uen.Length > 0 && !SgIds.IsUen(uen) ? "A UEN is 9 or 10 letters and digits, like 201912345K.".Translate() : string.Empty;
        CsnError = csn.Length > 0 && !SgIds.IsCsn(csn)
            ? "A CPF Submission Number is your UEN, the payment type and 2 digits, like 201912345KPTE01.".Translate()
            : string.Empty;
        EmailError = email.Length > 0 && !DataValidator.IsValidEmail(email) ? "Please enter a valid email address.".Translate() : string.Empty;
        return UenError.Length == 0 && CsnError.Length == 0 && EmailError.Length == 0;
    }

    [RelayCommand]
    private void Save()
    {
        if (IsLoadingRates || !IsOpen || Data is not { } data)
            return;
        if (!Validate())
            return;

        SgPayrollSetup setup = data.Settings.Company.SgPayroll ??= new SgPayrollSetup();
        SgPayrollSetup before = Copy(setup);

        setup.Uen = SgIds.Normalize(Uen);
        setup.CpfSubmissionNumber = SgIds.Normalize(CpfSubmissionNumber);
        setup.WorkWeek = (SgWorkWeek)Math.Clamp(WorkWeekIndex, 0, WorkWeekChoices.Count - 1);
        setup.RestDay = RestDays[Math.Clamp(RestDayIndex, 0, RestDays.Length - 1)];
        setup.PayDay = (SgPayDay)Math.Clamp(PayDayIndex, 0, PayDayChoices.Count - 1);
        setup.CommunityChest = CommunityChest;
        setup.AisRegistered = AisRegistered;
        setup.DeclarantName = DeclarantName.Trim();
        setup.DeclarantDesignation = DeclarantDesignation.Trim();
        setup.DeclarantPhone = DeclarantPhone.Trim();
        setup.DeclarantEmail = DeclarantEmail.Trim();

        SgPayrollSetup after = Copy(setup);
        HistoryFields.SgSetup.Note(before, after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Change payroll setup",
            () => Restore(data, before),
            () => Restore(data, after)));

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        SetupSaved?.Invoke(this, EventArgs.Empty);
        App.SgPayrollHub?.RaiseChanged();
    }

    private static SgPayrollSetup Copy(SgPayrollSetup setup) =>
        JsonSerializer.Deserialize<SgPayrollSetup>(JsonSerializer.Serialize(setup))!;

    /// <summary>Puts back everything but the pay items, which their own window saves and undoes.</summary>
    private void Restore(CompanyData data, SgPayrollSetup from)
    {
        SgPayrollSetup copy = Copy(from);
        copy.PayItems = data.Settings.Company.SgPayroll?.PayItems ?? copy.PayItems;
        data.Settings.Company.SgPayroll = copy;
        App.CompanyManager?.MarkAsChanged();
        SetupSaved?.Invoke(this, EventArgs.Empty);
        App.SgPayrollHub?.RaiseChanged();
    }

    #endregion
}
