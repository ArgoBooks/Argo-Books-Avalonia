using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Fynbos Bakery's 2026/27 tax year as design section 3 tells it, built through the real payroll service: every pay run, payment and filing up to a day.</summary>
internal static class ZaSampleYear
{
    public static readonly Func<DateTime, ZaPayrollRateTable?> EditionFor = ZaPayrollRateService.Shared.GetForDate;

    /// <summary>The monthly pay dates of design section 3: the 25th, or the working day before.</summary>
    public static readonly DateTime[] MonthlyPayDates =
    [
        new(2026, 3, 25), new(2026, 4, 24), new(2026, 5, 25), new(2026, 6, 25), new(2026, 7, 24),
        new(2026, 8, 25), new(2026, 9, 25), new(2026, 10, 23), new(2026, 11, 25), new(2026, 12, 24),
    ];

    /// <summary>Lerato's first weekly pay day; her last in the sample is the New Year week's, paid on 31 December.</summary>
    public static readonly DateTime FirstWeeklyPayDay = new(2026, 7, 3);

    public static readonly DateTime LastWeeklyNominalPayDay = new(2027, 1, 1);

    public static readonly DateTime InterimSubmitted = new(2026, 10, 20);

    public static readonly DateTime AyeshasLastDay = new(2027, 1, 29);

    public const string ResignedStatus = "06";

    public const decimal AyeshasUnusedLeave = 6.5m;

    /// <summary>The PRN eFiling gives the month's EMP201, as design 3.3 prints November's.</summary>
    public static string Prn(DateTime month) => "7230767891L" + month.ToString("yyMM", CultureInfo.InvariantCulture) + "0043";

    /// <summary>The day each month's SARS and fund payments are made: the 4th of the next month, or the working day before.</summary>
    public static DateTime PaymentDay(DateTime month)
    {
        DateTime fourth = new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(3);
        return ZaPayDays.Move(fourth, EditionFor(fourth)!.HolidayDates, toDayAfter: false);
    }

    public static Employee Find(CompanyData data, string firstNames) => data.Employees.Single(e => e.Za!.FirstNames == firstNames);

    /// <summary>The sample company with everything that happened on or before the day, in the order it happened: on a day with both, the weekly run is approved before the monthly one.</summary>
    public static CompanyData Build(DateTime through)
    {
        CompanyData data = ZaSampleStaff.Company();
        var events = new List<(DateTime Day, int Order, Action Act)>();

        foreach (DateTime payDate in MonthlyPayDates)
        {
            DateTime month = new(payDate.Year, payDate.Month, 1);
            events.Add((payDate, 2, () => MonthlyRun(data, month, payDate)));
            if (month.Month != 12)
            {
                events.Add((PaymentDay(month), 0, () => PayAndSubmit(data, month)));
            }
        }

        for (DateTime nominal = FirstWeeklyPayDay; nominal <= LastWeeklyNominalPayDay; nominal = nominal.AddDays(7))
        {
            DateTime friday = nominal;
            DateTime payDate = ZaPayDays.Move(friday, EditionFor(friday)!.HolidayDates, toDayAfter: false);
            events.Add((payDate, 1, () => WeeklyRun(data, friday, payDate)));
        }

        events.Add((InterimSubmitted, 0, () => SubmitInterim(data)));
        events.Add((AyeshasLastDay, 3, () => AyeshaLeaves(data)));

        foreach (var (_, _, act) in events.Where(e => e.Day <= through.Date).OrderBy(e => e.Day).ThenBy(e => e.Order))
        {
            act();
        }

        return data;
    }

    private static ZaPayrollService Service => ZaPayrollService.Shared;

    private static void MonthlyRun(CompanyData data, DateTime month, DateTime payDate)
    {
        PayRun run = Service.CreateDraft(data, PayFrequency.Monthly, month, month.AddMonths(1).AddDays(-1), payDate);
        ZaPayEntries Entries(string firstNames) => run.Lines.Single(l => l.EmployeeId == Find(data, firstNames).Id).Za!.Entries;

        if (month.Month == 7)
        {
            Entries("Ayesha").LeaveDays = 6m;
        }
        else if (month.Month == 12)
        {
            ZaPayEntries ayesha = Entries("Ayesha");
            ayesha.LeaveDays = 2m;
            ayesha.OneOffs.Add(new ZaOneOff { Kind = ZaOneOffKind.Bonus, Amount = 22_000m });
            Entries("Thabo").OvertimeHours = 6m;
        }

        Service.Recalculate(data, run);
        Service.ApproveAndRecord(data, run);
    }

    private static void WeeklyRun(CompanyData data, DateTime nominal, DateTime payDate)
    {
        PayRun run = Service.CreateDraft(data, PayFrequency.Weekly, nominal.AddDays(-6), nominal, payDate);
        if (nominal == new DateTime(2026, 12, 18))
        {
            run.Lines.Single().Za!.Entries.SundayHours = 5m;
            Service.Recalculate(data, run);
        }

        Service.ApproveAndRecord(data, run);
    }

    /// <summary>The month's EMP201 marked submitted with its PRN, and what the month owes SARS and each fund paid, all on the payment day.</summary>
    private static void PayAndSubmit(CompanyData data, DateTime month)
    {
        DateTime paidOn = PaymentDay(month);
        ZaEmp201.MarkSubmitted(data, ZaEmp201.For(data, month, EditionFor), Prn(month), paidOn);
        foreach (ZaAgencyOwed owed in ZaRemittances.Owed(data, paidOn, EditionFor).Where(o => !o.IsPaid && o.Month == month).ToList())
        {
            string? reference = owed.AgencyId == ZaStatutoryCodes.SarsAgency ? Prn(month) : null;
            ZaRemittances.Record(data, owed, new ZaPaymentDetails(paidOn, reference, 0m));
        }
    }

    private static void SubmitInterim(CompanyData data)
    {
        ZaPayrollRateTable edition = EditionFor(new DateTime(2026, 8, 31))!;
        ZaCertificates.Issue(data, ZaCertificates.Build(data, 2027, ZaCertificates.InterimPeriod, edition), InterimSubmitted);
        data.ZaPayrollFilings!.Returns.Add(new PayrollFiledReturn { Kind = ZaReturnKinds.Emp501Interim, Key = "2027", FiledOn = InterimSubmitted });
    }

    private static void AyeshaLeaves(CompanyData data)
    {
        Employee ayesha = Find(data, "Ayesha");
        ZaFinalPayDraft draft = ZaFinalPay.Draft(data, ayesha, AyeshasLastDay, ResignedStatus, AyeshasLastDay, null, false, AyeshasUnusedLeave);
        ZaFinalPay.Approve(data, draft.Run, ayesha, ResignedStatus, AyeshasLastDay);
    }
}
