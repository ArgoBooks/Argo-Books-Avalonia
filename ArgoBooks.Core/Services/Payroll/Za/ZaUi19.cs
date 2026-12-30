using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>One month of a leaver's pay on the UI-19: the remuneration UIF counts, before its ceiling, and the hours paid.</summary>
public sealed record ZaUi19Month(DateTime Month, decimal Remuneration, decimal Hours);

/// <summary>The UI-19 the Department of Employment and Labour's form asks for when someone leaves, which the employee needs to claim from the UIF.</summary>
/// <param name="ReasonCode">The UIF employment status code the person left with, such as "06" for resigned.</param>
/// <param name="MonthlyRemuneration">The regular pay a month on the last day: the salary, or the hourly rate over the usual hours, with the fixed allowances.</param>
/// <param name="NoContributionReason">The UIF declaration's reason code when nothing was contributed, such as "01" for under 24 hours a month.</param>
/// <param name="Months">The last six months of employment, oldest first.</param>
public sealed record ZaUi19(
    string EmployerName,
    string? TradingName,
    string EmployerAddress,
    string? UifReference,
    string? PayeReference,
    string? CompanyRegistration,
    string? Email,
    string? Phone,
    string? ContactName,
    string? ContactPosition,
    string Surname,
    string FirstNames,
    string Initials,
    string? IdNumber,
    string? OtherNumber,
    DateTime? StartDate,
    DateTime? LastDay,
    string? ReasonCode,
    decimal MonthlyRemuneration,
    decimal HoursPerMonth,
    bool Contributor,
    string? NoContributionReason,
    IReadOnlyList<ZaUi19Month> Months)
{
    #region Reasons for leaving, by UIF employment status code

    public const string Resigned = "Resigned";
    public const string Dismissed = "Dismissed";
    public const string ContractEnded = "Contract ended";
    public const string Retrenched = "Retrenched";
    public const string Retired = "Retired";
    public const string Died = "Died";
    public const string ConstructiveDismissal = "Constructive dismissal";
    public const string EmployerInsolvent = "Employer insolvent";
    public const string BusinessClosed = "Business closed";
    public const string VoluntarySeverance = "Voluntary severance package";
    public const string Absconded = "Absconded";

    /// <summary>The reasons the final pay offers, in the order it lists them, each with its UIF employment status code.</summary>
    public static IReadOnlyList<(string Code, string Name)> Reasons { get; } =
    [
        ("06", Resigned), ("04", Dismissed), ("05", ContractEnded), ("11", Retrenched), ("03", Retired), ("02", Died),
        ("07", ConstructiveDismissal), ("08", EmployerInsolvent), ("14", BusinessClosed), ("16", VoluntarySeverance), ("13", Absconded),
    ];

    #endregion

    #region Reasons for no UIF contribution, by the UIF declaration's code

    public const string UnderTwentyFourHours = "Works fewer than 24 hours a month";
    public const string Government = "Works for national or provincial government";
    public const string Repatriated = "Goes home at the end of the contract";
    public const string CommissionOnly = "Earns commission only";
    public const string NoPay = "No pay in the period";

    #endregion

    /// <summary>The English name of a reason for leaving, or null for a status code the final pay doesn't offer.</summary>
    public static string? ReasonName(string? code) => Reasons.FirstOrDefault(r => r.Code == code?.Trim()).Name;

    public static string? NoContributionName(string? code) => code?.Trim() switch
    {
        ZaUifDeclarationFile.UnderTwentyFourHours => UnderTwentyFourHours,
        "03" => Government,
        "04" => Repatriated,
        ZaUifDeclarationFile.CommissionOnly => CommissionOnly,
        ZaUifDeclarationFile.NoIncomePaid => NoPay,
        _ => null,
    };

    /// <summary>The employee's UI-19 from the last six months of their recorded pay up to their last day.</summary>
    public static ZaUi19 For(CompanyData data, Employee employee)
    {
        CompanyInfo company = data.Settings.Company;
        ZaPayrollSetup setup = company.ZaPayroll ?? new ZaPayrollSetup();
        ZaEmployee za = employee.Za ?? new ZaEmployee();
        DateTime? lastDay = (za.Leaving?.LastDay ?? employee.EndDate)?.Date;

        List<(DateTime PayDate, ZaPayLine Line)> lines = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId))
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.Za != null).Select(l => (PayDate: r.PayDate.Date, Line: l.Za!)))
            .OrderBy(l => l.PayDate)
            .ToList();

        // A final pay can be dated after the last day, so the months run to whichever is later.
        DateTime end = new[] { lastDay, lines.Count > 0 ? lines[^1].PayDate : (DateTime?)null, employee.StartDate?.Date }.Max() ?? DateTime.Today;
        var endMonth = new DateTime(end.Year, end.Month, 1);
        DateTime? startMonth = employee.StartDate is { } joined ? new DateTime(joined.Year, joined.Month, 1) : null;
        List<ZaUi19Month> months = Enumerable.Range(0, 6)
            .Select(i => endMonth.AddMonths(i - 5))
            .Where(m => startMonth == null || m >= startMonth)
            .Select(m =>
            {
                List<ZaPayLine> own = lines.Where(l => l.PayDate.Year == m.Year && l.PayDate.Month == m.Month).Select(l => l.Line).ToList();
                return new ZaUi19Month(m, own.Sum(l => l.UifBase), own.Sum(l => l.OrdinaryHours + l.OvertimeHours + l.SundayHours + l.HolidayHours));
            })
            .ToList();

        DateTime from = months.Count > 0 ? months[0].Month : endMonth;
        List<ZaPayLine> recent = lines.Where(l => l.PayDate >= from).Select(l => l.Line).ToList();
        bool contributed = recent.Count > 0
            ? recent.SelectMany(l => l.Statutory).Any(s => s.Code == ZaStatutoryCodes.Uif && s.Employee > 0m)
            : za.Uif.Contributes;
        string? noContribution = contributed ? null
            : recent.All(l => l.Items.All(i => i.Amount == 0m)) ? ZaUifDeclarationFile.NoIncomePaid
            : za.Uif.NotContributingReason ?? ZaUifDeclarationFile.UnderTwentyFourHours;

        string? id = ZaIdNumbers.IsValidIdNumber(za.IdNumber) ? za.IdNumber!.Trim() : null;
        string? other = id != null ? null : new[] { za.PassportNumber, za.PermitNumber, za.IdNumber }
            .Select(n => n?.Trim())
            .FirstOrDefault(n => !string.IsNullOrEmpty(n));
        string surname = Blank(za.Surname) ?? LastWord(employee.Name);
        string firstNames = Blank(za.FirstNames) ?? AllButLastWord(employee.Name);

        return new ZaUi19(
            company.Name,
            Blank(setup.TradingName),
            ZaPayslips.AddressLine(company),
            Blank(setup.LabourUifReference),
            Blank(setup.PayeReference),
            Blank(setup.CompanyRegistration),
            Blank(setup.ContactEmail) ?? Blank(company.Email),
            Blank(setup.ContactPhone) ?? Blank(company.Phone),
            Blank(setup.ContactName),
            Blank(setup.ContactPosition),
            surname,
            firstNames,
            Blank(za.Initials) ?? new string(firstNames.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]).ToArray()),
            id,
            other,
            employee.StartDate?.Date,
            lastDay,
            Blank(za.Leaving?.Status),
            RegularMonthlyPay(employee, lastDay ?? end),
            Math.Round(ZaBcea.MonthlyHours(employee.StandardHoursPerWeek ?? 0m), 2, MidpointRounding.AwayFromZero),
            contributed,
            noContribution,
            months);
    }

    /// <summary>The regular pay a month on the day: the salary, or the hourly rate over the usual hours, with the fixed allowances.</summary>
    internal static decimal RegularMonthlyPay(Employee employee, DateTime day)
    {
        decimal rate = ZaPayslips.RateOn(employee, day);
        decimal pay = employee.PayType == PayType.Hourly ? rate * ZaBcea.MonthlyHours(employee.StandardHoursPerWeek ?? 0m) : rate / 12m;
        return Math.Round(pay + (employee.Za?.Allowances.Sum(a => a.MonthlyAmount) ?? 0m), 2, MidpointRounding.AwayFromZero);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string LastWord(string name) => name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;

    private static string AllButLastWord(string name)
    {
        string[] words = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 ? string.Join(' ', words[..^1]) : string.Empty;
    }
}
