using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A fund, medical scheme, union or council in payroll setup: a summary line, and the inline editor its Edit button opens.</summary>
public sealed partial class ZaSetupFundRow : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<ZaSetupFundRow> _remove;

    public ZaSetupFundRow(IReadOnlyList<ZaChoice<ZaFundKind>> kinds, ZaFund fund, bool inUse, bool editing, Action changed, Action<ZaSetupFundRow> remove)
    {
        _changed = changed;
        _remove = remove;
        Kinds = kinds;
        Id = fund.Id;
        InUse = inUse;
        _name = fund.Name;
        _kindIndex = Math.Max(0, kinds.ToList().FindIndex(k => k.Value == fund.Kind));
        _number = fund.Number ?? string.Empty;
        _dueDay = fund.DueDay.ToString(CultureInfo.InvariantCulture);
        _isEditing = editing;
    }

    public IReadOnlyList<ZaChoice<ZaFundKind>> Kinds { get; }

    public string Id { get; }

    /// <summary>Employees belong to the fund, so taking it out of setup would leave their contributions with nowhere to go.</summary>
    public bool InUse { get; }

    public bool CanRemove => !InUse;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KindName))]
    private int _kindIndex;

    [ObservableProperty]
    private string _number;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DueText))]
    private string _dueDay;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummary))]
    private bool _isEditing;

    public bool IsSummary => !IsEditing;

    [ObservableProperty]
    private string _error = string.Empty;

    public ZaFundKind Kind => KindIndex >= 0 && KindIndex < Kinds.Count ? Kinds[KindIndex].Value : ZaFundKind.Pension;

    public string KindName => KindIndex >= 0 && KindIndex < Kinds.Count ? Kinds[KindIndex].Label : string.Empty;

    private int? Day => int.TryParse(DueDay.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int day) && day is >= 1 and <= 31 ? day : null;

    public string DueText => Day is { } day ? "Paid by the {0}".TranslateFormat(ZaPayText.Ordinal(day)) : string.Empty;

    public bool Check()
    {
        Error = Name.Trim().Length == 0 ? "Give the fund a name.".Translate()
            : Day == null ? "Enter a day of the month from 1 to 31.".Translate()
            : string.Empty;
        if (Error.Length > 0)
            IsEditing = true;
        return Error.Length == 0;
    }

    public ZaFund ToSaved() => new()
    {
        Id = Id,
        Name = Name.Trim(),
        Kind = Kind,
        Number = Number.Trim().Length > 0 ? Number.Trim() : null,
        DueDay = Day ?? 7,
    };

    public string Snapshot() => $"{Id}:{Name}:{KindIndex}:{Number}:{DueDay}";

    partial void OnNameChanged(string value) => _changed();

    partial void OnKindIndexChanged(int value) => _changed();

    partial void OnNumberChanged(string value) => _changed();

    partial void OnDueDayChanged(string value) => _changed();

    [RelayCommand]
    private void Edit() => IsEditing = !IsEditing;

    [RelayCommand]
    private void Remove()
    {
        if (!InUse)
            _remove(this);
    }
}

/// <summary>The South African payroll setup window: SARS and Department of Labour references, the contact, pay days, programs, and funds.</summary>
public partial class ZaPayrollSetupModalViewModel : ViewModelBase, ICompanyWindow
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(PayeReference), nameof(SdlReference), nameof(UifReference), nameof(LabourUifReference), nameof(SelectedIndustry), nameof(FortnightFrom),
    ];

    private readonly ZaPayrollRateService _rates;
    private bool _loading;
    private bool _etiOffForIndustry;
    private int _openRequests;
    private string _snapshot = string.Empty;

    public ZaPayrollSetupModalViewModel(ZaPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? ZaPayrollRateService.Shared;
        AsOf = asOf;
        Missing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasMissing));
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Raised after a save or its undo, so the pages showing payroll can refresh.</summary>
    public event EventHandler? Saved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private ZaPayrollRateTable? Rates =>
        _rates.IsLoaded ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault() : null;

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoadingRates;

    /// <summary>What the setup still needs before the first pay run, one sentence each.</summary>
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
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadZaRates");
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

    public void CloseForCompanyChange()
    {
        _openRequests++;
        IsOpen = false;
        Funds.Clear();
        Missing.Clear();
        _snapshot = string.Empty;
    }

    #endregion

    #region Fields

    public IReadOnlyList<ZaIndustryChoice> Industries { get; } = ZaSicCodes.All.Select(c => new ZaIndustryChoice(c.Code, c.Description)).ToList();

    public IReadOnlyList<ZaChoice<int>> MonthlyPayDays { get; } =
        Enumerable.Range(1, 31).Select(d => new ZaChoice<int>(d, ZaPayText.Ordinal(d))).Append(new ZaChoice<int>(0, "Last working day".Translate())).ToList();

    public IReadOnlyList<ZaChoice<DayOfWeek>> WeekDays { get; } =
        new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Select(d => new ZaChoice<DayOfWeek>(d, (d switch
            {
                DayOfWeek.Monday => "Monday", DayOfWeek.Tuesday => "Tuesday", DayOfWeek.Wednesday => "Wednesday", DayOfWeek.Thursday => "Thursday",
                DayOfWeek.Friday => "Friday", DayOfWeek.Saturday => "Saturday", _ => "Sunday",
            }).Translate()))
            .ToList();

    public IReadOnlyList<ZaChoice<ZaPayDayMove>> PayDayMoveChoices { get; } =
    [
        new(ZaPayDayMove.WorkingDayBefore, "the working day before".Translate()), new(ZaPayDayMove.WorkingDayAfter, "the working day after".Translate()),
    ];

    public IReadOnlyList<ZaChoice<ZaFundKind>> FundKinds { get; } =
    [
        new(ZaFundKind.Pension, ZaStatutoryCodes.PensionName.Translate()), new(ZaFundKind.Provident, ZaStatutoryCodes.ProvidentName.Translate()),
        new(ZaFundKind.RetirementAnnuity, ZaStatutoryCodes.AnnuityName.Translate()), new(ZaFundKind.MedicalAid, ZaStatutoryCodes.MedicalName.Translate()),
        new(ZaFundKind.UnionOrCouncil, ZaStatutoryCodes.UnionName.Translate()),
    ];

    public string PayeHelp { get; } = "10 digits starting with 7, from your SARS registration letter.".Translate();

    public string SdlUifHelp { get; } = "L (or U) and the same 9 digits as your PAYE reference.".Translate();

    public string LabourUifHelp { get; } = "From your Department of Employment and Labour registration, such as 264875/7.".Translate();

    [ObservableProperty]
    private string _payeReference = string.Empty;

    [ObservableProperty]
    private string _payeReferenceError = string.Empty;

    [ObservableProperty]
    private string _sdlReference = string.Empty;

    [ObservableProperty]
    private string _sdlReferenceError = string.Empty;

    [ObservableProperty]
    private string _uifReference = string.Empty;

    [ObservableProperty]
    private string _uifReferenceError = string.Empty;

    [ObservableProperty]
    private ZaIndustryChoice? _selectedIndustry;

    [ObservableProperty]
    private string _industryNote = string.Empty;

    [ObservableProperty]
    private string _labourUifReference = string.Empty;

    [ObservableProperty]
    private string _labourUifReferenceError = string.Empty;

    [ObservableProperty]
    private string _coidaNumber = string.Empty;

    [ObservableProperty]
    private string _contactName = string.Empty;

    [ObservableProperty]
    private string _contactPosition = string.Empty;

    [ObservableProperty]
    private string _contactPhone = string.Empty;

    [ObservableProperty]
    private string _contactEmail = string.Empty;

    [ObservableProperty]
    private int _monthlyPayDayIndex;

    [ObservableProperty]
    private int _weeklyPayDayIndex;

    [ObservableProperty]
    private int _payDayMoveIndex;

    [ObservableProperty]
    private bool _showsFortnightly;

    [ObservableProperty]
    private int _fortnightDayIndex = 4;

    [ObservableProperty]
    private DateTimeOffset? _fortnightFrom;

    [ObservableProperty]
    private bool _sdlRegistered = true;

    [ObservableProperty]
    private string _sdlNote = string.Empty;

    [ObservableProperty]
    private bool _claimEti = true;

    [ObservableProperty]
    private bool _canClaimEti = true;

    [ObservableProperty]
    private string _etiNote = string.Empty;

    public ObservableCollection<ZaSetupFundRow> Funds { get; } = [];

    #endregion

    #region Loading

    private void Load()
    {
        _loading = true;
        try
        {
            CompanyData? data = Data;
            ZaPayrollSetup setup = data?.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
            ZaPayrollRateTable? rates = Rates;

            PayeReference = setup.PayeReference ?? string.Empty;
            SdlReference = setup.SdlReference ?? string.Empty;
            UifReference = setup.UifReference ?? string.Empty;
            SelectedIndustry = Industries.FirstOrDefault(i => i.Code == setup.Sic7Code?.Trim());
            LabourUifReference = setup.LabourUifReference ?? string.Empty;
            CoidaNumber = setup.CoidaNumber ?? string.Empty;
            ContactName = setup.ContactName ?? string.Empty;
            ContactPosition = setup.ContactPosition ?? string.Empty;
            ContactPhone = setup.ContactPhone ?? string.Empty;
            ContactEmail = setup.ContactEmail ?? string.Empty;
            MonthlyPayDayIndex = Math.Max(0, MonthlyPayDays.ToList().FindIndex(d => d.Value == setup.MonthlyPayDay));
            WeeklyPayDayIndex = Math.Max(0, WeekDays.ToList().FindIndex(d => d.Value == setup.WeeklyPayDay));
            PayDayMoveIndex = Math.Max(0, PayDayMoveChoices.ToList().FindIndex(m => m.Value == setup.PayDayMoves));
            FortnightFrom = setup.FortnightFirstPayDay is { } first ? new DateTimeOffset(first) : null;
            FortnightDayIndex = Math.Max(0, WeekDays.ToList().FindIndex(d => d.Value == (setup.FortnightFirstPayDay?.DayOfWeek ?? setup.WeeklyPayDay)));
            ShowsFortnightly = setup.FortnightFirstPayDay != null
                               || (data?.Employees.Any(e => e.Za != null && !e.IsArchived && e.PayFrequency == PayFrequency.Biweekly) ?? false);
            SdlRegistered = setup.SdlRegistered;
            ClaimEti = setup.ClaimEti && CanClaimEti;
            _etiOffForIndustry = false;

            SdlNote = rates == null ? string.Empty : "Required once your pay bill is over {0} a year".TranslateFormat(ZaPayText.WholeRand(rates.Sdl.PayBillThreshold));
            EtiNote = rates == null ? string.Empty : "For staff aged {0} to {1} earning under {2} a month".TranslateFormat(
                rates.Eti.MinimumAge, rates.Eti.MaximumAge, ZaPayText.WholeRand(rates.Eti.TableAt(Today).Bands.Last().From));

            Funds.Clear();
            HashSet<string> used = (data?.Employees ?? [])
                .Where(e => e.Za != null)
                .SelectMany(e => e.Za!.Funds.Select(m => m.FundId).Append(e.Za.MedicalAid?.FundId ?? string.Empty))
                .ToHashSet(StringComparer.Ordinal);
            foreach (ZaFund fund in setup.Funds)
                Funds.Add(new ZaSetupFundRow(FundKinds, fund, used.Contains(fund.Id), editing: false, Changed, RemoveFund));

            PayeReferenceError = SdlReferenceError = UifReferenceError = LabourUifReferenceError = string.Empty;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
        _snapshot = FormSnapshot();
    }

    #endregion

    #region Working out

    private void Changed()
    {
        if (!_loading)
            Refresh();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName == null || !Inputs.Contains(e.PropertyName))
            return;
        Refresh();
    }

    // A code the ETI Act leaves out turns the incentive off, and picking another code afterwards turns it back on.
    partial void OnSelectedIndustryChanged(ZaIndustryChoice? value)
    {
        bool noEti = value != null && ZaSicCodes.NoEti.Contains(value.Code);
        CanClaimEti = !noEti;
        IndustryNote = noEti ? "Businesses in this industry can't claim the Employment Tax Incentive.".Translate() : string.Empty;
        if (noEti)
        {
            if (!_loading && ClaimEti)
                _etiOffForIndustry = true;
            ClaimEti = false;
        }
        else if (_etiOffForIndustry)
        {
            _etiOffForIndustry = false;
            ClaimEti = true;
        }
    }

    // The fortnights count from a pay day, so the weekday and the first date stay the same day of the week.
    partial void OnFortnightDayIndexChanged(int value)
    {
        if (_loading || FortnightFrom is not { } from || value < 0 || value >= WeekDays.Count)
            return;
        DayOfWeek day = WeekDays[value].Value;
        if (from.DayOfWeek != day)
            FortnightFrom = from.AddDays(((int)day - (int)from.DayOfWeek + 7) % 7);
    }

    partial void OnFortnightFromChanged(DateTimeOffset? value)
    {
        if (_loading || value is not { } from)
            return;
        int index = WeekDays.ToList().FindIndex(d => d.Value == from.DayOfWeek);
        if (index >= 0 && index != FortnightDayIndex)
            FortnightDayIndex = index;
    }

    private void Refresh()
    {
        CheckLive();
        var missing = new List<string>();
        if (PayeReference.Trim().Length == 0)
            missing.Add("Add your PAYE reference.".Translate());
        if (LabourUifReference.Trim().Length == 0)
            missing.Add("Add your UIF reference number from the Department of Labour.".Translate());
        if (SelectedIndustry == null)
            missing.Add("Add your industry code.".Translate());
        if (ShowsFortnightly && FortnightFrom == null)
            missing.Add("Add the day fortnightly staff are paid from.".Translate());
        if (!missing.SequenceEqual(Missing))
        {
            Missing.Clear();
            foreach (string item in missing)
                Missing.Add(item);
        }
    }

    /// <summary>The reference checks shown once a whole number is typed.</summary>
    private void CheckLive()
    {
        string paye = Clean(PayeReference);
        PayeReferenceError = paye.Length >= 10 && !ZaIdNumbers.IsValidPayeReference(paye) ? PayeMessage : string.Empty;
        string sdl = Clean(SdlReference);
        SdlReferenceError = sdl.Length >= 10 && !SameAsPaye(sdl, 'L') ? SdlMessage : string.Empty;
        string uif = Clean(UifReference);
        UifReferenceError = uif.Length >= 10 && !SameAsPaye(uif, 'U') ? UifMessage : string.Empty;
        string labour = LabourUifReference.Trim();
        LabourUifReferenceError = labour.Length >= 8 && !ZaIdNumbers.IsValidLabourUifReference(labour) ? LabourMessage : string.Empty;
    }

    private static string PayeMessage => "This PAYE reference doesn't check out. It's 10 digits starting with 7.".Translate();

    private static string SdlMessage => "This SDL reference doesn't check out. It's L and the same 9 digits as your PAYE reference.".Translate();

    private static string UifMessage => "This UIF reference doesn't check out. It's U and the same 9 digits as your PAYE reference.".Translate();

    private static string LabourMessage => "This UIF reference number doesn't check out. Copy it as your Department of Labour registration shows it.".Translate();

    private static string Clean(string text) => ZaPayText.Digits(text).ToUpperInvariant();

    // The SDL and UIF references share the PAYE reference's last nine digits, so a valid one that doesn't match is a typing slip.
    private bool SameAsPaye(string reference, char letter)
    {
        bool valid = letter == 'L' ? ZaIdNumbers.IsValidSdlReference(reference) : ZaIdNumbers.IsValidSarsUifReference(reference);
        string paye = Clean(PayeReference);
        return valid && (!ZaIdNumbers.IsValidPayeReference(paye) || paye[1..] == reference[1..]);
    }

    #endregion

    #region Saving

    private bool Validate()
    {
        CheckLive();
        string paye = Clean(PayeReference), sdl = Clean(SdlReference), uif = Clean(UifReference), labour = LabourUifReference.Trim();
        if (paye.Length > 0 && !ZaIdNumbers.IsValidPayeReference(paye))
            PayeReferenceError = PayeMessage;
        if (sdl.Length > 0 && !SameAsPaye(sdl, 'L'))
            SdlReferenceError = SdlMessage;
        if (uif.Length > 0 && !SameAsPaye(uif, 'U'))
            UifReferenceError = UifMessage;
        if (labour.Length > 0 && !ZaIdNumbers.IsValidLabourUifReference(labour))
            LabourUifReferenceError = LabourMessage;
        bool funds = Funds.Aggregate(true, (ok, row) => row.Check() && ok);
        return funds && PayeReferenceError.Length + SdlReferenceError.Length + UifReferenceError.Length + LabourUifReferenceError.Length == 0;
    }

    [RelayCommand]
    private void Save()
    {
        if (IsLoadingRates || !IsOpen || Data is not { } data || !Validate())
            return;

        ZaPayrollSetup? before = data.Settings.Company.ZaPayroll is { } held ? Copy(held) : null;
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ??= new ZaPayrollSetup();

        setup.PayeReference = Text(Clean(PayeReference));
        setup.SdlReference = Text(Clean(SdlReference));
        setup.UifReference = Text(Clean(UifReference));
        setup.Sic7Code = SelectedIndustry?.Code;
        setup.LabourUifReference = Text(LabourUifReference);
        setup.CoidaNumber = Text(CoidaNumber);
        setup.ContactName = Text(ContactName);
        setup.ContactPosition = Text(ContactPosition);
        setup.ContactPhone = Text(ZaPayText.Digits(ContactPhone));
        setup.ContactEmail = Text(ContactEmail);
        setup.MonthlyPayDay = MonthlyPayDayIndex >= 0 && MonthlyPayDayIndex < MonthlyPayDays.Count ? MonthlyPayDays[MonthlyPayDayIndex].Value : 25;
        setup.WeeklyPayDay = WeeklyPayDayIndex >= 0 && WeeklyPayDayIndex < WeekDays.Count ? WeekDays[WeeklyPayDayIndex].Value : DayOfWeek.Friday;
        setup.PayDayMoves = PayDayMoveIndex >= 0 && PayDayMoveIndex < PayDayMoveChoices.Count ? PayDayMoveChoices[PayDayMoveIndex].Value : ZaPayDayMove.WorkingDayBefore;
        setup.FortnightFirstPayDay = FortnightFrom?.Date;
        setup.SdlRegistered = SdlRegistered;
        setup.ClaimEti = CanClaimEti && ClaimEti;
        setup.Funds = Funds.Select(f => f.ToSaved()).ToList();

        ZaPayrollSetup after = Copy(setup);
        HistoryFields.ZaPayrollSetup.Note(before ?? new ZaPayrollSetup(), after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Change payroll setup",
            () => Restore(data, before),
            () => Restore(data, after)));

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private static string? Text(string value) => value.Trim().Length > 0 ? value.Trim() : null;

    [RelayCommand]
    private void AddFund()
    {
        HashSet<string> taken = Funds.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        int n = 1;
        while (taken.Contains($"fund-{n}"))
            n++;
        Funds.Add(new ZaSetupFundRow(FundKinds, new ZaFund { Id = $"fund-{n}", Kind = ZaFundKind.Pension }, inUse: false, editing: true, Changed, RemoveFund));
    }

    private void RemoveFund(ZaSetupFundRow row)
    {
        Funds.Remove(row);
        Changed();
    }

    private static ZaPayrollSetup Copy(ZaPayrollSetup setup) => JsonSerializer.Deserialize<ZaPayrollSetup>(JsonSerializer.Serialize(setup))!;

    private void Restore(CompanyData data, ZaPayrollSetup? from)
    {
        data.Settings.Company.ZaPayroll = from == null ? null : Copy(from);
        App.CompanyManager?.MarkAsChanged();
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private string FormSnapshot() => string.Join('\u001f', new object?[]
    {
        PayeReference, SdlReference, UifReference, SelectedIndustry?.Code, LabourUifReference, CoidaNumber, ContactName, ContactPosition, ContactPhone,
        ContactEmail, MonthlyPayDayIndex, WeeklyPayDayIndex, PayDayMoveIndex, FortnightDayIndex, FortnightFrom, SdlRegistered, ClaimEti,
        string.Join(';', Funds.Select(f => f.Snapshot())),
    });

    #endregion
}
