using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Which program a row of India payroll setup switches on or off.</summary>
public enum IndiaProgramKind
{
    ProvidentFund,
    Esi,
    ProfessionalTax,
    WelfareFund,
    Gratuity,
    Bonus,
}

/// <summary>A drop-down under a program, such as the local body that collects a state's Professional Tax.</summary>
public sealed partial class IndiaProgramChoice(string key, string label, IReadOnlyList<string> options, int index, Action changed) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    public IReadOnlyList<string> Options { get; } = options;

    [ObservableProperty]
    private int _index = index;

    partial void OnIndexChanged(int value) => changed();
}

/// <summary>A band of the employer's own Professional Tax table, typed from its assessment order.</summary>
public sealed partial class IndiaBandRow(string upTo, string amount, Action<IndiaBandRow> remove) : ObservableObject
{
    /// <summary>Blank for the top band, which has no upper edge.</summary>
    [ObservableProperty]
    private string _upTo = upTo;

    [ObservableProperty]
    private string _amount = amount;

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>A program in India payroll setup with its switch, the note on when it is required, and any further choices.</summary>
public sealed partial class IndiaSetupProgram : ObservableObject
{
    private readonly Action _changed;

    public IndiaSetupProgram(IndiaProgramKind kind, string state, string name, bool isOn, bool canTurnOn, Action changed)
    {
        Kind = kind;
        State = state;
        Name = name;
        _isOn = isOn && canTurnOn;
        CanTurnOn = canTurnOn;
        _changed = changed;
        Choices.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChoices));
    }

    public IndiaProgramKind Kind { get; }

    /// <summary>The state code for a state levy, blank for the rest.</summary>
    public string State { get; }

    public string Name { get; }

    public bool CanTurnOn { get; }

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private bool _isOn;

    public ObservableCollection<IndiaProgramChoice> Choices { get; } = [];

    public bool HasChoices => Choices.Count > 0;

    /// <summary>A percentage the program is paid at, such as the bonus rate; null for programs without one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRate))]
    private string? _rate;

    public bool HasRate => Rate != null;

    [ObservableProperty]
    private bool _showsBands;

    public ObservableCollection<IndiaBandRow> Bands { get; } = [];

    [ObservableProperty]
    private string _error = string.Empty;

    public bool AllowsOwnTable { get; init; }

    public IReadOnlyList<string> LocalBodyIds { get; init; } = [];

    public IReadOnlyList<string> FundIds { get; init; } = [];

    public IndiaProgramChoice? Choice(string key) => Choices.FirstOrDefault(c => c.Key == key);

    [RelayCommand]
    private void AddBand() => Bands.Add(new IndiaBandRow(string.Empty, string.Empty, b => Bands.Remove(b)));

    partial void OnIsOnChanged(bool value) => _changed();
}

/// <summary>An employer registration number a state gives for one of its levies, such as Maharashtra's PTRC.</summary>
public sealed partial class IndiaRegistrationRow(string key, string label, string note, string missing, IndiaIdFormat format, string text, Action changed)
    : ObservableObject
{
    /// <summary>What the setup window lists while the number is blank.</summary>
    public string MissingText { get; } = missing;

    public string Key { get; } = key;

    public string State => Key[(Key.IndexOf(':') + 1)..];

    public string Label { get; } = label;

    public string Note { get; } = note;

    public string Example { get; } = format.Example;

    [ObservableProperty]
    private string _text = text;

    [ObservableProperty]
    private string _error = string.Empty;

    public string Cleaned => Text.Trim().ToUpperInvariant();

    public bool Check()
    {
        bool ok = Cleaned.Length == 0 || format.Pattern.Length == 0 || Regex.IsMatch(Cleaned, format.Pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        Error = ok ? string.Empty : "{0} should look like {1}.".TranslateFormat(format.Name, Example);
        return ok;
    }

    partial void OnTextChanged(string value) => changed();
}

/// <summary>The India payroll setup window (P2): the employer's codes, the pay calendar and the programs the company runs.</summary>
public partial class IndiaPayrollSetupModalViewModel : ViewModelBase
{
    /// <summary>The staff counts at which the Labour Codes make each program compulsory.</summary>
    public const int ProvidentFundStaff = 20;
    public const int EsiStaff = 10;
    public const int GratuityStaff = 10;
    public const int BonusStaff = 20;

    private static readonly Regex PfCodeShape = new("^[A-Z]{5}[0-9]{10}$", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex EsiCodeShape = new("^[0-9]{17}$", RegexOptions.None, TimeSpan.FromSeconds(1));

    private readonly IndiaPayrollRateService _rates;
    private bool _loading;
    private string _snapshot = string.Empty;
    private int _openRequests;
    private IndiaPayrollRateTable? _table;
    private Dictionary<string, int> _staff = [];

    public IndiaPayrollSetupModalViewModel(IndiaPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? IndiaPayrollRateService.Shared;
        AsOf = asOf;
        Missing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasMissing));
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Raised after a save or its undo, so the pages showing payroll can refresh.</summary>
    public event EventHandler? SetupSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static string StaysCovered(int staff) =>
        "Once registered, you stay covered even if you later have fewer than {0} employees.".TranslateFormat(staff);

    private IndiaPayrollRateTable? Rates =>
        _rates.IsLoaded ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault() : null;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoadingRates;

    [ObservableProperty]
    private string _tan = string.Empty;

    [ObservableProperty]
    private string _pfCode = string.Empty;

    [ObservableProperty]
    private string _pfCodeError = string.Empty;

    [ObservableProperty]
    private string _esiCode = string.Empty;

    [ObservableProperty]
    private string _esiCodeError = string.Empty;

    public string PfStaysCovered { get; } = StaysCovered(ProvidentFundStaff);

    public string EsiStaysCovered { get; } = StaysCovered(EsiStaff);

    public ObservableCollection<IndiaRegistrationRow> Registrations { get; } = [];

    public IReadOnlyList<string> WorkingDayChoices { get; } =
        ["Monday to Friday".Translate(), "Monday to Saturday".Translate(), "Every day".Translate()];

    [ObservableProperty]
    private int _workingDaysIndex = 1;

    public IReadOnlyList<string> PayDayChoices { get; } =
        ["Last working day of the month".Translate(), "Last day of the month".Translate(), "7th of the next month".Translate()];

    [ObservableProperty]
    private int _payDayIndex;

    public IReadOnlyList<string> UnpaidDayChoices { get; } =
        ["1 ÷ days in the month".Translate(), "1 ÷ 30".Translate(), "1 ÷ 26 working days".Translate()];

    [ObservableProperty]
    private int _unpaidDayIndex;

    [ObservableProperty]
    private string _minimumWage = string.Empty;

    [ObservableProperty]
    private string _minimumWageError = string.Empty;

    /// <summary>The kinds of business, in the order of <see cref="IndiaBusinessKind"/>.</summary>
    public IReadOnlyList<string> BusinessKindChoices { get; } =
    [
        "Company".Translate(), "Partnership firm or LLP".Translate(), "Trader registered for GST".Translate(),
        "Shop or other establishment".Translate(), "Factory".Translate(), "Other profession or trade".Translate(),
    ];

    /// <summary>The kind of business as a place in <see cref="BusinessKindChoices"/>; -1 until chosen.</summary>
    [ObservableProperty]
    private int _businessKindIndex = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBusinessQuestions))]
    private bool _showsBusinessKind;

    [ObservableProperty]
    private string _businessKindNote = string.Empty;

    [ObservableProperty]
    private string _turnover = string.Empty;

    [ObservableProperty]
    private string _turnoverError = string.Empty;

    [ObservableProperty]
    private string _turnoverLabel = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBusinessQuestions))]
    private bool _showsTurnover;

    [ObservableProperty]
    private string _turnoverNote = string.Empty;

    /// <summary>What the business runs, in the order of <see cref="IndiaEstablishmentKind"/>.</summary>
    public IReadOnlyList<string> EstablishmentKindChoices { get; } =
    [
        "Shop or office".Translate(), "Factory".Translate(), "Motor transport".Translate(), "Tramway".Translate(),
        "Plantation".Translate(), "Workshop".Translate(), "Society or trust".Translate(),
    ];

    [ObservableProperty]
    private int _establishmentKindIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBusinessQuestions))]
    private bool _showsEstablishmentKind;

    [ObservableProperty]
    private string _establishmentKindNote = string.Empty;

    [ObservableProperty]
    private bool _microEnterprise;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBusinessQuestions))]
    private bool _showsMicroEnterprise;

    [ObservableProperty]
    private string _microEnterpriseNote = string.Empty;

    /// <summary>True when the rules of a state the business has staff in read any of the questions about the business.</summary>
    public bool HasBusinessQuestions => ShowsBusinessKind || ShowsTurnover || ShowsEstablishmentKind || ShowsMicroEnterprise;

    public ObservableCollection<IndiaSetupProgram> Programs { get; } = [];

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
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIndiaRates");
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
    private void OpenSalaryComponents() => IndiaPayrollWindows.OpenSalaryComponents();

    #region Loading

    private void Load()
    {
        _loading = true;
        try
        {
            CompanyData? data = Data;
            IndiaPayrollSetup setup = data?.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
            IndiaPayrollRateTable? rates = Rates;
            string tan = data?.Settings.Company.India?.Tan ?? string.Empty;
            Tan = tan.Length > 0 ? tan : "Not added yet".Translate();
            PfCode = setup.PfEstablishmentCode;
            EsiCode = setup.EsiEmployerCode;
            WorkingDaysIndex = (int)setup.WorkingDays;
            PayDayIndex = (int)setup.PayDay;
            UnpaidDayIndex = (int)setup.UnpaidDayBasis;
            MinimumWage = setup.MinimumWage is { } wage ? IndiaFieldText.Rupees(wage) : string.Empty;
            PfCodeError = EsiCodeError = MinimumWageError = TurnoverError = string.Empty;

            // Edit Company's business type and last year's turnover answer the questions until payroll setup records its own answers.
            IndiaStateLevySetup levies = setup.StateLevies;
            BusinessKindIndex = (levies.BusinessKind ?? KindOf(data?.Settings.Company.BusinessType)) is { } kind ? (int)kind : -1;
            Turnover = (levies.Turnover ?? data?.Settings.Company.India?.TurnoverLastYear) is { } turnover ? IndiaFieldText.Rupees(turnover) : string.Empty;
            EstablishmentKindIndex = (int)levies.EstablishmentKind;
            MicroEnterprise = levies.MicroEnterprise;

            List<string> states = IndiaWorkStates.Of(data);
            Dictionary<string, int> staff = IndiaWorkStates.Staff(data);
            int total = staff.Values.Sum();
            _table = rates;
            _staff = staff;

            Registrations.Clear();
            Programs.Clear();

            decimal ceiling = rates?.ProvidentFund.CeilingOn(Today) ?? rates?.ProvidentFund.WageCeilings.MaxBy(c => c.From)?.Amount ?? 0m;
            IndiaSetupProgram pf = AddProgram(IndiaProgramKind.ProvidentFund, string.Empty, "Provident Fund (EPFO)".Translate(), setup.ProvidentFund, true,
                Threshold(total, ProvidentFundStaff));
            pf.Choices.Add(new IndiaProgramChoice("aboveCeiling", "PF on wages above {0}".TranslateFormat(IndiaPayText.Rupees(ceiling)),
                ["No".Translate(), "Yes".Translate()], setup.PfAboveCeiling ? 1 : 0, Refresh));
            AddProgram(IndiaProgramKind.Esi, string.Empty, "ESI".Translate(), setup.Esi, true, Threshold(total, EsiStaff));

            foreach (string state in states)
                AddProfessionalTax(data, setup, rates, state);
            foreach (string state in states)
                AddWelfareFund(setup, rates, state);

            AddProgram(IndiaProgramKind.Gratuity, string.Empty, "Gratuity".Translate(), setup.Gratuity, true, Threshold(total, GratuityStaff));
            IndiaSetupProgram bonus = AddProgram(IndiaProgramKind.Bonus, string.Empty, "Bonus".Translate(), setup.Bonus, true, Threshold(total, BonusStaff));
            bonus.Rate = setup.BonusPercent.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally
        {
            _loading = false;
        }

        Refresh();
        _snapshot = FormSnapshot();
    }

    private IndiaSetupProgram AddProgram(IndiaProgramKind kind, string state, string name, bool isOn, bool canTurnOn, string note)
    {
        var program = new IndiaSetupProgram(kind, state, name, isOn, canTurnOn, Refresh) { Note = note };
        Programs.Add(program);
        return program;
    }

    private static string Threshold(int staff, int required) => staff >= required
        ? "Required: you have {0} employees.".TranslateFormat(staff)
        : "By choice: required at {0} employees".TranslateFormat(required);

    private void AddProfessionalTax(CompanyData? data, IndiaPayrollSetup setup, IndiaPayrollRateTable? rates, string state)
    {
        IndiaStateLevySetup levies = setup.StateLevies;
        string stateName = RegionCodes.NameOf("India", state).Translate();
        IndiaProfessionalTaxRates? pt = rates?.ProfessionalTaxFor(state, Today);
        if (pt is not { Levied: true })
        {
            AddProgram(IndiaProgramKind.ProfessionalTax, state, "Professional Tax, {0}".TranslateFormat(stateName), false, false,
                "{0} has no Professional Tax.".TranslateFormat(stateName));
            return;
        }

        string key = IndiaStatutoryCodes.ProfessionalTax(state);
        if (pt.EmployerRegistration is { } format)
        {
            Registrations.Add(new IndiaRegistrationRow(key, "Professional Tax employer no.".Translate(), "{0} ({1})".TranslateFormat(stateName, format.Name),
                "Add your Professional Tax employer number for {0}.".TranslateFormat(stateName), format, levies.Registrations.GetValueOrDefault(key) ?? string.Empty, Refresh));
        }

        List<string> bodyIds = [.. pt.LocalBodies.Select(b => b.Id)];
        List<string> bodyNames = [.. pt.LocalBodies.Select(b => b.Name)];
        if (pt.CustomBandsAllowed)
        {
            if (bodyIds.Count == 0)
            {
                bodyIds.Add(string.Empty);
                bodyNames.Add("The state's table".Translate());
            }

            bodyIds.Add(IndiaProfessionalTaxRates.CustomLocalBodyId);
            bodyNames.Add("Your own table, from your assessment order".Translate());
        }

        var program = new IndiaSetupProgram(IndiaProgramKind.ProfessionalTax, state, "Professional Tax, {0}".TranslateFormat(stateName),
            !levies.ProfessionalTaxOff.Contains(state, StringComparer.OrdinalIgnoreCase), true, Refresh)
        {
            Note = DuesNote(pt, LastYearTax(data, state)),
            AllowsOwnTable = pt.CustomBandsAllowed,
            LocalBodyIds = bodyIds,
        };
        Programs.Add(program);

        if (bodyIds.Count > 0)
        {
            string chosen = levies.ProfessionalTaxLocalBodies.GetValueOrDefault(state) ?? pt.DefaultLocalBody ?? string.Empty;
            int index = Math.Max(0, bodyIds.FindIndex(id => string.Equals(id, chosen, StringComparison.OrdinalIgnoreCase)));
            program.Choices.Add(new IndiaProgramChoice("localBody",
                pt.LocalBodies.Count > 0 ? "Local body that collects it".Translate() : "Figures used".Translate(), bodyNames, index, Refresh));
        }

        if (pt.LumpSum is { } lump)
        {
            bool once = levies.ProfessionalTaxLumpSumStates.Contains(state, StringComparer.OrdinalIgnoreCase);
            program.Choices.Add(new IndiaProgramChoice("lumpSum", "How you pay".Translate(),
                ["Each month".Translate(), "Once a year, in {0}".TranslateFormat(IndiaPayText.MonthName(lump.Month))], once ? 1 : 0, Refresh));
        }

        foreach (IndiaPtBand band in levies.ProfessionalTaxCustomBands.GetValueOrDefault(state) ?? [])
        {
            program.Bands.Add(new IndiaBandRow(band.Edge is { } edge ? IndiaFieldText.Rupees(edge) : string.Empty, IndiaFieldText.Rupees(band.Amount),
                b => program.Bands.Remove(b)));
        }
    }

    private void AddWelfareFund(IndiaPayrollSetup setup, IndiaPayrollRateTable? rates, string state)
    {
        IndiaStateLevySetup levies = setup.StateLevies;
        string stateName = RegionCodes.NameOf("India", state).Translate();
        List<string> funds = rates?.LabourWelfareFundsOf(state) ?? [];
        string fund = levies.WelfareFunds.GetValueOrDefault(state) ?? funds.FirstOrDefault() ?? string.Empty;
        IndiaLabourWelfareFundRates? lwf = rates?.LabourWelfareFundFor(state, Today, fund);
        if (lwf is not { Levied: true })
        {
            AddProgram(IndiaProgramKind.WelfareFund, state, "Labour Welfare Fund, {0}".TranslateFormat(stateName), false, false,
                "{0} has no Labour Welfare Fund.".TranslateFormat(stateName));
            return;
        }

        string key = IndiaStatutoryCodes.LabourWelfareFund(state);
        if (lwf.EmployerRegistration is { } format)
        {
            Registrations.Add(new IndiaRegistrationRow(key, "Labour Welfare Fund employer no.".Translate(), "{0} ({1})".TranslateFormat(stateName, format.Name),
                "Add your Labour Welfare Fund employer number for {0}.".TranslateFormat(stateName), format, levies.Registrations.GetValueOrDefault(key) ?? string.Empty, Refresh));
        }

        var program = new IndiaSetupProgram(IndiaProgramKind.WelfareFund, state, "Labour Welfare Fund, {0}".TranslateFormat(stateName),
            !levies.WelfareFundOff.Contains(state, StringComparer.OrdinalIgnoreCase), true, Refresh)
        {
            FundIds = funds,
        };
        Programs.Add(program);

        if (funds.Count > 1)
        {
            List<string> names = funds.Select(f => rates!.LabourWelfareFundFor(state, Today, f) is { } version
                ? version.Covers is { Length: > 0 } covers ? $"{version.AgencyNameOrDefault()}: {covers.Translate()}" : version.AgencyNameOrDefault()
                : f).ToList();
            int index = Math.Max(0, funds.FindIndex(f => string.Equals(f, fund, StringComparison.OrdinalIgnoreCase)));
            program.Choices.Add(new IndiaProgramChoice("fund", "Fund your business pays into".Translate(), names, index, Refresh));
        }
    }

    /// <summary>When the state's return falls due, in the words the setup window shows, for the band last year's tax puts the business in.</summary>
    private string DuesNote(IndiaProfessionalTaxRates pt, decimal lastYearTax)
    {
        List<IndiaLevyDue> dues = pt.Dues.Where(d => d.AppliesTo(lastYearTax)).ToList();
        IndiaLevyDue? due = dues.FirstOrDefault(d => d.Task != IndiaDueTask.Pay) ?? dues.FirstOrDefault();
        if (due == null)
            return "Required.".Translate();

        bool returns = due.Task != IndiaDueTask.Pay;
        int periods = due.PeriodEndMonths.Count;
        string when = periods switch
        {
            1 => (returns ? "Required. Return yearly by {0}" : "Required. Pay yearly by {0}").TranslateFormat(
                due.DueDate(Today).ToString("d MMMM", CultureInfo.InvariantCulture)),
            0 or 12 => (returns ? "Required. Return monthly by day {0} of the next month" : "Required. Pay monthly by day {0} of the next month").TranslateFormat(due.Day),
            _ => (returns ? "Required. Return every {0} months by day {1} of the month after" : "Required. Pay every {0} months by day {1} of the month after")
                .TranslateFormat(12 / periods, due.Day),
        };

        return due.LastYearTaxUnder is { } under
            ? "{0} (last year's tax was under {1}).".TranslateFormat(when, IndiaPayText.Rupees(under))
            : due.LastYearTaxAtLeast is { } atLeast
                ? "{0} (last year's tax was {1} or more).".TranslateFormat(when, IndiaPayText.Rupees(atLeast))
                : when + ".";
    }

    /// <summary>The Professional Tax recorded pay runs took in the state over the last tax year.</summary>
    private decimal LastYearTax(CompanyData? data, string state)
    {
        DateTime start = IndiaTaxYear.Start(Today).AddYears(-1);
        DateTime end = IndiaTaxYear.Start(Today).AddDays(-1);
        string code = IndiaStatutoryCodes.ProfessionalTax(state);
        return data?.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= start && r.PayDate.Date <= end)
            .SelectMany(r => r.Lines)
            .Where(l => l.India != null)
            .SelectMany(l => l.India!.Statutory)
            .Where(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase))
            .Sum(s => s.Employee) ?? 0m;
    }

    /// <summary>The kind of business Edit Company's business type settles, or null for one that could be several, such as a sole proprietor.</summary>
    private static IndiaBusinessKind? KindOf(string? businessType) => businessType switch
    {
        CompanyInfo.LimitedCompany or CompanyInfo.Corporation => IndiaBusinessKind.Company,
        CompanyInfo.Partnership or CompanyInfo.Llp => IndiaBusinessKind.Firm,
        _ => null,
    };

    #endregion

    #region Working out

    partial void OnPfCodeChanged(string value) => Refresh();

    partial void OnEsiCodeChanged(string value) => Refresh();

    partial void OnBusinessKindIndexChanged(int value) => Refresh();

    partial void OnEstablishmentKindIndexChanged(int value) => Refresh();

    partial void OnMicroEnterpriseChanged(bool value) => Refresh();

    private IndiaBusinessKind? ChosenKind => BusinessKindIndex >= 0 && BusinessKindIndex < BusinessKindChoices.Count ? (IndiaBusinessKind)BusinessKindIndex : null;

    private IndiaEstablishmentKind ChosenEstablishment => (IndiaEstablishmentKind)Math.Clamp(EstablishmentKindIndex, 0, EstablishmentKindChoices.Count - 1);

    /// <summary>Updates the list of what's still needed and which choices show, as the form changes.</summary>
    private void Refresh()
    {
        if (_loading)
            return;

        foreach (IndiaSetupProgram program in Programs.Where(p => p.AllowsOwnTable))
        {
            IndiaProgramChoice? body = program.Choice("localBody");
            program.ShowsBands = program.IsOn && body != null && body.Index >= 0 && body.Index < program.LocalBodyIds.Count
                                 && program.LocalBodyIds[body.Index] == IndiaProfessionalTaxRates.CustomLocalBodyId;
        }

        RefreshBusinessQuestions();

        var missing = new List<string>();
        if (Data?.Settings.Company.India?.Tan is not { Length: > 0 })
            missing.Add("Add your TAN in Edit Company.".Translate());
        if (IsOn(IndiaProgramKind.ProvidentFund) && PfCode.Trim().Length == 0)
            missing.Add("Add your PF establishment code.".Translate());
        if (IsOn(IndiaProgramKind.Esi) && EsiCode.Trim().Length == 0)
            missing.Add("Add your ESI employer code.".Translate());
        foreach (IndiaRegistrationRow row in Registrations.Where(r => r.Cleaned.Length == 0))
        {
            bool on = Programs.Any(p => p.IsOn && p.State == row.State
                                        && (row.Key.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal)
                                            ? p.Kind == IndiaProgramKind.ProfessionalTax
                                            : p.Kind == IndiaProgramKind.WelfareFund));
            if (on)
                missing.Add(row.MissingText);
        }

        if (!missing.SequenceEqual(Missing))
        {
            Missing.Clear();
            foreach (string item in missing)
                Missing.Add(item);
        }
    }

    private bool IsOn(IndiaProgramKind kind) => Programs.Any(p => p.Kind == kind && p.IsOn);

    /// <summary>Shows each question about the business where a state that is switched on reads it, and the welfare fund notes for the answers.</summary>
    private void RefreshBusinessQuestions()
    {
        IndiaBusinessKind? kind = ChosenKind;
        List<string> byKind = [], byTurnover = [], byEstablishment = [], micro = [];
        foreach (IndiaSetupProgram program in Programs.Where(p => p.CanTurnOn && p.State.Length > 0))
        {
            string stateName = RegionCodes.NameOf("India", program.State).Translate();
            if (program.Kind == IndiaProgramKind.ProfessionalTax && program.IsOn
                && _table?.ProfessionalTaxFor(program.State, Today)?.BusinessOwnTax is { } business)
            {
                if (business.Entries.Any(e => e.Kinds.Count > 0))
                    byKind.Add(stateName);
                if (business.Entries.Any(e => e.ByTurnover.Count > 0 && (kind is not { } known || e.Kinds.Count == 0 || e.Kinds.Contains(known))))
                    byTurnover.Add(stateName);
            }
            else if (program.Kind == IndiaProgramKind.WelfareFund && WelfareFundOf(program) is { } lwf)
            {
                program.Note = WelfareFundNote(lwf, program.State, stateName);
                if (!program.IsOn)
                    continue;
                if (lwf.MinimumEmployeesByKind.Count > 0 || lwf.FactoriesAlwaysCovered)
                    byEstablishment.Add(stateName);
                if (lwf.ExcludesMicroEnterprises)
                    micro.Add(stateName);
            }
        }

        ShowsBusinessKind = byKind.Count > 0;
        BusinessKindNote = "Sets your business's own Professional Tax in {0}.".TranslateFormat(IndiaPayText.List(byKind));
        ShowsTurnover = byTurnover.Count > 0;
        TurnoverLabel = kind == IndiaBusinessKind.Other ? "Yearly gross income".Translate() : "Yearly turnover".Translate();
        TurnoverNote = "Bands your business's own Professional Tax in {0}.".TranslateFormat(IndiaPayText.List(byTurnover));
        ShowsEstablishmentKind = byEstablishment.Count > 0;
        EstablishmentKindNote = "Sets how many staff bring you into the Labour Welfare Fund in {0}.".TranslateFormat(IndiaPayText.List(byEstablishment));
        ShowsMicroEnterprise = micro.Count > 0;
        MicroEnterpriseNote = "The Labour Welfare Fund leaves out micro enterprises in {0}.".TranslateFormat(IndiaPayText.List(micro));
    }

    /// <summary>The welfare fund the row's state charges, the one picked where the state has more than one.</summary>
    private IndiaLabourWelfareFundRates? WelfareFundOf(IndiaSetupProgram program)
    {
        IndiaProgramChoice? choice = program.Choice("fund");
        string? fund = choice != null && choice.Index >= 0 && choice.Index < program.FundIds.Count ? program.FundIds[choice.Index] : program.FundIds.FirstOrDefault();
        return _table?.LabourWelfareFundFor(program.State, Today, fund);
    }

    /// <summary>Whether the business has to join the state's welfare fund, from its staff there, what it runs and whether it is a micro enterprise.</summary>
    private string WelfareFundNote(IndiaLabourWelfareFundRates lwf, string state, string stateName)
    {
        if (MicroEnterprise && lwf.ExcludesMicroEnterprises)
            return "Not required: micro enterprises are left out.".Translate();
        if (lwf.MinimumEmployeesFor(ChosenEstablishment) is not { } minimum || minimum <= 0)
            return "Required.".Translate();
        return _staff.GetValueOrDefault(state) >= minimum
            ? "Required at {0} employees.".TranslateFormat(minimum)
            : "Not required until you have {0} employees in {1}.".TranslateFormat(minimum, stateName);
    }

    private string FormSnapshot() => string.Join('\u001f',
        PfCode, EsiCode, WorkingDaysIndex, PayDayIndex, UnpaidDayIndex, MinimumWage, BusinessKindIndex, Turnover, EstablishmentKindIndex, MicroEnterprise,
        string.Join(';', Registrations.Select(r => r.Text)),
        string.Join(';', Programs.Select(p => $"{p.IsOn}:{p.Rate}:{string.Join(',', p.Choices.Select(c => c.Index))}:{string.Join(',', p.Bands.Select(b => b.UpTo + "/" + b.Amount))}")));

    #endregion

    #region Saving

    private bool Validate(out decimal? minimumWage, out decimal? turnover, out decimal bonusPercent, out Dictionary<string, List<IndiaPtBand>> bands)
    {
        minimumWage = null;
        turnover = null;
        bonusPercent = 0m;
        bands = new Dictionary<string, List<IndiaPtBand>>(StringComparer.OrdinalIgnoreCase);
        bool ok = true;

        string pf = PfCode.Trim().ToUpperInvariant();
        PfCodeError = pf.Length > 0 && !PfCodeShape.IsMatch(pf) ? "A PF establishment code is 5 letters and 10 digits, like MHPUN0123456000.".Translate() : string.Empty;
        string esi = IndianIds.Clean(EsiCode);
        EsiCodeError = esi.Length > 0 && !EsiCodeShape.IsMatch(esi) ? "An ESI employer code is 17 digits, like 33000123450001001.".Translate() : string.Empty;
        ok &= PfCodeError.Length == 0 && EsiCodeError.Length == 0;

        MinimumWageError = string.Empty;
        if (MinimumWage.Trim().Length > 0)
        {
            if (IndiaFieldText.ParseRupees(MinimumWage) is { } wage && wage > 0m)
                minimumWage = wage;
            else
            {
                MinimumWageError = "Enter the monthly minimum wage, like 13,450.".Translate();
                ok = false;
            }
        }

        TurnoverError = string.Empty;
        if (ShowsTurnover && Turnover.Trim().Length > 0)
        {
            if (IndiaFieldText.ParseRupees(Turnover) is { } amount)
                turnover = amount;
            else
            {
                TurnoverError = "Enter the yearly amount in rupees, like 25,00,000.".Translate();
                ok = false;
            }
        }

        foreach (IndiaRegistrationRow row in Registrations)
            ok &= row.Check();

        foreach (IndiaSetupProgram program in Programs)
        {
            program.Error = string.Empty;
            if (program.Kind == IndiaProgramKind.Bonus)
            {
                if (decimal.TryParse(program.Rate?.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal rate)
                    && IndiaLeaving.ExactBonusPercent(rate) is var exact && exact >= IndiaLeaving.OneTwelfthPercent && exact <= 20m)
                    bonusPercent = exact;
                else
                {
                    program.Error = "Bonus is between 8.33% and 20% of wages.".Translate();
                    ok = false;
                }
            }

            if (program.ShowsBands)
            {
                List<IndiaPtBand>? table = Bands(program);
                if (table == null)
                {
                    program.Error = "Enter each band's top pay and tax as numbers, lowest first, with the last band's top left blank.".Translate();
                    ok = false;
                }
                else
                    bands[program.State] = table;
            }
        }

        return ok;
    }

    /// <summary>The employer's own table as typed, or null when a band is unreadable or out of order.</summary>
    private static List<IndiaPtBand>? Bands(IndiaSetupProgram program)
    {
        var bands = new List<IndiaPtBand>();
        decimal last = -1m;
        for (int i = 0; i < program.Bands.Count; i++)
        {
            IndiaBandRow row = program.Bands[i];
            bool top = i == program.Bands.Count - 1;
            if (IndiaFieldText.ParseRupees(row.Amount) is not { } amount || amount < 0m)
                return null;
            decimal? upTo = IndiaFieldText.ParseRupees(row.UpTo);
            if ((upTo == null && !top) || (upTo is { } edge && edge <= last))
                return null;
            last = upTo ?? last;
            bands.Add(new IndiaPtBand { UpTo = upTo, Amount = amount });
        }

        return bands.Count > 0 ? bands : null;
    }

    [RelayCommand]
    private void Save()
    {
        if (IsLoadingRates || !IsOpen || Data is not { } data)
            return;
        if (!Validate(out decimal? minimumWage, out decimal? turnover, out decimal bonusPercent, out Dictionary<string, List<IndiaPtBand>> bands))
            return;

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ??= new IndiaPayrollSetup();
        IndiaPayrollSetup before = Copy(setup);

        setup.PfEstablishmentCode = PfCode.Trim().ToUpperInvariant();
        setup.EsiEmployerCode = IndianIds.Clean(EsiCode);
        setup.WorkingDays = (IndiaWorkingDays)Math.Clamp(WorkingDaysIndex, 0, 2);
        setup.PayDay = (IndiaPayDay)Math.Clamp(PayDayIndex, 0, 2);
        setup.UnpaidDayBasis = (IndiaUnpaidDayBasis)Math.Clamp(UnpaidDayIndex, 0, 2);
        setup.MinimumWage = minimumWage;

        // An answer only counts once the window shows its question, so one filled in from Edit Company isn't saved unseen.
        if (ShowsBusinessKind)
            setup.StateLevies.BusinessKind = ChosenKind;
        if (ShowsTurnover)
            setup.StateLevies.Turnover = turnover;
        setup.StateLevies.EstablishmentKind = ChosenEstablishment;
        setup.StateLevies.MicroEnterprise = MicroEnterprise;
        foreach (IndiaSetupProgram program in Programs)
            Apply(setup, program, bonusPercent, bands);
        foreach (IndiaRegistrationRow row in Registrations)
        {
            if (row.Cleaned.Length > 0)
                setup.StateLevies.Registrations[row.Key] = row.Cleaned;
            else
                setup.StateLevies.Registrations.Remove(row.Key);
        }

        IndiaPayrollSetup after = Copy(setup);
        HistoryFields.IndiaPayrollSetup.Note(before, after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Change payroll setup",
            () => Restore(data, before),
            () => Restore(data, after)));

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        SetupSaved?.Invoke(this, EventArgs.Empty);
    }

    private static void Apply(IndiaPayrollSetup setup, IndiaSetupProgram program, decimal bonusPercent, Dictionary<string, List<IndiaPtBand>> bands)
    {
        IndiaStateLevySetup levies = setup.StateLevies;
        string state = program.State;
        switch (program.Kind)
        {
            case IndiaProgramKind.ProvidentFund:
                setup.ProvidentFund = program.IsOn;
                setup.PfAboveCeiling = program.Choice("aboveCeiling")?.Index == 1;
                break;
            case IndiaProgramKind.Esi:
                setup.Esi = program.IsOn;
                break;
            case IndiaProgramKind.Gratuity:
                setup.Gratuity = program.IsOn;
                break;
            case IndiaProgramKind.Bonus:
                setup.Bonus = program.IsOn;
                setup.BonusPercent = bonusPercent;
                break;
            case IndiaProgramKind.ProfessionalTax when program.CanTurnOn:
                SetIn(levies.ProfessionalTaxOff, state, !program.IsOn);
                if (program.Choice("localBody") is { } body && body.Index >= 0 && body.Index < program.LocalBodyIds.Count
                    && program.LocalBodyIds[body.Index] is { Length: > 0 } bodyId)
                    levies.ProfessionalTaxLocalBodies[state] = bodyId;
                else
                    levies.ProfessionalTaxLocalBodies.Remove(state);
                if (program.Choice("lumpSum") is { } lump)
                    SetIn(levies.ProfessionalTaxLumpSumStates, state, lump.Index == 1);
                if (bands.TryGetValue(state, out List<IndiaPtBand>? table))
                    levies.ProfessionalTaxCustomBands[state] = table;
                else if (!program.ShowsBands)
                    levies.ProfessionalTaxCustomBands.Remove(state);
                break;
            case IndiaProgramKind.WelfareFund when program.CanTurnOn:
                SetIn(levies.WelfareFundOff, state, !program.IsOn);
                if (program.Choice("fund") is { } fund && fund.Index >= 0 && fund.Index < program.FundIds.Count)
                    levies.WelfareFunds[state] = program.FundIds[fund.Index];
                break;
        }
    }

    private static void SetIn(List<string> states, string state, bool present)
    {
        states.RemoveAll(s => string.Equals(s, state, StringComparison.OrdinalIgnoreCase));
        if (present)
            states.Add(state);
    }

    private static IndiaPayrollSetup Copy(IndiaPayrollSetup setup) =>
        JsonSerializer.Deserialize<IndiaPayrollSetup>(JsonSerializer.Serialize(setup))!;

    /// <summary>Puts back everything but the salary components, which their own window saves and undoes.</summary>
    private void Restore(CompanyData data, IndiaPayrollSetup from)
    {
        IndiaPayrollSetup copy = Copy(from);
        copy.Components = data.Settings.Company.IndiaPayroll?.Components ?? copy.Components;
        copy.StateLevies.Registrations = new Dictionary<string, string>(copy.StateLevies.Registrations, StringComparer.OrdinalIgnoreCase);
        copy.StateLevies.ProfessionalTaxCustomBands = new Dictionary<string, List<IndiaPtBand>>(copy.StateLevies.ProfessionalTaxCustomBands, StringComparer.OrdinalIgnoreCase);
        copy.StateLevies.ProfessionalTaxLocalBodies = new Dictionary<string, string>(copy.StateLevies.ProfessionalTaxLocalBodies, StringComparer.OrdinalIgnoreCase);
        copy.StateLevies.WelfareFunds = new Dictionary<string, string>(copy.StateLevies.WelfareFunds, StringComparer.OrdinalIgnoreCase);
        data.Settings.Company.IndiaPayroll = copy;
        App.CompanyManager?.MarkAsChanged();
        SetupSaved?.Invoke(this, EventArgs.Empty);
    }

    #endregion
}
