using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The sample shop's year to December 2026 on the real engine, recorded, with the design's UANs and ESI numbers.</summary>
internal static class IndiaSampleYear
{
    public static readonly DateTime December = new(2026, 12, 1);

    public static CompanyData Shop(IndiaPayrollRateService rates)
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Settings.Company.IndiaPayroll!.PfEstablishmentCode = "MHPUN0123456000";
        data.Settings.Company.IndiaPayroll.EsiEmployerCode = "33000123450001001";
        data.Employees.Single(e => e.Id == "EMP-002").India!.Pan = "BQKPK7723L";
        data.Employees.Single(e => e.Id == "EMP-002").India!.Uan = "101234567890";
        data.Employees.Single(e => e.Id == "EMP-005").India!.Uan = "100987654321";
        foreach ((string id, string ip) in new[] { ("EMP-003", "3415678901"), ("EMP-004", "3412233445"), ("EMP-005", "3412345678"), ("EMP-006", "3419988776") })
            data.Employees.Single(e => e.Id == id).India!.EsiNumber = ip;

        var service = new IndiaPayrollService(new IndiaPayrollEngine(), rates);
        for (var month = new DateTime(2026, 4, 1); month < December; month = month.AddMonths(1))
        {
            DateTime end = month.AddMonths(1).AddDays(-1);
            PayRun run = service.CreateDraft(data, end, month, end)!;
            run.Status = PayRunStatus.Approved;
            data.PayRuns.Add(run);
        }

        PayRun december = service.CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate)!;
        IndiaSampleStaff.EnterDecember(december);
        service.Recalculate(data, december);
        december.Status = PayRunStatus.Approved;
        data.PayRuns.Add(december);
        return data;
    }

    public static PayRun DecemberRun(CompanyData data) => data.PayRuns.Single(r => r.PeriodStart == December && r.VoidsPayRunId == null);

    /// <summary>Records paying everything due before 2027, a day before each due date, which leaves December's amounts and the year's Professional Tax owed.</summary>
    public static void PayBeforeDecember(CompanyData data, IndiaPayrollRateService rates)
    {
        foreach (IndiaAgencyOwed owed in IndiaRemittances.ForRuns(data, rates.GetForDate).Where(o => !o.IsPaid && o.Due < new DateTime(2027, 1, 1)))
            IndiaRemittances.Record(data, owed, new IndiaPaymentDetails(owed.Due!.Value.AddDays(-1), null));
    }
}
