using System.Collections.ObjectModel;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The one-off pay, deductions and travel categories the Irish Other pay editor offers, with the English names kept on the lines.</summary>
internal static class IePayRunKinds
{
    public static readonly (IeOtherPayKind Kind, string Name)[] Pay =
    [
        (IeOtherPayKind.Bonus, IePay.Bonus),
        (IeOtherPayKind.Commission, IePay.Commission),
        (IeOtherPayKind.BackPay, IePay.BackPay),
        (IeOtherPayKind.HolidayPayInAdvance, IePay.HolidayPayInAdvance),
        (IeOtherPayKind.SickPay, IePay.SickPay),
        (IeOtherPayKind.PublicHolidayPay, IePay.PublicHolidayPay),
        (IeOtherPayKind.RemoteWorkingDays, IePay.RemoteWorking),
        (IeOtherPayKind.TravelAndSubsistence, IePay.TravelAndSubsistence),
        (IeOtherPayKind.OtherPay, IePay.OtherPay),
    ];

    public static readonly (IeOtherPayKind Kind, IeSacrificeKind? Sacrifice, string Name)[] Deductions =
    [
        (IeOtherPayKind.SalarySacrifice, IeSacrificeKind.TravelPass, IePay.TravelPassSacrifice),
        (IeOtherPayKind.SalarySacrifice, IeSacrificeKind.CycleToWork, IePay.CycleToWorkSacrifice),
        (IeOtherPayKind.Advance, null, IePay.AdvanceRepaid),
        (IeOtherPayKind.Loan, null, IePay.LoanRepayment),
        (IeOtherPayKind.Union, null, IePay.UnionFee),
        (IeOtherPayKind.OtherDeduction, null, IePay.OtherDeduction),
    ];

    /// <summary>Revenue's sub-categories for tax-free travel and subsistence, as Enhanced Reporting names them.</summary>
    public static readonly (IeTravelCategory Category, string Name)[] Travel =
    [
        (IeTravelCategory.TravelVouched, "Travel, vouched"),
        (IeTravelCategory.TravelUnvouched, "Travel, unvouched"),
        (IeTravelCategory.SubsistenceVouched, "Subsistence, vouched"),
        (IeTravelCategory.SubsistenceUnvouched, "Subsistence, unvouched"),
        (IeTravelCategory.SiteBasedEmployees, "Site based employees"),
        (IeTravelCategory.EmergencyTravel, "Emergency travel"),
        (IeTravelCategory.EatingOnSite, "Eating on site"),
        (IeTravelCategory.AdvancePayment, "Advance payment"),
    ];

    public static IeOtherPayKind? PayKindAt(int index) => index >= 0 && index < Pay.Length ? Pay[index].Kind : null;
}

/// <summary>A pay frequency the Irish pay run window offers on step 1, one for each pay day switched on in setup.</summary>
public sealed record IePayRunFrequencyOption(PayFrequency Frequency, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One employee on the Irish pay run's hours and pay step: what was typed for the period, and the gross it works out to.</summary>
public sealed partial class IePayRunHoursRow : ObservableObject
{
    private readonly Action _changed;
    private bool _showing;

    public IePayRunHoursRow(string employeeId, string name, bool isHourly, bool hasOvertime, Action changed)
    {
        EmployeeId = employeeId;
        Name = name;
        IsHourly = isHourly;
        HasOvertime = hasOvertime;
        _changed = changed;
        _overtime = hasOvertime ? "0" : string.Empty;
    }

    public string EmployeeId { get; }

    public string Name { get; }

    /// <summary>Paid by the hour, so the row asks for hours instead of days paid.</summary>
    public bool IsHourly { get; }

    public bool IsSalaried => !IsHourly;

    /// <summary>Whether overtime can be entered; a director's cell shows a dash.</summary>
    public bool HasOvertime { get; }

    /// <summary>The days the draft started with: none for the whole period, or 0 for someone a second run already paid.</summary>
    public decimal? InitialDaysPaid { get; init; }

    public IReadOnlyList<string> PayKindNames { get; init; } = [];

    public IReadOnlyList<string> DeductionKindNames { get; init; } = [];

    public IReadOnlyList<string> TravelCategoryNames { get; init; } = [];

    /// <summary>Whether the days paid were typed rather than worked out, so a sick day added later doesn't overwrite them.</summary>
    public bool DaysTyped { get; private set; }

    [ObservableProperty]
    private string _monthlyPay = string.Empty;

    [ObservableProperty]
    private string _daysPaid = string.Empty;

    /// <summary>"of 21": the period's working days.</summary>
    [ObservableProperty]
    private string _daysOf = string.Empty;

    [ObservableProperty]
    private string _hours = "0";

    [ObservableProperty]
    private string _overtime;

    [ObservableProperty]
    private string _bonus = "0.00";

    /// <summary>The benefits in kind for the period, read only, such as "337.50 car".</summary>
    [ObservableProperty]
    private string _benefits = "–";

    /// <summary>What the Other pay cell shows: the one-off pay less the deductions typed.</summary>
    [ObservableProperty]
    private string _otherPay = "0.00";

    [ObservableProperty]
    private bool _isOtherPayOpen;

    [ObservableProperty]
    private string _gross = string.Empty;

    public ObservableCollection<IePayRunOtherPayEntry> OtherPayItems { get; } = [];

    public ObservableCollection<IePayRunDeductionEntry> Deductions { get; } = [];

    /// <summary>Shows the worked-out days paid without counting them as typed.</summary>
    public void ShowDays(string days)
    {
        _showing = true;
        DaysPaid = days;
        _showing = false;
    }

    partial void OnDaysPaidChanged(string value)
    {
        if (_showing)
            return;
        DaysTyped = true;
        _changed();
    }

    partial void OnHoursChanged(string value) => _changed();

    partial void OnOvertimeChanged(string value) => _changed();

    partial void OnBonusChanged(string value) => _changed();

    [RelayCommand]
    private void ToggleOtherPay() => IsOtherPayOpen = !IsOtherPayOpen;

    [RelayCommand]
    private void AddOtherPay() => OtherPayItems.Add(NewPay(0));

    [RelayCommand]
    private void AddDeduction() => Deductions.Add(NewDeduction(0));

    /// <summary>Adds one-off pay of the kind at the index of the editor's kinds, as the Other pay editor would; quantity is the weeks or days it covers.</summary>
    public IePayRunOtherPayEntry EnterOtherPay(int kindIndex, string amount, string quantity = "", int categoryIndex = 0, string description = "")
    {
        IePayRunOtherPayEntry entry = NewPay(kindIndex);
        entry.Amount = amount;
        entry.Quantity = quantity;
        entry.CategoryIndex = categoryIndex;
        entry.Description = description;
        OtherPayItems.Add(entry);
        _changed();
        return entry;
    }

    /// <summary>Adds a deduction of the kind at the index of the editor's deduction kinds, as the Other pay editor would.</summary>
    public IePayRunDeductionEntry EnterDeduction(int kindIndex, string amount, string description = "")
    {
        IePayRunDeductionEntry entry = NewDeduction(kindIndex);
        entry.Amount = amount;
        entry.Description = description;
        Deductions.Add(entry);
        _changed();
        return entry;
    }

    private IePayRunOtherPayEntry NewPay(int kindIndex) =>
        new(PayKindNames, TravelCategoryNames, kindIndex, _changed, e => Remove(OtherPayItems, e));

    private IePayRunDeductionEntry NewDeduction(int kindIndex) => new(DeductionKindNames, kindIndex, _changed, e => Remove(Deductions, e));

    private void Remove<T>(ObservableCollection<T> list, T entry)
    {
        list.Remove(entry);
        _changed();
    }
}

/// <summary>One piece of one-off pay in the Other pay editor: its kind, the weeks or days it covers, the travel category or description, and the amount.</summary>
public sealed partial class IePayRunOtherPayEntry(
    IReadOnlyList<string> names, IReadOnlyList<string> categoryNames, int kindIndex, Action changed, Action<IePayRunOtherPayEntry> remove) : ObservableObject
{
    public IReadOnlyList<string> Names { get; } = names;

    public IReadOnlyList<string> CategoryNames { get; } = categoryNames;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuantity), nameof(QuantityLabel), nameof(HasCategory), nameof(HasDescription), nameof(AmountHint))]
    private int _kindIndex = kindIndex;

    [ObservableProperty]
    private string _quantity = string.Empty;

    [ObservableProperty]
    private int _categoryIndex;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _amount = string.Empty;

    private IeOtherPayKind? Kind => IePayRunKinds.PayKindAt(KindIndex);

    /// <summary>Holiday pay in advance asks for weeks, and sick pay, public holiday pay and remote working for days.</summary>
    public bool HasQuantity => Kind is IeOtherPayKind.HolidayPayInAdvance or IeOtherPayKind.SickPay or IeOtherPayKind.PublicHolidayPay or IeOtherPayKind.RemoteWorkingDays;

    public string QuantityLabel => Kind == IeOtherPayKind.HolidayPayInAdvance ? "weeks".Translate() : "days".Translate();

    public bool HasCategory => Kind == IeOtherPayKind.TravelAndSubsistence;

    public bool HasDescription => Kind == IeOtherPayKind.OtherPay;

    /// <summary>The amount box says it is worked out from the weeks or days when left empty.</summary>
    public string AmountHint => HasQuantity ? "Worked out".Translate() : "0.00";

    partial void OnKindIndexChanged(int value) => changed();

    partial void OnQuantityChanged(string value) => changed();

    partial void OnCategoryIndexChanged(int value) => changed();

    partial void OnDescriptionChanged(string value) => changed();

    partial void OnAmountChanged(string value) => changed();

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>One deduction in the Other pay editor: its kind, a description for any other deduction, and the amount.</summary>
public sealed partial class IePayRunDeductionEntry(IReadOnlyList<string> names, int kindIndex, Action changed, Action<IePayRunDeductionEntry> remove) : ObservableObject
{
    public IReadOnlyList<string> Names { get; } = names;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    private int _kindIndex = kindIndex;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _amount = string.Empty;

    public bool HasDescription => KindIndex >= 0 && KindIndex < IePayRunKinds.Deductions.Length && IePayRunKinds.Deductions[KindIndex].Kind == IeOtherPayKind.OtherDeduction;

    partial void OnKindIndexChanged(int value) => changed();

    partial void OnDescriptionChanged(string value) => changed();

    partial void OnAmountChanged(string value) => changed();

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>One line of an employee's pay on the Irish review step.</summary>
public sealed record IePayRunReviewLine(string Name, string Amount, bool IsTotal = false, bool IsNet = false);

/// <summary>One employee on the Irish review step: gross and net, opening to every line, the employer's cost and the tax basis.</summary>
public sealed partial class IePayRunReviewEmployee : ObservableObject
{
    public required string EmployeeId { get; init; }

    public required string Name { get; init; }

    public required string Gross { get; init; }

    public required string Net { get; init; }

    public required IReadOnlyList<IePayRunReviewLine> Lines { get; init; }

    public string EmployerCost { get; init; } = string.Empty;

    /// <summary>The tax basis with its credits and cut-off, then the PRSI class and weeks.</summary>
    public string Basis { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>Something that stops the Irish run being approved until it is fixed, with the button that opens where it is fixed when there is one.</summary>
public sealed partial class IePayRunBlock(string text, string? fixText = null, Action? fix = null) : ObservableObject
{
    public string Text { get; } = text;

    public string FixText { get; } = fixText ?? string.Empty;

    public bool HasFix => fix != null;

    [RelayCommand]
    private void Fix() => fix?.Invoke();
}

/// <summary>What the run owes one body, on the review's totals card: "Owed to Revenue", the amount, and what it is for and by when.</summary>
public sealed record IePayRunOwedRow(string AgencyId, string Name, string Amount, string Note);
