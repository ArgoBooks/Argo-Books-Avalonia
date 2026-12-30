using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>The rules for someone leaving: when final pay is due, and the IR21 tax clearance that holds a non-citizen's pay until IRAS replies.</summary>
public static class SgLeaving
{
    /// <summary>Worked in Singapore 60 days or less in the year.</summary>
    public const string SixtyDays = "sixty-days";

    /// <summary>Earned under the low-income limit a year and worked here 183 days or more in the year.</summary>
    public const string LowIncomeYear = "low-income-year";

    /// <summary>Earned under the low-income limit a year and worked here 3 or more years in a row.</summary>
    public const string LowIncomeThreeYears = "low-income-three-years";

    /// <summary>A permanent resident who isn't leaving Singapore for good and signed a Letter of Undertaking.</summary>
    public const string PrUndertaking = "pr-undertaking";

    /// <summary>Moving to another company in the group, or in a merger or takeover.</summary>
    public const string GroupTransfer = "group-transfer";

    /// <summary>Away 3 to 6 months for training or work, coming back to the same employer.</summary>
    public const string ShortAbsence = "short-absence";

    /// <summary>The questions IRAS asks before tax clearance, in the order the leaving window asks them.</summary>
    public static IReadOnlyList<string> Exemptions { get; } = [SixtyDays, LowIncomeYear, LowIncomeThreeYears, PrUndertaking, GroupTransfer, ShortAbsence];

    /// <summary>Whether the exemption can be ticked for the employee; only a permanent resident can sign the Letter of Undertaking.</summary>
    public static bool Applies(SgEmployee sg, string exemption) =>
        exemption != PrUndertaking || sg.Citizenship == SgCitizenship.PermanentResident;

    /// <summary>Whether the employee is leaving, isn't a citizen, and has none of IRAS's exemptions ticked.</summary>
    public static bool NeedsIr21(SgEmployee sg) =>
        sg.Leaving != null
        && sg.Citizenship != SgCitizenship.Citizen
        && !(sg.Leaving.Ir21?.Exemptions ?? []).Any(e => Exemptions.Contains(e) && Applies(sg, e));

    /// <summary>IRAS's low-income exemption needs pay strictly below the limit for the year.</summary>
    public static bool UnderLowIncome(SgIr21Rules rules, decimal yearPay) => yearPay < rules.LowIncome;

    /// <summary>The last day for resigning with notice, retiring, a contract ending or a death; 7 days after for resigning without notice; 3 working days after a dismissal or retrenchment.</summary>
    public static DateTime FinalPayDue(Models.Payroll.Sg.SgLeaving leaving, IReadOnlyList<SgPublicHoliday> holidays) => leaving.Reason switch
    {
        SgLeavingReason.ResignedWithoutNotice => leaving.LastDay.Date.AddDays(7),
        SgLeavingReason.Dismissed or SgLeavingReason.Retrenched => WorkingDaysAfter(leaving.LastDay.Date, 3, holidays),
        _ => leaving.LastDay.Date,
    };

    // The final pay rule names no work pattern, so a working day is a business day: Monday to Friday and not a public holiday.
    private static DateTime WorkingDaysAfter(DateTime day, int count, IReadOnlyList<SgPublicHoliday> holidays)
    {
        for (int i = 0; i < count; i++)
            day = SgWorkCalendar.NextBusinessDay(day.AddDays(1), holidays);
        return day;
    }

    /// <summary>The day the employer must start holding the employee's pay: the notice date, or a month before the last day when no notice date is set; null when no IR21 is needed.</summary>
    public static DateTime? HoldFrom(SgEmployee sg)
    {
        if (!NeedsIr21(sg))
            return null;
        Models.Payroll.Sg.SgLeaving leaving = sg.Leaving!;
        return leaving.NoticeGivenOn?.Date ?? SgDueDays.Ir21Due(leaving.LastDay);
    }

    /// <summary>Whether a payment made on the day is held for tax clearance: from the hold date until IRAS's release.</summary>
    public static bool IsHeld(SgEmployee sg, DateTime payDate) =>
        HoldFrom(sg) is { } from
        && payDate.Date >= from
        && !(sg.Leaving!.Ir21?.ReleasedOn is { } released && payDate.Date >= released.Date);

    /// <summary>The gross and net pay recorded for the employee and still held for tax clearance; nothing once IRAS has released it.</summary>
    public static (decimal Gross, decimal Net) HeldAmounts(CompanyData data, Employee employee)
    {
        if (employee.Sg is not { } sg || HoldFrom(sg) is not { } from || sg.Leaving!.Ir21?.ReleasedOn != null)
            return (0m, 0m);

        List<PayRunLine> held = [.. data.PayRuns
            .Where(r => SgPayrollService.Stands(r) && r.PayDate.Date >= from)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.Sg is { HeldForTaxClearance: true }))];
        return (held.Sum(l => l.GrossPay), held.Sum(l => l.NetPay));
    }
}
