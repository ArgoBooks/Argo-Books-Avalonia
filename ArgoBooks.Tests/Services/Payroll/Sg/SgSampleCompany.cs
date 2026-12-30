using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using static ArgoBooks.Tests.Services.Payroll.Sg.SgSampleStaff;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>Kampong Glam Bakehouse as of Thursday 31 December 2026 (design section 3): its setup and staff, October to December run through the real pay run service and approved, and October's and November's payments recorded.</summary>
internal static class SgSampleCompany
{
    public static readonly DateTime OctoberPaidOn = new(2026, 11, 13);
    public static readonly DateTime NovemberPaidOn = new(2026, 12, 14);

    // An empty cache folder, so only the editions built into the app are read.
    private static readonly Lazy<SgPayrollRateService> BuiltIn = new(() =>
        new SgPayrollRateService(new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-sg-sample-year-" + Guid.NewGuid().ToString("N")))));

    public static SgPayrollRateService Rates => BuiltIn.Value;

    public static SgPayrollService Service() => new(rates: Rates);

    /// <summary>The bakery with its three runs approved; December's CPF Board and MUIS payments are still owed.</summary>
    public static CompanyData Build()
    {
        SgPayrollService service = Service();
        CompanyData data = Company();

        Approve(service, data, October, OctoberPayDate);
        PayCpfAndMuis(data, October, OctoberPaidOn);
        Approve(service, data, November, NovemberPayDate);
        PayCpfAndMuis(data, November, NovemberPaidOn);
        Approve(service, data, December, DecemberPayDate, EnterDecember);
        return data;
    }

    /// <summary>The approved run for the wage month.</summary>
    public static PayRun Run(CompanyData data, DateTime wageMonth) => data.PayRuns.Single(r => r.PeriodStart == wageMonth);

    public static void PayCpfAndMuis(CompanyData data, DateTime wageMonth, DateTime paidOn)
    {
        SgRemittances.Record(data, SgAgencies.Cpf, wageMonth, paidOn, null, 0m);
        SgRemittances.Record(data, SgAgencies.Muis, wageMonth, paidOn, null, 0m);
    }

    private static void Approve(SgPayrollService service, CompanyData data, DateTime wageMonth, DateTime payDate, Action<PayRunLine>? enter = null)
    {
        PayRun run = service.CreateDraft(data, wageMonth, payDate) ?? throw new InvalidOperationException($"No edition for {wageMonth:MMMM yyyy}.");
        foreach (PayRunLine line in run.Lines)
        {
            // Daniel's hours are typed for each run, as the user does.
            if (line.EmployeeId == DanielId)
                line.Sg!.Hours = 96m;
            enter?.Invoke(line);
        }

        service.Recalculate(data, run);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
    }
}
