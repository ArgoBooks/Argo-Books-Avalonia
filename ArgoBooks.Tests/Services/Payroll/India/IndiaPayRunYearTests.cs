using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The real engine over the sample shop's year to December 2026, and the state levies a pay run works out from the whole business.</summary>
public class IndiaPayRunYearTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-year-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IndiaPayrollRateService Rates() => new(new UsCachePlatformService(_cache));

    private IndiaPayrollService Service() => new(new IndiaPayrollEngine(), Rates());

    private static CompanyData SampleShop()
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Employees.Single(e => e.Id == "EMP-002").India!.Pan = "BQKPK7723L";
        IndiaEmployee vikas = data.Employees.Single(e => e.Id == "EMP-005").India!;
        vikas.JobTitle = "Fitter";
        vikas.FatherOrSpouseName = "Shankar More";
        vikas.BankAccount = "50100012344521";
        vikas.Ifsc = "HDFC0001234";
        return data;
    }

    /// <summary>Records April to November and drafts December with section 3's attendance.</summary>
    private static PayRun December(CompanyData data, IndiaPayrollService service)
    {
        for (var month = new DateTime(2026, 4, 1); month < new DateTime(2026, 12, 1); month = month.AddMonths(1))
        {
            Record(data, service, month);
        }

        PayRun december = service.CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate)!;
        IndiaSampleStaff.EnterDecember(december);
        service.Recalculate(data, december);
        return december;
    }

    private static PayRun Record(CompanyData data, IndiaPayrollService service, DateTime month, IEnumerable<string>? only = null)
    {
        DateTime end = month.AddMonths(1).AddDays(-1);
        PayRun run = service.CreateDraft(data, end, month, end, only)!;
        run.Status = PayRunStatus.Approved;
        data.PayRuns.Add(run);
        return run;
    }

    private static IEnumerable<IndiaStatutoryLine> All(PayRun run) => run.Lines.SelectMany(l => l.India!.Statutory);

    [Fact]
    public void DecemberAfterTheYearSoFarMatchesSectionThree()
    {
        CompanyData data = SampleShop();
        PayRun run = December(data, Service());

        Assert.Equal(2_50_505m, run.TotalGross);
        Assert.Equal(2_28_258m, run.Lines.Sum(l => l.NetPay));
        Assert.Equal(800m, All(run).Where(s => s.Code == "pt:MH").Sum(s => s.Employee));
        Assert.Equal(125m, All(run).Where(s => s.Code == "lwf:MH").Sum(s => s.Employee));
        Assert.Equal(375m, All(run).Where(s => s.Code == "lwf:MH").Sum(s => s.Employer));
        Assert.Equal(8_125m, All(run).Where(s => s.Code == IndiaStatutoryCodes.Tds).Sum(s => s.Employee));
        Assert.Equal(16_046m, All(run).Sum(s => s.Employer));
        Assert.Equal(2_66_551m, run.TotalGross + All(run).Sum(s => s.Employer));
        Assert.Equal(38_293m, All(run).Sum(s => s.Employee + s.Employer));
    }

    [Fact]
    public void EachBodyIsOwedDecembersAmountsByItsOwnDay()
    {
        CompanyData data = SampleShop();
        PayRun run = December(data, Service());

        List<IndiaRunDue> dues = IndiaPayrollDues.For(data, run, Rates().GetForDate(run.PayDate));

        Assert.Equal(
            new Dictionary<string, (decimal, DateTime?)>
            {
                ["epfo"] = (26_608m, new DateTime(2027, 1, 15)),
                ["esic"] = (2_260m, new DateTime(2027, 1, 15)),
                ["income-tax"] = (8_125m, new DateTime(2027, 1, 7)),
                ["lwf:MH"] = (500m, new DateTime(2027, 1, 14)),
                ["pt:MH"] = (800m, new DateTime(2027, 3, 15)),
            },
            dues.ToDictionary(d => d.AgencyId, d => (d.Amount, d.Due)));
    }

    [Fact]
    public void ABusinessThatTookAtLeastALakhOfProfessionalTaxLastYearPaysItMonthly()
    {
        CompanyData data = SampleShop();
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-LAST",
            PayDate = new DateTime(2026, 3, 31),
            PeriodStart = new DateTime(2026, 3, 1),
            PeriodEnd = new DateTime(2026, 3, 31),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-001", India = new IndiaPayLine { Statutory = [new IndiaStatutoryLine { Code = "pt:MH", AgencyId = "pt:MH", Employee = 1_00_000m }] } }],
        });
        PayRun run = December(data, Service());

        IndiaRunDue pt = IndiaPayrollDues.For(data, run, Rates().GetForDate(run.PayDate)).Single(d => d.AgencyId == "pt:MH");

        Assert.Equal(new DateTime(2027, 1, 15), pt.Due);
    }

    [Fact]
    public void TheVikasMorePayslipPrintsFormVsRows()
    {
        CompanyData data = SampleShop();
        PayRun run = December(data, Service());

        IndiaPayslip slip = IndiaPayslips.For(data, run, run.Lines.Single(l => l.EmployeeId == "EMP-005"));

        Assert.Equal("Fitter", slip.Designation);
        Assert.Equal("Shankar More", slip.FatherOrSpouseName);
        Assert.Equal("HDFC Bank ···4521", slip.BankAccount);
        Assert.Equal(
            new IndiaPayslipLine[] { new("Basic", 10_645m, 98_645m, 11_000m), new("House rent allowance", 4_258m, 39_458m, 4_400m), new("Special allowance", 6_387m, 59_187m, 6_600m) },
            slip.Earnings);
        // PF wages are capped at ₹15,000 until the ₹25,000 ceiling starts on 17 September 2026, so the year's PF is under section 3's ₹18,940.
        Assert.Equal(
            new IndiaPayslipLine[]
            {
                new("Provident Fund", 2_044m, 17_214m), new("ESI", 128m, 1_184m), new("Professional Tax", 200m, 1_800m),
                new("Labour Welfare Fund", 25m, 50m), new("Income tax (TDS)", 0m, 0m),
            },
            slip.Deductions);
        Assert.Equal(20_248m, slip.Deductions.Sum(d => d.YearToDate));
        Assert.Equal(
            new IndiaEmployerCost[] { new("PF pension", 1_419m), new("PF", 625m), new("EDLI", 85m), new("ESI", 554m), new("LWF", 75m) },
            slip.EmployerCosts);
        Assert.Equal(18_893m, slip.NetPay);
    }

    // 2026-27's figures again as 2027-28, so a run paid in April 2027 has an edition for its pay date.
    private IndiaPayrollService ServiceWithNextYear(Action<IndiaPayrollRateTable>? change = null)
    {
        IndiaPayrollRateTable next = IndiaTaxTestData.Edition();
        next.EditionId = "IN-2027-28";
        next.EffectiveFrom = new DateTime(2027, 4, 1);
        next.EffectiveTo = new DateTime(2028, 3, 31);
        change?.Invoke(next);
        var rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache), IndiaRateTestData.Embedded(IndiaTaxTestData.Edition(), next), _ => []);
        return new IndiaPayrollService(new IndiaPayrollEngine(), rates);
    }

    [Fact]
    public void MarchWagesPaidInAprilTakeTdsOnThePayDatesYearAndTheRestOnTheWageMonths()
    {
        CompanyData data = SampleShop();
        data.Employees.Single(e => e.Id == "EMP-003").India!.Salaries
            .Add(IndiaSampleStaff.Salary(new DateTime(2026, 10, 1), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m)));
        IndiaPayrollService service = ServiceWithNextYear(next =>
        {
            next.Esi.WageCeiling = 30_000m;
            next.IncomeTax.NewRegime.StandardDeduction = 1_00_000m;
        });

        PayRun march = service.CreateDraft(data, new DateTime(2027, 4, 7), new DateTime(2027, 3, 1), new DateTime(2027, 3, 31))!;

        Assert.False(march.Lines.Single(l => l.EmployeeId == "EMP-003").India!.EsiCovered);
        IndiaTaxWorking priya = march.Lines.Single(l => l.EmployeeId == "EMP-002").India!.IncomeTax!;
        Assert.Equal("2027-28", priya.TaxYear);
        Assert.Equal(1_00_000m, priya.StandardDeduction);
    }

    [Fact]
    public void WagesPaidTheNextMonthTakeTheYearsProfessionalTaxInTheWagesOwnYear()
    {
        CompanyData data = SampleShop();
        data.Employees.RemoveAll(e => e.Id != "EMP-002");
        data.Employees[0].Province = "ML";
        IndiaPayrollService service = ServiceWithNextYear();

        decimal taken = 0m;
        for (var month = new DateTime(2026, 4, 1); month <= new DateTime(2027, 3, 1); month = month.AddMonths(1))
        {
            PayRun run = service.CreateDraft(data, month.AddMonths(1).AddDays(6), month, month.AddMonths(1).AddDays(-1))!;
            run.Status = PayRunStatus.Approved;
            data.PayRuns.Add(run);
            taken += All(run).Where(s => s.Code == IndiaStatutoryCodes.ProfessionalTax("ML")).Sum(s => s.Employee);
        }

        Assert.Equal(2_500m, taken);
    }

    [Fact]
    public void StaffByStateIsTheMostEmployedInAnyMonthOfTheLastTwelve()
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Employees.Add(IndiaSampleStaff.Person("EMP-007", "Left in May", new DateTime(2024, 1, 1), pension: true,
            IndiaSampleStaff.Salary(new DateTime(2024, 1, 1), ("basic", 15_000m))));
        data.Employees[^1].EndDate = new DateTime(2026, 5, 15);
        data.Employees.Add(IndiaSampleStaff.Person("EMP-008", "Left last year", new DateTime(2024, 1, 1), pension: true,
            IndiaSampleStaff.Salary(new DateTime(2024, 1, 1), ("basic", 15_000m))));
        data.Employees[^1].EndDate = new DateTime(2025, 11, 30);
        data.Employees.Add(IndiaSampleStaff.Person("EMP-009", "Joined in Karnataka", new DateTime(2026, 11, 1), pension: true,
            IndiaSampleStaff.Salary(new DateTime(2026, 11, 1), ("basic", 15_000m))));
        data.Employees[^1].Province = "KA";
        data.Employees.Add(IndiaSampleStaff.Person("EMP-010", "Joining next year", new DateTime(2027, 2, 1), pension: true,
            IndiaSampleStaff.Salary(new DateTime(2027, 2, 1), ("basic", 15_000m))));

        Dictionary<string, int> staff = IndiaStateLevyRun.StaffByState(data, new DateTime(2026, 12, 31));

        Assert.Equal(7, staff["MH"]);
        Assert.Equal(1, staff["KA"]);
    }

    /// <summary>Ten people in Haryana on ₹30,000, with January to May recorded at the old ₹34 cap before the ₹35 cap from 1 January was published.</summary>
    private static CompanyData HaryanaAtTheOldCap()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Localization.Currency = "INR";
        data.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();
        for (int i = 1; i <= 10; i++)
        {
            Employee person = IndiaSampleStaff.Person($"EMP-{i:000}", $"Worker {i}", new DateTime(2025, 1, 1), pension: true,
                IndiaSampleStaff.Salary(new DateTime(2025, 1, 1), ("basic", 15_000m), ("special", 15_000m)));
            person.Province = "HR";
            data.Employees.Add(person);
        }

        for (int month = 1; month <= 5; month++)
        {
            var start = new DateTime(2026, month, 1);
            data.PayRuns.Add(new PayRun
            {
                Id = $"PR-OLD-{month}",
                PayDate = start.AddMonths(1).AddDays(-1),
                PeriodStart = start,
                PeriodEnd = start.AddMonths(1).AddDays(-1),
                Status = PayRunStatus.Approved,
                Lines = [.. data.Employees.Select(e => new PayRunLine
                {
                    EmployeeId = e.Id,
                    EmployeeName = e.Name,
                    GrossPay = 30_000m,
                    India = new IndiaPayLine
                    {
                        WageMonth = start,
                        Statutory = [new IndiaStatutoryLine { Code = "lwf:HR", AgencyId = "lwf:HR", Name = "Labour Welfare Fund", Employee = 34m, Employer = 68m, Wages = 30_000m }],
                    },
                })],
            });
        }

        return data;
    }

    [Fact]
    public void JuneTakesWhatTheOldCapLeftShortAndRecordsIt()
    {
        CompanyData data = HaryanaAtTheOldCap();

        PayRun june = Service().CreateDraft(data, new DateTime(2026, 6, 30), new DateTime(2026, 6, 1), new DateTime(2026, 6, 30))!;

        IndiaStatutoryLine lwf = june.Lines[0].India!.Statutory.Single(s => s.Code == "lwf:HR");
        Assert.Equal((40m, 80m), (lwf.Employee, lwf.Employer));
        Assert.Equal((5m, 10m), (lwf.CatchUpEmployee, lwf.CatchUpEmployer));
        Assert.Equal(june.Lines[0].GrossPay - june.Lines[0].India!.Statutory.Sum(s => s.Employee), june.Lines[0].NetPay);
    }

    [Fact]
    public void ACatchUpTakenOnceIsNeverTakenAgain()
    {
        CompanyData data = HaryanaAtTheOldCap();
        IndiaPayrollService service = Service();
        Record(data, service, new DateTime(2026, 6, 1));

        PayRun secondJune = service.CreateDraft(data, new DateTime(2026, 6, 30), new DateTime(2026, 6, 1), new DateTime(2026, 6, 30))!;
        PayRun july = service.CreateDraft(data, new DateTime(2026, 7, 31), new DateTime(2026, 7, 1), new DateTime(2026, 7, 31))!;

        Assert.All(All(secondJune).Concat(All(july)).Where(s => s.Code == "lwf:HR"), s => Assert.Equal(0m, s.CatchUpEmployee + s.CatchUpEmployer));
        Assert.All(All(july).Where(s => s.Code == "lwf:HR"), s => Assert.Equal((35m, 70m), (s.Employee, s.Employer)));
    }

    [Fact]
    public void MadhyaPradeshsEmployerMinimumIsToppedUpAcrossTheRun()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Localization.Currency = "INR";
        data.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();
        for (int i = 1; i <= 12; i++)
        {
            Employee person = IndiaSampleStaff.Person($"EMP-{i:000}", $"Worker {i}", new DateTime(2025, 1, 1), pension: true,
                IndiaSampleStaff.Salary(new DateTime(2025, 1, 1), ("basic", 10_000m), ("special", 10_000m)));
            person.Province = "MP";
            data.Employees.Add(person);
        }

        PayRun june = Service().CreateDraft(data, new DateTime(2026, 6, 30), new DateTime(2026, 6, 1), new DateTime(2026, 6, 30))!;

        List<IndiaStatutoryLine> lwf = [.. All(june).Where(s => s.Code == "lwf:MP")];
        Assert.Equal(12, lwf.Count);
        Assert.Equal(120m, lwf.Sum(s => s.Employee));
        Assert.Equal(2_500m, lwf.Sum(s => s.Employer));
        Assert.Equal(1_900m, lwf.Sum(s => s.TopUp));
        Assert.All(lwf, s => Assert.InRange(s.TopUp, 158m, 159m));
    }

    [Fact]
    public void VoidingNegatesTheCatchUpAndTopUpToo()
    {
        CompanyData data = HaryanaAtTheOldCap();
        IndiaPayrollService service = Service();
        PayRun june = Record(data, service, new DateTime(2026, 6, 1));

        PayRun reversal = service.Void(data, june)!;

        IndiaStatutoryLine lwf = reversal.Lines[0].India!.Statutory.Single(s => s.Code == "lwf:HR");
        Assert.Equal((-5m, -10m), (lwf.CatchUpEmployee, lwf.CatchUpEmployer));
    }
}
