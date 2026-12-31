using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Data;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A local tax area offered as a tick box, with its rate.</summary>
public partial class UsLocalAreaChoice : ObservableObject
{
    private readonly Action<UsLocalAreaChoice>? _picked;

    /// <param name="picked">Called when the owner ticks or unticks the box, not when the list is built.</param>
    /// <param name="isChanged">True for a saved area the tables retired or never had, which stays until the owner unticks it or picks another.</param>
    public UsLocalAreaChoice(UsLocalArea area, bool isSelected, Action<UsLocalAreaChoice>? picked = null, bool isChanged = false)
    {
        Area = area;
        IsChanged = isChanged;
        IsSelected = isSelected;
        _picked = picked;
        Text = isChanged ? area.Name : Describe(area);
        ChangedNote = isChanged ? "This tax area ended or changed. Pick their local tax again.".Translate() : string.Empty;
    }

    public UsLocalArea Area { get; }

    public bool IsChanged { get; }

    /// <summary>The area's name and its rate, such as "Philadelphia (3.75% resident, 3.44% non-resident)".</summary>
    public string Text { get; }

    public string ChangedNote { get; }

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => _picked?.Invoke(this);

    internal static string Describe(UsLocalArea area) =>
        string.IsNullOrWhiteSpace(area.RateText) ? area.Name : $"{area.Name} ({area.RateText})";
}

/// <summary>One area in a state's full list, named the way the tick boxes name it.</summary>
public sealed class UsLocalAreaOption(UsLocalArea area)
{
    public UsLocalArea Area { get; } = area;

    public string Text { get; } = UsLocalAreaChoice.Describe(area);
}

/// <summary>One box of a state or local withholding certificate, drawn from a field its tax class declares.</summary>
public partial class UsFormFieldRow : ObservableObject
{
    private readonly UsStateFormField _field;

    public UsFormFieldRow(UsStateFormField field, UsStateForm? filed)
    {
        _field = field;
        Label = field.Label.Translate();
        Help = string.IsNullOrWhiteSpace(field.Help) ? string.Empty : field.Help.Translate();
        Options = field.Options?.Select(o => o.Label.Translate()).ToList() ?? [];

        switch (field.Kind)
        {
            case UsStateFormFieldKind.Choice:
                string chosen = filed?.Choice(field.Key, string.Empty) ?? string.Empty;
                int index = field.Options?.ToList().FindIndex(o => string.Equals(o.Key, chosen, StringComparison.OrdinalIgnoreCase)) ?? -1;

                // The certificate's first option is the default when nothing was filed.
                SelectedIndex = Options.Count == 0 ? -1 : Math.Max(index, 0);
                break;
            case UsStateFormFieldKind.Toggle:
                IsOn = filed?.Toggle(field.Key) == true;
                break;
            default:
                bool answered = filed != null && filed.Choice(field.Key, string.Empty).Length > 0;
                Text = answered ? UsEmployeeModalViewModel.Invariant(filed!.Number(field.Key)) : string.Empty;
                break;
        }
    }

    public string Key => _field.Key;

    public UsStateFormFieldKind Kind => _field.Kind;

    public string Label { get; }

    public string Help { get; }

    public bool HasHelp => Help.Length > 0;

    public IReadOnlyList<string> Options { get; }

    public bool IsChoice => Kind == UsStateFormFieldKind.Choice;

    public bool IsToggle => Kind == UsStateFormFieldKind.Toggle;

    public bool IsNumber => !IsChoice && !IsToggle;

    public string Placeholder => Kind == UsStateFormFieldKind.Money ? "0.00" : "0";

    [ObservableProperty]
    private int _selectedIndex = -1;

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private bool _isOn;

    /// <summary>What is wrong with the typed value, in English, or empty when it is fine.</summary>
    public string Problem()
    {
        switch (Kind)
        {
            case UsStateFormFieldKind.Count:
                return UsEmployeeModalViewModel.TryWhole(Text, out _) ? string.Empty : UsEmployeeModalViewModel.WholeNumberError;
            case UsStateFormFieldKind.Money:
                return TryMoney(out _) ? string.Empty : UsEmployeeModalViewModel.AmountError;
            case UsStateFormFieldKind.Percent:
                if (!UsEmployeeModalViewModel.TryAmount(Text, out decimal percent))
                {
                    return UsEmployeeModalViewModel.AmountError;
                }

                return percent > 100m ? UsEmployeeModalViewModel.PercentError : string.Empty;
            default:
                return string.Empty;
        }
    }

    /// <summary>Saves the box under its key the way <see cref="UsStateForm"/> reads it back, numbers always in invariant form.</summary>
    public void WriteTo(UsStateForm form)
    {
        bool blank = string.IsNullOrWhiteSpace(Text);
        switch (Kind)
        {
            case UsStateFormFieldKind.Choice:
                if (_field.Options is { Count: > 0 } options && SelectedIndex >= 0 && SelectedIndex < options.Count)
                {
                    Save(form, options[SelectedIndex].Key);
                }

                break;
            case UsStateFormFieldKind.Toggle:
                form.Fields[Key] = IsOn ? "true" : "false";
                break;
            case UsStateFormFieldKind.Count:
                UsEmployeeModalViewModel.TryWhole(Text, out int whole);
                Save(form, blank ? string.Empty : whole.ToString(CultureInfo.InvariantCulture));
                break;
            case UsStateFormFieldKind.Money:
                TryMoney(out decimal money);
                Save(form, blank ? string.Empty : UsEmployeeModalViewModel.Invariant(money));
                break;
            default:
                UsEmployeeModalViewModel.TryAmount(Text, out decimal amount);
                Save(form, blank ? string.Empty : UsEmployeeModalViewModel.Invariant(amount));
                break;
        }
    }

    // A box the certificate fills with a decrease takes a negative amount; every other amount is 0 or more.
    private bool TryMoney(out decimal amount) => _field.AllowNegative
        ? UsEmployeeModalViewModel.TrySignedAmount(Text, out amount)
        : UsEmployeeModalViewModel.TryAmount(Text, out amount);

    // A blank answer is left out of the form, so the state's own rule for an unanswered box applies instead of a zero.
    private void Save(UsStateForm form, string value)
    {
        if (value.Length == 0)
        {
            form.Fields.Remove(Key);
        }
        else
        {
            form.Fields[Key] = value;
        }
    }

    public string Snapshot() => $"{Key}={SelectedIndex}:{Text}:{IsOn}";
}

/// <summary>One certificate on the Tax forms tab: a state's withholding form, or the form for a state's local taxes.</summary>
public partial class UsStateFormSection : ObservableObject
{
    /// <param name="hasCommonFields">True for a state income tax form, which always asks for additional withholding and the exempt box.</param>
    public UsStateFormSection(string state, string title, string note, IReadOnlyList<UsStateFormField> fields, UsStateForm? filed,
        bool hasCommonFields)
    {
        State = state;
        Title = title;
        Note = note;
        HasCommonFields = hasCommonFields;
        Fields = fields.Select(f => new UsFormFieldRow(f, filed)).ToList();
        if (hasCommonFields && filed != null)
        {
            AdditionalWithholding = UsEmployeeModalViewModel.Fmt(filed.AdditionalWithholding);
            Exempt = filed.Exempt;
        }

        foreach (UsFormFieldRow field in Fields)
        {
            field.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(UsFormFieldRow.IsOn) or nameof(UsFormFieldRow.SelectedIndex))
                {
                    AnswerChanged?.Invoke(this, EventArgs.Empty);
                }
            };
        }
    }

    /// <summary>Raised when a tick box or choice changes, since some of them, such as a reciprocity exemption, change which other forms apply.</summary>
    public event EventHandler? AnswerChanged;

    public string State { get; }

    public string Title { get; }

    public bool HasCommonFields { get; }

    public IReadOnlyList<UsFormFieldRow> Fields { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string _note = string.Empty;

    public bool HasNote => !string.IsNullOrEmpty(Note);

    [ObservableProperty]
    private string _additionalWithholding = string.Empty;

    [ObservableProperty]
    private bool _exempt;

    /// <summary>The first thing wrong with the typed values, in English, or empty.</summary>
    public string Problem()
    {
        if (HasCommonFields && !UsEmployeeModalViewModel.TryAmount(AdditionalWithholding, out _))
        {
            return UsEmployeeModalViewModel.AmountError;
        }

        return Fields.Select(f => f.Problem()).FirstOrDefault(p => p.Length > 0) ?? string.Empty;
    }

    /// <summary>Writes the boxes into the form, keeping any other keys it already holds.</summary>
    public void WriteTo(UsStateForm form)
    {
        foreach (UsFormFieldRow field in Fields)
        {
            field.WriteTo(form);
        }

        if (HasCommonFields)
        {
            form.AdditionalWithholding = UsEmployeeModalViewModel.TryAmount(AdditionalWithholding, out decimal extra) ? extra : 0m;
            form.Exempt = Exempt;
        }
    }

    public string Snapshot() => $"{State}:{AdditionalWithholding}:{Exempt}:{string.Join(';', Fields.Select(f => f.Snapshot()))}";
}

/// <summary>A state program the employee can be exempt from, offered as a tick box on the Tax forms tab.</summary>
public partial class UsProgramExemptionRow(string code, string label, bool isExempt) : ObservableObject
{
    public string Code { get; } = code;

    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isExempt = isExempt;
}

/// <summary>A kind of deduction offered in the picker, with its shown name.</summary>
public record UsDeductionKindChoice(UsDeductionKind Kind, string Label);

/// <summary>A job offered in the tipped job list, with its box 14b code and translated name.</summary>
public record TippedJobOption(string Code, string Name);

/// <summary>One deduction line on the Deductions tab.</summary>
public partial class UsDeductionRow : ObservableObject
{
    private readonly Action<UsDeductionRow> _kindChanged;

    public UsDeductionRow(
        UsDeductionKind kind, string amount, bool isPercentOfGross, UsHsaCoverage coverage,
        IReadOnlyList<UsDeductionKindChoice> kindChoices, IReadOnlyList<string> modeChoices, IReadOnlyList<string> coverageChoices,
        Action<UsDeductionRow> remove, Action<UsDeductionRow> kindChanged)
    {
        _kind = kind;
        _amount = amount;
        _isPercentOfGross = isPercentOfGross;
        _hsaCoverage = coverage;
        _kindChanged = kindChanged;
        KindChoices = kindChoices;
        ModeChoices = modeChoices;
        CoverageChoices = coverageChoices;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public IReadOnlyList<UsDeductionKindChoice> KindChoices { get; }

    public IReadOnlyList<string> ModeChoices { get; }

    /// <summary>"Self-only" and "Family", in that order, for an HSA's coverage picker.</summary>
    public IReadOnlyList<string> CoverageChoices { get; }

    public IRelayCommand RemoveCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHsa))]
    private UsDeductionKind _kind;

    public bool IsHsa => Kind == UsDeductionKind.Hsa;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoverageIndex))]
    private UsHsaCoverage _hsaCoverage;

    /// <summary>0 is self-only and 1 is family, for the picker.</summary>
    public int CoverageIndex
    {
        get => HsaCoverage == UsHsaCoverage.Family ? 1 : 0;
        set => HsaCoverage = value == 1 ? UsHsaCoverage.Family : UsHsaCoverage.SelfOnly;
    }

    [ObservableProperty]
    private string _amount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmountModeIndex))]
    private bool _isPercentOfGross;

    /// <summary>0 is "% of gross" and 1 is "$ each pay", for the picker.</summary>
    public int AmountModeIndex
    {
        get => IsPercentOfGross ? 0 : 1;
        set => IsPercentOfGross = value == 0;
    }

    partial void OnKindChanged(UsDeductionKind value) => _kindChanged(this);
}

/// <summary>
/// The US employee form: a window of tabs. This part holds the Details tab, and the other tabs
/// are filled in beside it.
/// </summary>
public partial class UsEmployeeModalViewModel : ViewModelBase
{
    private const string NewHireDirectory =
        "https://www.acf.hhs.gov/css/contact-information/state-new-hire-reporting-websites";

    private readonly IUsLocalAreaSource? _givenAreas;
    private IUsLocalAreaSource _areas;
    private readonly UsPayrollRateService _rates;
    private readonly DateTime? _asOf;
    private DateTime _formDate;
    private readonly IUsStateWithholdingSource _states;
    private readonly IUsLocalTaxSource _locals;
    private UsCensusGeocoder? _geocoder;
    private readonly IErrorLogger? _log;

    // Saved area ids kept out of sight while no tables are loaded, so an edit then never drops their local tax.
    private readonly List<string> _workHiddenIds = [];
    private readonly List<string> _homeHiddenIds = [];

    // Built once per state while the window is open, so a certificate hidden and shown again keeps what was typed.
    private readonly Dictionary<string, UsStateFormSection> _localSections = [];
    private UsStateFormSection? _homeSection;

    private string _loadedWorkState = string.Empty;
    private string _loadedHomeState = string.Empty;
    private int _openCount;

    private Employee? _editing;
    private bool _loading;
    private string _snapshot = string.Empty;

    /// <param name="asOf">Today for the form, the real today unless given.</param>
    public UsEmployeeModalViewModel(
        IUsLocalAreaSource? areas = null,
        UsPayrollRateService? rates = null,
        DateTime? asOf = null,
        IUsStateWithholdingSource? states = null,
        IUsLocalTaxSource? locals = null,
        UsCensusGeocoder? geocoder = null,
        IErrorLogger? log = null)
    {
        _rates = rates ?? UsPayrollRateService.Shared;
        _asOf = asOf;
        _formDate = Today;
        _givenAreas = areas;
        _areas = areas ?? new EditionLocalAreas(_rates, _formDate);
        _states = states ?? new UsStateWithholdingRegistry();
        _locals = locals ?? new UsLocalTaxRegistry();
        _geocoder = geocoder;
        _log = log;
    }

    private UsCensusGeocoder Geocoder => _geocoder ??= new UsCensusGeocoder();

    private IErrorLogger? Log => _log ?? App.ErrorLogger;

    private DateTime Today => (_asOf ?? DateTime.Today).Date;

    /// <summary>The employee's next pay date: one pay period after their last approved pay, or today when that has passed or they were never paid.</summary>
    private DateTime NextPayDate(Employee? employee)
    {
        DateTime? last = employee == null
            ? null
            : App.CompanyManager?.CompanyData?.PayRuns
                .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId == null && r.Lines.Any(l => l.EmployeeId == employee.Id))
                .Select(r => (DateTime?)r.PayDate.Date)
                .Max();
        if (last is not { } paid)
        {
            return Today;
        }

        DateTime next = employee!.PayFrequency switch
        {
            PayFrequency.Weekly => paid.AddDays(7),
            PayFrequency.SemiMonthly => paid.AddDays(15),
            PayFrequency.Monthly => paid.AddMonths(1),
            PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
            _ => paid.AddDays(14),
        };
        return next > Today ? next : Today;
    }

    // The edition the employee's next pay reads, so the window flags what that run will refuse; the nearest while a new half-year's is on its way.
    private UsPayrollRateTable? Edition
    {
        get
        {
            // Nothing reads the tables while their first read runs, so a binding on an opening window never waits on it.
            if (IsLoadingRates)
            {
                return null;
            }

            DateTime date = _formDate;
            IReadOnlyList<UsPayrollRateTable> all = _rates.GetAll();
            return _rates.GetForDate(date)
                ?? all.Where(t => t.EffectiveFrom <= date).MaxBy(t => t.EffectiveFrom)
                ?? all.MinBy(t => t.EffectiveFrom);
        }
    }

    /// <summary>The state's figures in the edition the form reads, or null when it has none.</summary>
    private UsStateRates? StateRates(string state)
    {
        if (state.Length == 0)
        {
            return null;
        }

        UsPayrollRateTable? edition = Edition;
        return edition == null ? null : edition.StateFor(state, Within(edition));
    }

    /// <summary>The form's date moved inside the edition, which is the nearest one when none covers the date.</summary>
    private DateTime Within(UsPayrollRateTable edition)
    {
        DateTime date = _formDate;
        return date < edition.EffectiveFrom ? edition.EffectiveFrom : date > edition.EffectiveTo ? edition.EffectiveTo : date;
    }

    // Without tables the app still knows which states tax wages, because each of them has a withholding class.
    private bool HasIncomeTax(string state) => StateRates(state)?.HasIncomeTax ?? _states.For(state) != null;

    private static string Code(string state) => UsTaxCodes.Normalize(state);

    /// <summary>Raised after a save, so the page can reload.</summary>
    public event EventHandler? EmployeeSaved;

    public ObservableCollection<PayFrequency> Frequencies { get; } =
        [PayFrequency.Weekly, PayFrequency.Biweekly, PayFrequency.SemiMonthly, PayFrequency.Monthly];

    public ObservableCollection<UsLocalAreaChoice> WorkAreaChoices { get; } = [];

    public ObservableCollection<UsLocalAreaChoice> HomeAreaChoices { get; } = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _modalTitle = "Add employee";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab))]
    [NotifyPropertyChangedFor(nameof(IsTaxFormsTab))]
    [NotifyPropertyChangedFor(nameof(IsDeductionsTab))]
    [NotifyPropertyChangedFor(nameof(IsSickLeaveTab))]
    [NotifyPropertyChangedFor(nameof(IsEarlierTab))]
    private int _selectedTabIndex;

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (value == 4)
        {
            RefreshEarlierRows();
        }
    }

    public bool IsDetailsTab => SelectedTabIndex == 0;

    public bool IsTaxFormsTab => SelectedTabIndex == 1;

    public bool IsDeductionsTab => SelectedTabIndex == 2;

    public bool IsSickLeaveTab => SelectedTabIndex == 3;

    public bool IsEarlierTab => SelectedTabIndex == 4;

    #region Details fields

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _employeeNumber = string.Empty;

    [ObservableProperty]
    private bool _isSalaried = true;

    [ObservableProperty]
    private string _payRate = string.Empty;

    [ObservableProperty]
    private PayFrequency _payFrequency = PayFrequency.Biweekly;

    [ObservableProperty]
    private string _workStreet = string.Empty;

    [ObservableProperty]
    private string _workCity = string.Empty;

    [ObservableProperty]
    private string _workState = string.Empty;

    [ObservableProperty]
    private string _workZip = string.Empty;

    [ObservableProperty]
    private string _homeStreet = string.Empty;

    [ObservableProperty]
    private string _homeCity = string.Empty;

    [ObservableProperty]
    private string _homeState = string.Empty;

    [ObservableProperty]
    private string _homeZip = string.Empty;

    [ObservableProperty]
    private string _homeCountry = "United States";

    [ObservableProperty]
    private bool _homeStateCertificateFiled;

    [ObservableProperty]
    private string _ssn = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _startDate;

    [ObservableProperty]
    private DateTimeOffset? _endDate;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string _nameError = string.Empty;

    [ObservableProperty]
    private string _payRateError = string.Empty;

    [ObservableProperty]
    private string _workStateError = string.Empty;

    [ObservableProperty]
    private string _ssnError = string.Empty;

    [ObservableProperty]
    private string _endDateError = string.Empty;

    public string PayRateHint => IsSalaried ? "Annual salary before deductions.".Translate() : "Rate per hour.".Translate();

    partial void OnIsSalariedChanged(bool value) => OnPropertyChanged(nameof(PayRateHint));

    #endregion

    #region Local areas

    [ObservableProperty]
    private bool _showWorkAreas;

    [ObservableProperty]
    private bool _showWorkAreaList;

    [ObservableProperty]
    private string _workSingleAreaText = string.Empty;

    [ObservableProperty]
    private string _workAreasNote = string.Empty;

    [ObservableProperty]
    private bool _showHomeAreas;

    [ObservableProperty]
    private bool _showHomeAreaList;

    [ObservableProperty]
    private string _homeSingleAreaText = string.Empty;

    [ObservableProperty]
    private string _homeAreasNote = string.Empty;

    /// <summary>The work state's areas that best match what is typed, for the ones a ZIP code or address can't find.</summary>
    [ObservableProperty]
    private IReadOnlyList<UsLocalAreaOption> _workStateAreas = [];

    [ObservableProperty]
    private UsLocalAreaOption? _selectedWorkStateArea;

    [ObservableProperty]
    private string? _workStateAreaSearch;

    public bool HasWorkStateAreas => _workAllAreas.Count > 0;

    /// <summary>The home state's areas that best match what is typed, for the ones a ZIP code or address can't find.</summary>
    [ObservableProperty]
    private IReadOnlyList<UsLocalAreaOption> _homeStateAreas = [];

    [ObservableProperty]
    private UsLocalAreaOption? _selectedHomeStateArea;

    [ObservableProperty]
    private string? _homeStateAreaSearch;

    public bool HasHomeStateAreas => _homeAllAreas.Count > 0;

    // The state each full list was built for, as a state's list can run to thousands of areas.
    private string? _workListState;
    private string? _homeListState;
    private List<UsLocalAreaOption> _workAllAreas = [];
    private List<UsLocalAreaOption> _homeAllAreas = [];

    // Pennsylvania has about 4,500 areas, more than the dropdown can draw quickly, so it offers only the best few matches of what is typed.
    private const int ListMatches = 50;
    private const int ListMinimumTyped = 2;


    partial void OnWorkZipChanged(string value) => RefreshAreas(false);

    partial void OnWorkStateChanged(string value)
    {
        RefreshAreas(false);
        RefreshStateNotes();
        if (!_loading)
        {
            // Going back to the saved state shows its saved certificate again, since saving writes this form over that certificate.
            RefreshWorkStateForm(Code(value) == _loadedWorkState ? _editing?.Us?.StateForm : null);
            RefreshProgramExemptions();
        }
    }

    partial void OnHomeZipChanged(string value) => RefreshAreas(true);

    partial void OnHomeStateChanged(string value)
    {
        RefreshAreas(true);
        RefreshStateNotes();
        RefreshHomeStateForm();
    }

    partial void OnHomeCountryChanged(string value)
    {
        RefreshAreas(true);
        RefreshStateNotes();
        RefreshHomeStateForm();
    }

    partial void OnHomeStateCertificateFiledChanged(bool value) => RefreshHomeStateForm();

    private bool HomeIsInUs => CraFormat.IsUnitedStates(HomeCountry);

    /// <summary>Rebuilds one side's list from its ZIP and state, keeping ticks that still apply and every changed area still ticked.</summary>
    /// <param name="savedIds">The employee's saved area ids when the form opens; null when the address changes.</param>
    private void RefreshAreas(bool home, IEnumerable<string>? savedIds = null)
    {
        if (_loading)
        {
            return;
        }

        ObservableCollection<UsLocalAreaChoice> choices = home ? HomeAreaChoices : WorkAreaChoices;
        List<string> hidden = home ? _homeHiddenIds : _workHiddenIds;
        string state = Code(home ? HomeState : WorkState);
        string zip = home ? HomeZip : WorkZip;
        bool usAddress = !home || HomeIsInUs;

        List<UsLocalArea> found = usAddress
            ? _areas.ForZip(zip).Where(a => state.Length == 0 || Code(a.State) == state).ToList()
            : [];

        List<string> ticked;
        var changed = new List<UsLocalAreaChoice>();
        var extra = new List<UsLocalArea>();
        if (savedIds == null)
        {
            ticked = choices.Where(c => c.IsSelected && !c.IsChanged).Select(c => c.Area.Id).ToList();
            changed.AddRange(choices.Where(c => c.IsChanged && c.IsSelected));
        }
        else
        {
            hidden.Clear();
            ticked = savedIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            List<string> unlisted = ticked.Where(id => !found.Any(a => SameId(a.Id, id))).ToList();
            bool tablesLoaded = unlisted.Count > 0 && Edition != null;
            foreach (string id in unlisted)
            {
                UsLocalArea? area = _areas.Find(id);
                if (area is { Retired: false })
                {
                    extra.Add(area);
                }
                else if (tablesLoaded)
                {
                    changed.Add(new UsLocalAreaChoice(area ?? EndedArea(id, state), true, c => OnAreaPicked(home, c), isChanged: true));
                }
                else
                {
                    hidden.Add(id);
                }
            }
        }

        // A lone area is ticked for them only when it holds most of the ZIP code and nothing saved is waiting on a replacement pick.
        bool lonePartial = found.Count == 1 && !_areas.CoversMostOf(zip, found[0].Id);
        bool pickedForThem = found.Count == 1 && !lonePartial && extra.Count == 0 && changed.Count == 0 && hidden.Count == 0;

        choices.Clear();
        foreach (UsLocalAreaChoice choice in changed)
        {
            choices.Add(choice);
        }

        foreach (UsLocalArea area in found)
        {
            bool selected = pickedForThem || ticked.Any(id => SameId(id, area.Id));
            choices.Add(new UsLocalAreaChoice(area, selected, c => OnAreaPicked(home, c)));
        }

        foreach (UsLocalArea area in extra)
        {
            choices.Add(new UsLocalAreaChoice(area, true, c => OnAreaPicked(home, c)));
        }

        string note = found.Count > 1
            ? "This ZIP code covers more than one tax area. Pick theirs, or find it from the address.".Translate()
            : lonePartial && !choices.Any(c => c.IsSelected)
                ? "This tax area covers only part of this ZIP code. Tick it if the address is inside it, or find it from the address.".Translate()
                : choices.Count == 0 && SideHasLocalTax(home)
                    ? NoAreasNote
                    : string.Empty;
        ShowAreas(home, note);
        RefreshStateAreas(home, usAddress ? state : string.Empty);
        RefreshEarlierRows();
        RefreshLocalForms();
    }

    private static string NoAreasNote => "No local tax found for this ZIP code.".Translate();

    private void RefreshStateAreas(bool home, string state)
    {
        if (state == (home ? _homeListState : _workListState))
        {
            return;
        }

        // Areas the state's own rules apply without a pick, such as Oregon's statewide transit tax and Maryland's fallback rates, stay off the list.
        List<UsLocalAreaOption> options = state.Length == 0
            ? []
            : _areas.ForState(state)
                .Where(a => a.Kind is not ("statewide" or "default" or "special"))
                .Select(a => new UsLocalAreaOption(a))
                .ToList();

        if (home)
        {
            _homeListState = state;
            _homeAllAreas = options;
            HomeStateAreas = Matches(options, HomeStateAreaSearch);
            OnPropertyChanged(nameof(HasHomeStateAreas));
        }
        else
        {
            _workListState = state;
            _workAllAreas = options;
            WorkStateAreas = Matches(options, WorkStateAreaSearch);
            OnPropertyChanged(nameof(HasWorkStateAreas));
        }
    }

    partial void OnWorkStateAreaSearchChanged(string? value) => WorkStateAreas = Matches(_workAllAreas, value);

    partial void OnHomeStateAreaSearchChanged(string? value) => HomeStateAreas = Matches(_homeAllAreas, value);

    private static IReadOnlyList<UsLocalAreaOption> Matches(List<UsLocalAreaOption> all, string? typed)
    {
        string text = (typed ?? string.Empty).Trim();
        return text.Length < ListMinimumTyped ? [] : all.RankBySearch(text, o => [o.Text]).Take(ListMatches).ToList();
    }

    partial void OnSelectedWorkStateAreaChanged(UsLocalAreaOption? value) => PickFromList(false, value);

    partial void OnSelectedHomeStateAreaChanged(UsLocalAreaOption? value) => PickFromList(true, value);

    /// <summary>Ticks an area picked from the state's full list, beside any the ZIP code or address found.</summary>
    private void PickFromList(bool home, UsLocalAreaOption? option)
    {
        if (option == null)
        {
            return;
        }

        // An employee has one Ohio city or JEDD and one Pennsylvania earned income tax area on each side, so a new pick replaces the old one and its local services tax.
        if (OnePerSide(option.Area.Family) is { } group)
        {
            ObservableCollection<UsLocalAreaChoice> side = home ? HomeAreaChoices : WorkAreaChoices;
            foreach (UsLocalAreaChoice old in side.Where(c => c.IsSelected && OnePerSide(c.Area.Family) == group && !SameId(c.Area.Id, option.Area.Id)).ToList())
            {
                old.IsSelected = false;
                foreach (UsLocalAreaChoice services in side.Where(c => c.IsSelected && SameId(c.Area.Id, old.Area.Id + "-LST")).ToList())
                {
                    services.IsSelected = false;
                }
            }
        }

        Tick(home, option.Area);

        // Pennsylvania's local services tax is charged where they work, under its own id beside the area's earned income tax, as the ZIP lists show.
        if (!home && _areas.Find(option.Area.Id + "-LST") is { Retired: false } lst)
        {
            Tick(home, lst);
        }

        string note = home ? HomeAreasNote : WorkAreasNote;
        ShowAreas(home, note == NoAreasNote ? string.Empty : note);

        // The dropdown writes the picked name back into its box after this runs, so the box is cleared once it has finished.
        Dispatcher.UIThread.Post(() => ClearListPick(home));
    }

    private static string? OnePerSide(string family) => family switch
    {
        "oh-municipal" => "oh-municipal",
        "pa-eit" or "pa-philadelphia" => "pa-eit",
        _ => null,
    };

    private void Tick(bool home, UsLocalArea area)
    {
        ObservableCollection<UsLocalAreaChoice> choices = home ? HomeAreaChoices : WorkAreaChoices;
        UsLocalAreaChoice? listed = choices.FirstOrDefault(c => !c.IsChanged && SameId(c.Area.Id, area.Id));
        if (listed == null)
        {
            listed = new UsLocalAreaChoice(area, false, c => OnAreaPicked(home, c));
            choices.Add(listed);
        }

        listed.IsSelected = true;
    }

    private void ClearListPick(bool home)
    {
        if (home)
        {
            HomeStateAreaSearch = null;
            SelectedHomeStateArea = null;
        }
        else
        {
            WorkStateAreaSearch = null;
            SelectedWorkStateArea = null;
        }
    }

    private bool SideHasLocalTax(bool home)
    {
        string state = Code(home ? HomeState : WorkState);
        return (!home || HomeIsInUs) && state.Length > 0 && _areas.StateHasLocalTax(state);
    }

    private void ShowAreas(bool home, string note)
    {
        ObservableCollection<UsLocalAreaChoice> choices = home ? HomeAreaChoices : WorkAreaChoices;
        bool single = choices.Count == 1 && choices[0].IsSelected && !choices[0].IsChanged;
        bool show = choices.Count > 0 || SideHasLocalTax(home);
        bool list = choices.Count > 0 && !single;
        string singleText = single ? choices[0].Text : string.Empty;

        if (home)
        {
            ShowHomeAreas = show;
            ShowHomeAreaList = list;
            HomeSingleAreaText = singleText;
            HomeAreasNote = note;
        }
        else
        {
            ShowWorkAreas = show;
            ShowWorkAreaList = list;
            WorkSingleAreaText = singleText;
            WorkAreasNote = note;
        }
    }

    private void OnAreaPicked(bool home, UsLocalAreaChoice picked)
    {
        // Ticking another area is picking again, so the changed areas it replaces are unticked and stay in view.
        if (picked.IsSelected && !picked.IsChanged)
        {
            (home ? _homeHiddenIds : _workHiddenIds).Clear();
            foreach (UsLocalAreaChoice old in (home ? HomeAreaChoices : WorkAreaChoices).Where(c => c.IsChanged && c.IsSelected).ToList())
            {
                old.IsSelected = false;
            }
        }

        RefreshEarlierRows();
        RefreshLocalForms();
    }

    /// <summary>An area the form's edition no longer has, named by the latest loaded edition that still does, or by its id.</summary>
    private UsLocalArea EndedArea(string id, string state)
    {
        UsLocalAreaRates? last = _rates.GetAll()
            .OrderByDescending(t => t.EffectiveFrom)
            .Select(t => t.Area(id))
            .OfType<UsLocalAreaRates>()
            .FirstOrDefault();
        return new UsLocalArea(id, last?.State ?? state, last?.Name ?? id, last?.Kind ?? string.Empty, 0m, 0m, string.Empty,
            string.Empty, string.Empty, true);
    }

    private string AreaName(string id) => (_areas.Find(id) ?? EndedArea(id, string.Empty)).Name;

    private static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private Task FindWorkAreaFromAddressAsync() => FindAreasFromAddressAsync(false);

    [RelayCommand]
    private Task FindHomeAreaFromAddressAsync() => FindAreasFromAddressAsync(true);

    /// <summary>Sends the side's street address to the Census Bureau and ticks the areas it lies in.</summary>
    private async Task FindAreasFromAddressAsync(bool home)
    {
        int opened = _openCount;
        Address address = home
            ? new Address { Street = HomeStreet, City = HomeCity, State = HomeState, ZipCode = HomeZip, Country = HomeCountry }
            : new Address { Street = WorkStreet, City = WorkCity, State = WorkState, ZipCode = WorkZip, Country = "United States" };

        IReadOnlyList<string> keys = await Geocoder.LookupAsync(address, CancellationToken.None);

        // The window may have been closed or opened on someone else while the Census Bureau answered.
        if (opened != _openCount)
        {
            return;
        }

        IReadOnlyList<UsLocalArea> areas = keys.Count == 0 ? [] : _areas.ForCensus(keys);
        string note;
        if (keys.Count == 0)
        {
            note = "The Census Bureau couldn't match this address. Pick the area from the list.".Translate();
        }
        else if (areas.Count == 0)
        {
            note = "No local tax area covers this address. Check the list.".Translate();
        }
        else
        {
            PickAreas(home, areas);
            note = string.Empty;
        }

        ShowAreas(home, note);
    }

    private void PickAreas(bool home, IReadOnlyList<UsLocalArea> areas)
    {
        ObservableCollection<UsLocalAreaChoice> choices = home ? HomeAreaChoices : WorkAreaChoices;
        foreach (UsLocalArea area in areas.Where(a => !choices.Any(c => !c.IsChanged && SameId(c.Area.Id, a.Id))))
        {
            choices.Add(new UsLocalAreaChoice(area, false, c => OnAreaPicked(home, c)));
        }

        (home ? _homeHiddenIds : _workHiddenIds).Clear();
        foreach (UsLocalAreaChoice choice in choices.ToList())
        {
            choice.IsSelected = !choice.IsChanged && areas.Any(a => SameId(a.Id, choice.Area.Id));
        }
    }

    #endregion

    #region State notes

    /// <summary>True when the home state's reciprocity list names the work state, the only pairs with an exemption certificate to give.</summary>
    public bool ShowHomeCertificate
    {
        get
        {
            string work = Code(WorkState);
            string home = Code(HomeState);
            if (work.Length == 0 || home.Length == 0 || work == home || !HomeIsInUs)
            {
                return false;
            }

            UsPayrollRateTable? edition = Edition;
            return edition == null || UsPayrollEngine.HasReciprocity(edition, home, work, Within(edition));
        }
    }

    // A resident of a reciprocal state files the work state's certificate with the employer to be exempt from its withholding.
    public string HomeCertificateText =>
        "They gave you {0}'s exemption certificate".TranslateFormat(UsStates.Name(Code(WorkState)));

    public bool ShowNewHireNote => _editing == null && WorkState.Trim().Length > 0;

    private UsNewHire NewHire => StateRates(Code(WorkState))?.NewHire ?? new UsNewHire();

    public string NewHireNote =>
        "Report new hires to {0} within {1} days.".TranslateFormat(UsStates.Name(Code(WorkState)), NewHire.Days);

    public string NewHireLink => string.IsNullOrWhiteSpace(NewHire.Url) ? NewHireDirectory : NewHire.Url.Trim();

    private void RefreshStateNotes()
    {
        OnPropertyChanged(nameof(ShowHomeCertificate));
        OnPropertyChanged(nameof(HomeCertificateText));
        OnPropertyChanged(nameof(ShowNewHireNote));
        OnPropertyChanged(nameof(NewHireNote));
        OnPropertyChanged(nameof(NewHireLink));
    }

    [RelayCommand]
    private void OpenNewHireLink() => UrlHelper.SafeOpenUrl(NewHireLink);

    #endregion

    #region Open and close

    /// <summary>True while the US editions are read for the first time; the form fills in once they are.</summary>
    [ObservableProperty]
    private bool _isLoadingRates;

    /// <summary>The wait for the first read of the US editions, which finishes once the form is filled in.</summary>
    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    private int _openRequests;

    public void OpenAdd()
    {
        _editing = null;
        ModalTitle = "Add employee".Translate();
        Open(FillNew);
    }

    public void OpenEdit(Employee employee)
    {
        _editing = employee;
        ModalTitle = "Edit employee".Translate();
        Open(() => Load(employee));
    }

    private void Open(Action fill)
    {
        int request = ++_openRequests;
        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            if (Fill(fill))
            {
                IsOpen = true;
            }

            return;
        }

        // The first read checks any cached copies, which can take seconds, so the window opens at once and fills in after it.
        IsLoadingRates = true;
        Task read = _rates.LoadAsync();
        IsOpen = true;
        RatesLoaded = FillOnceReadAsync(request, read, fill);
    }

    private async Task FillOnceReadAsync(int request, Task read, Action fill)
    {
        try
        {
            await read;
        }
        catch (Exception ex)
        {
            Log?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadUsRates");
        }

        // A later open fills in for itself, and a window closed meanwhile has nothing to fill.
        if (request != _openRequests)
        {
            return;
        }

        IsLoadingRates = false;
        if (IsOpen)
        {
            Fill(fill);
        }
    }

    /// <summary>Fills in the form, or on a fault logs it, closes the window and tells the owner; false when it couldn't.</summary>
    private bool Fill(Action fill)
    {
        try
        {
            fill();
            _snapshot = FormSnapshot();
            return true;
        }

        // A form that stopped partway may still hold the last employee's figures, so it closes rather than let Save write them here.
        catch (Exception ex)
        {
            Log?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.FillUsEmployee");
            _loading = false;
            IsOpen = false;
            _ = App.ShowErrorDialogAsync("Couldn't open this employee".Translate(),
                "Their saved details couldn't be read, so the window closed without changing anything.".Translate());
            return false;
        }
    }

    private void FillNew()
    {
        Load(null);

        CompanyInfo? company = App.CompanyManager?.CompanyData?.Settings.Company;
        if (company != null)
        {
            _loading = true;
            WorkStreet = company.Address ?? string.Empty;
            WorkCity = company.City ?? string.Empty;
            WorkState = StateCode(company.ProvinceState);
            WorkZip = company.PostalCode ?? string.Empty;
            _loading = false;
            RefreshAreas(false);
            RefreshStateNotes();
            RefreshWorkStateForm(null);
            RefreshProgramExemptions();
        }
    }

    private static string StateCode(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        if (text.Length == 2)
        {
            return text.ToUpperInvariant();
        }

        return Regions.Find(Regions.UnitedStates, text)?.Code ?? string.Empty;
    }

    private void Load(Employee? e)
    {
        _loading = true;
        _openCount++;
        _trialFaults.Clear();
        _formDate = NextPayDate(e);
        _areas = _givenAreas ?? new EditionLocalAreas(_rates, _formDate);
        _workListState = _homeListState = null;
        _homeSection = null;
        _localSections.Clear();
        LocalForms.Clear();
        SelectedTabIndex = 0;
        Name = e?.Name ?? string.Empty;
        EmployeeNumber = e?.EmployeeNumber ?? string.Empty;
        IsSalaried = e == null || e.PayType == PayType.Salary;
        PayRate = e == null || e.PayRate == 0m ? string.Empty : CurrencyService.Format(e.PayRate);
        PayFrequency = e?.PayFrequency ?? PayFrequency.Biweekly;
        StartDate = e?.StartDate is { } start ? new DateTimeOffset(start) : null;
        EndDate = e?.EndDate is { } end ? new DateTimeOffset(end) : null;
        Notes = e?.Notes ?? string.Empty;

        UsEmployee us = e?.Us ?? new UsEmployee();
        Ssn = us.Ssn;
        WorkStreet = us.WorkAddress.Street;
        WorkCity = us.WorkAddress.City;
        WorkState = string.IsNullOrWhiteSpace(us.WorkAddress.State) ? e?.Province ?? string.Empty : us.WorkAddress.State;
        WorkZip = us.WorkAddress.ZipCode;
        HomeStreet = e?.Address.Street ?? string.Empty;
        HomeCity = e?.Address.City ?? string.Empty;
        HomeState = e?.Address.State ?? string.Empty;
        HomeZip = e?.Address.ZipCode ?? string.Empty;
        HomeCountry = string.IsNullOrWhiteSpace(e?.Address.Country) ? "United States" : e.Address.Country;
        HomeStateCertificateFiled = us.HomeStateCertificateFiled;
        _loadedWorkState = Code(WorkState);
        _loadedHomeState = Code(HomeState);
        LoadTaxTabs(us);
        LoadEarlier(e?.EarlierThisYear);

        NameError = PayRateError = WorkStateError = SsnError = EndDateError = string.Empty;
        TippedJobError = TaxFormsError = DeductionsError = SickLeaveError = EarlierError = string.Empty;
        EarlierPaidUpToError = EarlierQuarterGrossPayError = string.Empty;
        _loading = false;

        RefreshAreas(false, us.WorkLocalAreaIds);
        RefreshAreas(true, us.HomeLocalAreaIds);
        RefreshStateNotes();
        RefreshWorkStateForm(us.StateForm);
        RefreshProgramExemptions();
        RefreshEarlierRows();
    }

    private string FormSnapshot() => string.Join('\u001f',
        Name, EmployeeNumber, IsSalaried, PayRate, PayFrequency,
        WorkStreet, WorkCity, WorkState, WorkZip, HomeStreet, HomeCity, HomeState, HomeZip, HomeCountry,
        HomeStateCertificateFiled, Ssn, StartDate, EndDate, Notes,
        string.Join(',', SavedAreaIds(false)), string.Join(',', SavedAreaIds(true)),
        W4VersionIndex, W4FilingStatusIndex, W4MultipleJobs, W4Dependents, W4OtherIncome, W4Deductions,
        W4ExtraWithholding, W4Exempt, W4MaritalIndex, W4Allowances,
        WorkStateForm?.Snapshot(), HomeStateForm?.Snapshot(), string.Join('|', LocalForms.Select(f => f.Snapshot())),
        ExemptFromSocialSecurityAndMedicare, ExemptFromFuta, NonresidentAlien, StatutoryEmployee,
        GetsTips, SelectedTippedJob?.Code,
        string.Join(',', ProgramExemptions.Select(r => $"{r.Code}:{r.IsExempt}")),
        Age50OrOlder, Age55OrOlder, CoveredByRetirementPlan, EmployerHsa,
        string.Join(',', DeductionRows.Select(r => $"{r.Kind}:{r.Amount}:{r.IsPercentOfGross}:{r.HsaCoverage}")),
        SickLeaveOn, SickByPeriod, SickPerHoursWorked, SickHoursEachPeriod, SickCap, SickOpeningBalance,
        EarlierPaidUpTo, EarlierGrossPay, EarlierEmployerHsa, EarlierQualifiedOvertime,
        EarlierTipsReported, EarlierSocialSecurityTips, EarlierUncollectedSocialSecurity, EarlierUncollectedMedicare,
        EarlierQuarterTipsReported, EarlierQuarterSocialSecurityTips, EarlierQuarterUncollectedSocialSecurity, EarlierQuarterUncollectedMedicare,
        string.Join(',', EarlierTaxRows.Select(r => $"{r.Code}:{r.TaxableWages}:{r.Withheld}:{r.Employer}")),
        string.Join(',', EarlierDeductionRows.Select(r => $"{r.Kind}:{r.Amount}")),
        EarlierQuarterGrossPay,
        string.Join(',', EarlierQuarterTaxRows.Select(r => $"{r.Code}:{r.TaxableWages}:{r.Withheld}:{r.Employer}")));

    public bool HasChanges => FormSnapshot() != _snapshot;

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (!IsLoadingRates && HasChanges)
        {
            bool confirmed = _editing == null
                ? await ConfirmDiscardNewAsync()
                : await ConfirmDiscardEditsAsync();

            if (!confirmed)
            {
                return;
            }
        }

        Close();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    #endregion

    #region Tax forms, deductions and sick leave

    internal const string AmountError = "Enter an amount of 0 or more.";
    public const string WholeNumberError = "Enter a whole number of 0 or more.";
    public const string PercentError = "A percent cannot be more than 100.";

    public IReadOnlyList<string> W4Versions { get; } = ["2020 or later".Translate(), "Before 2020".Translate()];

    public IReadOnlyList<string> W4FilingStatuses { get; } =
    [
        "Single or married filing separately".Translate(),
        "Married filing jointly".Translate(),
        "Head of household".Translate(),
    ];

    public IReadOnlyList<string> W4MaritalStatuses { get; } = ["Single".Translate(), "Married".Translate()];

    public IReadOnlyList<UsDeductionKindChoice> DeductionKinds { get; } =
    [
        new(UsDeductionKind.Traditional401k, "401(k)".Translate()),
        new(UsDeductionKind.SimpleIra, "SIMPLE IRA".Translate()),
        new(UsDeductionKind.Section125Health, "Health insurance (Section 125)".Translate()),
        new(UsDeductionKind.Hsa, "HSA".Translate()),
    ];

    public IReadOnlyList<string> AmountModes { get; } = ["% of gross".Translate(), "$ each pay".Translate()];

    public IReadOnlyList<string> HsaCoverages { get; } = ["Self-only".Translate(), "Family".Translate()];

    public ObservableCollection<UsDeductionRow> DeductionRows { get; } = [];

    [ObservableProperty]
    private string _taxFormsError = string.Empty;

    [ObservableProperty]
    private string _deductionsError = string.Empty;

    [ObservableProperty]
    private string _sickLeaveError = string.Empty;

    #region Federal W-4

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsW4Before2020))]
    [NotifyPropertyChangedFor(nameof(IsW42020OrLater))]
    private int _w4VersionIndex;

    public bool IsW4Before2020 => W4VersionIndex == 1;

    public bool IsW42020OrLater => W4VersionIndex != 1;

    [ObservableProperty]
    private int _w4FilingStatusIndex;

    [ObservableProperty]
    private bool _w4MultipleJobs;

    [ObservableProperty]
    private string _w4Dependents = string.Empty;

    [ObservableProperty]
    private string _w4OtherIncome = string.Empty;

    [ObservableProperty]
    private string _w4Deductions = string.Empty;

    [ObservableProperty]
    private string _w4ExtraWithholding = string.Empty;

    [ObservableProperty]
    private bool _w4Exempt;

    [ObservableProperty]
    private int _w4MaritalIndex;

    [ObservableProperty]
    private string _w4Allowances = string.Empty;

    #endregion

    #region Tips

    public IReadOnlyList<TippedJobOption> TippedJobs { get; } = new[] { UsTippedOccupations.NotListed }
        .Concat(UsTippedOccupations.Codes)
        .Select(code => new TippedJobOption(code, UsTippedOccupations.Name(code).Translate()))
        .ToList();

    [ObservableProperty]
    private bool _getsTips;

    [ObservableProperty]
    private TippedJobOption? _selectedTippedJob;

    [ObservableProperty]
    private string _tippedJobError = string.Empty;

    // The boxes stay until the window closes, so clearing a figure to retype it never hides the box being typed in.
    [ObservableProperty]
    private bool _showEarlierTips;

    private void RevealEarlierTips() => ShowEarlierTips |= GetsTips || EarlierTipBoxes.Concat(EarlierQuarterTipBoxes)
        .Any(b => !string.IsNullOrWhiteSpace(b) && (!TryAmount(b, out decimal amount) || amount != 0m));

    partial void OnGetsTipsChanged(bool value) => RevealEarlierTips();
    partial void OnEarlierTipsReportedChanged(string value) => RevealEarlierTips();
    partial void OnEarlierSocialSecurityTipsChanged(string value) => RevealEarlierTips();
    partial void OnEarlierUncollectedSocialSecurityChanged(string value) => RevealEarlierTips();
    partial void OnEarlierUncollectedMedicareChanged(string value) => RevealEarlierTips();
    partial void OnEarlierQuarterTipsReportedChanged(string value) => RevealEarlierTips();
    partial void OnEarlierQuarterSocialSecurityTipsChanged(string value) => RevealEarlierTips();
    partial void OnEarlierQuarterUncollectedSocialSecurityChanged(string value) => RevealEarlierTips();
    partial void OnEarlierQuarterUncollectedMedicareChanged(string value) => RevealEarlierTips();

    #endregion

    #region State and local certificates

    /// <summary>The work state's withholding form, drawn whenever a work state is chosen.</summary>
    [ObservableProperty]
    private UsStateFormSection? _workStateForm;

    /// <summary>The home state's withholding form, drawn only when the home state withholds instead of or beside the work state.</summary>
    [ObservableProperty]
    private UsStateFormSection? _homeStateForm;

    /// <summary>One form for each state of the chosen local areas whose local taxes ask the employee something.</summary>
    public ObservableCollection<UsStateFormSection> LocalForms { get; } = [];

    /// <summary>Rebuilds the work state's form, from what was filed when one is given and blank otherwise.</summary>
    private void RefreshWorkStateForm(UsStateForm? filed)
    {
        string state = Code(WorkState);
        WorkStateForm = state.Length == 0 ? null : StateSection(state, filed, string.Empty);
        if (WorkStateForm != null)
        {
            WorkStateForm.AnswerChanged += (_, _) => RefreshHomeStateForm();
        }

        RefreshHomeStateForm();
    }

    private void RefreshHomeStateForm()
    {
        if (_loading)
        {
            return;
        }

        string home = Code(HomeState);
        string reason = HomeWithholdingReason(home);
        if (reason.Length == 0)
        {
            HomeStateForm = null;
            return;
        }

        if (_homeSection?.State == home)
        {
            _homeSection.Note = StateNote(home, reason);
        }
        else
        {
            UsStateForm? filed = home == _loadedHomeState ? _editing?.Us?.HomeStateForm : null;
            _homeSection = StateSection(home, filed, reason);
        }

        HomeStateForm = _homeSection;
    }

    /// <summary>Why the home state withholds under the pay run's reciprocity or resident-credit rule, as the note over its form; empty when neither applies.</summary>
    private string HomeWithholdingReason(string home)
    {
        string work = Code(WorkState);
        UsPayrollRateTable? edition = Edition;
        if (edition == null || work.Length == 0 || !HomeIsInUs)
        {
            return string.Empty;
        }

        string homeName = UsStates.Name(home);
        string workName = UsStates.Name(work);
        return UsPayrollEngine.HomeWithholding(edition, home, work, Within(edition), ClaimsReciprocity(work)) switch
        {
            UsHomeWithholding.Reciprocity => "{0} withholds for them instead of {1}.".TranslateFormat(homeName, workName),
            UsHomeWithholding.ResidentCredit => "{0} withholds the part of its tax above {1}'s.".TranslateFormat(homeName, workName),
            _ => string.Empty,
        };
    }

    /// <summary>True when the employee gave the home state's certificate or answered the work state's own nonresident exemption, such as DC's D-4 line 5, as the pay run reads them.</summary>
    private bool ClaimsReciprocity(string work)
    {
        if (ShowHomeCertificate && HomeStateCertificateFiled)
        {
            return true;
        }

        if (WorkStateForm is not { } section)
        {
            return false;
        }

        var answers = new UsStateForm();
        section.WriteTo(answers);
        return _states.For(work)?.ClaimsReciprocity(answers) == true;
    }

    private UsStateFormSection StateSection(string state, UsStateForm? filed, string reason)
    {
        bool hasIncomeTax = HasIncomeTax(state);
        IReadOnlyList<UsStateFormField> fields = hasIncomeTax ? _states.For(state)?.FormFields ?? [] : [];
        string title = "{0} withholding form".TranslateFormat(UsStates.Name(state));
        return new UsStateFormSection(state, title, StateNote(state, reason), fields, filed, hasIncomeTax);
    }

    private string StateNote(string state, string reason)
    {
        string name = UsStates.Name(state);
        string own = !HasIncomeTax(state)
            ? "{0} has no state income tax.".TranslateFormat(name)
            : StateRates(state)?.UsesFederalW4 == true
                ? "{0} uses the federal W-4.".TranslateFormat(name)
                : string.Empty;

        return string.Join(' ', new[] { reason, own }.Where(s => s.Length > 0));
    }

    private void RefreshLocalForms()
    {
        if (_loading)
        {
            return;
        }

        List<string> states = WorkAreaChoices.Concat(HomeAreaChoices)
            .Where(c => c.IsSelected)
            .Select(c => Code(c.Area.State))
            .Where(s => s.Length > 0)
            .Distinct()
            .ToList();

        var wanted = new List<UsStateFormSection>();
        foreach (string state in states)
        {
            IReadOnlyList<UsStateFormField> fields = _locals.For(state)?.FormFields ?? [];
            if (fields.Count == 0)
            {
                continue;
            }

            if (!_localSections.TryGetValue(state, out UsStateFormSection? section))
            {
                UsStateForm? filed = _editing?.Us?.LocalForms.FirstOrDefault(f => Code(f.Key) == state).Value;
                section = new UsStateFormSection(state, "{0} local tax form".TranslateFormat(UsStates.Name(state)), string.Empty,
                    fields, filed, false);
                _localSections[state] = section;
            }

            wanted.Add(section);
        }

        if (!wanted.SequenceEqual(LocalForms))
        {
            LocalForms.Clear();
            foreach (UsStateFormSection section in wanted)
            {
                LocalForms.Add(section);
            }
        }
    }

    #endregion

    #region Tax flags and deductions

    [ObservableProperty]
    private bool _exemptFromSocialSecurityAndMedicare;

    [ObservableProperty]
    private bool _exemptFromFuta;

    [ObservableProperty]
    private bool _nonresidentAlien;

    [ObservableProperty]
    private bool _statutoryEmployee;

    [ObservableProperty]
    private bool _age50OrOlder;

    /// <summary>Allows the HSA catch-up, which starts at 55.</summary>
    [ObservableProperty]
    private bool _age55OrOlder;

    partial void OnAge50OrOlderChanged(bool value)
    {
        if (!value && !_loading)
        {
            Age55OrOlder = false;
        }
    }

    partial void OnAge55OrOlderChanged(bool value)
    {
        if (value && !_loading)
        {
            Age50OrOlder = true;
        }
    }

    [ObservableProperty]
    private bool _coveredByRetirementPlan;

    [ObservableProperty]
    private string _employerHsa = string.Empty;

    /// <summary>One box for each work-state program the employee can be exempt from, such as WA Cares.</summary>
    public ObservableCollection<UsProgramExemptionRow> ProgramExemptions { get; } = [];

    public bool HasProgramExemptions => ProgramExemptions.Count > 0;

    private List<string> _savedExemptions = [];

    private void RefreshProgramExemptions()
    {
        string work = Code(WorkState);

        // Another state's exemption is other paper, so a changed work state starts with every box clear.
        List<string> ticked = work == _loadedWorkState ? _savedExemptions : [];

        ProgramExemptions.Clear();
        foreach (UsProgramRates program in StateRates(work)?.Programs.Where(p => p.EmployeeExemption) ?? [])
        {
            bool exempt = ticked.Any(c => SameId((c ?? string.Empty).Trim(), program.Code));
            ProgramExemptions.Add(new UsProgramExemptionRow(program.Code, "Exempt from {0}".TranslateFormat(program.Name), exempt));
        }

        OnPropertyChanged(nameof(HasProgramExemptions));
    }

    /// <summary>The saved codes with the work state's programs replaced by the boxes, keeping other states' codes for a move back.</summary>
    private List<string> ProgramExemptionsToSave(IEnumerable<string> saved)
    {
        UsStateRates? work = StateRates(Code(WorkState));
        if (work == null)
        {
            return saved.ToList();
        }

        return saved
            .Where(c => !work.Programs.Any(p => SameId((c ?? string.Empty).Trim(), p.Code)))
            .Concat(ProgramExemptions.Where(r => r.IsExempt).Select(r => r.Code))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    [RelayCommand]
    private void AddDeduction()
    {
        DeductionRows.Add(NewRow(UsDeductionKind.Traditional401k, string.Empty, true, UsHsaCoverage.SelfOnly));
        CoveredByRetirementPlan = true;
        RefreshEarlierRows();
    }

    private UsDeductionRow NewRow(UsDeductionKind kind, string amount, bool percent, UsHsaCoverage coverage) =>
        new(kind, amount, percent, coverage, DeductionKinds, AmountModes, HsaCoverages,
            row =>
            {
                DeductionRows.Remove(row);
                RefreshEarlierRows();
            }, OnDeductionKindChanged);

    private void OnDeductionKindChanged(UsDeductionRow row)
    {
        RefreshEarlierRows();
        if (!_loading && row.Kind is UsDeductionKind.Traditional401k or UsDeductionKind.SimpleIra)
        {
            CoveredByRetirementPlan = true;
        }
    }

    #endregion

    #region Sick leave

    [ObservableProperty]
    private bool _sickLeaveOn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SickByPeriod))]
    [NotifyPropertyChangedFor(nameof(SickPerHours))]
    [NotifyPropertyChangedFor(nameof(SickPerPeriod))]
    private int _sickModeIndex;

    public bool SickByPeriod => SickModeIndex == 1;

    /// <summary>The "per hours worked" choice, for its radio button.</summary>
    public bool SickPerHours
    {
        get => SickModeIndex != 1;
        set
        {
            if (value)
            {
                SickModeIndex = 0;
            }
        }
    }

    /// <summary>The "each pay period" choice, for its radio button.</summary>
    public bool SickPerPeriod
    {
        get => SickModeIndex == 1;
        set
        {
            if (value)
            {
                SickModeIndex = 1;
            }
        }
    }

    [ObservableProperty]
    private string _sickPerHoursWorked = "30";

    [ObservableProperty]
    private string _sickHoursEachPeriod = string.Empty;

    [ObservableProperty]
    private string _sickCap = string.Empty;

    [ObservableProperty]
    private string _sickOpeningBalance = "0";

    #endregion

    internal static string Fmt(decimal value) => value == 0m ? string.Empty : value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>The number as <see cref="UsStateForm.Number"/> reads it back: invariant, with no group separators or trailing zeros.</summary>
    internal static string Invariant(decimal value) => value.ToString("0.##########", CultureInfo.InvariantCulture);

    internal static bool TryAmount(string text, out decimal value)
    {
        value = 0m;
        return string.IsNullOrWhiteSpace(text)
            || (Behaviors.CurrencyInputBehavior.TryParse(text, out value) && value >= 0m);
    }

    internal static bool TrySignedAmount(string text, out decimal value)
    {
        value = 0m;
        return string.IsNullOrWhiteSpace(text) || Behaviors.CurrencyInputBehavior.TryParse(text, out value);
    }

    internal static bool TryWhole(string text, out int value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(text) || (int.TryParse(text.Trim(), out value) && value >= 0);
    }

    private static decimal Amount(string text) => TryAmount(text, out decimal v) ? v : 0m;

    private void LoadTaxTabs(UsEmployee us)
    {
        UsW4 w4 = us.W4;
        W4VersionIndex = w4.Version == UsW4Version.Before2020 ? 1 : 0;
        W4FilingStatusIndex = (int)w4.FilingStatus;
        W4MaritalIndex = w4.FilingStatus == UsFilingStatus.MarriedJointly ? 1 : 0;
        W4MultipleJobs = w4.MultipleJobs;
        W4Dependents = Fmt(w4.DependentsAmount);
        W4OtherIncome = Fmt(w4.OtherIncome);
        W4Deductions = Fmt(w4.Deductions);
        W4ExtraWithholding = Fmt(w4.ExtraWithholding);
        W4Exempt = w4.Exempt;
        W4Allowances = w4.Allowances == 0 ? string.Empty : w4.Allowances.ToString(CultureInfo.InvariantCulture);

        ExemptFromSocialSecurityAndMedicare = us.ExemptFromSocialSecurityAndMedicare;
        ExemptFromFuta = us.ExemptFromFuta;
        NonresidentAlien = us.NonresidentAlien;
        StatutoryEmployee = us.StatutoryEmployee;
        GetsTips = us.GetsTips;
        SelectedTippedJob = TippedJobs.FirstOrDefault(j => j.Code == us.TippedOccupationCode);
        Age50OrOlder = us.Age50OrOlder;
        Age55OrOlder = us.Age55OrOlder;
        CoveredByRetirementPlan = us.RetirementPlan;
        EmployerHsa = Fmt(us.EmployerHsaPerPeriod);
        _savedExemptions = us.ProgramExemptions.ToList();

        DeductionRows.Clear();
        foreach (UsDeduction d in us.Deductions)
        {
            DeductionRows.Add(NewRow(d.Kind, Fmt(d.Amount), d.IsPercentOfGross, d.HsaCoverage));
        }

        UsSickLeave? sick = us.SickLeave;
        SickLeaveOn = sick != null;
        SickModeIndex = sick?.Mode == UsSickAccrual.PerPayPeriod ? 1 : 0;
        SickPerHoursWorked = sick is { PerHoursWorked: > 0 } ? Fmt(sick.PerHoursWorked) : "30";
        SickHoursEachPeriod = sick?.Mode == UsSickAccrual.PerPayPeriod ? Fmt(sick.HoursEarned) : string.Empty;
        SickCap = sick?.Cap is { } cap ? cap.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        SickOpeningBalance = sick == null ? "0" : sick.OpeningBalance.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void ValidateTaxTabs()
    {
        bool badAmount = !TryAmount(W4ExtraWithholding, out _);
        bool badWhole = false;

        if (IsW4Before2020)
        {
            badWhole = !TryWhole(W4Allowances, out _);
        }
        else
        {
            badAmount |= !TryAmount(W4Dependents, out _) || !TryAmount(W4OtherIncome, out _)
                || !TryAmount(W4Deductions, out _);
        }

        string taxForms = badAmount ? AmountError : badWhole ? WholeNumberError : string.Empty;
        if (taxForms.Length == 0)
        {
            taxForms = new[] { WorkStateForm, HomeStateForm }.Concat(LocalForms)
                .OfType<UsStateFormSection>()
                .Select(f => f.Problem())
                .FirstOrDefault(p => p.Length > 0) ?? string.Empty;
        }

        TaxFormsError = taxForms.Length == 0 ? string.Empty : taxForms.Translate();

        string deductions = string.Empty;
        if (!TryAmount(EmployerHsa, out _))
        {
            deductions = AmountError;
        }

        foreach (UsDeductionRow row in DeductionRows)
        {
            if (!TryAmount(row.Amount, out decimal amount))
            {
                deductions = AmountError;
            }
            else if (row.IsPercentOfGross && amount > 100m)
            {
                deductions = PercentError;
            }
        }

        DeductionsError = deductions.Length == 0 ? string.Empty : deductions.Translate();

        SickLeaveError = string.Empty;
        if (SickLeaveOn)
        {
            string rate = SickByPeriod ? SickHoursEachPeriod : SickPerHoursWorked;
            if (!TryAmount(SickCap, out _) || !TryAmount(SickOpeningBalance, out _))
            {
                SickLeaveError = AmountError.Translate();
            }
            else if (!TryAmount(rate, out decimal value) || value <= 0m)
            {
                SickLeaveError = SickByPeriod
                    ? "Enter how many hours they earn each pay period.".Translate()
                    : "Enter how many hours worked earn 1 hour.".Translate();
            }
        }
    }

    private void ApplyTaxTabsTo(UsEmployee us)
    {
        bool before2020 = IsW4Before2020;
        UsW4 w4 = us.W4;
        w4.Version = before2020 ? UsW4Version.Before2020 : UsW4Version.Form2020OrLater;
        w4.FilingStatus = before2020
            ? W4MaritalIndex == 1 ? UsFilingStatus.MarriedJointly : UsFilingStatus.SingleOrMarriedSeparately
            : (UsFilingStatus)Math.Clamp(W4FilingStatusIndex, 0, 2);
        w4.MultipleJobs = W4MultipleJobs;
        w4.DependentsAmount = Amount(W4Dependents);
        w4.OtherIncome = Amount(W4OtherIncome);
        w4.Deductions = Amount(W4Deductions);
        w4.ExtraWithholding = Amount(W4ExtraWithholding);
        w4.Exempt = W4Exempt;
        TryWhole(W4Allowances, out int allowances);
        w4.Allowances = allowances;

        ApplyCertificatesTo(us);

        us.ExemptFromSocialSecurityAndMedicare = ExemptFromSocialSecurityAndMedicare;
        us.ExemptFromFuta = ExemptFromFuta;
        us.NonresidentAlien = NonresidentAlien;
        us.StatutoryEmployee = StatutoryEmployee;
        us.GetsTips = GetsTips;
        // The W-2 still reports the year's earlier tips under this code after the box is unticked.
        us.TippedOccupationCode = SelectedTippedJob?.Code;
        us.ProgramExemptions = ProgramExemptionsToSave(us.ProgramExemptions);
        us.Age50OrOlder = Age50OrOlder;
        us.Age55OrOlder = Age55OrOlder;
        us.RetirementPlan = CoveredByRetirementPlan;
        us.EmployerHsaPerPeriod = Amount(EmployerHsa);
        us.Deductions = DeductionRows
            .Select(r => new UsDeduction
            {
                Kind = r.Kind,
                Amount = Amount(r.Amount),
                IsPercentOfGross = r.IsPercentOfGross,
                HsaCoverage = r.IsHsa ? r.HsaCoverage : UsHsaCoverage.SelfOnly,
            })
            .ToList();

        us.SickLeave = SickLeaveOn
            ? new UsSickLeave
            {
                Mode = SickByPeriod ? UsSickAccrual.PerPayPeriod : UsSickAccrual.PerHoursWorked,
                HoursEarned = SickByPeriod ? Amount(SickHoursEachPeriod) : 1m,
                PerHoursWorked = Amount(SickPerHoursWorked),
                Cap = string.IsNullOrWhiteSpace(SickCap) ? null : Amount(SickCap),
                OpeningBalance = Amount(SickOpeningBalance),
            }
            : null;
    }

    private void ApplyCertificatesTo(UsEmployee us)
    {
        // A form filed for another state starts over, so no other state's answers stay behind under the same keys.
        if (WorkStateForm is { } work)
        {
            if (work.State != _loadedWorkState)
            {
                us.StateForm = new UsStateForm();
            }

            work.WriteTo(us.StateForm);
        }

        if (HomeStateForm is { } home)
        {
            if (home.State != _loadedHomeState || us.HomeStateForm == null)
            {
                us.HomeStateForm = new UsStateForm();
            }

            home.WriteTo(us.HomeStateForm);
        }
        else if (Code(HomeState) != _loadedHomeState)
        {
            us.HomeStateForm = null;
        }

        foreach (UsStateFormSection local in LocalForms)
        {
            string key = us.LocalForms.Keys.FirstOrDefault(k => Code(k) == local.State) ?? local.State;
            if (!us.LocalForms.TryGetValue(key, out UsStateForm? form))
            {
                form = new UsStateForm();
                us.LocalForms[key] = form;
            }

            local.WriteTo(form);
        }
    }

    #endregion

    #region Earlier this year

    public ObservableCollection<EarlierTaxRow> EarlierTaxRows { get; } = [];

    public ObservableCollection<EarlierDeductionRow> EarlierDeductionRows { get; } = [];

    // The saved figures, used to fill rows that have not been typed into yet.
    private EarlierThisYear? _earlierSaved;

    [ObservableProperty]
    private DateTimeOffset? _earlierPaidUpTo;

    [ObservableProperty]
    private string _earlierGrossPay = string.Empty;

    [ObservableProperty]
    private string _earlierError = string.Empty;

    [ObservableProperty]
    private string _earlierPaidUpToError = string.Empty;

    [ObservableProperty]
    private string _earlierQuarterGrossPayError = string.Empty;

    [ObservableProperty]
    private string _earlierEmployerHsa = string.Empty;

    [ObservableProperty]
    private string _earlierQualifiedOvertime = string.Empty;

    [ObservableProperty]
    private bool _showEarlierEmployerHsa;

    [ObservableProperty]
    private string _earlierTipsReported = string.Empty;

    [ObservableProperty]
    private string _earlierSocialSecurityTips = string.Empty;

    [ObservableProperty]
    private string _earlierUncollectedSocialSecurity = string.Empty;

    [ObservableProperty]
    private string _earlierUncollectedMedicare = string.Empty;

    [ObservableProperty]
    private string _earlierQuarterTipsReported = string.Empty;

    [ObservableProperty]
    private string _earlierQuarterSocialSecurityTips = string.Empty;

    [ObservableProperty]
    private string _earlierQuarterUncollectedSocialSecurity = string.Empty;

    [ObservableProperty]
    private string _earlierQuarterUncollectedMedicare = string.Empty;

    // A trial pay on which the engine shows the local taxes it charges without a picked area.
    private const decimal TrialPay = 1000m;

    private readonly HashSet<string> _trialFaults = [];

    public ObservableCollection<EarlierTaxRow> EarlierQuarterTaxRows { get; } = [];

    [ObservableProperty]
    private string _earlierQuarterGrossPay = string.Empty;

    [ObservableProperty]
    private bool _showEarlierQuarter;

    [ObservableProperty]
    private string _earlierQuarterTitle = string.Empty;

    // Quarterly returns report only what was paid in their quarter, so pay up to a date inside a quarter needs that quarter's part apart; a first quarter has no earlier quarter to hold the rest.
    partial void OnEarlierPaidUpToChanged(DateTimeOffset? value)
    {
        DateTime? day = value?.Date;
        ShowEarlierQuarter = day is { } d && UsDueDates.Quarter(d) > 1 && d != UsDueDates.QuarterEnd(d);
        EarlierQuarterTitle = day is { } paid
            ? "Of this, paid from {0} to {1}".TranslateFormat(new DateTime(paid.Year, (UsDueDates.Quarter(paid) - 1) * 3 + 1, 1).ToString("d MMMM"), paid.ToString("d MMMM"))
            : string.Empty;
    }

    private void LoadEarlier(EarlierThisYear? e)
    {
        _earlierSaved = e;
        EarlierPaidUpTo = e == null ? null : new DateTimeOffset(e.PaidThrough);
        EarlierGrossPay = Fmt(e?.GrossPay ?? 0m);
        EarlierEmployerHsa = Fmt(e?.EmployerHsa ?? 0m);
        EarlierQualifiedOvertime = Fmt(e?.QualifiedOvertime ?? 0m);
        EarlierQuarterGrossPay = e?.UsQuarter is { } quarter ? Typed(quarter.GrossPay) : string.Empty;
        EarlierTipsReported = Fmt(e?.UsTipsReported ?? 0m);
        EarlierSocialSecurityTips = Fmt(e?.UsSocialSecurityTips ?? 0m);
        EarlierUncollectedSocialSecurity = Fmt(e?.UsUncollectedSocialSecurity ?? 0m);
        EarlierUncollectedMedicare = Fmt(e?.UsUncollectedMedicare ?? 0m);
        EarlierQuarterTipsReported = QuarterTyped(e?.UsQuarter?.UsTipsReported, e?.UsTipsReported);
        EarlierQuarterSocialSecurityTips = QuarterTyped(e?.UsQuarter?.UsSocialSecurityTips, e?.UsSocialSecurityTips);
        EarlierQuarterUncollectedSocialSecurity = QuarterTyped(e?.UsQuarter?.UsUncollectedSocialSecurity, e?.UsUncollectedSocialSecurity);
        EarlierQuarterUncollectedMedicare = QuarterTyped(e?.UsQuarter?.UsUncollectedMedicare, e?.UsUncollectedMedicare);
        ShowEarlierTips = false;
        RevealEarlierTips();
        EarlierTaxRows.Clear();
        EarlierDeductionRows.Clear();
        EarlierQuarterTaxRows.Clear();
    }

    // An employee with no earlier tips in the year or the quarter keeps the quarter's tip boxes blank rather than showing zero.
    private static string QuarterTyped(decimal? quarter, decimal? year) =>
        quarter is { } part && (part != 0m || year is not (null or 0m)) ? Typed(part) : string.Empty;

    private IEnumerable<string> EarlierTipBoxes =>
        [EarlierTipsReported, EarlierSocialSecurityTips, EarlierUncollectedSocialSecurity, EarlierUncollectedMedicare];

    private IEnumerable<string> EarlierQuarterTipBoxes =>
        [EarlierQuarterTipsReported, EarlierQuarterSocialSecurityTips, EarlierQuarterUncollectedSocialSecurity, EarlierQuarterUncollectedMedicare];

    /// <summary>The taxes and deductions this employee has right now, keeping anything already typed.</summary>
    private void RefreshEarlierRows()
    {
        if (_loading)
        {
            return;
        }

        var typedTaxes = EarlierTaxRows.ToDictionary(r => r.Code);
        var typedDeductions = EarlierDeductionRows.ToDictionary(r => r.Kind, r => r.Amount);
        string state = WorkState.Trim().ToUpperInvariant();
        string home = Code(HomeState);

        var wanted = new List<(string Code, string Label, bool EmployerOnly, bool HasEmployerShare)>
        {
            ("federal", "Federal income tax".Translate(), false, false),
            ("social-security", "Social Security".Translate(), false, false),
            ("medicare", "Medicare".Translate(), false, false),
            ("futa", "FUTA".Translate(), false, false),
        };

        if (state.Length > 0)
        {
            string name = UsStates.Name(state);
            if (HasIncomeTax(state))
            {
                wanted.Add(($"state:{state}", "{0} income tax".TranslateFormat(name), false, false));
            }

            if (home.Length > 0 && home != state && HomeWithholdingReason(home).Length > 0)
            {
                wanted.Add(($"state:{home}", "{0} income tax".TranslateFormat(UsStates.Name(home)), false, false));
            }

            bool employeeUnemployment = StateRates(state)?.Unemployment.EmployeeRate > 0m;
            wanted.Add(($"sui:{state}", "{0} unemployment tax".TranslateFormat(name), !employeeUnemployment, employeeUnemployment));

            foreach (UsProgramRates program in StateRates(state)?.Programs ?? [])
            {
                if (ProgramExemptions.Any(r => r.IsExempt && string.Equals(r.Code, program.Code, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                bool employee = program.EmployeeRate > 0m || program.OwnerTyped || program.EmployeeMaxShare > 0m;
                bool employer = program.EmployerRate > 0m || program.EmployerRateByCompany || program.EmployeeMaxShare != null;
                wanted.Add((UsTaxCodes.Program(state, program.Code), program.Name, employer && !employee, employer && employee));
            }
        }

        foreach (string id in SavedAreaIds(false).Concat(SavedAreaIds(true)).Distinct())
        {
            wanted.Add(($"local:{id}", AreaName(id), false, AreaHasEmployerShare(id)));
        }

        foreach ((string code, string name) in UnpickedLocals().Where(l => wanted.All(w => w.Code != l.Code)))
        {
            wanted.Add((code, name, false, false));
        }

        // A tax paid earlier stays on the year's forms even when the form no longer charges it, such as a state they worked in before.
        foreach (UsTaxAmount kept in _earlierSaved?.UsTaxes.Where(t => wanted.All(w => w.Code != t.Code)
                     && (t.TaxableWages != 0m || t.Withheld != 0m || t.Employer != 0m)) ?? [])
        {
            decimal employee = _earlierSaved!.EmployeeShare(kept);
            decimal employer = _earlierSaved.EmployerShare(kept);
            wanted.Add((kept.Code, EarlierLabel(kept.Code), employee == 0m && employer != 0m, employee != 0m && employer != 0m));
        }

        EarlierTaxRows.Clear();
        foreach ((string code, string label, bool employerOnly, bool hasEmployerShare) in wanted)
        {
            UsTaxAmount? saved = _earlierSaved?.UsTaxes.FirstOrDefault(t => t.Code == code);
            if (typedTaxes.TryGetValue(code, out EarlierTaxRow? typed))
            {
                // A row can change layout as the form changes, so what was typed moves by whose share it is, and keeps a box for every share filled in.
                (string employee, string employer) = typed.EmployerOnly
                    ? (string.Empty, typed.Withheld)
                    : (typed.Withheld, typed.HasEmployerShare ? typed.Employer : string.Empty);
                bool both = employerOnly ? !string.IsNullOrWhiteSpace(employee) : !hasEmployerShare && !string.IsNullOrWhiteSpace(employer);
                bool oneBox = employerOnly && !both;
                bool twoBoxes = hasEmployerShare || both;
                EarlierTaxRows.Add(new EarlierTaxRow(code, label, typed.TaxableWages, oneBox ? employer : employee,
                    twoBoxes ? employer : string.Empty, oneBox, twoBoxes));
            }
            else
            {
                decimal paid = saved == null ? 0m
                    : employerOnly ? _earlierSaved!.EmployerShare(saved)
                    : hasEmployerShare ? _earlierSaved!.EmployeeShare(saved)
                    : saved.Withheld;
                string employer = hasEmployerShare ? Fmt(saved == null ? 0m : _earlierSaved!.EmployerShare(saved)) : string.Empty;
                EarlierTaxRows.Add(new EarlierTaxRow(code, label, Fmt(saved?.TaxableWages ?? 0m), Fmt(paid), employer, employerOnly, hasEmployerShare));
            }
        }

        // The quarter's rows follow the year's, so each tax has the same boxes in both.
        var typedQuarter = EarlierQuarterTaxRows.ToDictionary(r => r.Code);
        EarlierQuarterTaxRows.Clear();
        foreach (EarlierTaxRow year in EarlierTaxRows)
        {
            if (typedQuarter.TryGetValue(year.Code, out EarlierTaxRow? typed)
                && typed.EmployerOnly == year.EmployerOnly && typed.HasEmployerShare == year.HasEmployerShare)
            {
                EarlierQuarterTaxRows.Add(new EarlierTaxRow(year.Code, year.Label, typed.TaxableWages, typed.Withheld, typed.Employer,
                    year.EmployerOnly, year.HasEmployerShare));
                continue;
            }

            UsTaxAmount? saved = _earlierSaved?.UsQuarter?.UsTaxes.FirstOrDefault(t => t.Code == year.Code);
            if (saved == null)
            {
                EarlierQuarterTaxRows.Add(new EarlierTaxRow(year.Code, year.Label, string.Empty, string.Empty, string.Empty,
                    year.EmployerOnly, year.HasEmployerShare));
                continue;
            }

            decimal paid = year.EmployerOnly ? saved.Employer : saved.Withheld;
            string employer = year.HasEmployerShare ? Typed(saved.Employer) : string.Empty;
            EarlierQuarterTaxRows.Add(new EarlierTaxRow(year.Code, year.Label, Typed(saved.TaxableWages), Typed(paid), employer,
                year.EmployerOnly, year.HasEmployerShare));
        }

        ShowEarlierEmployerHsa = DeductionRows.Any(r => r.IsHsa) || Amount(EmployerHsa) > 0m || Amount(EarlierEmployerHsa) > 0m;

        EarlierDeductionRows.Clear();
        foreach (UsDeductionKind kind in DeductionRows.Select(r => r.Kind).Distinct())
        {
            string amount = typedDeductions.TryGetValue(kind, out string? typed)
                ? typed
                : Fmt(_earlierSaved?.UsDeductions.FirstOrDefault(d => d.Kind == kind)?.Amount ?? 0m);
            string label = DeductionKinds.First(k => k.Kind == kind).Label;
            EarlierDeductionRows.Add(new EarlierDeductionRow(kind, label, amount));
        }
    }

    /// <summary>The name of a tax by its code, for a saved figure the form no longer offers.</summary>
    private string EarlierLabel(string code)
    {
        string[] parts = code.Split(':');
        return parts[0] switch
        {
            "local" when parts.Length > 1 => AreaName(code["local:".Length..]),
            "state" when parts.Length > 1 => "{0} income tax".TranslateFormat(UsStates.Name(parts[1])),
            "sui" when parts.Length > 1 => "{0} unemployment tax".TranslateFormat(UsStates.Name(parts[1])),
            "program" when parts.Length > 2 => StateRates(parts[1])?.Programs
                .FirstOrDefault(p => string.Equals(p.Code, parts[2], StringComparison.OrdinalIgnoreCase))?.Name ?? parts[2],
            _ => code,
        };
    }

    // Denver's head tax and St. Louis's payroll expense tax also charge the employer, which the area's tables say.
    private bool AreaHasEmployerShare(string id) =>
        Edition?.Area(id)?.Parameters is { ValueKind: System.Text.Json.JsonValueKind.Object } parameters
        && (parameters.TryGetProperty("employerAmount", out _) || parameters.TryGetProperty("payrollExpenseRate", out _));

    /// <summary>The local taxes a trial pay charges beyond the picked areas, such as Oregon's statewide transit tax, or none when the form can't be paid yet.</summary>
    private List<(string Code, string Name)> UnpickedLocals()
    {
        UsPayrollRateTable? edition = Edition;
        if (edition == null || Code(WorkState).Length == 0)
        {
            return [];
        }

        var trial = new Employee();
        ApplyFormTo(trial, 0m);
        UsEmployee us = trial.Us!;
        us.WorkLocalAreaIds = us.WorkLocalAreaIds.Where(id => edition.Area(id) is { Retired: false }).ToList();
        us.HomeLocalAreaIds = us.HomeLocalAreaIds.Where(id => edition.Area(id) is { Retired: false }).ToList();

        UsPayResult result;
        try
        {
            result = new UsPayrollEngine(_states, _locals).Calculate(new UsPayInput(trial, new UsPayAmounts(TrialPay, 0m, 0m, 0m, 0m, 0m),
                Within(edition), PayFrequency.PeriodsPerYear(), App.CompanyManager?.CompanyData?.Settings.Company.UsPayroll, edition,
                new UsYearToDate(), 1, 0m));
        }

        // The trial only guides which rows to offer, so a form the engine can't pay yet just goes without these rows.
        catch (UsPayrollNotSupportedException)
        {
            return [];
        }

        // Saved rows stay whatever the trial does, so a fault in the tables is logged and the employee can still be saved.
        catch (Exception ex)
        {
            // The ZIP box reruns the trial on every keystroke, so each fault is logged once while the window is open.
            if (_trialFaults.Add($"{ex.GetType().FullName}: {ex.Message}"))
            {
                Log?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.EmployeeTrialPay");
            }

            return [];
        }

        return result.Taxes
            .Where(t => t.Code.StartsWith("local:", StringComparison.Ordinal))
            .Select(t => (t.Code, t.Name))
            .ToList();
    }

    private bool EarlierIsEmpty() =>
        EarlierPaidUpTo == null
        && string.IsNullOrWhiteSpace(EarlierGrossPay)
        && EarlierTaxRows.All(r => string.IsNullOrWhiteSpace(r.TaxableWages) && string.IsNullOrWhiteSpace(r.Withheld)
            && string.IsNullOrWhiteSpace(r.Employer))
        && EarlierDeductionRows.All(r => string.IsNullOrWhiteSpace(r.Amount))
        && (!ShowEarlierEmployerHsa || string.IsNullOrWhiteSpace(EarlierEmployerHsa))
        && string.IsNullOrWhiteSpace(EarlierQualifiedOvertime)
        && EarlierTipBoxes.All(string.IsNullOrWhiteSpace)
        && EarlierQuarterTipBoxes.All(string.IsNullOrWhiteSpace)
        && string.IsNullOrWhiteSpace(EarlierQuarterGrossPay)
        && EarlierQuarterTaxRows.All(r => string.IsNullOrWhiteSpace(r.TaxableWages) && string.IsNullOrWhiteSpace(r.Withheld)
            && string.IsNullOrWhiteSpace(r.Employer));

    private void ValidateEarlier()
    {
        EarlierError = EarlierPaidUpToError = EarlierQuarterGrossPayError = string.Empty;

        RefreshEarlierRows();
        if (EarlierIsEmpty())
        {
            return;
        }

        bool bad = !TryAmount(EarlierGrossPay, out _)
            || EarlierTaxRows.Any(r => !TryAmount(r.TaxableWages, out _) || !TryAmount(r.Withheld, out _) || !TryAmount(r.Employer, out _))
            || EarlierDeductionRows.Any(r => !TryAmount(r.Amount, out _))
            || (ShowEarlierEmployerHsa && !TryAmount(EarlierEmployerHsa, out _))
            || !TryAmount(EarlierQualifiedOvertime, out _)
            || EarlierTipBoxes.Any(b => !TryAmount(b, out _))
            || (ShowEarlierQuarter && (!TryAmount(EarlierQuarterGrossPay, out _)
                || EarlierQuarterTipBoxes.Any(b => !TryAmount(b, out _))
                || EarlierQuarterTaxRows.Any(r => !TryAmount(r.TaxableWages, out _) || !TryAmount(r.Withheld, out _) || !TryAmount(r.Employer, out _))));

        if (bad)
        {
            EarlierError = AmountError.Translate();
        }
        else if (EarlierPaidUpTo == null)
        {
            EarlierPaidUpToError = "Enter the date they were paid up to.".Translate();
        }
        else if (ShowEarlierQuarter && string.IsNullOrWhiteSpace(EarlierQuarterGrossPay))
        {
            EarlierQuarterGrossPayError = "Enter the gross pay paid this quarter, or 0 if there was none.".Translate();
        }
        else if (ShowEarlierQuarter && EarlierQuarterTipBoxes.Zip(EarlierTipBoxes).Any(b => string.IsNullOrWhiteSpace(b.First) && Amount(b.Second) != 0m))
        {
            EarlierError = "Enter the tips and uncollected tax from this quarter, or 0 if there were none.".Translate();
        }
        else if (ShowEarlierQuarter && QuarterExceedsYear())
        {
            EarlierError = "The amounts paid this quarter can't be more than the year's.".Translate();
        }
        else if (TipsExceedGross())
        {
            EarlierError = "Tips can't be more than the gross pay, which includes them.".Translate();
        }
    }

    private bool TipsExceedGross() =>
        Math.Max(Amount(EarlierTipsReported), Amount(EarlierSocialSecurityTips)) > Amount(EarlierGrossPay)
        || (ShowEarlierQuarter && !string.IsNullOrWhiteSpace(EarlierQuarterGrossPay)
            && Math.Max(Amount(EarlierQuarterTipsReported), Amount(EarlierQuarterSocialSecurityTips)) > Amount(EarlierQuarterGrossPay));

    private bool QuarterExceedsYear()
    {
        if (Amount(EarlierQuarterGrossPay) > Amount(EarlierGrossPay))
        {
            return true;
        }

        if (EarlierQuarterTipBoxes.Zip(EarlierTipBoxes).Any(b => Amount(b.First) > Amount(b.Second)))
        {
            return true;
        }

        var years = EarlierTaxRows.ToDictionary(r => r.Code);
        return EarlierQuarterTaxRows.Any(q => years.TryGetValue(q.Code, out EarlierTaxRow? y)
            && ((Amount(y.TaxableWages) > 0m && Amount(q.TaxableWages) > Amount(y.TaxableWages))
                || Amount(q.Withheld) > Amount(y.Withheld)
                || Amount(q.Employer) > Amount(y.Employer)));
    }

    private EarlierThisYear? BuildEarlier()
    {
        if (EarlierIsEmpty() || EarlierPaidUpTo is not { } paidUpTo)
        {
            return null;
        }

        return new EarlierThisYear
        {
            Year = paidUpTo.Year,
            PaidThrough = paidUpTo.DateTime.Date,
            GrossPay = Amount(EarlierGrossPay),
            UsTaxes = EarlierTaxRows
                .Select(r => new UsTaxAmount
                {
                    Code = r.Code,
                    TaxableWages = Amount(r.TaxableWages),
                    Withheld = r.EmployerOnly ? 0m : Amount(r.Withheld),
                    Employer = r.EmployerOnly ? Amount(r.Withheld) : r.HasEmployerShare ? Amount(r.Employer) : 0m,
                })
                .ToList(),
            UsDeductions = EarlierDeductionRows
                .Select(r => new UsDeductionAmount { Kind = r.Kind, Amount = Amount(r.Amount) })
                .ToList(),
            EmployerHsa = ShowEarlierEmployerHsa ? Amount(EarlierEmployerHsa) : 0m,
            QualifiedOvertime = Amount(EarlierQualifiedOvertime),
            UsTipsReported = Amount(EarlierTipsReported),
            UsSocialSecurityTips = Amount(EarlierSocialSecurityTips),
            UsUncollectedSocialSecurity = Amount(EarlierUncollectedSocialSecurity),
            UsUncollectedMedicare = Amount(EarlierUncollectedMedicare),
            UsSharesApart = true,
            UsQuarter = ShowEarlierQuarter ? BuildEarlierQuarter() : null,
        };
    }

    /// <summary>The quarter's part, where a blank tax box takes the year's figure in proportion to the quarter's gross pay.</summary>
    private UsEarlierQuarter BuildEarlierQuarter()
    {
        decimal yearGross = Amount(EarlierGrossPay);
        decimal quarterGross = Amount(EarlierQuarterGrossPay);
        decimal share = yearGross == 0m ? 0m : Math.Clamp(quarterGross / yearGross, 0m, 1m);
        var years = EarlierTaxRows.ToDictionary(r => r.Code);

        decimal Box(string quarterBox, string? yearBox) => string.IsNullOrWhiteSpace(quarterBox)
            ? Math.Round(Amount(yearBox ?? string.Empty) * share, 2, MidpointRounding.AwayFromZero)
            : Amount(quarterBox);

        return new UsEarlierQuarter
        {
            GrossPay = quarterGross,

            // Uncollected tax depends on which pays were short, not on gross pay, so the quarter's tip figures are typed rather than worked out.
            UsTipsReported = Amount(EarlierQuarterTipsReported),
            UsSocialSecurityTips = Amount(EarlierQuarterSocialSecurityTips),
            UsUncollectedSocialSecurity = Amount(EarlierQuarterUncollectedSocialSecurity),
            UsUncollectedMedicare = Amount(EarlierQuarterUncollectedMedicare),
            UsTaxes = EarlierQuarterTaxRows.Select(r =>
            {
                years.TryGetValue(r.Code, out EarlierTaxRow? year);
                decimal paid = Box(r.Withheld, year?.Withheld);
                return new UsTaxAmount
                {
                    Code = r.Code,
                    TaxableWages = Box(r.TaxableWages, year?.TaxableWages),
                    Withheld = r.EmployerOnly ? 0m : paid,
                    Employer = r.EmployerOnly ? paid : r.HasEmployerShare ? Box(r.Employer, year?.Employer) : 0m,
                };
            }).ToList(),
        };
    }

    // A saved quarter figure shows even at zero, so a blank box always means one not filled in.
    private static string Typed(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    #endregion

    #region Save

    private List<string> SavedAreaIds(bool home) =>
        (home ? HomeAreaChoices : WorkAreaChoices).Where(c => c.IsSelected).Select(c => c.Area.Id)
            .Concat(home ? _homeHiddenIds : _workHiddenIds)
            .Distinct()
            .ToList();

    private static decimal Parse(string text) =>
        Behaviors.CurrencyInputBehavior.TryParse(text, out decimal d) ? d : 0m;

    [RelayCommand]
    private void Save()
    {
        if (IsLoadingRates || !IsOpen)
        {
            return;
        }

        if (_editing != null && !HasChanges)
        {
            Close();
            return;
        }

        decimal rate = Parse(PayRate);

        NameError = string.IsNullOrWhiteSpace(Name) ? "Enter a name.".Translate() : string.Empty;
        PayRateError = rate <= 0 ? "Enter a pay rate.".Translate() : string.Empty;
        WorkStateError = WorkState.Trim().Length == 0 ? "Choose the state where they work.".Translate() : string.Empty;
        EndDateError = StartDate is { } start && EndDate is { } end && end < start
            ? "The end date cannot be before the start date.".Translate()
            : string.Empty;

        // Checked but not required, so someone can be paid before their number arrives.
        string digits = new(Ssn.Where(char.IsAsciiDigit).ToArray());
        SsnError = Ssn.Trim().Length > 0 && digits.Length != 9
            ? "A Social Security number is 9 digits.".Translate()
            : string.Empty;
        TippedJobError = GetsTips && SelectedTippedJob == null
            ? "Choose the tipped job for this employee.".Translate()
            : string.Empty;

        ValidateTaxTabs();
        ValidateEarlier();

        if (NameError.Length > 0 || PayRateError.Length > 0 || WorkStateError.Length > 0
            || EndDateError.Length > 0 || SsnError.Length > 0)
        {
            return;
        }

        if (TippedJobError.Length > 0 || TaxFormsError.Length > 0 || DeductionsError.Length > 0 || SickLeaveError.Length > 0
            || EarlierError.Length > 0 || EarlierPaidUpToError.Length > 0 || EarlierQuarterGrossPayError.Length > 0)
        {
            SelectedTabIndex = TippedJobError.Length > 0 || TaxFormsError.Length > 0 ? 1
                : DeductionsError.Length > 0 ? 2
                : SickLeaveError.Length > 0 ? 3
                : 4;
            return;
        }

        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return;
        }

        if (_editing == null)
        {
            Add(data, rate);
        }
        else
        {
            Update(data, _editing, rate);
        }

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        EmployeeSaved?.Invoke(this, EventArgs.Empty);
    }

    private void Add(CompanyData data, decimal rate)
    {
        var employee = new Employee
        {
            Id = new IdGenerator(data).NextEmployeeId(),
            CreatedAt = DateTime.UtcNow,
        };

        ApplyFormTo(employee, rate);
        data.Employees.Add(employee);

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Add employee '{employee.Name}'",
            () =>
            {
                data.Employees.RemoveRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                data.Employees.RestoreRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            }));
    }

    // Edits in place so the pay run lines and lists holding the same object stay valid.
    private void Update(CompanyData data, Employee employee, decimal rate)
    {
        Employee before = Snapshot(employee);
        ApplyFormTo(employee, rate);
        Employee after = Snapshot(employee);

        HistoryFields.UsEmployee.Note(before, after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Edit employee '{employee.Name}'",
            () =>
            {
                Restore(employee, before);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                Restore(employee, after);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            }));
    }

    private void ApplyFormTo(Employee employee, decimal rate)
    {
        string workState = WorkState.Trim().ToUpperInvariant();

        employee.Name = Name.Trim();
        employee.EmployeeNumber = EmployeeNumber.Trim();
        employee.Province = workState;
        employee.PayType = IsSalaried ? PayType.Salary : PayType.Hourly;
        employee.PayRate = rate;
        employee.PayFrequency = PayFrequency;
        employee.StartDate = StartDate?.DateTime;
        employee.EndDate = EndDate?.DateTime;
        employee.Notes = Notes.Trim();
        employee.Address = new Address
        {
            Street = HomeStreet.Trim(),
            City = HomeCity.Trim(),
            State = HomeState.Trim().ToUpperInvariant(),
            ZipCode = HomeZip.Trim(),
            Country = HomeCountry.Trim(),
        };

        // Edited in place, so the tax forms, deductions and sick leave that other tabs own are kept.
        UsEmployee us = employee.Us ??= new UsEmployee();
        us.Ssn = new string(Ssn.Where(char.IsAsciiDigit).ToArray());
        us.WorkAddress = new Address
        {
            Street = WorkStreet.Trim(),
            City = WorkCity.Trim(),
            State = workState,
            ZipCode = WorkZip.Trim(),
            Country = "United States",
        };
        us.WorkLocalAreaIds = SavedAreaIds(false);
        us.HomeLocalAreaIds = SavedAreaIds(true);
        us.HomeStateCertificateFiled = ShowHomeCertificate && HomeStateCertificateFiled;
        ApplyTaxTabsTo(us);
        employee.EarlierThisYear = BuildEarlier();

        employee.UpdatedAt = DateTime.UtcNow;
    }

    private static Employee Snapshot(Employee e) => new()
    {
        Name = e.Name,
        EmployeeNumber = e.EmployeeNumber,
        Province = e.Province,
        PayType = e.PayType,
        PayRate = e.PayRate,
        PayFrequency = e.PayFrequency,
        StartDate = e.StartDate,
        EndDate = e.EndDate,
        Notes = e.Notes,
        Address = Clone(e.Address),
        Us = e.Us == null ? null : JsonSerializer.Deserialize<UsEmployee>(JsonSerializer.Serialize(e.Us)),
        EarlierThisYear = e.EarlierThisYear?.Clone(),
        UpdatedAt = e.UpdatedAt,
    };

    private static void Restore(Employee target, Employee from)
    {
        target.Name = from.Name;
        target.EmployeeNumber = from.EmployeeNumber;
        target.Province = from.Province;
        target.PayType = from.PayType;
        target.PayRate = from.PayRate;
        target.PayFrequency = from.PayFrequency;
        target.StartDate = from.StartDate;
        target.EndDate = from.EndDate;
        target.Notes = from.Notes;
        target.Address = Clone(from.Address);
        target.Us = from.Us == null ? null : JsonSerializer.Deserialize<UsEmployee>(JsonSerializer.Serialize(from.Us));
        target.EarlierThisYear = from.EarlierThisYear?.Clone();
        target.UpdatedAt = from.UpdatedAt;
    }

    private static Address Clone(Address a) => new()
    {
        Street = a.Street,
        City = a.City,
        State = a.State,
        ZipCode = a.ZipCode,
        Country = a.Country,
    };

    #endregion
}
