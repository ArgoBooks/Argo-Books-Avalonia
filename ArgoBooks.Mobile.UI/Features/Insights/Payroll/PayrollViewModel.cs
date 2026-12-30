using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>Plain words for payroll statuses, shared by the pay run and employee screens.</summary>
public static class PayrollWords
{
    public static (string Text, PillKind Kind) RunStatus(string status) => status switch
    {
        "Approved" => ("Approved".Translate(), PillKind.Success),
        "Draft" => ("Draft".Translate(), PillKind.Warning),
        "Void" => ("Void".Translate(), PillKind.Neutral),
        "Reversal" => ("Reversal".Translate(), PillKind.Neutral),
        _ => (InsightsFormat.SentenceCase(status), PillKind.Neutral)
    };

    public static (string Text, PillKind Kind) EmployeeStatus(string status) => status switch
    {
        "Active" => ("Active".Translate(), PillKind.Success),
        "Left" => ("Left".Translate(), PillKind.Neutral),
        "Archived" => ("Archived".Translate(), PillKind.Neutral),
        _ => (InsightsFormat.SentenceCase(status), PillKind.Neutral)
    };

    /// <summary>How a person is paid, as the computer words it, in the phone's language.</summary>
    public static string Role(string? role) => role switch
    {
        null or "" => "Employee".Translate(),
        "Hourly" => "Hourly".Translate(),
        "Salaried" => "Salaried".Translate(),
        _ => role
    };

    /// <summary>"Dec 6 to Dec 19".</summary>
    public static string Period(SnapPayRun run) => InsightsFormat.Range(run.PeriodStart, run.PeriodEnd);
}

/// <summary>A pay run row: its period, pay day and people, then gross and deductions, with net pay and the status on the right.</summary>
public sealed record PayRunRow(string Id, string Period, string Subtitle, decimal Gross, decimal Deductions, decimal Net, string StatusText, PillKind StatusKind)
{
    public bool HasDivider { get; init; }
}

/// <summary>Pay runs grouped by the year they were paid in.</summary>
public sealed record PayRunYear(string Title, IReadOnlyList<PayRunRow> Rows);

/// <summary>Payroll: this year's approved totals, every pay run by year, and a link to the employees.</summary>
public sealed partial class PayrollViewModel : InsightsViewModel
{
    public PayrollViewModel(IBooksHub? hub = null) : base(hub)
    {
        Rebuild();
    }

    [ObservableProperty]
    public partial bool HasPayroll { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<PayRunYear> Years { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasRuns { get; private set; }

    [ObservableProperty]
    public partial string YearLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial decimal YearGross { get; private set; }

    [ObservableProperty]
    public partial decimal YearDeductions { get; private set; }

    [ObservableProperty]
    public partial decimal YearNet { get; private set; }

    [ObservableProperty]
    public partial string YearCaption { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string EmployeesText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasEmployees { get; private set; }

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void OpenRun(PayRunRow? row)
    {
        if (row is not null)
            Open(Routes.PayRun(row.Id));
    }

    [RelayCommand]
    private void OpenEmployees() => Open("employees");

    private void Rebuild()
    {
        UpdateNotice();
        if (Snapshot is not { } books)
        {
            HasPayroll = ShowEmpty = HasRuns = HasEmployees = false;
            Years = [];
            return;
        }

        var runs = books.Lists.PayRuns;
        var people = books.Lists.Employees;
        HasPayroll = runs.Count > 0 || people.Count > 0;
        ShowEmpty = !HasPayroll;
        HasRuns = runs.Count > 0;
        HasEmployees = people.Count > 0;
        var active = people.Count(e => e.Status == "Active");
        EmployeesText = active == people.Count
            ? InsightsFormat.Count(people.Count, "1 person".Translate(), "{0} people".Translate())
            : "{0} active of {1}".TranslateFormat(active, people.Count);

        var year = DateText.Today.Year;
        var counted = runs.Where(r => r.PayDate.Year == year && r.Status == "Approved").ToList();
        YearLabel = "Net pay in {0}".TranslateFormat(year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        YearGross = counted.Sum(r => r.TotalGross);
        YearDeductions = counted.Sum(r => r.TotalWithheld);
        YearNet = counted.Sum(r => r.TotalNetPay);
        YearCaption = counted.Count == 0
            ? "No approved pay runs yet this year".Translate()
            : "Across {0}".TranslateFormat(InsightsFormat.Count(counted.Count, "1 approved pay run".Translate(), "{0} approved pay runs".Translate()));

        Years = runs
            .OrderByDescending(r => r.PayDate)
            .GroupBy(r => r.PayDate.Year)
            .Select(g => new PayRunYear(g.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                g.Select((r, i) => Row(r) with { HasDivider = i > 0 }).ToList()))
            .ToList();
    }

    private static PayRunRow Row(SnapPayRun run)
    {
        var (text, kind) = PayrollWords.RunStatus(run.Status);
        var paid = run.Status == "Approved" ? "Paid {0}".TranslateFormat(DateText.Short(run.PayDate)) : "Pay day {0}".TranslateFormat(DateText.Short(run.PayDate));
        var subtitle = paid + " · " + InsightsFormat.Count(run.EmployeeCount, "1 person".Translate(), "{0} people".Translate());
        return new PayRunRow(run.Id, PayrollWords.Period(run), subtitle, run.TotalGross, run.TotalWithheld, run.TotalNetPay, text, kind);
    }
}

/// <summary>One pay run's totals; what each person was paid stays on the computer.</summary>
public sealed partial class PayRunDetailViewModel : InsightsViewModel
{
    private readonly string _id;

    public PayRunDetailViewModel(string id, IBooksHub? hub = null) : base(hub)
    {
        _id = id;
        Rebuild();
    }

    [ObservableProperty]
    public partial SnapPayRun? Run { get; private set; }

    [ObservableProperty]
    public partial bool Found { get; private set; }

    [ObservableProperty]
    public partial bool ShowMissing { get; private set; }

    [ObservableProperty]
    public partial string Period { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Subtitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial PillKind StatusKind { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<Fact> Facts { get; private set; } = [];

    protected override void OnBooksChanged() => Rebuild();

    private void Rebuild()
    {
        UpdateNotice();
        Run = Snapshot?.Lists.PayRuns.FirstOrDefault(r => r.Id == _id);
        Found = Run is not null;
        ShowMissing = Snapshot is not null && Run is null;
        if (Run is not { } run)
            return;
        Period = PayrollWords.Period(run);
        var people = InsightsFormat.Count(run.EmployeeCount, "1 person".Translate(), "{0} people".Translate());
        Subtitle = run.Status switch
        {
            "Approved" => "Paid to {0}".TranslateFormat(people),
            "Void" => "Cancelled on your computer".Translate(),
            "Reversal" => "Reverses a cancelled pay run".Translate(),
            _ => "Waiting for approval · {0}".TranslateFormat(people)
        };
        (StatusText, StatusKind) = PayrollWords.RunStatus(run.Status);
        Facts =
        [
            new Fact("Pay day".Translate(), DateText.Long(run.PayDate)),
            new Fact("Pay period".Translate(), "{0} to {1}".TranslateFormat(InsightsFormat.DateWithYear(run.PeriodStart), InsightsFormat.DateWithYear(run.PeriodEnd))) { HasDivider = true }
        ];
    }
}

/// <summary>An employee: name, how they are paid and whether they still work here.</summary>
public sealed record EmployeeRow(string Name, string Role, string StatusText, PillKind StatusKind)
{
    public bool HasDivider { get; init; }
}

/// <summary>The people on the payroll, current first; nothing more leaves the computer.</summary>
public sealed partial class EmployeesViewModel : InsightsViewModel
{
    public EmployeesViewModel(IBooksHub? hub = null) : base(hub)
    {
        Rebuild();
    }

    [ObservableProperty]
    public partial IReadOnlyList<EmployeeRow> Current { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<EmployeeRow> Former { get; private set; } = [];

    [ObservableProperty]
    public partial string CurrentTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FormerTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCurrent { get; private set; }

    [ObservableProperty]
    public partial bool HasFormer { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    protected override void OnBooksChanged() => Rebuild();

    private void Rebuild()
    {
        UpdateNotice();
        var people = Snapshot?.Lists.Employees ?? [];
        Current = Rows(people.Where(e => e.Status == "Active"));
        Former = Rows(people.Where(e => e.Status != "Active"));
        HasCurrent = Current.Count > 0;
        HasFormer = Former.Count > 0;
        CurrentTitle = "Working here · {0}".TranslateFormat(Current.Count);
        FormerTitle = "No longer here · {0}".TranslateFormat(Former.Count);
        ShowEmpty = Snapshot is not null && people.Count == 0;
    }

    private static IReadOnlyList<EmployeeRow> Rows(IEnumerable<SnapEmployee> people) =>
        people.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select((e, i) =>
            {
                var (text, kind) = PayrollWords.EmployeeStatus(e.Status);
                return new EmployeeRow(e.Name, PayrollWords.Role(e.Role?.Trim()), text, kind) { HasDivider = i > 0 };
            })
            .ToList();
}
