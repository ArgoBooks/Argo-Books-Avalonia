using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// The three step pay run: pick the period and the people, enter the amounts, review and
/// approve.
///
/// The draft run is built on entering step 2 and recalculated on every amount change, so
/// step 3 is only ever displaying figures that already exist rather than computing them as
/// it renders.
/// </summary>
public partial class PayRunModalsViewModel : ViewModelBase, ICompanyWindow
{
    /// <summary>
    /// One rate service for the whole modal, shared with the payroll service rather than
    /// constructed wherever a table is wanted.
    ///
    /// It matters because an edition can be downloaded mid-session. Each instance parses and
    /// caches the editions it finds, so a second instance would keep serving the editions that
    /// existed when it was built and quietly disagree with the one that just fetched a new one.
    /// </summary>
    private readonly PayrollRateService _rates = new();

    private readonly PayrollService _payroll;

    // The app's shared US editions, so an update fetched by the Employees or Pay runs page is seen here too.
    private readonly UsPayrollRateService _usRates;
    private readonly UsPayrollService _usPayroll;
    private PayRun? _draft;

    /// <summary>True while a rate download is in flight, so a rapid date change cannot start several.</summary>
    private bool _fetchingRates;

    /// <summary>The editions this run of the app has already asked the website about.</summary>
    private static readonly HashSet<string> CheckedEditions = new(StringComparer.OrdinalIgnoreCase);

    public PayRunModalsViewModel(UsPayrollRateService? usRates = null, IUsPayrollCalculator? usCalculator = null)
    {
        _payroll = new PayrollService(_rates);
        _usRates = usRates ?? UsPayrollRateService.Shared;
        _usPayroll = new UsPayrollService(usCalculator, _usRates, App.ErrorLogger);
    }

    /// <summary>True for a US company, whose run has its own columns, review rows and totals, and its own rate editions.</summary>
    [ObservableProperty]
    private bool _isUnitedStates;

    /// <summary>The pay run events say which country's payroll ran, so each country's use can be told apart.</summary>
    public static string TelemetryRegionFor(PayrollRegion region) => region switch
    {
        PayrollRegion.UnitedStates => "US",
        PayrollRegion.India => "IN",
        PayrollRegion.SouthAfrica => "ZA",
        PayrollRegion.Singapore => "SG",
        PayrollRegion.Ireland => "IE",
        PayrollRegion.Colombia => "CO",
        _ => "CA",
    };

    // The window serves Canadian and US companies; every other country's pay run has its own window.
    private PayrollRegion Region => IsUnitedStates ? PayrollRegion.UnitedStates : PayrollRegion.Canada;

    [ObservableProperty]
    private bool _isRunModalOpen;

    /// <summary>1 = period, 2 = amounts, 3 = review.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep1))]
    [NotifyPropertyChangedFor(nameof(IsStep2))]
    [NotifyPropertyChangedFor(nameof(IsStep3))]
    [NotifyPropertyChangedFor(nameof(BackButtonText))]
    [NotifyPropertyChangedFor(nameof(NextButtonText))]
    private int _step = 1;

    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;

    public string BackButtonText => Step == 1 ? "Cancel" : "Back";
    public string NextButtonText => Step == 3 ? "Approve" : "Next";

    #region Step 1: the period

    [ObservableProperty]
    private DateTimeOffset? _payDate = DateTimeOffset.Now;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string? _payDateError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodError))]
    private DateTimeOffset? _periodStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodError))]
    private DateTimeOffset? _periodEnd;

    /// <summary>
    /// Why the period will not do, or empty when it will.
    ///
    /// A backwards period calculates perfectly happily, which is why it needs catching here. The
    /// deduction arithmetic divides annual figures by the number of pay periods and never looks
    /// at the dates, so nothing downstream objects. It surfaces later, on a pay stub that reads
    /// as nonsense and in the 27 consecutive periods a record of employment is built from, where
    /// it costs somebody part of an EI claim.
    ///
    /// A single day period is allowed. It is a real thing, so the test is "ends before it
    /// starts" rather than "does not end after it starts".
    /// </summary>
    public string PeriodError =>
        PeriodStart is { } start && PeriodEnd is { } end && end.Date < start.Date
            ? "The period ends before it starts."
            : string.Empty;

    /// <summary>
    /// Which CRA edition the pay date falls in. Shown because three provinces carry different
    /// figures in each half of 2026, so a wrong pay date is a silent class of error.
    /// </summary>
    [ObservableProperty]
    private string _rateEditionNote = string.Empty;

    /// <summary>Set when no edition covers the pay date. Blocks the run rather than guessing.</summary>
    [ObservableProperty]
    private string _blockingError = string.Empty;

    public ObservableCollection<PayRunEmployeeSelection> SelectableEmployees { get; } = [];

    /// <summary>
    /// Why there is nobody to pay, or empty when there is. Two different sentences rather than
    /// one, because the fix is different: an employer with no employees has to add one, and an
    /// employer whose staff are all archived has to restore one. An empty list said neither and
    /// read like something had failed to load.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNobodyToPay), nameof(CanGoNext))]
    private string _noEmployeesMessage = string.Empty;

    public bool HasNobodyToPay => NoEmployeesMessage.Length > 0;

    /// <summary>Why the typed amounts can't be worked out, or empty when they can; the run can't go on while it is set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _amountsError = string.Empty;

    /// <summary>True while the US editions are read for the first time; the run can't leave the first step until they are.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private bool _isLoadingUsRates;

    /// <summary>The wait for the first read of the US editions, which finishes once the window shows the edition.</summary>
    internal Task UsRatesLoaded { get; private set; } = Task.CompletedTask;

    public bool CanGoNext => !HasNobodyToPay && PayDateError == null && AmountsError.Length == 0 && !IsLoadingUsRates;

    partial void OnPayDateChanged(DateTimeOffset? value)
    {
        RefreshPayDateError();
        RefreshRateEdition();
        PrefillPeriod();
    }

    #endregion

    #region Step 2: the amounts

    public ObservableCollection<PayRunAmountRow> AmountRows { get; } = [];

    [ObservableProperty]
    private string _totalGross = "$0.00";

    /// <summary>True when anyone in the run gets tips, which adds the tip column.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunModalWidth))]
    private bool _showTipColumns;

    // The tip boxes need room, or the other columns get too narrow to type in.
    public double RunModalWidth => ShowTipColumns ? 960 : 820;

    #endregion

    #region Step 3: the review

    public ObservableCollection<PayRunReviewRow> ReviewRows { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    [ObservableProperty]
    private bool _hasWarnings;

    /// <summary>What the employees receive: their net pay plus any mileage paid back with it.</summary>
    [ObservableProperty]
    private string _totalNetPay = "$0.00";

    [ObservableProperty]
    private string _totalMileage = "$0.00";

    [ObservableProperty]
    private bool _hasMileage;

    [ObservableProperty]
    private string _totalRemittance = "$0.00";

    [ObservableProperty]
    private string _totalWithheld = "$0.00";

    [ObservableProperty]
    private string _totalEmployerShare = "$0.00";

    [ObservableProperty]
    private string _totalCost = "$0.00";

    [ObservableProperty]
    private string _totalCostCaption = "Gross plus your share of taxes".Translate();

    /// <summary>
    /// When the withheld amounts are due. A regular remitter pays by the 15th of the month
    /// after the one the employees were paid in.
    /// </summary>
    [ObservableProperty]
    private string _remittanceDueNote = string.Empty;

    /// <summary>When the employees are owed their net pay, worded like the remittance note beside it.</summary>
    [ObservableProperty]
    private string _netPayDueNote = string.Empty;

    #endregion

    /// <summary>Raised after approve or void, so the pay runs page reloads.</summary>
    public event EventHandler? PayRunChanged;

    #region Opening

    public void OpenRunModal()
    {
        PayrollRegion region = PayrollCountry.For(App.CompanyManager?.CompanyData);
        switch (region)
        {
            case PayrollRegion.India:
                IndiaPayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.Ireland:
                IePayrollWindows.OpenRunPayroll();
                return;
            case PayrollRegion.Colombia:
                CoPayrollWindows.OpenRunPayroll();
                return;
        }

        MileageRates.CheckForUpdateOnce();
        IsUnitedStates = region == PayrollRegion.UnitedStates;
        _draft = null;
        Step = 1;
        PayDate = DateTimeOffset.Now;
        RefreshPayDateError();
        BlockingError = string.Empty;

        // Nothing from the last run may survive into this one.
        ResetRunState();

        RefreshRateEdition();
        PrefillPeriod();
        LoadSelectableEmployees();

        IsRunModalOpen = true;
    }

    [RelayCommand]
    private void CloseRunModal()
    {
        IsRunModalOpen = false;
        _draft = null;
    }

    /// <summary>Closes the window and drops the run it was working out, so approving can never add it to another company.</summary>
    public void CloseForCompanyChange()
    {
        CloseRunModal();
        ResetRunState();
        SelectableEmployees.Clear();
    }

    /// <summary>
    /// True once the run holds work that retyping would cost something.
    ///
    /// Step 1 is deliberately not guarded: the pay date, the period and the employee ticks are
    /// all prefilled defaults, so abandoning there loses nothing anyone chose. From step 2 the
    /// amounts are hand entered, which is the part worth asking about, and the rows survive
    /// stepping back so the check does not depend on where they are now.
    /// </summary>
    private bool HasRunInProgress => Step > 1 || AmountRows.Count > 0;

    [RelayCommand]
    private async Task RequestCloseRunModalAsync()
    {
        if (HasRunInProgress && !await ConfirmDiscardNewAsync())
        {
            return;
        }

        CloseRunModal();
    }

    private void LoadSelectableEmployees()
    {
        SelectableEmployees.Clear();
        NoEmployeesMessage = string.Empty;

        List<Employee> employees = App.CompanyManager?.CompanyData?.Employees ?? [];

        foreach (Employee e in employees.Where(e => !e.IsArchived).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            SelectableEmployees.Add(new PayRunEmployeeSelection
            {
                Id = e.Id,
                Name = e.Name,
                Detail = $"{e.Province} - {e.PayFrequency.DisplayName()}",
                IsSelected = true,
            });
        }

        if (SelectableEmployees.Count > 0)
        {
            return;
        }

        // Archived staff are excluded from a pay run but still exist, so "no employees" would be
        // wrong here and would send the employer off to add someone they already have.
        NoEmployeesMessage = employees.Count > 0
            ? "Every employee is archived, so there is nobody to pay. Restore someone on the Employees page first."
            : "There are no employees yet. Add one on the Employees page, then come back and run payroll.";
    }

    private void RefreshRateEdition()
    {
        DateTime date = PayDate?.DateTime ?? DateTime.Today;

        if (IsUnitedStates)
        {
            RefreshUsRateEdition(date);
            return;
        }

        PayrollRateTable? table = _rates.GetForDate(date);

        if (table == null)
        {
            RateEditionNote = string.Empty;
            BlockingError = $"No CRA payroll tables are loaded for {date:d MMMM yyyy}. " +
                            "Checking for an update.";

            // CRA publishes twice a year on dates nobody chooses, so the edition a pay date needs can exist on the server while this install has never seen it.
            _ = FetchRatesForAsync(date);
            return;
        }

        BlockingError = string.Empty;
        RateEditionNote = $"Using CRA tables effective {table.EffectiveFrom:d MMMM yyyy}.";

        // CRA can amend an edition part way through its period, and the correction reaches the website as a file.
        if (CheckedEditions.Add(table.EditionId))
            _ = CheckForCorrectionAsync(table.EditionId);
    }

    /// <summary>Takes a corrected copy of an edition already in use from the website, in the background.</summary>
    private async Task CheckForCorrectionAsync(string editionId)
    {
        try
        {
            if (await new PayrollRateUpdateService(_rates).TryUpdateAsync(editionId))
                await Dispatcher.UIThread.InvokeAsync(RefreshRateEdition);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Api, "Payroll.CheckForCorrection");
        }
    }

    /// <summary>
    /// Tries to fetch the edition covering this pay date, and refreshes the screen if one
    /// arrives.
    ///
    /// Deliberately silent when it fails. Being offline, or asking before CRA's file has been
    /// uploaded, is the ordinary case rather than an error: the message already on screen says
    /// the tables are missing, which is both true and the only thing the user can act on.
    /// </summary>
    private async Task FetchRatesForAsync(DateTime payDate)
    {
        if (_fetchingRates)
        {
            return;
        }

        _fetchingRates = true;

        try
        {
            bool arrived = await new PayrollRateUpdateService(_rates).TryUpdateForDateAsync(payDate);

            if (!arrived)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                    BlockingError = $"No CRA payroll tables are loaded for {payDate:d MMMM yyyy}. " +
                                    "Update the rates before running payroll for this date.");
                return;
            }

            // Back on the UI thread, and through the same path as any other date change so the
            // note and the blocking error are set by one piece of code rather than two.
            await Dispatcher.UIThread.InvokeAsync(RefreshRateEdition);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Api, "Payroll.FetchRates");
        }
        finally
        {
            _fetchingRates = false;
        }
    }

    private void RefreshUsRateEdition(DateTime date)
    {
        if (!_usRates.IsLoaded)
        {
            // The first read checks any cached copies, which can take seconds, so the window waits for it without holding up the screen.
            RateEditionNote = "Loading the US payroll tables...".Translate();
            BlockingError = string.Empty;
            if (!IsLoadingUsRates)
            {
                IsLoadingUsRates = true;
                UsRatesLoaded = WaitForUsRatesAsync();
            }

            return;
        }

        ShowUsRateEdition(date);
    }

    /// <summary>Waits for the first read of the US editions off the screen's thread, then shows the edition for the pay date.</summary>
    private async Task WaitForUsRatesAsync()
    {
        try
        {
            await _usRates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadUsRates");
        }
        finally
        {
            IsLoadingUsRates = false;
        }

        // A read that failed is retried here on the screen's thread, so the window still ends on an edition or a message.
        if (IsUnitedStates)
        {
            ShowUsRateEdition(PayDate?.DateTime ?? DateTime.Today);
        }
    }

    private void ShowUsRateEdition(DateTime date)
    {
        UsPayrollRateTable? table = _usRates.GetForDate(date);

        if (table == null)
        {
            RateEditionNote = string.Empty;
            BlockingError = "No US payroll tables are loaded for {0}. Checking for an update.".TranslateFormat($"{date:d MMMM yyyy}");

            // The edition a pay date needs can be on the server before this install has it.
            _ = FetchUsRatesForAsync(date);
            return;
        }

        BlockingError = string.Empty;
        RateEditionNote = "Using US payroll tables effective {0}.".TranslateFormat($"{table.EffectiveFrom:d MMMM yyyy}");

        // A state can change its rates part way through an edition, and the correction reaches the website as a file.
        if (CheckedEditions.Add(table.EditionId))
            _ = CheckForUsCorrectionAsync(table.EditionId);
    }

    /// <summary>Takes a corrected copy of a US edition already in use from the website, in the background.</summary>
    private async Task CheckForUsCorrectionAsync(string editionId)
    {
        try
        {
            string fileId = editionId.StartsWith("US-", StringComparison.OrdinalIgnoreCase) ? editionId[3..] : editionId;
            if (await new UsPayrollRateUpdateService(_usRates).TryUpdateAsync(fileId))
                await Dispatcher.UIThread.InvokeAsync(RefreshRateEdition);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Api, "Payroll.CheckForUsCorrection");
        }
    }

    /// <summary>Tries to fetch the US edition covering this pay date, quietly like the Canadian one, and refreshes the screen if one arrives.</summary>
    private async Task FetchUsRatesForAsync(DateTime payDate)
    {
        if (_fetchingRates)
        {
            return;
        }

        _fetchingRates = true;

        try
        {
            bool arrived = await new UsPayrollRateUpdateService(_usRates).TryUpdateForDateAsync(payDate);

            if (!arrived)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                    BlockingError = "No US payroll tables are loaded for {0}. Update the rates before running payroll for this date."
                        .TranslateFormat($"{payDate:d MMMM yyyy}"));
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(RefreshRateEdition);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Api, "Payroll.FetchUsRates");
        }
        finally
        {
            _fetchingRates = false;
        }
    }

    /// <summary>
    /// Prefills the period from the most common frequency among the selected employees, which
    /// is right for the overwhelmingly common case of everyone on the same schedule and easy
    /// to correct when it is not.
    /// </summary>
    private void PrefillPeriod()
    {
        DateTime end = PayDate?.DateTime.Date ?? DateTime.Today;

        PayFrequency frequency = App.CompanyManager?.CompanyData?.Employees
            .Where(e => !e.IsArchived)
            .GroupBy(e => e.PayFrequency)
            .OrderByDescending(g => g.Count())
            .Select(g => (PayFrequency?)g.Key)
            .FirstOrDefault() ?? PayFrequency.Biweekly;

        DateTime start = frequency switch
        {
            PayFrequency.Weekly => end.AddDays(-6),
            PayFrequency.Biweekly => end.AddDays(-13),
            PayFrequency.SemiMonthly => end.AddDays(-14),
            PayFrequency.Monthly => end.AddMonths(-1).AddDays(1),
            PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
            _ => end.AddDays(-13),
        };

        PeriodStart = new DateTimeOffset(start);
        PeriodEnd = new DateTimeOffset(end);
    }

    #endregion

    #region Navigation

    [RelayCommand]
    private void Back()
    {
        if (Step == 1)
        {
            CloseRunModal();
            return;
        }

        Step--;

        // The amounts are worked out afresh when the run comes back to them, so their refusal mustn't hold the first step.
        if (Step == 1)
        {
            AmountsError = string.Empty;
        }
    }

    // Approving books the wages as expenses dated on the pay date, so a filed date stops the run at the first step.
    private void RefreshPayDateError() =>
        PayDateError = FiledPeriodText.FormError(App.CompanyManager?.CompanyData, PayDate);

    [RelayCommand]
    private void Next()
    {
        RefreshPayDateError();
        if (PayDateError != null || IsLoadingUsRates) return;

        switch (Step)
        {
            case 1:
                if (!BuildDraft())
                {
                    return;
                }

                Step = 2;
                break;

            case 2:
                if (!Recalculate())
                {
                    return;
                }

                BuildReview();
                Step = 3;
                break;

            case 3:
                if (AmountsError.Length > 0)
                {
                    return;
                }

                Approve();
                break;
        }
    }

    #endregion

    #region Step 1 to 2: build the draft

    private bool BuildDraft()
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return false;
        }

        List<string> chosen = SelectableEmployees.Where(e => e.IsSelected).Select(e => e.Id).ToList();
        if (chosen.Count == 0)
        {
            BlockingError = "Select at least one employee.";
            return false;
        }

        // Refused, but not restated. PeriodError is already on screen beside the date that is
        // wrong, and copying it into BlockingError put the same sentence in two places at once.
        if (PeriodError.Length > 0)
        {
            return false;
        }

        DateTime payDate = PayDate?.DateTime.Date ?? DateTime.Today;

        // Asked before the draft is built, not after. The calculator throws for a province it has no table for.
        List<string> unsupported = IsUnitedStates ? [] : data.Employees
            .Where(e => chosen.Contains(e.Id) && !_payroll.Supports(payDate, e.Province))
            .Select(e => $"{e.Name} ({e.Province})")
            .ToList();

        if (unsupported.Count > 0)
        {
            BlockingError = $"No rate table covers the province of employment for "
                            + $"{string.Join(", ", unsupported)}. Correct it on the Employees page, "
                            + "or leave them out of this run.";
            return false;
        }

        try
        {
            // Checked before the draft is built, like the provinces above, since the engine refuses what it can't work out.
            if (IsUnitedStates && _usPayroll.Unsupported(data, payDate, chosen) is { Count: > 0 } usUnsupported)
            {
                BlockingError = string.Join(" ", usUnsupported.Select(r => UsRefusal(r, payDate)));
                return false;
            }

            DateTime start = PeriodStart?.DateTime.Date ?? payDate;
            DateTime end = PeriodEnd?.DateTime.Date ?? payDate;
            _draft = IsUnitedStates
                ? _usPayroll.CreateDraft(data, payDate, start, end, chosen)
                : _payroll.CreateDraft(data, payDate, start, end, chosen);

            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunDrafted, TelemetryRegionFor(Region));
        }
        catch (UsPayrollNotSupportedException ex)
        {
            _draft = null;
            BlockingError = UsCantWorkOut(ex);
            return false;
        }
        catch (Exception ex)
        {
            // A backstop for anything the check above did not anticipate. Refusing to start the
            // run and saying so beats taking the window down with the draft half built.
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.BuildDraft");
            _draft = null;
            BlockingError = IsUnitedStates ? UsTablesFault() : $"This pay run could not be calculated: {ex.Message}";
            return false;
        }

        if (_draft == null)
        {
            // GetForDate returned null. Never fall back to another edition: the figures would
            // look plausible and be wrong.
            RefreshRateEdition();
            return false;
        }

        BlockingError = string.Empty;
        BuildAmountRows(data);
        return true;
    }

    /// <summary>
    /// Drops everything the previous run left behind.
    ///
    /// Detaching the handlers matters as much as clearing the list: a discarded row that is
    /// still subscribed keeps driving recalculation for a draft it no longer belongs to.
    /// </summary>
    private void ResetRunState()
    {
        ClearAmountRows();
        ShowTipColumns = false;
        AmountsError = string.Empty;
        ReviewRows.Clear();
        Warnings.Clear();
        HasWarnings = false;
        TotalGross = CurrencyService.Format(0m);
        TotalNetPay = CurrencyService.Format(0m);
        TotalMileage = CurrencyService.Format(0m);
        HasMileage = false;
        TotalRemittance = CurrencyService.Format(0m);
        TotalWithheld = CurrencyService.Format(0m);
        TotalEmployerShare = CurrencyService.Format(0m);
        TotalCost = CurrencyService.Format(0m);
        TotalCostCaption = "Gross plus your share of taxes".Translate();
        RemittanceDueNote = string.Empty;
        NetPayDueNote = string.Empty;
    }

    private void ClearAmountRows()
    {
        foreach (PayRunAmountRow existing in AmountRows)
        {
            existing.Changed -= OnAmountChanged;
        }

        AmountRows.Clear();
    }

    private void BuildAmountRows(CompanyData data)
    {
        // What has already been typed, keyed by employee.
        var typed = AmountRows.ToDictionary(
            r => r.EmployeeId,
            r => (r.Hours, r.Bonus, r.VacationPay, r.VacationPaidOut, r.IncludeMileage, r.OvertimeHours, r.SickHours, r.CardTipsText, r.CashTipsText),
            StringComparer.Ordinal);

        ClearAmountRows();

        if (_draft == null)
        {
            return;
        }

        foreach (PayRunLine line in _draft.Lines)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            bool hourly = employee?.PayType == PayType.Hourly;

            var row = new PayRunAmountRow
            {
                EmployeeId = line.EmployeeId,
                EmployeeName = line.EmployeeName,
                IsHourly = hourly,
                IsUnitedStates = IsUnitedStates,
                ShowOvertime = IsUnitedStates && hourly,
                ShowSick = IsUnitedStates && employee?.Us?.SickLeave != null,
                GetsTips = IsUnitedStates && employee?.Us?.GetsTips == true,
                RateNote = employee == null
                    ? string.Empty
                    : hourly
                        ? $"{CurrencyService.Format(employee.PayRate)} / hour"
                        : $"{CurrencyService.Format(employee.PayRate)} / year",
                UnitLabel = hourly ? "hrs".Translate() : string.Empty,
                MoneySign = hourly ? string.Empty : CurrencyService.CurrentSymbol,
                Hours = string.Empty,
                BasePay = hourly ? string.Empty : line.BasePay.ToString("0.00", CultureInfo.CurrentCulture),
                Bonus = string.Empty,
                VacationPay = string.Empty,

                // Vacation pay on someone's last cheque is almost always the payout of what they did not take.
                VacationPaidOut = employee?.EndDate is { } leaving && leaving.Date <= _draft.PeriodEnd.Date,
                MileageText = line.Mileage > 0 ? CurrencyService.Format(line.Mileage) : string.Empty,
            };

            // Restored before the handler is attached, so putting the figures back does not
            // trigger a recalculation per field; the one below covers the whole rebuild.
            if (typed.TryGetValue(line.EmployeeId, out var previous))
            {
                row.Hours = previous.Hours;
                row.Bonus = previous.Bonus;
                row.VacationPay = previous.VacationPay;
                row.VacationPaidOut = previous.VacationPaidOut;
                row.IncludeMileage = previous.IncludeMileage;
                row.OvertimeHours = previous.OvertimeHours;
                row.SickHours = previous.SickHours;
                row.CardTipsText = previous.CardTipsText;
                row.CashTipsText = previous.CashTipsText;
            }

            row.Changed += OnAmountChanged;
            AmountRows.Add(row);
        }

        ShowTipColumns = AmountRows.Any(r => r.GetsTips);

        // The same pair the amount-changed handler runs, or the rows show an empty Gross until the first keystroke even though the figures are known.
        Recalculate();
        UpdateGrossTotal();
    }

    private void OnAmountChanged(object? sender, EventArgs e)
    {
        Recalculate();
        UpdateGrossTotal();
    }

    private static string UsCantWorkOut(UsPayrollNotSupportedException ex) => UsCantWorkOut(ex.Message.TrimEnd('.'));

    private static string UsCantWorkOut(string names) =>
        "US payroll can't be worked out yet for {0}. Leave them out of this run, or check back after an update.".TranslateFormat(names);

    // Only a state missing from the tables waits for new rates; a work state or area the owner can fix sends them to the employee.
    private static string UsRefusal(UsPayRefusal refusal, DateTime payDate) => refusal.Kind switch
    {
        UsPayRefusalKind.NoWorkState =>
            "{0} has no work state. Add one on the Employees page, or leave them out of this run.".TranslateFormat(refusal.EmployeeName),
        UsPayRefusalKind.NotAUsState =>
            "{0} works in {1}, which isn't a US state. Correct their work state on the Employees page, or leave them out of this run."
                .TranslateFormat(refusal.EmployeeName, refusal.Detail),
        UsPayRefusalKind.AreaChanged when refusal.Detail.Length == 0 =>
            "A local tax area for {0} ended or changed. Edit them on the Employees page and pick their local tax again, or leave them out of this run."
                .TranslateFormat(refusal.EmployeeName),
        UsPayRefusalKind.AreaChanged =>
            "The local tax area {0} for {1} ended or changed. Edit them on the Employees page and pick their local tax again, or leave them out of this run."
                .TranslateFormat(refusal.Detail, refusal.EmployeeName),
        UsPayRefusalKind.StateNotInTables =>
            "US payroll can't be worked out yet for {0}, since {1} isn't in the US payroll tables for {2}. Leave them out of this run, or check back after the rates are updated."
                .TranslateFormat(refusal.EmployeeName, refusal.Detail, $"{payDate:d MMMM yyyy}"),
        _ => UsCantWorkOut($"{refusal.EmployeeName} ({refusal.Detail})"),
    };

    /// <summary>Pushes the typed amounts onto the draft and re-runs the deductions; false when the engine can't work them out.</summary>
    private bool Recalculate()
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (_draft == null || data == null)
        {
            return false;
        }

        foreach (PayRunLine line in _draft.Lines)
        {
            PayRunAmountRow? row = AmountRows.FirstOrDefault(r => r.EmployeeId == line.EmployeeId);
            if (row == null)
            {
                continue;
            }

            line.HoursWorked = Parse(row.Hours);
            line.Bonus = Parse(row.Bonus);
            line.VacationPay = IsUnitedStates ? 0m : Parse(row.VacationPay);
            line.VacationPaidOut = !IsUnitedStates && row.VacationPaidOut;

            if (IsUnitedStates)
            {
                line.Us ??= new UsPayLine();
                line.Us.OvertimeHours = Parse(row.OvertimeHours);
                line.Us.SickHours = Parse(row.SickHours);
                line.Us.CardTips = row.GetsTips ? row.CardTips : 0m;
                line.Us.CashTips = row.GetsTips ? row.CashTips : 0m;
            }

            // A salaried person's base pay stays editable, since a mid-period start or an
            // unpaid day is entered by adjusting it.
            if (!row.IsHourly)
            {
                line.BasePay = Parse(row.BasePay);
            }

            // Ticking again asks for the owed trips afresh, since a Pay back may have paid some of them meanwhile.
            if (!PaysMileage(row))
            {
                MileagePayback.ClearMileage(line);
            }
            else if (line.MileageTrips.Count == 0)
            {
                MileagePayback.FillLine(data, _draft, line);
            }
        }

        if (IsUnitedStates)
        {
            try
            {
                _usPayroll.Recalculate(data, _draft);
            }
            catch (UsPayrollNotSupportedException ex)
            {
                return RefuseAmounts(UsCantWorkOut(ex));
            }
            catch (Exception ex)
            {
                // A fault in the rate data is refused like a rule the app can't work out yet, so the window stays usable.
                App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.UsRecalculate");
                return RefuseAmounts(UsTablesFault());
            }
        }
        else
        {
            _payroll.Recalculate(data, _draft);
        }

        AmountsError = string.Empty;
        foreach (PayRunAmountRow row in AmountRows)
        {
            PayRunLine? line = _draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId);
            row.GrossDisplay = line == null ? CurrencyService.Format(0) : CurrencyService.Format(line.GrossPay);
        }

        return true;
    }

    // The owner can't act on an exception's own text, so a US run's fault is put as what they can do about it.
    private static string UsTablesFault() =>
        "US payroll couldn't work out this pay run because of a problem in the payroll tables. Check back after the rates are updated.".Translate();

    // The draft is left half worked out, so its figures are blanked rather than shown as if they were right.
    private bool RefuseAmounts(string message)
    {
        AmountsError = message;
        foreach (PayRunAmountRow row in AmountRows)
        {
            row.GrossDisplay = string.Empty;
        }

        return false;
    }

    private void UpdateGrossTotal() =>
        TotalGross = AmountsError.Length > 0 ? string.Empty : CurrencyService.Format(_draft?.TotalGross ?? 0m);

    // Only a row that showed mileage and is still ticked pays it, so the run never pays trips nobody saw.
    private static bool PaysMileage(PayRunAmountRow? row) => row is { IncludeMileage: true, MileageText.Length: > 0 };

    #endregion

    #region Step 3: the review

    private void BuildReview()
    {
        ReviewRows.Clear();
        Warnings.Clear();

        CompanyData? data = App.CompanyManager?.CompanyData;
        if (_draft == null || data == null)
        {
            return;
        }

        PayrollRateTable? rates = IsUnitedStates ? null : _rates.GetForDate(_draft.PayDate);

        AddOverlapWarning(data);
        AddEarlierPayReminders(data);

        if (IsUnitedStates)
        {
            BuildUsReview();
            return;
        }

        foreach (PayRunLine line in _draft.Lines)
        {
            bool quebec = CraFormat.IsQuebec(line.Province);

            ReviewRows.Add(new PayRunReviewRow
            {
                EmployeeName = line.EmployeeName,
                Gross = CurrencyService.Format(line.GrossPay),
                Cpp = CurrencyService.Format(line.CppEmployee + line.Cpp2Employee),

                // Quebec's pension money is QPP, stored in the CPP fields because it is the same column, but naming it CPP on the review would misstate it.
                CppLabel = quebec ? "QPP" : "CPP",
                Ei = CurrencyService.Format(line.EiEmployee),

                // Without this the breakdown does not add up to the net pay beside it for a
                // Quebec employee, because QPIP is withheld and was shown nowhere.
                Qpip = CurrencyService.Format(line.QpipEmployee),
                HasQpip = line.QpipEmployee != 0m,
                FederalTax = CurrencyService.Format(line.FederalTax),
                ProvincialTax = CurrencyService.Format(line.ProvincialTax),
                ProvincialTaxLabel = $"{line.Province} tax",
                Mileage = CurrencyService.Format(line.Mileage),
                HasMileage = line.Mileage != 0m,

                // What the employee receives, as on the pay stub, so the mileage in the breakdown adds up to it.
                NetPay = CurrencyService.Format(line.TotalPaid),
            });

            AddWarningsFor(data, line, rates);
        }

        HasWarnings = Warnings.Count > 0;

        TotalNetPay = CurrencyService.Format(_draft.TotalNetPay + _draft.TotalMileage);
        TotalMileage = CurrencyService.Format(_draft.TotalMileage);
        HasMileage = _draft.TotalMileage != 0m;
        TotalRemittance = CurrencyService.Format(_draft.TotalRemittance);
        TotalWithheld = CurrencyService.Format(_draft.TotalWithheld);
        TotalEmployerShare = CurrencyService.Format(_draft.TotalEmployerShare);
        TotalCost = CurrencyService.Format(_draft.TotalCost);
        NetPayDueNote = "Due to your employees on {0}.".TranslateFormat($"{_draft.PayDate:d MMMM yyyy}");

        // CRA runs four schedules, so this follows the employer's assigned type rather than
        // assuming the 15th. An accelerated remitter's real deadline can be three weeks earlier.
        RemitterType remitter = data.Settings.Company.RemitterType;

        // The deadline for the period this pay date falls IN. NextRemittance answers a different
        // question, "which deadline has not passed yet", and returns the previous period's.
        DateTime due = PayrollService.RemittanceDueFor(_draft.PayDate, remitter);

        // Quebec income tax, QPP and QPIP are paid to Revenu Quebec, so for a Quebec employee the
        // total above is two payments and the note names both.
        decimal quebecShare = _draft.QuebecRemittance;

        RemittanceDueNote = quebecShare == 0m
            ? $"Due to CRA by {due:d MMMM yyyy}."
            : $"{CurrencyService.Format(_draft.CraRemittance)} due to CRA by {due:d MMMM yyyy}, "
              + $"{CurrencyService.Format(quebecShare)} to Revenu Quebec.";
    }

    private void AddEarlierPayReminders(CompanyData data)
    {
        if (_draft == null)
        {
            return;
        }

        foreach (PayRunLine line in _draft.Lines)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            if (employee != null && _payroll.NeedsEarlierPayReminder(data, employee, _draft.PeriodStart, _draft.PayDate))
            {
                Warnings.Add(IsUnitedStates
                    ? "If {0} was paid earlier this year, enter that pay under Earlier this year so limits and W-2s are right."
                        .TranslateFormat(employee.Name)
                    : "{0} could have been paid earlier this year. If they were, enter that pay under Earlier this year so limits and slips are right."
                        .TranslateFormat(employee.Name));
            }
        }
    }

    private void BuildUsReview()
    {
        if (_draft == null)
        {
            return;
        }

        foreach (PayRunLine line in _draft.Lines)
        {
            var row = new PayRunReviewRow
            {
                EmployeeName = line.EmployeeName,
                Gross = CurrencyService.Format(line.GrossPay),
                IsUnitedStates = true,
                Mileage = CurrencyService.Format(line.Mileage),
                HasMileage = line.Mileage != 0m,
                NetPay = CurrencyService.Format(line.TotalPaid),
            };

            foreach (UsDeductionLine d in line.Us?.Deductions ?? [])
            {
                row.UsLines.Add(new PayRunReviewLine(DeductionName(d.Kind), CurrencyService.Format(d.Amount)));
            }

            foreach (UsTaxLine t in (line.Us?.Taxes ?? []).Where(t => t.Employee != 0m))
            {
                row.UsLines.Add(new PayRunReviewLine(TaxName(t), CurrencyService.Format(t.Employee)));
            }

            // Cash tips are in gross but not in net pay, so the breakdown takes them off again.
            if (line.CashTips != 0m)
            {
                row.UsLines.Add(new PayRunReviewLine("Cash tips (already received)".Translate(), CurrencyService.Format(line.CashTips)));
            }

            foreach (UsDeductionLine d in (line.Us?.Deductions ?? []).Where(d => d.ReducedBy > 0m))
            {
                row.Notes.Add("{0} reduced by {1} so take-home pay isn't below zero."
                    .TranslateFormat(DeductionName(d.Kind), CurrencyService.Format(d.ReducedBy)));
            }

            // A local line is cut only when it is a flat fee, which gives way whole; a state or federal line loses its extra withholding.
            foreach (UsTaxLine t in (line.Us?.Taxes ?? []).Where(t => t.ReducedBy > 0m))
            {
                row.Notes.Add(t.Code.StartsWith("local:", StringComparison.Ordinal)
                    ? "{0} reduced by {1} so take-home pay isn't below zero.".TranslateFormat(TaxName(t), CurrencyService.Format(t.ReducedBy))
                    : "{0}: extra withholding reduced by {1} so take-home pay isn't below zero."
                        .TranslateFormat(TaxName(t), CurrencyService.Format(t.ReducedBy)));
            }

            decimal collected = (line.Us?.Taxes ?? []).Sum(t => t.CollectedForEarlier);
            if (collected != 0m)
            {
                row.Notes.Add("Includes {0} of tax on earlier tips that couldn't be taken then."
                    .TranslateFormat(CurrencyService.Format(collected)));
            }

            ReviewRows.Add(row);
            AddTipWarnings(line);
        }

        HasWarnings = Warnings.Count > 0;

        TotalNetPay = CurrencyService.Format(_draft.TotalNetPay + _draft.TotalMileage);
        TotalMileage = CurrencyService.Format(_draft.TotalMileage);
        HasMileage = _draft.TotalMileage != 0m;

        // Taxes only, so the figure matches what the agencies are paid; the deductions show on each employee's row.
        TotalRemittance = CurrencyService.Format(_draft.TotalRemittance);
        TotalWithheld = CurrencyService.Format(_draft.TotalWithheld);
        TotalEmployerShare = CurrencyService.Format(_draft.TotalEmployerShare);
        TotalCost = CurrencyService.Format(_draft.TotalCost);

        // Cash tips are already in the employees' hands, so the total cost leaves them out and the caption says so.
        TotalCostCaption = _draft.TotalCashTips > 0m
            ? "Gross less cash tips, plus your share of taxes".Translate()
            : "Gross plus your share of taxes".Translate();
        NetPayDueNote = "Due to your employees on {0}.".TranslateFormat($"{_draft.PayDate:d MMMM yyyy}");
        RemittanceDueNote = string.Empty;
    }

    /// <summary>Names the tax on tips this pay leaves short, drops, or gives up collecting.</summary>
    private void AddTipWarnings(PayRunLine line)
    {
        List<UsTaxLine> taxes = line.Us?.Taxes ?? [];

        string Named(Func<UsTaxLine, decimal> amount) => string.Join(", ",
            taxes.Where(t => amount(t) > 0m).Select(t => $"{TaxName(t)} {CurrencyService.Format(amount(t))}"));

        if (Named(t => t.TipShortfall) is { Length: > 0 } shortfall)
        {
            Warnings.Add("{0}: not all the tax on tips could be taken from this pay ({1}). A later pay can collect it until {2}, and what is still short then goes on the W-2."
                .TranslateFormat(line.EmployeeName, shortfall, $"{UsTips.CollectBy(_draft!.PayDate):d MMMM yyyy}"));
        }

        if (Named(t => t.Uncollected) is { Length: > 0 } uncollected)
        {
            Warnings.Add("{0}: some tax on tips couldn't be taken from this pay and won't be collected later ({1})."
                .TranslateFormat(line.EmployeeName, uncollected));
        }

        if (Named(t => t.WrittenOff) is { Length: > 0 } writtenOff)
        {
            Warnings.Add("{0}: the time to collect tax on earlier tips has passed ({1}), so it goes on the W-2."
                .TranslateFormat(line.EmployeeName, writtenOff));
        }
    }

    /// <summary>A tax line's name in the user's language; program and local area names are kept as the payroll tables give them.</summary>
    private static string TaxName(UsTaxLine tax)
    {
        string[] parts = tax.Code.Split(':');
        return parts[0] switch
        {
            UsTaxCodes.Federal => "Federal income tax".Translate(),
            UsTaxCodes.SocialSecurity => "Social Security".Translate(),
            UsTaxCodes.Medicare => "Medicare".Translate(),
            "state" when parts.Length > 1 => "{0} income tax".TranslateFormat(UsStates.Name(parts[1])),
            "sui" when parts.Length > 1 => "{0} unemployment tax".TranslateFormat(UsStates.Name(parts[1])),
            _ => tax.Name,
        };
    }

    private static string DeductionName(UsDeductionKind kind) => kind switch
    {
        UsDeductionKind.Traditional401k => "401(k)".Translate(),
        UsDeductionKind.SimpleIra => "SIMPLE IRA".Translate(),
        UsDeductionKind.Section125Health => "Health insurance (Section 125)".Translate(),
        _ => "HSA".Translate(),
    };

    /// <summary>
    /// Says so when somebody in this run has already been paid for a period that overlaps this
    /// one.
    ///
    /// A warning and not a refusal, deliberately. Paying the same period twice is usually a
    /// mistake and occasionally exactly right: a correction after an error, or a bonus paid on
    /// its own. Nothing in the data distinguishes the two, so blocking would be wrong the first
    /// time somebody genuinely needs a second run, and there would be no way past it.
    ///
    /// Overlap rather than an exact match, because 3 to 16 August followed by 10 to 23 August
    /// pays a week twice just as surely and is far harder to notice by eye.
    ///
    /// A voided run does not count. Voiding is how a run is undone, so its period has not been
    /// paid, and warning about it would send the employer looking for something that is no
    /// longer there.
    /// </summary>
    private void AddOverlapWarning(CompanyData data)
    {
        if (_draft == null)
        {
            return;
        }

        DateTime start = _draft.PeriodStart.Date;
        DateTime end = _draft.PeriodEnd.Date;

        AddDistantPayDateWarning(start, end);
        var paying = _draft.Lines.Select(l => l.EmployeeId).ToHashSet(StringComparer.Ordinal);

        foreach (PayRun run in data.PayRuns)
        {
            if (run.Id == _draft.Id
                || run.Status != PayRunStatus.Approved
                || run.VoidsPayRunId is { Length: > 0 }
                || run.PeriodStart.Date > end
                || run.PeriodEnd.Date < start
                || !run.Lines.Any(l => paying.Contains(l.EmployeeId)))
            {
                continue;
            }

            Warnings.Add($"{run.Id} already paid {run.PeriodStart:d MMM} to {run.PeriodEnd:d MMM yyyy}, "
                         + "which overlaps this period. Continue only if this run is meant to be on top of it.");
        }
    }

    /// <summary>
    /// Says so when the pay date is nowhere near the period it pays for.
    ///
    /// The two are only loosely related by design: the pay date picks the CRA edition and the
    /// period never enters the arithmetic at all, so a period two years from its pay date
    /// calculates without complaint. It is also precisely what a mistyped year looks like, and
    /// the year is the digit nobody re-reads.
    ///
    /// Ninety days, and only measured forwards from the end of the period, because paying weeks
    /// after a period ends is ordinary and paying BEFORE it ends is a legitimate advance. A
    /// warning rather than a refusal: correcting an old period is a real thing to do, and the
    /// app cannot tell a deliberate one from a typo.
    /// </summary>
    private void AddDistantPayDateWarning(DateTime periodStart, DateTime periodEnd)
    {
        if (_draft == null)
        {
            return;
        }

        DateTime payDate = _draft.PayDate.Date;

        if (payDate >= periodStart.AddDays(-90) && payDate <= periodEnd.AddDays(90))
        {
            return;
        }

        Warnings.Add($"The pay date is {payDate:d MMM yyyy} but the period runs "
                     + $"{periodStart:d MMM yyyy} to {periodEnd:d MMM yyyy}. Check the year if that "
                     + "was not deliberate.");
    }

    /// <summary>
    /// Flags anything that changes the numbers without being visible on the row: a maximum
    /// reached partway through the period, or a missing TD1.
    /// </summary>
    private void AddWarningsFor(CompanyData data, PayRunLine line, PayrollRateTable? rates)
    {
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        if (employee == null || rates == null)
        {
            return;
        }

        PayrollYearToDate ytd = _payroll.YearToDateFor(data, employee.Id, _draft, includeLaterRuns: true);

        // Quebec runs its own plans at its own maximums, so the figure to compare against is not the federal one.
        bool quebec = CraFormat.IsQuebec(employee.Province);
        QuebecRates? qc = quebec ? rates.Quebec : null;

        decimal pensionMax = qc?.Qpp.MaxContributionEmployee ?? rates.Cpp.MaxContributionEmployee;
        decimal eiMax = qc?.EiMaxPremiumEmployee ?? rates.Ei.MaxPremiumEmployee;

        if (!employee.IsCppExempt && ytd.CppEmployee + line.CppEmployee >= pensionMax)
        {
            Warnings.Add($"{employee.Name} has reached the {(quebec ? "QPP" : "CPP")} maximum for the year.");
        }

        // Counted the way the calculation counts it, or someone who moved into or out of Quebec
        // this year is told too early, or never.
        decimal eiSoFar = ytd.EiCountedIn(quebec, rates.Ei.RateEmployee, rates.Ei.QuebecRateEmployee);
        if (!employee.IsEiExempt && Math.Round(eiSoFar + line.EiEmployee, 2, MidpointRounding.AwayFromZero) >= eiMax)
        {
            Warnings.Add($"{employee.Name} has reached the EI maximum for the year.");
        }

        if (quebec && ytd.QpipEmployee + line.QpipEmployee >= (qc?.Qpip.MaxPremiumEmployee ?? decimal.MaxValue))
        {
            Warnings.Add($"{employee.Name} has reached the QPIP maximum for the year.");
        }

        if (employee.FederalClaimAmount == 0 && employee.ProvincialClaimAmount == 0
            && !employee.FederalClaimIsZero && !employee.ProvincialClaimIsZero)
        {
            Warnings.Add($"{employee.Name} has no TD1 on file, so the basic personal amount is used.");
        }

        // Quebec is held outside the provinces table, so asking that table alone reported a
        // fully supported jurisdiction as missing on every Quebec run.
        if (!_payroll.Supports(_draft?.PayDate ?? DateTime.Today, employee.Province))
        {
            Warnings.Add($"{employee.Name} works in {employee.Province}, which has no rate table loaded.");
        }
    }

    #endregion

    #region Approve

    private void Approve()
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (_draft == null || data == null)
        {
            return;
        }

        PayRun run = _draft;

        // Worked out again, since a Pay back recorded while the window was open may have paid some of these trips already.
        foreach (PayRunLine line in run.Lines)
        {
            if (PaysMileage(AmountRows.FirstOrDefault(r => r.EmployeeId == line.EmployeeId)))
            {
                MileagePayback.FillLine(data, run, line);
            }
            else
            {
                MileagePayback.ClearMileage(line);
            }
        }

        data.PayRuns.Add(run);

        List<Core.Models.Transactions.Expense> expenses = IsUnitedStates
            ? _usPayroll.ApproveAndRecord(data, run)
            : _payroll.ApproveAndRecord(data, run);

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, TelemetryRegionFor(Region));
        if (run.TotalMileage > 0)
        {
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.MileagePaidBack, "payroll");
        }

        App.CompanyManager?.MarkAsChanged();

        // Undo has to take the expenses with it, otherwise the wages stay in the books after
        // the run they came from is gone.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Approve pay run {run.Id}",
            () =>
            {
                data.PayRuns.RemoveRecord(run);
                PayrollService.RemoveWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                PayRunChanged?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                data.PayRuns.RestoreRecord(run);
                PayrollService.RestoreWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                PayRunChanged?.Invoke(this, EventArgs.Empty);
            }));

        _draft = null;
        IsRunModalOpen = false;
        PayRunChanged?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    internal static decimal Parse(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out decimal d) ? d : 0m;
}

/// <summary>One employee on the step 1 checklist.</summary>
public partial class PayRunEmployeeSelection : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    private bool _isSelected = true;
}

/// <summary>One employee's editable amounts on step 2.</summary>
public partial class PayRunAmountRow : ObservableObject
{
    /// <summary>Raised on any amount edit so the owning modal re-runs the deductions.</summary>
    public event EventHandler? Changed;

    [ObservableProperty]
    private string _employeeId = string.Empty;

    [ObservableProperty]
    private string _employeeName = string.Empty;

    [ObservableProperty]
    private bool _isHourly;

    [ObservableProperty]
    private bool _isUnitedStates;

    /// <summary>US overtime is typed for hourly employees only.</summary>
    [ObservableProperty]
    private bool _showOvertime;

    /// <summary>US sick hours are typed for anyone who tracks sick leave; a salaried employee's pay stays the same.</summary>
    [ObservableProperty]
    private bool _showSick;

    [ObservableProperty]
    private string _overtimeHours = string.Empty;

    [ObservableProperty]
    private string _sickHours = string.Empty;

    /// <summary>Tips are typed only for an employee who gets them.</summary>
    [ObservableProperty]
    private bool _getsTips;

    [ObservableProperty]
    private string _cardTipsText = string.Empty;

    [ObservableProperty]
    private string _cashTipsText = string.Empty;

    /// <summary>Tips paid out on this check.</summary>
    public decimal CardTips
    {
        get => PayRunModalsViewModel.Parse(CardTipsText);
        set => CardTipsText = value.ToString(CultureInfo.CurrentCulture);
    }

    /// <summary>Tips the employee already has in hand.</summary>
    public decimal CashTips
    {
        get => PayRunModalsViewModel.Parse(CashTipsText);
        set => CashTipsText = value.ToString(CultureInfo.CurrentCulture);
    }

    [ObservableProperty]
    private string _rateNote = string.Empty;

    /// <summary>
    /// What the amount box is measured in: hours for an hourly employee, money for a salaried
    /// one. Sits beside the box because the column serves both and a placeholder disappears the
    /// moment anything is typed, which is precisely when the reader is checking what they
    /// entered.
    /// </summary>
    [ObservableProperty]
    private string _unitLabel = string.Empty;

    /// <summary>The currency sign in front of a salaried employee's pay box, the money counterpart of "hrs".</summary>
    [ObservableProperty]
    private string _moneySign = string.Empty;

    [ObservableProperty]
    private string _hours = string.Empty;

    [ObservableProperty]
    private string _basePay = string.Empty;

    [ObservableProperty]
    private string _bonus = string.Empty;

    [ObservableProperty]
    private string _vacationPay = string.Empty;

    /// <summary>The vacation pay is for vacation not taken, so income tax treats it like a bonus.</summary>
    [ObservableProperty]
    private bool _vacationPaidOut;

    [ObservableProperty]
    private string _grossDisplay = string.Empty;

    /// <summary>The tax-free mileage the employee is owed up to the end of the period, or empty when they are owed none.</summary>
    [ObservableProperty]
    private string _mileageText = string.Empty;

    [ObservableProperty]
    private bool _includeMileage = true;

    partial void OnHoursChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnOvertimeHoursChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnSickHoursChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnCardTipsTextChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnCashTipsTextChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnBasePayChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnBonusChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnVacationPayChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnVacationPaidOutChanged(bool value) => Changed?.Invoke(this, EventArgs.Empty);
    partial void OnIncludeMileageChanged(bool value) => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>One employee's breakdown on step 3.</summary>
public partial class PayRunReviewRow : ObservableObject
{
    [ObservableProperty]
    private string _employeeName = string.Empty;

    [ObservableProperty]
    private string _gross = string.Empty;

    [ObservableProperty]
    private string _cpp = string.Empty;

    /// <summary>CPP, or QPP in Quebec. Carried as text so no new translation key is needed.</summary>
    [ObservableProperty]
    private string _cppLabel = "CPP";

    [ObservableProperty]
    private string _ei = string.Empty;

    [ObservableProperty]
    private string _qpip = string.Empty;

    /// <summary>Quebec only, so the row is absent rather than nil everywhere else.</summary>
    [ObservableProperty]
    private bool _hasQpip;

    [ObservableProperty]
    private string _federalTax = string.Empty;

    [ObservableProperty]
    private string _provincialTax = string.Empty;

    [ObservableProperty]
    private string _provincialTaxLabel = string.Empty;

    [ObservableProperty]
    private string _mileage = string.Empty;

    [ObservableProperty]
    private bool _hasMileage;

    [ObservableProperty]
    private string _netPay = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isUnitedStates;

    /// <summary>The US deductions and employee taxes, listed in the order the stub shows them.</summary>
    public ObservableCollection<PayRunReviewLine> UsLines { get; } = [];

    /// <summary>What was cut from the usual deductions or extra withholding so take-home pay isn't below zero.</summary>
    public ObservableCollection<string> Notes { get; } = [];

    public bool HasNotes => Notes.Count > 0;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>One named amount in a US review row.</summary>
public record PayRunReviewLine(string Name, string Amount);
