using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A month the Singapore pay run window offers on step 1: the next month to pay, or another run for a month already paid.</summary>
public sealed record SgPayRunMonthOption(DateTime Month, bool IsSecondRun, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One employee on the Singapore pay run's hours and pay step: what was typed for the month, and the gross it works out to.</summary>
public sealed partial class SgPayRunHoursRow : ObservableObject
{
    private readonly Action _changed;

    public SgPayRunHoursRow(string employeeId, string name, bool isHourly, bool coveredByPart4, Action changed)
    {
        EmployeeId = employeeId;
        Name = name;
        IsHourly = isHourly;
        CoveredByPart4 = coveredByPart4;
        _changed = changed;
        _overtimeHours = coveredByPart4 ? "0" : string.Empty;
    }

    public string EmployeeId { get; }

    public string Name { get; }

    /// <summary>The one-off pay items the Other pay editor offers, by name.</summary>
    public IReadOnlyList<string> ItemNames { get; init; } = [];

    /// <summary>The kinds of deduction the Other pay editor offers, by name.</summary>
    public IReadOnlyList<string> KindNames { get; init; } = [];

    /// <summary>Paid by the hour, so the row asks for hours instead of days worked.</summary>
    public bool IsHourly { get; }

    public bool IsSalaried => !IsHourly;

    /// <summary>Whether Part 4 of the Employment Act covers the employee; for others the overtime and rest day cells show a dash until clicked.</summary>
    public bool CoveredByPart4 { get; }

    [ObservableProperty]
    private string _monthlyPay = string.Empty;

    [ObservableProperty]
    private string _daysWorked = string.Empty;

    /// <summary>"of 23": the working days in the month, or in the part of it the employee works.</summary>
    [ObservableProperty]
    private string _daysOf = string.Empty;

    [ObservableProperty]
    private string _hours = "0";

    [ObservableProperty]
    private string _overtimeHours;

    [ObservableProperty]
    private string _restEmployerFull = string.Empty;

    [ObservableProperty]
    private string _restEmployerHalf = string.Empty;

    [ObservableProperty]
    private string _restEmployeeFull = string.Empty;

    [ObservableProperty]
    private string _restEmployeeHalf = string.Empty;

    [ObservableProperty]
    private string _holidaysWorked = string.Empty;

    /// <summary>What the rest day and holiday cell shows, such as "1 rest day, you asked".</summary>
    [ObservableProperty]
    private string _restDaySummary = string.Empty;

    [ObservableProperty]
    private bool _isRestDayOpen;

    [ObservableProperty]
    private string _bonus = "0.00";

    /// <summary>One-off pay other than the AWS, and deductions, as the Other pay cell's editor lists them.</summary>
    public ObservableCollection<SgPayRunOneOffEntry> OtherPayItems { get; } = [];

    public ObservableCollection<SgPayRunDeductionEntry> Deductions { get; } = [];

    /// <summary>What the Other pay cell shows: the one-off pay less the deductions typed.</summary>
    [ObservableProperty]
    private string _otherPaySummary = "0.00";

    [ObservableProperty]
    private bool _isOtherPayOpen;

    [ObservableProperty]
    private string _gross = string.Empty;

    partial void OnDaysWorkedChanged(string value) => _changed();

    partial void OnHoursChanged(string value) => _changed();

    partial void OnOvertimeHoursChanged(string value) => _changed();

    partial void OnRestEmployerFullChanged(string value) => _changed();

    partial void OnRestEmployerHalfChanged(string value) => _changed();

    partial void OnRestEmployeeFullChanged(string value) => _changed();

    partial void OnRestEmployeeHalfChanged(string value) => _changed();

    partial void OnHolidaysWorkedChanged(string value) => _changed();

    partial void OnBonusChanged(string value) => _changed();

    [RelayCommand]
    private void ToggleRestDay() => IsRestDayOpen = !IsRestDayOpen;

    [RelayCommand]
    private void ToggleOtherPay() => IsOtherPayOpen = !IsOtherPayOpen;

    [RelayCommand]
    private void AddOtherPay() => OtherPayItems.Add(new SgPayRunOneOffEntry(ItemNames, 0, string.Empty, _changed, e => Remove(OtherPayItems, e)));

    [RelayCommand]
    private void AddDeduction() => Deductions.Add(new SgPayRunDeductionEntry(KindNames, 0, string.Empty, _changed, e => Remove(Deductions, e)));

    /// <summary>Adds a one-off amount as the item at the index of the window's one-off items, as the Other pay editor would.</summary>
    public SgPayRunOneOffEntry EnterOtherPay(int itemIndex, string amount)
    {
        var entry = new SgPayRunOneOffEntry(ItemNames, itemIndex, amount, _changed, e => Remove(OtherPayItems, e));
        OtherPayItems.Add(entry);
        _changed();
        return entry;
    }

    /// <summary>Adds a deduction of the kind at the index of the window's deduction kinds, as the Other pay editor would.</summary>
    public SgPayRunDeductionEntry EnterDeduction(int kindIndex, string amount)
    {
        var entry = new SgPayRunDeductionEntry(KindNames, kindIndex, amount, _changed, e => Remove(Deductions, e));
        Deductions.Add(entry);
        _changed();
        return entry;
    }

    private void Remove<T>(ObservableCollection<T> list, T entry)
    {
        list.Remove(entry);
        _changed();
    }
}

/// <summary>One one-off amount in the Other pay editor: which pay item, and how much.</summary>
public sealed partial class SgPayRunOneOffEntry(IReadOnlyList<string> names, int itemIndex, string amount, Action changed, Action<SgPayRunOneOffEntry> remove) : ObservableObject
{
    public IReadOnlyList<string> Names { get; } = names;

    [ObservableProperty]
    private int _itemIndex = itemIndex;

    [ObservableProperty]
    private string _amount = amount;

    partial void OnItemIndexChanged(int value) => changed();

    partial void OnAmountChanged(string value) => changed();

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>One deduction in the Other pay editor: what kind, and how much.</summary>
public sealed partial class SgPayRunDeductionEntry(IReadOnlyList<string> names, int kindIndex, string amount, Action changed, Action<SgPayRunDeductionEntry> remove) : ObservableObject
{
    public IReadOnlyList<string> Names { get; } = names;

    [ObservableProperty]
    private int _kindIndex = kindIndex;

    [ObservableProperty]
    private string _amount = amount;

    partial void OnKindIndexChanged(int value) => changed();

    partial void OnAmountChanged(string value) => changed();

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>One line of an employee's pay on the Singapore review step.</summary>
public sealed record SgPayRunReviewLine(string Name, string Amount, bool IsTotal = false, bool IsNet = false);

/// <summary>One employee on the Singapore review step: gross and net, opening to every line, the employer's cost and the CPF wages.</summary>
public sealed partial class SgPayRunReviewEmployee : ObservableObject
{
    public required string EmployeeId { get; init; }

    public required string Name { get; init; }

    public required string Gross { get; init; }

    public required string Net { get; init; }

    public required IReadOnlyList<SgPayRunReviewLine> Lines { get; init; }

    public string EmployerCost { get; init; } = string.Empty;

    public string CpfWages { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>Something that stops the Singapore run being approved until it is fixed, with the button that opens where it is fixed.</summary>
public sealed partial class SgPayRunBlock(string text, string fixText, Action fix) : ObservableObject
{
    public string Text { get; } = text;

    public string FixText { get; } = fixText;

    [RelayCommand]
    private void Fix() => fix();
}

/// <summary>What the run owes one body, on the review's totals card: "Owed to CPF Board", the amount, and what it is for and by when.</summary>
public sealed record SgPayRunOwedRow(string AgencyId, string Name, string Amount, string Note);
