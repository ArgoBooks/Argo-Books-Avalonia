using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

/// <summary>Which deductions each local tax's own law lets lower its wages, run through the engine on the real editions.</summary>
public class LocalTaxWagesTests
{
    private static UsPayResult Pay(string fileId, string state, UsEmployee us, decimal basePay, IUsLocalTax local)
    {
        UsPayrollRateTable rates = UsTestEditions.Load(fileId);
        DateTime payDate = fileId == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15);
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding(state, 0m)), new FakeLocals(local));
        return engine.Calculate(new UsPayInput(UsEngineTestData.Employee(state, us: us), new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, 0m),
            payDate, 26, null, rates, new UsYearToDate(), 5, 0m));
    }

    private static UsDeduction Percent(UsDeductionKind kind, decimal percent) => new() { Kind = kind, Amount = percent, IsPercentOfGross = true };

    private static UsDeduction Flat(UsDeductionKind kind, decimal amount) => new() { Kind = kind, Amount = amount };

    [Theory]
    [InlineData("2026-07", UsDeductionKind.Traditional401k)]
    [InlineData("2027-01", UsDeductionKind.Traditional401k)]
    [InlineData("2026-07", UsDeductionKind.SimpleIra)]
    [InlineData("2027-01", UsDeductionKind.SimpleIra)]
    public void PennsylvaniaEarnedIncomeTaxKeepsRetirementDeferralsInWages(string fileId, UsDeductionKind kind)
    {
        // REV-415 keeps deferred compensation in PA compensation, which Act 32 earned income follows: Pittsburgh resident 3% x 2,000 = 60.00.
        var us = new UsEmployee { HomeLocalAreaIds = ["PA-700102"], WorkLocalAreaIds = ["PA-700102"], Deductions = [Percent(kind, 10m)] };

        UsTaxLine line = Assert.Single(Pay(fileId, "PA", us, 2000m, new PaLocalTax()).Taxes, t => t.Code == "local:PA-700102");

        Assert.Equal(60.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void KentuckyOccupationalTaxKeepsDeferralsAndCafeteriaPlanReductionsInWages(string fileId)
    {
        // KRS 67.750(2) includes 401(k) deferrals and section 125 reductions in compensation: Winchester 2% x 2,000 = 40.00.
        var us = new UsEmployee
        {
            WorkLocalAreaIds = ["KY-183"],
            Deductions = [Percent(UsDeductionKind.Traditional401k, 10m), Flat(UsDeductionKind.Section125Health, 100m)],
        };

        UsTaxLine line = Assert.Single(Pay(fileId, "KY", us, 2000m, new KyLocalTax()).Taxes, t => t.Code == "local:KY-183");

        Assert.Equal(40.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void BirminghamOccupationalTaxKeepsRetirementDeferralsInWages(string fileId)
    {
        // Birmingham code 3A-2-1 counts 401(k) and 403(b) deferrals as gross receipts: 1% x 2,000 = 20.00.
        var us = new UsEmployee { WorkLocalAreaIds = ["AL-BIRMINGHAM"], Deductions = [Percent(UsDeductionKind.Traditional401k, 10m)] };

        UsTaxLine line = Assert.Single(Pay(fileId, "AL", us, 2000m, new AlLocalTax()).Taxes, t => t.Code == "local:AL-BIRMINGHAM");

        Assert.Equal(20.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void WilmingtonEarnedIncomeTaxKeepsRetirementDeferralsInWages(string fileId)
    {
        // Wilmington EIT regulations tax deferred compensation when it is earned: 1.25% x 2,000 = 25.00.
        var us = new UsEmployee { WorkLocalAreaIds = ["DE-WILMINGTON"], Deductions = [Percent(UsDeductionKind.SimpleIra, 10m)] };

        UsTaxLine line = Assert.Single(Pay(fileId, "DE", us, 2000m, new DeLocalTax()).Taxes, t => t.Code == "local:DE-WILMINGTON");

        Assert.Equal(25.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Theory]
    [InlineData("2026-07", UsDeductionKind.Traditional401k)]
    [InlineData("2027-01", UsDeductionKind.Traditional401k)]
    [InlineData("2026-07", UsDeductionKind.SimpleIra)]
    [InlineData("2027-01", UsDeductionKind.SimpleIra)]
    public void DetroitIncomeTaxKeepsRetirementDeferralsInWages(string fileId, UsDeductionKind kind)
    {
        // MCL 141.604(2) counts all salaries and wages with no deferral exclusion (Form 5469: "All compensation"): resident 2.4% x 2,000 = 48.00.
        var us = new UsEmployee { HomeLocalAreaIds = ["MI-DETROIT"], Deductions = [Percent(kind, 10m)] };

        UsTaxLine line = Assert.Single(Pay(fileId, "MI", us, 2000m, new MiLocalTax()).Taxes, t => t.Code == "local:MI-DETROIT");

        Assert.Equal(48.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void OhioCityTaxUsesMedicareWagesAndTheSchoolDistrictUsesStateWages(string fileId)
    {
        // CCA-102 taxes box 5 wages (2,000 - 100 = 1,900 x 2.5% = 47.50); the SD guidelines use state wages (2,000 - 200 - 100 = 1,700 x 1% = 17.00).
        var us = new UsEmployee
        {
            WorkLocalAreaIds = ["OH-16000"],
            HomeLocalAreaIds = ["OH-0505"],
            Deductions = [Percent(UsDeductionKind.Traditional401k, 10m), Flat(UsDeductionKind.Section125Health, 100m)],
        };

        UsPayResult result = Pay(fileId, "OH", us, 2000m, new OhLocalTax());

        UsTaxLine city = Assert.Single(result.Taxes, t => t.Code == "local:OH-16000");
        Assert.Equal(47.50m, city.Employee);
        Assert.Equal(1900m, city.TaxableWages);
        UsTaxLine district = Assert.Single(result.Taxes, t => t.Code == "local:OH-0505");
        Assert.Equal(17.00m, district.Employee);
        Assert.Equal(1700m, district.TaxableWages);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void OhioTraditionalSchoolDistrictTaxesTheStateWageBase(string fileId)
    {
        // Traditional districts withhold on the employer withholding base, which excludes the 401(k) deferral: (2,000 - 200) x 1.75% = 31.50.
        var us = new UsEmployee { HomeLocalAreaIds = ["OH-1105"], Deductions = [Flat(UsDeductionKind.Traditional401k, 200m)] };

        UsTaxLine line = Assert.Single(Pay(fileId, "OH", us, 2000m, new OhLocalTax()).Taxes, t => t.Code == "local:OH-1105");

        Assert.Equal(31.50m, line.Employee);
        Assert.Equal(1800m, line.TaxableWages);
    }
}
