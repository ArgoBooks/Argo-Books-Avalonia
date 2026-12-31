using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>What a row of the Payroll submissions table is about.</summary>
public enum IeSubmissionRowKind { Run, Correction, Deletion, EnhancedReporting }

/// <summary>One row of the Payroll submissions table: a pay run's file, its correction or deletion, or a month's Enhanced Reporting file.</summary>
public sealed record IeSubmissionRow
{
    public required IeSubmissionRowKind Kind { get; init; }

    public required string PayDate { get; init; }

    public required string Run { get; init; }

    public required string Payslips { get; init; }

    public required string Status { get; init; }

    /// <summary>A file is waiting to go to Revenue, which shows the status beside its buttons.</summary>
    public bool IsReady { get; init; }

    /// <summary>Revenue accepted it or has it, which shows the status with a tick.</summary>
    public bool IsAccepted { get; init; }

    /// <summary>Neither ready nor accepted: sent without a response, or refused.</summary>
    public bool IsOther => !IsReady && !IsAccepted;

    public bool CanDownload { get; init; }

    public bool CanImport { get; init; }

    public bool CanMarkSent { get; init; }

    public bool CanCorrect { get; init; }

    /// <summary>Revenue's errors and warnings, or what stops the file being made.</summary>
    public IReadOnlyList<string> Messages { get; init; } = [];

    public bool HasMessages => Messages.Count > 0;

    /// <summary>The row a Due dates row opened the window on.</summary>
    public bool IsHighlighted { get; init; }

    /// <summary>The pay run, or the Enhanced Reporting reference.</summary>
    public string Key { get; init; } = string.Empty;

    public PayRun? PayRun { get; init; }

    /// <summary>The submission a response or Mark as sent applies to; null before the file is first made.</summary>
    public IeSubmission? Submission { get; init; }

    public IeErrPeriod? ErrPeriod { get; init; }

    internal DateTime SortDate { get; init; }
}

/// <summary>One line of the Monthly statement table: a tax, or the total, by the frequencies paid in the month.</summary>
public sealed record IeStatementRow(string Name, string Weekly, string Fortnightly, string FourWeekly, string Monthly, string Total, bool IsTotal = false)
{
    public bool ShowsWeekly { get; init; }

    public bool ShowsFortnightly { get; init; }

    public bool ShowsFourWeekly { get; init; }

    public bool ShowsMonthly { get; init; }
}

/// <summary>A month in the Monthly statement drop-down.</summary>
public sealed record IeMonthOption(DateTime Month, string Text)
{
    public override string ToString() => Text;
}

/// <summary>One payslip in the Correct form, with what a report can get wrong.</summary>
public sealed partial class IeCorrectionLine : ObservableObject
{
    internal IeCorrectionLine(PayRunLine line, IeReportedDetails reported, string prsi, string? refused)
    {
        EmployeeId = line.EmployeeId;
        Name = line.EmployeeName;
        Reported = reported;
        InitialPrsi = prsi;
        Refused = refused ?? string.Empty;
        _ppsn = reported.Ppsn;
        _employmentId = reported.EmploymentId;
        _startDate = IeEmployeeText.Offset(reported.StartDate);
        _leaveDate = IeEmployeeText.Offset(reported.LeaveDate);
        _directorIndex = (int)reported.Director;
        _prsi = prsi;
    }

    public string EmployeeId { get; }

    public string Name { get; }

    internal IeReportedDetails Reported { get; }

    internal string InitialPrsi { get; }

    /// <summary>Revenue's message when it refused this payslip.</summary>
    public string Refused { get; }

    public bool IsRefused => Refused.Length > 0;

    [ObservableProperty]
    private string _ppsn;

    [ObservableProperty]
    private string _employmentId;

    [ObservableProperty]
    private DateTimeOffset? _startDate;

    [ObservableProperty]
    private DateTimeOffset? _leaveDate;

    [ObservableProperty]
    private int _directorIndex;

    /// <summary>The PRSI subclasses and weeks, such as "A1 5" or "AL 1, A0 1".</summary>
    [ObservableProperty]
    private string _prsi;
}

/// <summary>An employee whose PPSN, Employment ID or name changed after Revenue had their payslips, with the files that put Revenue's record right.</summary>
public sealed record IeEmployeeCorrectionCard(string EmployeeId, string Title, string Text, IeEmployeeCorrection Correction);
