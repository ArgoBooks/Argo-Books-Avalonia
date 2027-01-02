using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One employee's month on the hours step: the days, the night, holiday and overtime hours, and what that earns.</summary>
public partial class CoPayRunHoursRow : ObservableObject
{
    public event EventHandler? Changed;

    public string EmployeeId { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>The monthly salary, as the row shows it.</summary>
    public string Salary { get; init; } = string.Empty;

    [ObservableProperty]
    private string _days = "30";

    [ObservableProperty]
    private string _nightHours = string.Empty;

    [ObservableProperty]
    private string _holidayHours = string.Empty;

    [ObservableProperty]
    private string _overtimeHours = string.Empty;

    /// <summary>One-off payments the month brings, such as "Cesantías interest $720,000", or a dash.</summary>
    [ObservableProperty]
    private string _extras = "–";

    [ObservableProperty]
    private string _earned = string.Empty;

    public decimal CesantiasInterest { get; init; }

    /// <summary>A prima typed for the month, or null for the half year's prima June and December work out.</summary>
    public decimal? Prima { get; init; }

    partial void OnDaysChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);

    partial void OnNightHoursChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);

    partial void OnHolidayHoursChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);

    partial void OnOvertimeHoursChanged(string value) => Changed?.Invoke(this, EventArgs.Empty);

    public static decimal Parse(string text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : 0m;
}

/// <summary>One line of an employee's month on the review step.</summary>
public sealed class CoPayRunReviewLine
{
    public string Name { get; init; } = string.Empty;

    public string Amount { get; init; } = string.Empty;

    public bool IsTotal { get; init; }

    public bool IsNet { get; init; }
}

/// <summary>An employee on the review step, opened out to show their pay, deductions and what the employer pays on top.</summary>
public partial class CoPayRunReviewEmployee : ObservableObject
{
    public string Name { get; init; } = string.Empty;

    public string Earned { get; init; } = string.Empty;

    public string Net { get; init; } = string.Empty;

    public ObservableCollection<CoPayRunReviewLine> Lines { get; } = [];

    /// <summary>The employer's contributions on the employee, in one line.</summary>
    public string EmployerCost { get; init; } = string.Empty;

    /// <summary>The contribution base and the withholding base, in one line.</summary>
    public string Basis { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>Something the run leaves to pay or set aside, with when and where.</summary>
public sealed class CoPayRunOwedRow
{
    public string Name { get; init; } = string.Empty;

    public string Note { get; init; } = string.Empty;

    public string Amount { get; init; } = string.Empty;
}
