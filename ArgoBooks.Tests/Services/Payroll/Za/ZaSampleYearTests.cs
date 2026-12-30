using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Fynbos Bakery's tax year to Monday 4 January 2027, built through the payroll service, against every figure of design section 3.</summary>
public class ZaSampleYearTests
{
    private static readonly DateTime Today = new(2027, 1, 4);

    // Every test here only reads the company, so one build serves them all.
    private static readonly Lazy<CompanyData> Year = new(() => ZaSampleYear.Build(Today));

    private static CompanyData Data => Year.Value;

    private static decimal Statutory(PayRunLine line, string code, bool employer) =>
        line.Za!.Statutory.Where(s => s.Code == code).Sum(s => employer ? s.Employer : s.Employee);

    private static IEnumerable<PayRunLine> LinesOf(string firstNames) =>
        Data.PayRuns.SelectMany(r => r.Lines).Where(l => l.EmployeeId == ZaSampleYear.Find(Data, firstNames).Id);

    private static bool IsMonthly(PayRun run) => run.Lines[0].Za!.Frequency == PayFrequency.Monthly;

    [Fact]
    public void TheYearHasThirtySevenApprovedRuns()
    {
        Assert.Equal(37, Data.PayRuns.Count);
        Assert.All(Data.PayRuns, r => Assert.Equal(PayRunStatus.Approved, r.Status));
        Assert.Equal(10, Data.PayRuns.Count(IsMonthly));
        Assert.Equal(27, Data.PayRuns.Count(r => r.Lines.Count == 1 && r.Lines[0].Za!.Frequency == PayFrequency.Weekly));
        Assert.Equal(ZaSampleYear.MonthlyPayDates, Data.PayRuns.Where(IsMonthly).Select(r => r.PayDate));
        Assert.All(Data.PayRuns.Where(IsMonthly), r => Assert.Equal(5, r.Lines.Count));
    }

    [Fact]
    public void LeratosWeeksRunSaturdayToFridayAndMoveOffChristmasAndNewYear()
    {
        List<PayRun> weekly = Data.PayRuns.Where(r => !IsMonthly(r)).ToList();

        Assert.Equal((new DateTime(2026, 6, 27), new DateTime(2026, 7, 3), new DateTime(2026, 7, 3)), (weekly[0].PeriodStart, weekly[0].PeriodEnd, weekly[0].PayDate));
        Assert.Equal((new DateTime(2026, 12, 19), new DateTime(2026, 12, 25), new DateTime(2026, 12, 24)), (weekly[^2].PeriodStart, weekly[^2].PeriodEnd, weekly[^2].PayDate));
        Assert.Equal((new DateTime(2026, 12, 26), new DateTime(2027, 1, 1), new DateTime(2026, 12, 31)), (weekly[^1].PeriodStart, weekly[^1].PeriodEnd, weekly[^1].PayDate));
    }

    public static TheoryData<int, int, decimal, decimal, decimal, decimal, decimal> Emp201s => new()
    {
        { 2026, 3, 21_722.87m, 1_302.49m, 1_314.72m, 1_725.00m, 22_615.08m },
        { 2026, 4, 21_721.19m, 1_302.43m, 1_314.72m, 1_725.00m, 22_613.34m },
        { 2026, 5, 21_719.51m, 1_302.36m, 1_314.72m, 1_725.00m, 22_611.59m },
        { 2026, 6, 21_719.13m, 1_302.35m, 1_314.72m, 1_725.00m, 22_611.20m },
        { 2026, 7, 21_717.40m, 1_366.28m, 1_442.72m, 2_550.00m, 21_976.40m },
        { 2026, 8, 21_715.66m, 1_353.42m, 1_417.12m, 3_112.50m, 21_373.70m },
        { 2026, 9, 21_713.93m, 1_353.35m, 1_417.12m, 3_112.50m, 21_371.90m },
        { 2026, 10, 21_713.28m, 1_366.13m, 1_442.72m, 2_437.50m, 22_084.63m },
        { 2026, 11, 21_711.49m, 1_353.26m, 1_417.12m, 3_112.50m, 21_369.37m },
        { 2026, 12, 27_429.71m, 1_592.51m, 1_455.76m, 2_085.00m, 28_392.98m },
    };

    [Theory]
    [MemberData(nameof(Emp201s))]
    public void EachMonthsEmp201HasTheDesignsFigures(int year, int month, decimal paye, decimal sdl, decimal uif, decimal eti, decimal payable)
    {
        ZaEmp201Figures figures = ZaEmp201.For(Data, new DateTime(year, month, 1), ZaSampleYear.EditionFor);

        Assert.Equal(paye, figures.Paye);
        Assert.Equal(sdl, figures.Sdl);
        Assert.Equal(uif, figures.Uif);
        Assert.Equal(0.00m, figures.Eti.BroughtForward);
        Assert.Equal(eti, figures.Eti.Calculated);
        Assert.Equal(eti, figures.Eti.Utilised);
        Assert.Equal(0.00m, figures.Eti.CarriedForward);
        Assert.Equal(payable, figures.TotalPayable);
        Assert.False(figures.ChangedSinceSubmitted);
    }

    [Fact]
    public void NovemberAndEveryEarlierEmp201IsSubmittedOnItsPaymentDay()
    {
        for (DateTime month = new(2026, 3, 1); month <= new DateTime(2026, 11, 1); month = month.AddMonths(1))
        {
            PayrollFiledReturn submitted = ZaEmp201.Submitted(Data, month) ?? throw new Xunit.Sdk.XunitException($"{month:yyyy-MM} isn't submitted.");
            Assert.Equal((ZaSampleYear.PaymentDay(month), ZaSampleYear.Prn(month)), (submitted.FiledOn, submitted.Reference));
        }

        PayrollFiledReturn november = ZaEmp201.Submitted(Data, new DateTime(2026, 11, 1))!;
        Assert.Equal((new DateTime(2026, 12, 4), "7230767891L26110043"), (november.FiledOn, november.Reference));
        Assert.Equal(new DateTime(2026, 4, 2), ZaSampleYear.PaymentDay(new DateTime(2026, 3, 1)));
        Assert.Equal(new DateTime(2026, 10, 2), ZaSampleYear.PaymentDay(new DateTime(2026, 9, 1)));
        Assert.Null(ZaEmp201.Submitted(Data, new DateTime(2026, 12, 1)));
    }

    public static TheoryData<string, decimal, decimal, decimal, decimal, decimal> TaxYearToDate => new()
    {
        { "Naledi", 710_000.00m, 169_963.30m, 1_771.20m, 6_837.50m, 455_015.50m },
        { "Pieter", 280_000.00m, 19_890.87m, 1_771.20m, 2_674.96m, 203_337.93m },
        { "Ayesha", 247_000.00m, 33_030.00m, 1_771.20m, 2_470.00m, 212_198.80m },
        { "Sipho", 54_000.00m, 0.00m, 540.00m, 540.00m, 53_460.00m },
        { "Thabo", 72_332.31m, 0.00m, 723.32m, 723.32m, 71_608.99m },
        { "Lerato", 34_880.00m, 0.00m, 348.80m, 348.80m, 34_531.20m },
    };

    [Theory]
    [MemberData(nameof(TaxYearToDate))]
    public void TheTaxYearSoFarIsDesignThreePointFour(string firstNames, decimal gross, decimal paye, decimal uif, decimal sdl, decimal net)
    {
        List<PayRunLine> lines = LinesOf(firstNames).ToList();

        Assert.Equal(gross, lines.Sum(l => l.GrossPay));
        Assert.Equal(paye, lines.Sum(l => Statutory(l, ZaStatutoryCodes.Paye, employer: false)));
        Assert.Equal(uif, lines.Sum(l => Statutory(l, ZaStatutoryCodes.Uif, employer: false)));
        Assert.Equal(sdl, lines.Sum(l => Statutory(l, ZaStatutoryCodes.Sdl, employer: true)));
        Assert.Equal(net, lines.Sum(l => l.NetPay));
    }

    [Fact]
    public void PietersLoanBenefitsAndCreditsAreDesignThreePointFour()
    {
        List<PayRunLine> lines = LinesOf("Pieter").ToList();

        Assert.Equal(1_495.64m, lines.SelectMany(l => l.Za!.Items).Where(i => i.Kind == ZaPayItemKind.LoanBenefit).Sum(i => i.Amount));
        Assert.Equal(10_330.50m, lines.Sum(l => l.Za!.Tax.MedicalCreditUsed + l.Za.Tax.AdditionalMedicalCreditUsed));
        Assert.Equal(10_000.00m, lines.SelectMany(l => l.Za!.Recoveries).Sum(r => r.Amount));
    }

    [Fact]
    public void OnlyDecemberIsStillOwedOnTheFourthOfJanuary()
    {
        Assert.Equal(50_942.98m, PayrollBooks.OwingAsOf(Data, Today).Sum(o => o.Amount));
    }

    [Fact]
    public void DecembersPaymentsAreDueOnTheSeventh()
    {
        List<ZaAgencyOwed> owed = ZaRemittances.Owed(Data, Today, ZaSampleYear.EditionFor).Where(o => !o.IsPaid).ToList();

        Assert.Equal(
            [
                (ZaStatutoryCodes.SarsAgency, 28_392.98m),
                (ZaStatutoryCodes.FundAgency("pension"), 9_750.00m),
                (ZaStatutoryCodes.FundAgency("provident"), 2_800.00m),
                (ZaStatutoryCodes.FundAgency("medical"), 10_000.00m),
            ],
            owed.Select(o => (o.AgencyId, o.Amount)).ToList());
        Assert.All(owed, o => Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2027, 1, 7)), (o.Month, o.Due)));
    }

    [Fact]
    public void EveryEarlierMonthIsPaidOnItsPaymentDay()
    {
        List<ZaAgencyOwed> paid = ZaRemittances.Owed(Data, Today, ZaSampleYear.EditionFor).Where(o => o.IsPaid).ToList();

        Assert.Equal(9 * 4, paid.Count);
        Assert.All(paid, o => Assert.Equal(ZaSampleYear.PaymentDay(o.Month), o.Payment!.PaidOn));
        Assert.Equal(21_369.37m, paid.Single(o => o.Month == new DateTime(2026, 11, 1) && o.AgencyId == ZaStatutoryCodes.SarsAgency).Amount);
        Assert.Equal("7230767891L26110043", paid.Single(o => o.Month == new DateTime(2026, 11, 1) && o.AgencyId == ZaStatutoryCodes.SarsAgency).Payment!.Reference);
    }

    [Fact]
    public void DecembersRunsTakeTheIncentiveInTheOrderTheyAreApproved()
    {
        List<PayRun> december = Data.PayRuns.Where(r => r.PayDate.Year == 2026 && r.PayDate.Month == 12).ToList();

        Assert.Equal(
            [
                (new DateTime(2026, 12, 4), 0.00m), (new DateTime(2026, 12, 11), 0.00m), (new DateTime(2026, 12, 18), 0.00m),
                (new DateTime(2026, 12, 24), 0.00m), (new DateTime(2026, 12, 24), -3_000.00m), (new DateTime(2026, 12, 31), 915.00m),
            ],
            december.Select(r => (r.PayDate, r.Lines.Sum(l => Statutory(l, ZaStatutoryCodes.Eti, employer: true)))).ToList());
        PayRunLine withEti = december[4].Lines.Single(l => l.Za!.Statutory.Any(s => s.Code == ZaStatutoryCodes.Eti));
        Assert.Equal("Naledi Mokoena", withEti.EmployeeName);
    }

    [Fact]
    public void LeratosDecemberWeeksAreDesignThreePointTwo()
    {
        List<PayRun> weeks = Data.PayRuns.Where(r => !IsMonthly(r) && r.PayDate.Year == 2026 && r.PayDate.Month == 12).ToList();

        Assert.Equal(
            [
                (1_280.00m, 12.80m, 12.80m, 38.40m), (1_280.00m, 12.80m, 12.80m, 38.40m), (1_600.00m, 16.00m, 16.00m, 48.00m),
                (1_280.00m, 12.80m, 12.80m, 38.40m), (1_280.00m, 12.80m, 12.80m, 953.40m),
            ],
            weeks.Select(r => r.Lines.Single()).Select(l => (
                l.GrossPay,
                Statutory(l, ZaStatutoryCodes.Uif, employer: false),
                Statutory(l, ZaStatutoryCodes.Sdl, employer: true),
                l.Za!.Statutory.Where(s => s.AgencyId == ZaStatutoryCodes.SarsAgency).Sum(s => s.Employee + s.Employer))).ToList());
    }

    [Fact]
    public void TheDecemberMonthlyRunIsDesignThreePointOne()
    {
        PayRun run = Data.PayRuns.Single(r => IsMonthly(r) && r.PayDate == new DateTime(2026, 12, 24));

        Assert.Equal(156_432.31m, run.TotalGross);
        Assert.Equal(27_429.71m, run.Lines.Sum(l => Statutory(l, ZaStatutoryCodes.Paye, employer: false)));
        Assert.Equal(114_516.92m, run.Lines.Sum(l => l.NetPay));
        Assert.Equal(27_276.38m, run.Lines.SelectMany(l => l.Za!.Statutory).Where(s => s.AgencyId == ZaStatutoryCodes.SarsAgency).Sum(s => s.Employee + s.Employer));
        Assert.Equal(8_910.99m, run.TotalEmployerShare);
        Assert.Equal(165_343.30m, run.Lines.Sum(l => l.TotalCost));
    }

    [Fact]
    public void TheInterimEmp501IsSubmittedWithSixCertificates()
    {
        ZaPayrollFilingRecords filings = Data.ZaPayrollFilings!;

        PayrollFiledReturn interim = filings.Returns.Single(r => r.Kind == ZaReturnKinds.Emp501Interim);
        Assert.Equal(("2027", ZaSampleYear.InterimSubmitted), (interim.Key, interim.FiledOn));
        Assert.Equal(
            Enumerable.Range(1, 6).Select(n => ZaCertificates.Number("7230767891", 2027, "08", n)),
            filings.Certificates.Select(c => c.Number));
        Assert.Equal("723076789120270800000000000001", filings.Certificates[0].Number);
        Assert.Equal(7, filings.NextCertificate);

        ZaEmp501Summary summary = ZaEmp501.Summary(Data, 2027, ZaEmp501.Interim, ZaSampleYear.EditionFor);
        Assert.Equal(
            (130_315.76m, 7_929.33m, 8_118.72m, 12_562.50m),
            (summary.Months.Sum(m => m.Paye), summary.Months.Sum(m => m.Sdl), summary.Months.Sum(m => m.Uif), summary.Months.Sum(m => m.Eti)));
    }

    [Fact]
    public void CoidaSoFarIsDesignThreePointSix()
    {
        ZaPayrollRateTable edition = ZaSampleYear.EditionFor(new DateTime(2026, 12, 24))!;

        ZaCoidaReturn figures = ZaCoida.Return(Data, 2027, edition, Today);

        Assert.Equal(683_212.31m, figures.EmployeesTotal);
        Assert.Equal(650_000.00m, figures.DirectorsTotal);
        Assert.All(figures.Headcount.Take(4), h => Assert.Equal(4, h.Employees));
        Assert.All(figures.Headcount.Skip(4).Take(6), h => Assert.Equal(5, h.Employees));
    }

    [Fact]
    public void AyeshaHasFiveAndAQuarterDaysOfLeaveBeforeJanuary()
    {
        Assert.Equal(5.25m, ZaLeave.Balance(Data, ZaSampleYear.Find(Data, "Ayesha"), Today));
    }
}
