using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Sg.SgSampleStaff;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The real pay engine behind the pay run service on the sample bakery: October and November recorded, then December with its bonuses and hours (design 3.2 and 3.3).</summary>
public class SgEngineAndServiceTests
{
    // An empty cache folder, so only the editions built into the app are read.
    private static SgPayrollService Service() =>
        new(rates: new SgPayrollRateService(new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-sg-engine-service-" + Guid.NewGuid().ToString("N")))));

    private static PayRun Draft(SgPayrollService service, CompanyData data, DateTime wageMonth, DateTime payDate, Action<PayRunLine>? enter = null)
    {
        PayRun run = service.CreateDraft(data, wageMonth, payDate) ?? throw new Xunit.Sdk.XunitException($"No edition for {wageMonth:MMMM yyyy}.");
        foreach (PayRunLine line in run.Lines)
        {
            // The service starts every line with no hours, so Daniel's are typed for each run as the user would.
            if (line.EmployeeId == DanielId)
                line.Sg!.Hours = 96m;
            enter?.Invoke(line);
        }

        service.Recalculate(data, run);
        return run;
    }

    private static (CompanyData Data, PayRun October, PayRun November, PayRun December) SampleQuarter()
    {
        SgPayrollService service = Service();
        CompanyData data = Company();

        PayRun october = Draft(service, data, October, OctoberPayDate);
        data.PayRuns.Add(october);
        service.ApproveAndRecord(data, october);

        PayRun november = Draft(service, data, November, NovemberPayDate);
        data.PayRuns.Add(november);
        service.ApproveAndRecord(data, november);

        PayRun december = Draft(service, data, December, DecemberPayDate, EnterDecember);
        data.PayRuns.Add(december);
        return (data, october, november, december);
    }

    private static decimal Owed(PayRun run, string agency) =>
        run.Lines.SelectMany(l => l.Sg!.Statutory).Where(s => s.AgencyId == agency).Sum(s => s.Employee + s.Employer);

    [Fact]
    public void OctoberAndNovemberGiveDesign32sTotals()
    {
        (_, PayRun october, PayRun november, _) = SampleQuarter();

        foreach (PayRun run in new[] { october, november })
        {
            Assert.Equal(PayRunStatus.Approved, run.Status);
            Assert.Equal(7, run.Lines.Count);
            Assert.Equal(26_950.00m, run.TotalGross);
            Assert.Equal(22_312.00m, run.TotalNetPay);
            Assert.Equal(8_449.50m, Owed(run, SgAgencies.Cpf));
            Assert.Equal(4.50m, Owed(run, SgAgencies.Muis));
        }
    }

    [Fact]
    public void DecemberGivesDesign33sRunTotals()
    {
        PayRun december = SampleQuarter().December;

        Assert.Equal("SG-2026", december.RateEditionId);
        Assert.Equal(DecemberPayDate, december.PayDate);
        Assert.Equal(47_360.56m, december.TotalGross);
        Assert.Equal(39_635.56m, december.TotalNetPay);
        Assert.Equal(53_873.56m, december.TotalCost);
        Assert.Equal(6_513.00m, december.TotalEmployerShare);
        Assert.Equal(14_231.50m, Owed(december, SgAgencies.Cpf));
        Assert.Equal(6.50m, Owed(december, SgAgencies.Muis));
    }

    [Fact]
    public void FarahsDecemberAwsGoesByTheRecordedMonths()
    {
        PayRun december = SampleQuarter().December;
        PayRunLine farah = december.Lines.Single(l => l.EmployeeId == FarahId);

        Assert.Equal(6_000m, farah.Sg!.AwSubject);
        Assert.Equal(5_180m, farah.Sg.CpfTotal);
        Assert.Equal(15_174.00m, farah.NetPay);
    }
}
