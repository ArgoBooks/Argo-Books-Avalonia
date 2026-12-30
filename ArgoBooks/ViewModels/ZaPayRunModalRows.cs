using System.Collections.ObjectModel;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One choice in the pay run's "Who" list: the staff paid at one frequency, such as "Monthly staff (5)".</summary>
public sealed record ZaPayRunFrequency(PayFrequency Frequency, string Label);

/// <summary>One kind of pay in the "Add pay" menu, which adds a row of that kind under the chosen employee.</summary>
public sealed partial class ZaPayKindChoice(ZaOneOffKind kind, string label, Action<ZaOneOffKind> add)
{
    public ZaOneOffKind Kind { get; } = kind;

    public string Label { get; } = label;

    [RelayCommand]
    private void Add() => add(Kind);
}

/// <summary>A one-off amount typed under an employee on the pay run's second step, such as a bonus or back pay.</summary>
public sealed partial class ZaPayRunOneOffRow(ZaOneOffKind kind, string name, Action changed, Action<ZaPayRunOneOffRow> remove) : ObservableObject
{
    public ZaOneOffKind Kind { get; } = kind;

    public string Name { get; } = name;

    /// <summary>A bonus always uses SARS's bonus method, so only the other kinds can be spread over several pays.</summary>
    public bool ShowsCovers => Kind != ZaOneOffKind.Bonus;

    [ObservableProperty]
    private string _amount = string.Empty;

    [ObservableProperty]
    private string _coversPeriods = "1";

    partial void OnAmountChanged(string value) => changed();

    partial void OnCoversPeriodsChanged(string value) => changed();

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>One employee on the pay run's hours and pay step: what was typed for the period, and the gross it works out to.</summary>
public sealed partial class ZaPayRunRow(string employeeId, string name, bool isHourly, Action changed) : ObservableObject
{
    public string EmployeeId { get; } = employeeId;

    public string Name { get; } = name;

    /// <summary>Hourly staff type their ordinary hours where salaried staff type days without pay.</summary>
    public bool IsHourly { get; } = isHourly;

    public bool IsSalaried => !IsHourly;

    public ObservableCollection<ZaPayRunOneOffRow> OneOffs { get; } = [];

    [ObservableProperty]
    private string _pay = string.Empty;

    [ObservableProperty]
    private string _daysWithoutPay = "0";

    [ObservableProperty]
    private string _ordinaryHours = "0";

    [ObservableProperty]
    private string _overtimeHours = "0";

    [ObservableProperty]
    private string _sundayHours = "0";

    [ObservableProperty]
    private string _holidayHours = "0";

    [ObservableProperty]
    private string _leaveDays = "0";

    [ObservableProperty]
    private string _gross = string.Empty;

    partial void OnDaysWithoutPayChanged(string value) => changed();

    partial void OnOrdinaryHoursChanged(string value) => changed();

    partial void OnOvertimeHoursChanged(string value) => changed();

    partial void OnSundayHoursChanged(string value) => changed();

    partial void OnHolidayHoursChanged(string value) => changed();

    partial void OnLeaveDaysChanged(string value) => changed();
}

/// <summary>One line of an employee's pay on the review step.</summary>
public sealed record ZaPayRunReviewLine(string Name, string Amount, bool IsTotal = false, bool IsNet = false);

/// <summary>One employee on the review step: gross and net, opening to every line, the employer's cost and the taxable benefits.</summary>
public sealed partial class ZaPayRunReviewEmployee : ObservableObject
{
    public required string Name { get; init; }

    public required string Gross { get; init; }

    public required string Net { get; init; }

    public required IReadOnlyList<ZaPayRunReviewLine> Lines { get; init; }

    public string EmployerCost { get; init; } = string.Empty;

    /// <summary>The fringe benefits taxed with the pay and the amount the tax was worked on.</summary>
    public string TaxNote { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}
