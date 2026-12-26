using System.Collections.ObjectModel;
using System.Text;
using ArgoBooks.Behaviors;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Contractors;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Contractors;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.Utilities;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Contractor slips: T4A slips and the CRA file in Canada, 1099-NEC copies and the IRIS figures in the US.</summary>
public partial class ContractorSlipsModalViewModel : ViewModelBase
{
    private T4AReturn? _canadaReturn;
    private Form1099NecReturn? _usReturn;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>Whether the company files 1099-NEC forms with the IRS rather than T4A slips with CRA.</summary>
    [ObservableProperty]
    private bool _isUnitedStates;

    /// <summary>Nullable because the year list pushes null back while it is being refilled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidHeader))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    private int? _selectedYear = DateTime.Today.Year;

    public ObservableCollection<int> AvailableYears { get; } = [];

    /// <summary>One row per contractor paid in the year, so each amount can be checked before anything is saved.</summary>
    public ObservableCollection<ContractorSlipRowViewModel> Rows { get; } = [];

    /// <summary>What stops the ticked slips being saved, listed together because fixing them means visiting other screens.</summary>
    public ObservableCollection<string> Problems { get; } = [];

    public bool HasProblems => Problems.Count > 0;

    /// <summary>Worth knowing before filing, but not a reason to stop.</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    public bool HasRows => Rows.Count > 0;

    public bool HasTickedRows => Rows.Any(r => r.IsSelected);

    /// <summary>Whether the buttons can save anything; a problem with a filing detail is shown under its box once a button is pressed.</summary>
    public bool CanFile => HasTickedRows && !HasProblems;

    public string PaidHeader => SelectedYear is { } year ? "Paid in {0}".TranslateFormat(year) : "Paid".Translate();

    public string EmptyTitle => SelectedYear is { } year ? "No contractors to file for {0}".TranslateFormat(year) : "No contractors to file".Translate();

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Set while several rows are filled in or ticked at once, so the problems are worked out once at the end.</summary>
    private bool _quiet;

    #region Amendments

    /// <summary>Original, amendment or cancellation, for the CRA file and the slips.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAmending))]
    private T4ReportType _filingType = T4ReportType.Original;

    public bool IsAmending => FilingType != T4ReportType.Original;

    /// <summary>Why it was amended. CRA takes it on the summary, for an amendment only.</summary>
    [ObservableProperty]
    private string _amendmentNote = string.Empty;

    public bool IsOriginalFiling
    {
        get => FilingType == T4ReportType.Original;
        set { if (value) { FilingType = T4ReportType.Original; } }
    }

    public bool IsAmendmentFiling
    {
        get => FilingType == T4ReportType.Amendment;
        set { if (value) { FilingType = T4ReportType.Amendment; } }
    }

    public bool IsCancelFiling
    {
        get => FilingType == T4ReportType.Cancel;
        set { if (value) { FilingType = T4ReportType.Cancel; } }
    }

    partial void OnFilingTypeChanged(T4ReportType value)
    {
        OnPropertyChanged(nameof(IsOriginalFiling));
        OnPropertyChanged(nameof(IsAmendmentFiling));
        OnPropertyChanged(nameof(IsCancelFiling));

        _quiet = true;
        foreach (ContractorSlipRowViewModel row in Rows)
        {
            row.IsSelected = DefaultTick(row.Amount);
        }
        _quiet = false;

        RefreshProblems();
    }

    /// <summary>An amendment starts with nothing ticked, because only the user knows which slips changed since they filed.</summary>
    private bool DefaultTick(decimal amount) => FilingType != T4ReportType.Amendment && NeedsSlip(amount);

    private void OnRowSelectionChanged()
    {
        if (!_quiet)
        {
            RefreshProblems();
        }
    }

    #endregion

    #region Filing details

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountNumberError))]
    private string _accountNumber = string.Empty;

    [ObservableProperty]
    private string _contactName = string.Empty;

    [ObservableProperty]
    private string _contactPhone = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContactEmailError))]
    private string _contactEmail = string.Empty;

    /// <summary>The company's EIN as typed; it is stored as digits only.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EinError))]
    private string _ein = string.Empty;

    public string AccountNumberError =>
        !string.IsNullOrWhiteSpace(AccountNumber) && !T4Service.IsPayrollAccountNumber(AccountNumber)
            ? "Nine digits, then RP, then four: 000000000RP0000.".Translate()
            : FieldProblem(T4ProblemField.PayrollAccountNumber);

    public string ContactNameError => FieldProblem(T4ProblemField.ContactName);

    public string ContactPhoneError => FieldProblem(T4ProblemField.ContactPhone);

    public string ContactEmailError =>
        !string.IsNullOrWhiteSpace(ContactEmail) && !T4Service.IsEmailAddress(ContactEmail)
            ? "That does not look like an email address.".Translate()
            : FieldProblem(T4ProblemField.ContactEmail);

    public string EinError =>
        !string.IsNullOrWhiteSpace(Ein) && Ein.Count(char.IsAsciiDigit) != 9
            ? "Nine digits, such as 12-3456789.".Translate()
            : FieldProblem(T4ProblemField.Ein);

    /// <summary>What validation said about one box, held back until a button that needs it has been pressed.</summary>
    private string FieldProblem(T4ProblemField field) =>
        _fileAttempted && _fieldProblems.TryGetValue(field, out string? message) ? message : string.Empty;

    private readonly Dictionary<T4ProblemField, string> _fieldProblems = [];

    private bool _fileAttempted;

    public bool HasValidationMessage => _fileAttempted && _fieldProblems.Count > 0;

    private void RefreshFieldErrors()
    {
        OnPropertyChanged(nameof(HasValidationMessage));
        OnPropertyChanged(nameof(AccountNumberError));
        OnPropertyChanged(nameof(ContactNameError));
        OnPropertyChanged(nameof(ContactPhoneError));
        OnPropertyChanged(nameof(ContactEmailError));
        OnPropertyChanged(nameof(EinError));
    }

    /// <summary>Stops the setters writing back while Open is filling them in.</summary>
    private bool _loading;

    partial void OnAccountNumberChanged(string value) => SaveDetails();

    partial void OnContactNameChanged(string value) => SaveDetails();

    partial void OnContactPhoneChanged(string value) => SaveDetails();

    partial void OnContactEmailChanged(string value) => SaveDetails();

    partial void OnEinChanged(string value) => SaveDetails();

    /// <summary>Written straight through as they are typed, so the problem list updates live.</summary>
    private void SaveDetails()
    {
        if (_loading || App.CompanyManager?.CompanyData is not { } data)
        {
            return;
        }

        CompanyInfo company = data.Settings.Company;

        if (IsUnitedStates)
        {
            company.Ein = new string(Ein.Where(char.IsAsciiDigit).ToArray());
            company.PayrollContactPhone = ContactPhone.Trim();
        }
        else
        {
            company.PayrollAccountNumber = AccountNumber.Trim();
            company.PayrollContactName = ContactName.Trim();
            company.PayrollContactPhone = ContactPhone.Trim();
            company.PayrollContactEmail = ContactEmail.Trim();
        }

        App.CompanyManager?.MarkChangedWithoutUndo();

        Rebuild();
    }

    #endregion

    /// <summary>The US heading, with the amount a contractor has to be paid in the chosen year to need a form.</summary>
    public string UsHeading =>
        "1099-NEC copies for contractors you paid {0} or more, and the figures to enter in IRIS.".TranslateFormat(
            CurrencyInfo.GetByCode("USD").Format(Form1099NecService.Threshold(SlipYear)));

    partial void OnSelectedYearChanged(int? value)
    {
        OnPropertyChanged(nameof(UsHeading));
        // Ignore the transient null the ComboBox reports while the year list is being refilled.
        if (value.HasValue && !_refillingYears)
        {
            Rows.Clear();
            Rebuild();
            _ = FetchPendingRatesAsync();
        }
    }

    /// <summary>Fetches the rates Canadian contractor payments are waiting on, then shows the totals again.</summary>
    private async Task FetchPendingRatesAsync()
    {
        try
        {
            if (App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year
                || ExchangeRateService.Instance is not { } rates)
                return;

            List<DateTime> dates = ContractorTotals.PendingDates(data, year);
            if (dates.Count == 0)
                return;

            await new RateReadinessService(rates, new ConnectivityService(), App.ErrorLogger).EnsureRatesAsync(dates);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (IsOpen && SelectedYear == year)
                    Rebuild();
            });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogWarning($"Could not fetch exchange rates for contractor payments: {ex.Message}", "ExchangeRate");
        }
    }

    /// <summary>Set while <see cref="AvailableYears"/> is being replaced.</summary>
    private bool _refillingYears;

    /// <summary>Opens the window on the newest year with contractor payments.</summary>
    public void Open()
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        CompanyInfo? company = data?.Settings.Company;

        IsUnitedStates = CraFormat.IsUnitedStates(company?.Country);
        Rows.Clear();
        StatusMessage = string.Empty;
        _fileAttempted = false;

        // This view model is a shell singleton, so an amendment chosen earlier in the session would otherwise still be selected.
        FilingType = T4ReportType.Original;
        AmendmentNote = string.Empty;

        _refillingYears = true;
        AvailableYears.Clear();

        List<int> years = data == null ? [] : ContractorTotals.Years(data);

        foreach (int year in years)
        {
            AvailableYears.Add(year);
        }

        if (AvailableYears.Count == 0)
        {
            AvailableYears.Add(DateTime.Today.Year);
        }

        _loading = true;
        AccountNumber = company?.PayrollAccountNumber ?? string.Empty;
        ContactName = company?.PayrollContactName ?? string.Empty;
        ContactPhone = company?.PayrollContactPhone ?? company?.Phone ?? string.Empty;
        ContactEmail = company?.PayrollContactEmail ?? company?.Email ?? string.Empty;
        Ein = ContractorDetails.Format(company?.Ein ?? string.Empty, ContractorKind.Business, unitedStates: true);
        _loading = false;

        _stateOnOpen = data == null ? null : StoredState(data);

        // Reselect before lifting the guard, so the refill produces one rebuild here rather than one from the setter as well.
        SelectedYear = null;
        SelectedYear = AvailableYears[0];
        _refillingYears = false;

        Rebuild();
        IsOpen = true;
        _ = FetchPendingRatesAsync();
    }

    [RelayCommand]
    private void Close()
    {
        RecordEdit();
        IsOpen = false;
    }

    #region Undo

    /// <summary>The filing details and saved slip amounts as stored, for comparing what a visit to this window changed.</summary>
    private sealed record StoredDetails(
        string? AccountNumber, string? ContactName, string? ContactPhone, string? ContactEmail, string? Ein,
        List<(string SupplierId, int TaxYear, decimal Amount)> Amounts)
    {
        public bool SameAs(StoredDetails other) =>
            AccountNumber == other.AccountNumber && ContactName == other.ContactName
            && ContactPhone == other.ContactPhone && ContactEmail == other.ContactEmail && Ein == other.Ein
            && Amounts.Count == other.Amounts.Count && Amounts.ToHashSet().SetEquals(other.Amounts);
    }

    private StoredDetails? _stateOnOpen;

    private static StoredDetails StoredState(CompanyData data)
    {
        CompanyInfo company = data.Settings.Company;
        return new StoredDetails(
            company.PayrollAccountNumber, company.PayrollContactName, company.PayrollContactPhone,
            company.PayrollContactEmail, company.Ein,
            data.ContractorSlipAmounts.Select(a => (a.SupplierId, a.TaxYear, a.Amount)).ToList());
    }

    /// <summary>One undo entry for the whole visit, since every box and amount saves as soon as it changes.</summary>
    private void RecordEdit()
    {
        if (_stateOnOpen is not { } before || App.CompanyManager?.CompanyData is not { } data)
        {
            return;
        }

        StoredDetails after = StoredState(data);
        _stateOnOpen = null;

        if (after.SameAs(before))
        {
            return;
        }

        void Apply(StoredDetails state)
        {
            CompanyInfo company = data.Settings.Company;
            company.PayrollAccountNumber = state.AccountNumber;
            company.PayrollContactName = state.ContactName;
            company.PayrollContactPhone = state.ContactPhone;
            company.PayrollContactEmail = state.ContactEmail;
            company.Ein = state.Ein;

            data.ContractorSlipAmounts.Clear();
            data.ContractorSlipAmounts.AddRange(state.Amounts.Select(a => new ContractorSlipAmount
            {
                SupplierId = a.SupplierId,
                TaxYear = a.TaxYear,
                Amount = a.Amount,
            }));

            App.CompanyManager?.MarkAsChanged();
        }

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Edit contractor slips",
            () => Apply(before),
            () => Apply(after)));
    }

    #endregion

    #region Rows

    private bool NeedsSlip(decimal amount) =>
        IsUnitedStates ? Form1099NecService.NeedsForm(amount, SlipYear) : T4AService.NeedsSlip(amount);

    private int SlipYear => SelectedYear ?? DateTime.Today.Year;

    /// <summary>Canadian slips are in Canadian dollars and US forms in US dollars, whatever currency the books are shown in.</summary>
    private string Money(decimal amount) => CurrencyInfo.GetByCode(IsUnitedStates ? "USD" : "CAD").Format(amount);

    private void Rebuild()
    {
        StatusMessage = string.Empty;

        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null || SelectedYear is not { } year)
        {
            _canadaReturn = null;
            _usReturn = null;
            Rows.Clear();
            RefreshProblems();
            return;
        }

        // Rows are reused by contractor, so the box being typed in keeps its focus and each row keeps its tick.
        Dictionary<string, ContractorSlipRowViewModel> previous = Rows.ToDictionary(r => r.SupplierId);
        List<ContractorSlipRowViewModel> rows = [];

        _quiet = true;

        if (IsUnitedStates)
        {
            _canadaReturn = null;
            _usReturn = Form1099NecService.Build(data, year);

            foreach (Form1099NecSlip slip in _usReturn.Slips)
            {
                rows.Add(ShowRow(previous, slip.SupplierId, slip.DisplayName, slip.Tin, slip.Kind,
                    slip.WorkedAmount, slip.Compensation, slip.IsEdited, slip.PendingPayments));
            }
        }
        else
        {
            _usReturn = null;
            _canadaReturn = T4AService.Build(data, year);

            foreach (T4ASlip slip in _canadaReturn.Slips)
            {
                string number = slip.Kind == ContractorKind.Person ? slip.Sin : slip.BusinessNumber;
                rows.Add(ShowRow(previous, slip.SupplierId, slip.DisplayName, number, slip.Kind,
                    slip.WorkedAmount, slip.Fees, slip.IsEdited, slip.PendingPayments));
            }
        }

        if (!rows.SequenceEqual(Rows))
        {
            Rows.Clear();
            foreach (ContractorSlipRowViewModel row in rows)
            {
                Rows.Add(row);
            }
        }

        _quiet = false;

        RefreshProblems();
    }

    /// <summary>Fills in one contractor's row, keeping its tick unless its slip amount changed.</summary>
    private ContractorSlipRowViewModel ShowRow(Dictionary<string, ContractorSlipRowViewModel> previous,
        string supplierId, string name, string taxNumber, ContractorKind kind,
        decimal worked, decimal amount, bool edited, int pending)
    {
        bool known = previous.TryGetValue(supplierId, out ContractorSlipRowViewModel? row);
        row ??= new ContractorSlipRowViewModel(supplierId, OnRowSelectionChanged, OnAmountTyped, UseWorkedAmount);
        bool amountChanged = row.Amount != amount;

        row.Name = name;
        row.HasTaxNumber = !string.IsNullOrEmpty(taxNumber);
        row.TaxNumber = row.HasTaxNumber
            ? ContractorDetails.Format(taxNumber, kind, IsUnitedStates)
            : "missing".Translate();
        row.WorkedAmount = worked;
        row.Paid = Money(worked);
        row.IsEdited = edited;
        row.UseWorkedText = "Use {0}".TranslateFormat(Money(worked));
        row.UnderThreshold = NeedsSlip(amount)
            ? string.Empty
            : IsUnitedStates ? "under {0}".TranslateFormat(CurrencyInfo.GetByCode("USD").Format(Form1099NecService.Threshold(SlipYear))) : "$500 or less".Translate();
        row.Pending = pending switch
        {
            0 => string.Empty,
            1 => "1 payment is waiting for an exchange rate".Translate(),
            _ => "{0} payments are waiting for an exchange rate".TranslateFormat(pending)
        };
        row.ShowAmount(amount, Money(amount));

        if (!known)
        {
            row.IsSelected = DefaultTick(amount);
        }
        else if (amountChanged)
        {
            row.IsSelected = NeedsSlip(amount);
        }

        return row;
    }

    /// <summary>Waits until the box has finished handing over its text, so putting the formatted amount back reaches the box.</summary>
    private void OnAmountTyped(ContractorSlipRowViewModel row) => Dispatcher.UIThread.Post(() => CommitAmount(row));

    private void CommitAmount(ContractorSlipRowViewModel row)
    {
        // Closing with Escape hands over a box's text only as the window hides, and an amount typed that late is dropped.
        if (!IsOpen || !Rows.Contains(row))
        {
            return;
        }

        if (!CurrencyInputBehavior.TryParse(row.AmountText, out decimal typed) || typed < 0m)
        {
            row.ShowAmount(row.Amount, Money(row.Amount));
            return;
        }

        SetAmount(row, Math.Round(typed, 2, MidpointRounding.AwayFromZero));
    }

    private void UseWorkedAmount(ContractorSlipRowViewModel row) => SetAmount(row, row.WorkedAmount);

    /// <summary>Saves a contractor's slip amount for the year, or forgets it when it matches what their payments add up to.</summary>
    private void SetAmount(ContractorSlipRowViewModel row, decimal amount)
    {
        decimal? saved = amount == row.WorkedAmount ? null : amount;

        if ((amount == row.Amount && row.IsEdited == saved.HasValue)
            || App.CompanyManager?.CompanyData is not { } data
            || SelectedYear is not { } year)
        {
            row.ShowAmount(row.Amount, Money(row.Amount));
            return;
        }

        ContractorTotals.SaveAmount(data, row.SupplierId, year, saved);
        App.CompanyManager?.MarkChangedWithoutUndo();

        Rebuild();
    }

    #endregion

    #region Problems

    /// <summary>Checks only the ticked slips, since those are the ones that get saved and filed.</summary>
    private void RefreshProblems()
    {
        Problems.Clear();
        Warnings.Clear();
        _fieldProblems.Clear();

        List<T4Problem> problems = [];
        List<string> warnings = [];

        if (BuildUsFilingReturn() is { } us)
        {
            problems = Form1099NecService.Validate(us);
            warnings = Form1099NecService.Warnings(us);
        }
        else if (BuildCanadaFilingReturn() is { } canada)
        {
            problems = T4AService.Validate(canada);
            warnings = T4AService.Warnings(canada);
        }

        foreach (T4Problem problem in problems)
        {
            if (problem.Field == T4ProblemField.None)
            {
                Problems.Add(problem.Message);
            }
            else
            {
                _fieldProblems[problem.Field] = problem.Message;
            }
        }
        RefreshFieldErrors();

        foreach (string warning in warnings)
        {
            Warnings.Add(warning);
        }

        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasTickedRows));
        OnPropertyChanged(nameof(CanFile));
    }

    private HashSet<string> TickedSuppliers() =>
        Rows.Where(r => r.IsSelected).Select(r => r.SupplierId).ToHashSet();

    /// <summary>The T4A return that gets saved, holding only the ticked slips and the chosen kind of filing.</summary>
    private T4AReturn? BuildCanadaFilingReturn()
    {
        if (_canadaReturn is not { } all)
        {
            return null;
        }

        HashSet<string> ticked = TickedSuppliers();

        return new T4AReturn
        {
            TaxYear = all.TaxYear,
            PayrollAccountNumber = all.PayrollAccountNumber,
            PayerName = all.PayerName,
            PayerAddress = all.PayerAddress,
            ContactName = all.ContactName,
            ContactPhone = all.ContactPhone,
            ContactEmail = all.ContactEmail,
            LanguageCode = all.LanguageCode,
            ReportType = FilingType,
            AmendmentNote = AmendmentNote,
            Slips = all.Slips.Where(s => ticked.Contains(s.SupplierId)).ToList(),
        };
    }

    /// <summary>The 1099-NEC return that gets saved, holding only the ticked forms.</summary>
    private Form1099NecReturn? BuildUsFilingReturn()
    {
        if (_usReturn is not { } all)
        {
            return null;
        }

        HashSet<string> ticked = TickedSuppliers();

        return new Form1099NecReturn
        {
            TaxYear = all.TaxYear,
            PayerName = all.PayerName,
            PayerAddress = all.PayerAddress,
            PayerEin = all.PayerEin,
            PayerPhone = all.PayerPhone,
            LeftOutCorporations = all.LeftOutCorporations,
            Slips = all.Slips.Where(s => ticked.Contains(s.SupplierId)).ToList(),
        };
    }

    #endregion

    #region Saving

    /// <summary>Saves a PDF per ticked contractor plus the summary or IRIS sheet, into a folder of the user's choosing.</summary>
    [RelayCommand]
    private async Task DownloadSlipsAsync()
    {
        // The EIN and phone are printed on every US copy, so they stop the download there; CRA's details only matter for the file.
        if (IsUnitedStates)
        {
            _fileAttempted = true;
            RefreshFieldErrors();
        }

        if (!CanFile || (IsUnitedStates && _fieldProblems.Count > 0))
        {
            return;
        }

        if (IsUnitedStates)
        {
            await DownloadUsFormsAsync();
        }
        else
        {
            await DownloadCanadaSlipsAsync();
        }
    }

    private async Task DownloadCanadaSlipsAsync()
    {
        if (BuildCanadaFilingReturn() is not { Slips.Count: > 0 } t4a)
        {
            return;
        }

        string? directory = await PickFolderAsync("Choose where to save the T4A slips");
        if (directory == null)
        {
            return;
        }

        try
        {
            directory = ExportFolderHelper.Resolve(directory, $"T4A {t4a.TaxYear}", t4a.Slips.Count + 1);

            foreach (T4ASlip slip in t4a.Slips)
            {
                byte[] bytes = await Task.Run(() => T4APdfRenderer.RenderSlip(t4a, slip));
                string name = $"T4A-{t4a.TaxYear}-{SafeFileName.Create(slip.DisplayName, "export", replaceSpaces: true)}.pdf";
                await File.WriteAllBytesAsync(UnusedPath.ForFile(Path.Combine(directory, name)), bytes);
            }

            byte[] summary = await Task.Run(() => T4APdfRenderer.RenderSummary(t4a));
            await File.WriteAllBytesAsync(Path.Combine(directory, $"T4A-Summary-{t4a.TaxYear}.pdf"), summary);

            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ContractorSlipsGenerated);

            StatusMessage = t4a.Slips.Count == 1
                ? "Saved the slip and the summary.".Translate()
                : "Saved {0} slips and the summary.".TranslateFormat(t4a.Slips.Count);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Contractors.T4ASlips");
            StatusMessage = "Could not save the slips: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    private async Task DownloadUsFormsAsync()
    {
        if (BuildUsFilingReturn() is not { Slips.Count: > 0 } forms)
        {
            return;
        }

        string? directory = await PickFolderAsync("Choose where to save the 1099-NEC copies");
        if (directory == null)
        {
            return;
        }

        try
        {
            directory = ExportFolderHelper.Resolve(directory, $"1099-NEC {forms.TaxYear}", forms.Slips.Count + 1);

            foreach (Form1099NecSlip slip in forms.Slips)
            {
                byte[] bytes = await Task.Run(() => Form1099NecPdfRenderer.RenderCopyB(forms, slip));
                string name = $"1099-NEC-{forms.TaxYear}-{SafeFileName.Create(slip.DisplayName, "export", replaceSpaces: true)}.pdf";
                await File.WriteAllBytesAsync(UnusedPath.ForFile(Path.Combine(directory, name)), bytes);
            }

            byte[] sheet = await Task.Run(() => Form1099NecPdfRenderer.RenderIrisSheet(forms));
            await File.WriteAllBytesAsync(Path.Combine(directory, $"1099-NEC-IRIS-figures-{forms.TaxYear}.pdf"), sheet);

            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ContractorSlipsGenerated);

            StatusMessage = forms.Slips.Count == 1
                ? "Saved the copy for your contractor and the figures to enter in IRIS.".Translate()
                : "Saved {0} copies for your contractors and the figures to enter in IRIS.".TranslateFormat(forms.Slips.Count);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Contractors.1099Nec");
            StatusMessage = "Could not save the slips: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    /// <summary>Writes the T4A XML CRA accepts, holding only the ticked slips.</summary>
    [RelayCommand]
    private async Task ExportXmlAsync()
    {
        _fileAttempted = true;
        RefreshFieldErrors();

        if (IsUnitedStates || !CanFile || _fieldProblems.Count > 0)
        {
            return;
        }

        var topLevel = App.DesktopMainWindow;

        if (topLevel?.StorageProvider == null || BuildCanadaFilingReturn() is not { Slips.Count: > 0 } filing)
        {
            return;
        }

        try
        {
            string suffix = FilingType switch
            {
                T4ReportType.Amendment => "-amended",
                T4ReportType.Cancel => "-cancelled",
                _ => string.Empty,
            };

            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the T4A XML for filing".Translate(),
                SuggestedFileName = $"T4A-{filing.TaxYear}{suffix}.xml",
                DefaultExtension = "xml",
                FileTypeChoices = [new FilePickerFileType("XML") { Patterns = ["*.xml"] }],
            });

            if (file == null)
            {
                return;
            }

            await File.WriteAllTextAsync(file.Path.LocalPath, T4AXmlWriter.BuildString(filing), new UTF8Encoding(false));

            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ContractorSlipsFiled);

            StatusMessage = IsAmending
                ? filing.Slips.Count == 1
                    ? "Saved the slip. Upload it through CRA's Internet File Transfer. Send it on its own: CRA rejects a return that mixes amended and original slips.".Translate()
                    : "Saved {0} slips. Upload them through CRA's Internet File Transfer. Send them on their own: CRA rejects a return that mixes amended and original slips."
                        .TranslateFormat(filing.Slips.Count)
                : "Saved. Upload it through CRA's Internet File Transfer.".Translate();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Contractors.T4AXml");
            StatusMessage = "Could not save the XML: {0}".TranslateFormat(ErrorText.For(ex));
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
            new FolderPickerOpenOptions { Title = title.Translate(), AllowMultiple = false });

        return folders.Count == 0 ? null : folders[0].Path.LocalPath;
    }

    #endregion
}

/// <summary>One contractor's line in the contractor slips window.</summary>
public partial class ContractorSlipRowViewModel : ObservableObject
{
    private readonly Action? _selectionChanged;
    private readonly Action<ContractorSlipRowViewModel>? _amountTyped;
    private readonly Action<ContractorSlipRowViewModel>? _useWorkedAmount;

    /// <summary>Set while the window puts an amount in the box, so it is not read back as typed.</summary>
    private bool _showingAmount;

    public ContractorSlipRowViewModel(string supplierId, Action? selectionChanged = null,
        Action<ContractorSlipRowViewModel>? amountTyped = null, Action<ContractorSlipRowViewModel>? useWorkedAmount = null)
    {
        SupplierId = supplierId;
        _selectionChanged = selectionChanged;
        _amountTyped = amountTyped;
        _useWorkedAmount = useWorkedAmount;
    }

    public string SupplierId { get; }

    /// <summary>Whether this contractor's slip goes in the files that are saved.</summary>
    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => _selectionChanged?.Invoke();

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _taxNumber = string.Empty;

    [ObservableProperty]
    private bool _hasTaxNumber;

    /// <summary>What the payments in the year add up to.</summary>
    public decimal WorkedAmount { get; set; }

    [ObservableProperty]
    private string _paid = string.Empty;

    /// <summary>The amount on the slip, which is the saved amount when there is one.</summary>
    public decimal Amount { get; private set; }

    /// <summary>The slip amount box, read back once it loses focus.</summary>
    [ObservableProperty]
    private string _amountText = string.Empty;

    partial void OnAmountTextChanged(string value)
    {
        if (!_showingAmount)
        {
            _amountTyped?.Invoke(this);
        }
    }

    /// <summary>True when the slip amount was typed in rather than worked out from the payments.</summary>
    [ObservableProperty]
    private bool _isEdited;

    [ObservableProperty]
    private string _useWorkedText = string.Empty;

    [ObservableProperty]
    private string _underThreshold = string.Empty;

    [ObservableProperty]
    private string _pending = string.Empty;

    /// <summary>Puts an amount in the box without it counting as typed.</summary>
    public void ShowAmount(decimal amount, string text)
    {
        Amount = amount;
        _showingAmount = true;
        AmountText = text;
        _showingAmount = false;
    }

    [RelayCommand]
    private void UseWorkedAmount() => _useWorkedAmount?.Invoke(this);
}
