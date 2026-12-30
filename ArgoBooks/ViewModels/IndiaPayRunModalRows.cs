using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One employee on the pay run's attendance and pay step: what was typed for the month, and the gross it works out to.</summary>
public sealed partial class IndiaPayRunAttendanceRow(string employeeId, string name, Action changed) : ObservableObject
{
    public string EmployeeId { get; } = employeeId;

    public string Name { get; } = name;

    [ObservableProperty]
    private string _monthlyPay = string.Empty;

    [ObservableProperty]
    private string _daysWithoutPay = "0";

    [ObservableProperty]
    private string _daysPaid = string.Empty;

    [ObservableProperty]
    private string _overtimeHours = "0";

    [ObservableProperty]
    private string _bonus = string.Empty;

    [ObservableProperty]
    private string _otherPay = string.Empty;

    [ObservableProperty]
    private string _gross = string.Empty;

    partial void OnDaysWithoutPayChanged(string value) => changed();

    partial void OnOvertimeHoursChanged(string value) => changed();

    partial void OnBonusChanged(string value) => changed();

    partial void OnOtherPayChanged(string value) => changed();
}

/// <summary>One line of an employee's pay on the review step.</summary>
public sealed record IndiaPayRunReviewLine(string Name, string Amount, bool IsTotal = false, bool IsNet = false);

/// <summary>One employee on the review step: gross and net, opening to every line, the employer's cost and the Code wages.</summary>
public sealed partial class IndiaPayRunReviewEmployee : ObservableObject
{
    public required string Name { get; init; }

    public required string Gross { get; init; }

    public required string Net { get; init; }

    public required IReadOnlyList<IndiaPayRunReviewLine> Lines { get; init; }

    public string EmployerCost { get; init; } = string.Empty;

    public string CodeWages { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>Something that stops the run being approved until it is fixed, or for some, until the owner accepts what happens instead.</summary>
public sealed partial class IndiaPayRunBlock(string text, string fixText, Action fix, string? overrideText, Action changed) : ObservableObject
{
    public string Text { get; } = text;

    /// <summary>The button that opens where the problem is fixed, such as the employee window.</summary>
    public string FixText { get; } = fixText;

    /// <summary>The button that accepts the outcome instead, such as "Take 20%"; null when the problem has to be fixed.</summary>
    public string? OverrideText { get; } = overrideText;

    public bool CanOverride => OverrideText != null;

    [ObservableProperty]
    private bool _isOverridden;

    [RelayCommand]
    private void Fix() => fix();

    [RelayCommand]
    private void Override() => IsOverridden = true;

    partial void OnIsOverriddenChanged(bool value) => changed();
}
