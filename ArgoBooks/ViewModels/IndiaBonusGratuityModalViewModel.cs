using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>An employee's line on the Bonus tab, ticked to pay their bonus in the next pay run.</summary>
public sealed partial class IndiaBonusPayRow : ObservableObject
{
    public required string EmployeeId { get; init; }

    public required string Employee { get; init; }

    public required string CanGetIt { get; init; }

    public required string Wages { get; init; }

    public required string Bonus { get; init; }

    public bool IsEligible { get; init; }

    /// <summary>The bonus still to pay, which a pay run would add.</summary>
    public decimal Owed { get; init; }

    /// <summary>Someone still on the payroll with bonus still to pay; a leaver's bonus is paid in their final settlement.</summary>
    public bool CanPay { get; init; }

    [ObservableProperty]
    private bool _isSelected;

    internal Action? Changed { get; init; }

    partial void OnIsSelectedChanged(bool value) => Changed?.Invoke();
}

/// <summary>An employee's line on the Gratuity tab: what they would get if they left on the day shown.</summary>
public sealed class IndiaGratuityRow
{
    public required string Employee { get; init; }

    public required string Joined { get; init; }

    public required string Service { get; init; }

    public string CountsAs { get; init; } = "";

    public bool HasCountsAs => CountsAs.Length > 0;

    public string CodeWages { get; init; } = "";

    public string Gratuity { get; init; } = "";

    /// <summary>Why nothing is due yet, such as "Not yet: needs 5 years", in place of the two amounts.</summary>
    public string NotYet { get; init; } = "";

    public bool IsDue => NotYet.Length == 0;
}

/// <summary>A gratuity a final settlement left for later, with the button that pays it.</summary>
public sealed class IndiaGratuityOwedRow
{
    public required string Text { get; init; }

    public required IRelayCommand PayCommand { get; init; }
}

/// <summary>The Bonus and gratuity window: the year's statutory bonus so far for each employee, and the gratuity each would get on leaving.</summary>
public partial class IndiaBonusGratuityModalViewModel : ViewModelBase
{
    private readonly IndiaPayrollRateService _rates;
    private readonly IndiaFinalSettlement _settlement;
    private readonly Func<bool> _hasPayroll;
    private decimal _percent;
    private string _year = string.Empty;
    private bool _filling;

    /// <param name="hasPayroll">Whether the plan unlocks payroll; null asks the app.</param>
    public IndiaBonusGratuityModalViewModel(IndiaPayrollRateService? rates = null, DateTime? asOf = null, Func<bool>? hasPayroll = null)
    {
        _rates = rates ?? IndiaPayrollRateService.Shared;
        _settlement = new IndiaFinalSettlement(_rates);
        _hasPayroll = hasPayroll ?? (() => App.HasPayrollFeatures);
        AsOf = asOf;
    }

    /// <summary>The day the window counts as today, which picks the bonus year and the day a gratuity is paid on.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Raised after a gratuity is paid and after its undo or redo, so the Pay Runs page reloads.</summary>
    public event EventHandler? PayRunChanged;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBonusTab), nameof(IsGratuityTab))]
    private int _tab;

    public bool IsBonusTab => Tab == 0;

    public bool IsGratuityTab => Tab == 1;

    [ObservableProperty]
    private string _bonusTitle = string.Empty;

    [ObservableProperty]
    private string _bonusPercent = string.Empty;

    [ObservableProperty]
    private string _bonusRange = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBonusError))]
    private string _bonusError = string.Empty;

    public bool HasBonusError => BonusError.Length > 0;

    [ObservableProperty]
    private string _bonusPayBy = string.Empty;

    [ObservableProperty]
    private string _bonusTotal = string.Empty;

    [ObservableProperty]
    private string _bonusRequired = string.Empty;

    [ObservableProperty]
    private string _gratuityAsOf = string.Empty;

    [ObservableProperty]
    private string _gratuityFormula = string.Empty;

    [ObservableProperty]
    private string _gratuityCeiling = string.Empty;

    [ObservableProperty]
    private string _gratuityTotal = string.Empty;

    [ObservableProperty]
    private string _gratuityRequired = string.Empty;

    [ObservableProperty]
    private string _gratuityFixedTerm = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddToPayRunCommand))]
    private bool _canAddToPayRun;

    public ObservableCollection<IndiaBonusPayRow> BonusRows { get; } = [];

    public ObservableCollection<IndiaGratuityRow> GratuityRows { get; } = [];

    public ObservableCollection<IndiaGratuityOwedRow> GratuityOwed { get; } = [];

    [ObservableProperty]
    private bool _hasGratuityOwed;

    public void Open(int tab = 0)
    {
        Tab = tab;
        BonusError = string.Empty;
        IsOpen = true;

        // A business that hasn't saved payroll setup pays bonus at the setup's default, as its pay runs and settlements do.
        IndiaPayrollSetup setup = Data?.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        _filling = true;
        _percent = setup.BonusPercent;
        BonusPercent = setup.BonusPercent.ToString("0.##", CultureInfo.CurrentCulture);
        _filling = false;

        if (_rates.IsLoaded)
        {
            Fill();
            return;
        }

        RatesLoaded = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIndiaRates");
        }

        if (IsOpen)
            Fill();
    }

    /// <summary>Closes the window, keeping a changed bonus percentage in payroll setup.</summary>
    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        if (Data is not { } data || (data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup()).BonusPercent == _percent || HasBonusError)
            return;

        decimal before = (data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup()).BonusPercent, after = _percent;

        // Undoing a Payroll setup save swaps in a copy of the setup, so each step finds the setup the company holds then.
        void Set(decimal percent)
        {
            (data.Settings.Company.IndiaPayroll ??= new IndiaPayrollSetup()).BonusPercent = percent;
            App.CompanyManager?.MarkAsChanged();
        }

        Set(after);
        HistoryFields.Note(HistoryFields.IndiaBonusPercentChange(before, after));
        App.UndoRedoManager.RecordAction(new DelegateAction("Change bonus percentage", () => Set(before), () => Set(after)));
    }

    partial void OnBonusPercentChanged(string value)
    {
        if (_filling)
            return;
        IndiaLeavingRules rules = Rules();
        bool parsed = decimal.TryParse(value.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal typed);
        decimal percent = IndiaLeaving.ExactBonusPercent(typed);
        if (!parsed || percent < rules.BonusMinimumPercent || percent > rules.BonusMaximumPercent)
        {
            BonusError = "Enter a percentage from {0} to {1}.".TranslateFormat(Number(rules.BonusMinimumPercent), Number(rules.BonusMaximumPercent));
            RefreshCanAdd();
            return;
        }

        BonusError = string.Empty;
        _percent = percent;
        FillBonus();
    }

    private IndiaLeavingRules Rules() => (_rates.IsLoaded ? _rates.GetForDate(AsOfDay(Data)) : null)?.Leaving ?? new IndiaLeavingRules();

    /// <summary>The end of the last month paid, which the year so far runs to, or today before any pay run.</summary>
    private DateTime AsOfDay(CompanyData? data) =>
        data?.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 } && r.Lines.Any(l => l.India is { Settlement: null }))
            .Select(r => (DateTime?)r.PeriodEnd.Date)
            .Max() ?? Today;

    private void Fill()
    {
        FillBonus();
        FillGratuity();
    }

    #region Bonus

    private void FillBonus()
    {
        BonusRows.Clear();
        if (Data is not { } data || _rates.GetForDate(AsOfDay(data)) is not { } table)
            return;

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        IndiaLeavingRules rules = table.Leaving;
        DateTime through = BonusThrough(data, table);
        _year = IndiaTaxYear.Label(through);
        DateTime yearStart = IndiaTaxYear.Start(through);

        BonusTitle = "Bonus for {0} at".TranslateFormat(_year);
        BonusRange = "{0}% is the legal minimum, {1}% the most.".TranslateFormat(Number(rules.BonusMinimumPercent), Number(rules.BonusMaximumPercent));
        decimal cap = Math.Max(rules.BonusCalculationCeiling, setup.MinimumWage ?? 0m);
        string payBy = IndiaPayText.LongDate(IndiaLeaving.BonusPayBy(through, rules));
        BonusPayBy = setup.MinimumWage > rules.BonusCalculationCeiling
            ? "Pay by {0}. Worked out on Code wages up to the {1} minimum wage.".TranslateFormat(payBy, IndiaPayText.Rupees(cap))
            : "Pay by {0}. Worked out on Code wages up to {1} a month.".TranslateFormat(payBy, IndiaPayText.Rupees(cap));

        decimal total = 0m;
        foreach (Employee employee in data.Employees.Where(e => (e.StartDate is not { } joined || joined.Date <= through)
                                                               && (e.EndDate is not { } left || left.Date >= yearStart)))
        {
            IndiaBonusQuote quote = IndiaLeaving.Bonus(data, employee, table, through, _percent);
            bool leaving = employee.EndDate != null || employee.IsArchived;
            bool eligible = quote.Status == IndiaBonusStatus.Eligible;
            if (eligible)
                total += quote.Earned;
            BonusRows.Add(new IndiaBonusPayRow
            {
                EmployeeId = employee.Id,
                Employee = employee.Name,
                CanGetIt = CanGetIt(employee, quote, rules, leaving),
                Wages = eligible ? IndiaPayText.Amount(quote.Wages) : "–",
                Bonus = eligible ? IndiaPayText.Amount(quote.Earned) : "–",
                IsEligible = eligible,
                Owed = quote.Owed,
                CanPay = eligible && !leaving && quote.Owed > 0m,
                IsSelected = eligible && !leaving && quote.Owed > 0m,
                Changed = RefreshCanAdd,
            });
        }

        BonusTotal = IndiaPayText.Amount(total);
        BonusRequired = IndiaLeaving.BonusRequired(data, rules, through)
            ? "Bonus is required: the business had {0} or more employees on a day this year.".TranslateFormat(rules.BonusRequiredAtStaff)
            : setup.Bonus
                ? "Bonus is required once you have {0} employees. You've turned it on by choice.".TranslateFormat(rules.BonusRequiredAtStaff)
                : "Bonus is required once you have {0} employees. It's turned off in payroll setup.".TranslateFormat(rules.BonusRequiredAtStaff);
        RefreshCanAdd();
    }

    // The year before stays on show until its bonus is paid or its pay-by day passes, since it is the one due.
    private DateTime BonusThrough(CompanyData data, IndiaPayrollRateTable table)
    {
        DateTime asOf = AsOfDay(data);
        DateTime previousEnd = IndiaTaxYear.Start(asOf).AddDays(-1);
        if (Today > IndiaLeaving.BonusPayBy(previousEnd, table.Leaving) || _rates.GetForDate(previousEnd) is not { } previous)
            return asOf;

        bool owed = data.Employees.Where(e => e.EndDate == null && !e.IsArchived)
            .Any(e => IndiaLeaving.Bonus(data, e, previous, previousEnd, _percent).Owed > 0m);
        return owed ? previousEnd : asOf;
    }

    private static string CanGetIt(Employee employee, IndiaBonusQuote quote, IndiaLeavingRules rules, bool leaving) => quote.Status switch
    {
        IndiaBonusStatus.WagesOver => "No: wages over {0}".TranslateFormat(IndiaPayText.Rupees(rules.BonusWageCeiling)),
        IndiaBonusStatus.TooFewDays => "No: fewer than {0} days' work this year".TranslateFormat(rules.BonusMinimumDays),
        IndiaBonusStatus.Off => "No: bonus is off in payroll setup".Translate(),
        IndiaBonusStatus.Disqualified => "No: dismissed for misconduct".Translate(),
        _ when leaving => employee.India?.Gender switch
        {
            IndiaGender.Male => "Yes (paid in his final settlement)".Translate(),
            IndiaGender.Female => "Yes (paid in her final settlement)".Translate(),
            _ => "Yes (paid in the final settlement)".Translate(),
        },
        _ when quote.Paid > 0m && quote.Owed == 0m => "Yes (paid)".Translate(),
        _ when quote.Paid > 0m => "Yes ({0} already paid)".TranslateFormat(IndiaPayText.Rupees(quote.Paid)),
        _ => "Yes".Translate(),
    };

    private void RefreshCanAdd() => CanAddToPayRun = BonusRows.Any(r => r.CanPay && r.IsSelected) && !HasBonusError;

    /// <summary>Opens Run payroll with the ticked bonuses filled in, for the next pay run, which needs the payroll plan.</summary>
    [RelayCommand(CanExecute = nameof(CanAddToPayRun))]
    private void AddToPayRun()
    {
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        Dictionary<string, decimal> bonuses = BonusRows.Where(r => r.CanPay && r.IsSelected).ToDictionary(r => r.EmployeeId, r => r.Owed);
        if (bonuses.Count == 0)
            return;

        string year = _year;
        Close();
        App.IndiaPayRunModalViewModel?.OpenWithBonuses(bonuses, year);
    }

    #endregion

    #region Gratuity

    private void FillGratuity()
    {
        GratuityRows.Clear();
        GratuityOwed.Clear();
        if (Data is not { } data || _rates.GetForDate(AsOfDay(data)) is not { } table)
        {
            HasGratuityOwed = false;
            return;
        }

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        IndiaLeavingRules rules = table.Leaving;
        DateTime day = AsOfDay(data);

        GratuityAsOf = "What each employee would get if they left on {0}.".TranslateFormat(IndiaPayText.LongDate(day));
        GratuityFormula = "{0} days' wages for each year of service: Code wages × {0} ÷ {1} × years.".TranslateFormat(
            Number(rules.GratuityDaysPerYear), Number(rules.GratuityDaysPerMonth));
        GratuityCeiling = "Over 6 months counts as a full year. The most is {0}.".TranslateFormat(IndiaPayText.Rupees(rules.GratuityCeiling));

        var quotes = data.Employees
            .Where(e => !e.IsArchived && IndiaLeaving.EmployedOn(e, day))
            .Select(e => (Employee: e, Quote: IndiaLeaving.Gratuity(data, e, table, day)))
            .OrderByDescending(p => p.Quote.Amount)
            .ThenBy(p => p.Employee.StartDate ?? DateTime.MaxValue)
            .ToList();

        decimal total = 0m;
        int? shownNeeds = null;
        foreach ((Employee employee, IndiaGratuityQuote quote) in quotes)
        {
            string service = IndiaSettlementStatements.ServiceText(LanguageServiceTranslationProvider.Instance, quote.Service.Years, quote.Service.Months);
            string joinedOn = employee.StartDate is { } started ? IndiaPayText.Date(started) : string.Empty;
            if (quote.IsDue)
            {
                total += quote.Amount;
                GratuityRows.Add(new IndiaGratuityRow
                {
                    Employee = employee.Name,
                    Joined = joinedOn,
                    Service = service,
                    CountsAs = "(counts as {0})".TranslateFormat(quote.Years),
                    CodeWages = IndiaPayText.Amount(quote.CodeWages),
                    Gratuity = IndiaPayText.Amount(quote.Amount),
                });
                continue;
            }

            // The first person not yet due says what it takes, and the rest with the same rule just say not yet.
            string notYet = quote.Status switch
            {
                IndiaGratuityStatus.Off => "Not paid: gratuity is off in payroll setup".Translate(),
                _ when shownNeeds == quote.MinimumYears => "Not yet".Translate(),
                _ when quote.MinimumYears == 1 => "Not yet: needs 1 year".Translate(),
                _ => "Not yet: needs {0} years".TranslateFormat(quote.MinimumYears),
            };
            if (quote.Status == IndiaGratuityStatus.TooSoon)
                shownNeeds = quote.MinimumYears;
            GratuityRows.Add(new IndiaGratuityRow
            {
                Employee = employee.Name,
                Joined = joinedOn,
                Service = service,
                NotYet = notYet,
            });
        }

        GratuityTotal = IndiaPayText.Amount(total);
        GratuityRequired = IndiaLeaving.GratuityRequired(data, rules, day)
            ? "Gratuity is required: the business had {0} or more employees on a day in the last 12 months.".TranslateFormat(rules.GratuityRequiredAtStaff)
            : setup.Gratuity
                ? "Gratuity is required once you have {0} employees. You've turned it on by choice.".TranslateFormat(rules.GratuityRequiredAtStaff)
                : "Gratuity is required once you have {0} employees. It's turned off in payroll setup.".TranslateFormat(rules.GratuityRequiredAtStaff);
        GratuityFixedTerm = rules.GratuityFixedTermYears == 1
            ? "Fixed-term employees qualify after 1 year.".Translate()
            : "Fixed-term employees qualify after {0} years.".TranslateFormat(rules.GratuityFixedTermYears);

        foreach ((Employee employee, PayRunLine line) in IndiaFinalSettlement.GratuityOwed(data))
        {
            IndiaSettlement settlement = line.India!.Settlement!;
            GratuityOwed.Add(new IndiaGratuityOwedRow
            {
                Text = settlement.GratuityPayBy is { } by
                    ? "{0}: {1}, due by {2}".TranslateFormat(employee.Name, IndiaPayText.Rupees(settlement.Gratuity), IndiaPayText.LongDate(by))
                    : "{0}: {1}".TranslateFormat(employee.Name, IndiaPayText.Rupees(settlement.Gratuity)),
                PayCommand = new RelayCommand(() => PayGratuity(employee, line)),
            });
        }

        HasGratuityOwed = GratuityOwed.Count > 0;
    }

    /// <summary>Pays a gratuity a final settlement left for later, as a one-person pay run, which needs the payroll plan.</summary>
    internal void PayGratuity(Employee employee, PayRunLine settled)
    {
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (Data is not { } data)
            return;

        PayRun? run;
        try
        {
            run = _settlement.GratuityLater(data, employee, settled, Today);
        }
        catch (IndiaPayrollNotSupportedException ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Validation, "Payroll.IndiaGratuityLater");
            return;
        }

        if (run == null)
            return;

        IndiaSettlementApproval approval = _settlement.Approve(data, run, employee);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.India));
        App.CompanyManager?.MarkAsChanged();
        HistoryFields.Note(HistoryFields.IndiaGratuityPaid(settled.India?.Settlement?.Gratuity ?? 0m));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Pay gratuity to {0}".TranslateFormat(employee.Name),
            () =>
            {
                approval.Undo();
                App.CompanyManager?.MarkAsChanged();
                PayRunChanged?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                approval.Redo();
                App.CompanyManager?.MarkAsChanged();
                PayRunChanged?.Invoke(this, EventArgs.Empty);
            }));

        FillGratuity();
        PayRunChanged?.Invoke(this, EventArgs.Empty);
        IndiaFinalSettlementModalViewModel.ShowStatement(data, run, employee.Name);
    }

    #endregion

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
