using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The shapes and rules the state files can ask for, on made-up figures; each state's real figures are checked in <see cref="IndiaStateCasesTests"/>.</summary>
public class IndiaStateLeviesTests
{
    private static readonly DateTime April = new(2026, 4, 1);

    [Fact]
    public void AYearlyBandIsSharedEvenlyWithTheRestInMarch()
    {
        IndiaPayrollRateTable table = Table(Yearly("MP", IndiaPtSpread.EvenOverYear, [], 225_000m, 0m, 300_000m, 1_500m, 400_000m, 2_000m, null, 2_500m));

        Assert.Equal([.. Enumerable.Repeat(166m, 11), 174m], Year(table, Person("MP"), _ => 30_000m));
        Assert.Equal([.. Enumerable.Repeat(208m, 11), 212m], Year(table, Person("MP"), _ => 50_000m));
    }

    [Fact]
    public void AQuarterlySpreadMatchesEachQuartersDeposit()
    {
        IndiaPayrollRateTable table = Table(Yearly("JH", IndiaPtSpread.EvenOverEachQuarter, [], 300_000m, 0m, null, 2_500m));

        List<decimal> year = Year(table, Person("JH"), _ => 50_000m);

        Assert.Equal([208m, 208m, 209m, 208m, 208m, 209m, 208m, 208m, 209m, 208m, 208m, 209m], year);
        Assert.Equal(2_500m, year.Sum());
    }

    [Fact]
    public void AllOwedIsTakenInSeptemberAndARiseInFebruary()
    {
        IndiaPayrollRateTable table = Table(Yearly("BR", IndiaPtSpread.AllOwedEachDeductionMonth, [9, 2], 300_000m, 0m, 500_000m, 1_000m, 1_000_000m, 2_000m, null, 2_500m));

        List<decimal> year = Year(table, Person("BR"), m => m.Month is >= 4 and <= 9 ? 30_000m : 80_000m);

        Assert.Equal([0m, 0m, 0m, 0m, 0m, 1_000m, 0m, 0m, 0m, 0m, 1_000m, 0m], year);
    }

    [Fact]
    public void HalfYearlyBandsChargeOnlyThoseEmployedOnTheHalfYearsFirstDay()
    {
        var pt = Rates("TN", IndiaPtShape.HalfYearlyByLocalBody, Bands(21_000m, 0m, 30_000m, 180m, 45_000m, 425m, 60_000m, 930m, 75_000m, 1_025m, null, 1_250m));
        pt.DeductionMonths = [8, 1];
        pt.EmployedOnPeriodStart = true;
        IndiaPayrollRateTable table = Table(pt);

        Assert.Equal([0m, 0m, 0m, 0m, 930m, 0m, 0m, 0m, 0m, 930m, 0m, 0m], Year(table, Person("TN"), _ => 10_000m));
        Assert.Equal([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 930m, 0m, 0m], Year(table, Person("TN", joined: new DateTime(2026, 4, 15)), _ => 10_000m));
    }

    [Fact]
    public void IncomeTaxPayersPayTheFlatAmountAndALateStartCatchesUpInFebruary()
    {
        IndiaPayrollRateTable table = Table(Punjab());

        Assert.Equal([.. Enumerable.Repeat(200m, 12)], Year(table, Person("PB"), _ => 40_000m));
        Assert.Equal([.. Enumerable.Repeat(0m, 12)], Year(table, Person("PB"), _ => 35_000m));
        Assert.Equal([0m, 0m, 0m, 0m, 0m, 0m, 200m, 200m, 200m, 200m, 1_400m, 200m], Year(table, Person("PB"), m => m.Month is >= 4 and <= 9 ? 30_000m : 60_000m));
    }

    [Fact]
    public void TheLumpSumIsTakenInItsMonthAndALateStartFallsBackToMonthly()
    {
        IndiaPayrollRateTable table = Table(Punjab());
        var context = new IndiaStateLevyContext { LumpSumStates = ["PB"] };

        Assert.Equal([2_200m, .. Enumerable.Repeat(0m, 11)], Year(table, Person("PB"), _ => 50_000m, context));
        Assert.Equal([0m, 0m, 0m, 0m, 0m, 0m, 200m, 200m, 200m, 200m, 1_400m, 200m], Year(table, Person("PB"), m => m.Month is >= 4 and <= 9 ? 30_000m : 60_000m, context));
    }

    [Fact]
    public void AReasonThatNeedsNoIncomeTaxExemptsOnlyBelowIt()
    {
        var pt = Rates("WB", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m));
        pt.ReasonsNeedNoIncomeTax = [IndiaPtExemptReason.Disability];
        pt.NoIncomeTaxTest = IncomeTest(1_200_000m);
        IndiaPayrollRateTable table = Table(pt);

        Assert.Equal(0m, Month(table, Person("WB", reason: IndiaPtExemptReason.Disability), April, 50_000m).Pt);
        Assert.Equal(200m, Month(table, Person("WB", reason: IndiaPtExemptReason.Disability), April, 120_000m).Pt);
    }

    [Fact]
    public void AReasonTheVersionInForceDoesNotAcceptExemptsNothing()
    {
        var pt = Rates("WB", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m));
        pt.ExemptionReasons = [IndiaPtExemptReason.Disability];
        IndiaPayrollRateTable table = Table(pt);

        Assert.Equal(200m, Month(table, Person("WB", reason: IndiaPtExemptReason.ArmedForces), new DateTime(2026, 12, 1), 20_000m).Pt);
        Assert.Equal(0m, Month(table, Person("WB", reason: IndiaPtExemptReason.Disability), new DateTime(2026, 12, 1), 20_000m).Pt);
    }

    [Fact]
    public void LeftOutPayAndABelowEdgeSetTheBand()
    {
        var pt = Rates("MN", IndiaPtShape.MonthlyBands, [new IndiaPtBand { Below = 4_000m, Amount = 0m }, new IndiaPtBand { Amount = 150m }]);
        pt.WageExcludes = [IndiaPayKind.HouseRentAllowance];
        IndiaPayrollRateTable table = Table(pt);
        DateTime december = new(2026, 12, 1);

        MonthResult result = Month(table, Person("MN"), december, 5_000m, Hra(1_000m));

        Assert.Equal(150m, result.Pt);
        Assert.Equal(4_000m, result.PtLine!.Wages);
        Assert.Equal(0m, Month(table, Person("MN"), december, 5_000m, Hra(1_001m)).Pt);
    }

    [Fact]
    public void ALocalBodyThatCollectsTheTaxIsPaidApart()
    {
        var pt = Rates("GJ", IndiaPtShape.MonthlyBands, Bands(12_000m, 0m, null, 200m));
        pt.LocalBodies = [new IndiaPtLocalBody { Id = "state", Name = "Rest of Gujarat" }, new IndiaPtLocalBody { Id = "amc", Name = "Ahmedabad", Payee = "Ahmedabad Municipal Corporation" }];
        pt.DefaultLocalBody = "state";
        IndiaPayrollRateTable table = Table(pt);

        IndiaStatutoryLine? line = Month(table, Person("GJ", localBody: "amc"), new DateTime(2026, 12, 1), 20_000m).PtLine;
        IndiaStatutoryLine? elsewhere = Month(table, Person("GJ"), new DateTime(2026, 12, 1), 20_000m).PtLine;

        Assert.Equal(("pt:GJ/amc", "Ahmedabad Municipal Corporation"), (line!.AgencyId, line.AgencyName));
        Assert.Equal("pt:GJ", elsewhere!.AgencyId);
    }

    [Fact]
    public void TheEmployersOwnTableAndCollectingAuthorityApply()
    {
        var pt = Rates("TN", IndiaPtShape.MonthlyBands, Bands(21_000m, 0m, null, 100m));
        pt.CustomBandsAllowed = true;
        pt.LocalBodies = [new IndiaPtLocalBody { Id = "chennai", Name = "Chennai", Bands = Bands(5_000m, 0m, null, 150m) }, new IndiaPtLocalBody { Id = "other", Name = "Other" }];
        pt.DefaultLocalBody = "other";
        IndiaPayrollRateTable table = Table(pt);
        DateTime december = new(2026, 12, 1);

        var custom = new IndiaStateLevyContext { CustomBands = new Dictionary<string, IReadOnlyList<IndiaPtBand>> { ["TN"] = Bands(1_000m, 0m, null, 175m) } };
        var chennai = new IndiaStateLevyContext { LocalBodies = new Dictionary<string, string> { ["TN"] = "chennai" } };

        Assert.Equal(175m, Month(table, Person("TN", localBody: "custom"), december, 10_000m, context: custom).Pt);
        Assert.Equal(150m, Month(table, Person("TN"), december, 10_000m, context: chennai).Pt);
        Assert.Equal(0m, Month(table, Person("TN"), december, 10_000m).Pt);
    }

    [Fact]
    public void APercentageKeepsPaiseAndTheEmployerPaysAMultiple()
    {
        var lwf = new IndiaLabourWelfareFundRates
        {
            State = "HR", Shape = IndiaLwfShape.MonthlyPercentageWithCap, EmployeeRate = 0.002m, EmployeeCap = 35m, EmployerMultiple = 2m,
            Sources = [IndiaRateTestData.Source()], Dues = Due(),
        };
        IndiaPayrollRateTable table = Table(lwf: lwf);
        DateTime may = new(2026, 5, 1);

        Assert.Equal((24.69m, 49.38m), Lwf(Month(table, Person("HR"), may, 12_345m)));
        Assert.Equal((35m, 70m), Lwf(Month(table, Person("HR"), may, 20_000m)));
    }

    [Fact]
    public void FlatAmountsKeepPaise()
    {
        var lwf = IndiaRateTestData.Lwf("DL");
        lwf.Employee = 0.75m;
        lwf.Employer = 2.25m;
        IndiaPayrollRateTable table = Table(lwf: lwf);

        Assert.Equal((0.75m, 2.25m), Lwf(Month(table, Person("DL"), new DateTime(2026, 6, 1), 20_000m)));
        Assert.Equal((0m, 0m), Lwf(Month(table, Person("DL"), new DateTime(2026, 7, 1), 20_000m)));
    }

    [Fact]
    public void TheBusinessesFundIsChargedAndPaidToItsOwnBoard()
    {
        var factories = IndiaRateTestData.Lwf("KL");
        factories.Fund = "factories";
        factories.Employee = 45m;
        factories.Employer = 45m;
        var shops = new IndiaLabourWelfareFundRates
        {
            State = "KL", Fund = "shops", Shape = IndiaLwfShape.MonthlyFlat, Employee = 50m, Employer = 50m, Sources = [IndiaRateTestData.Source()], Dues = Due(),
        };
        IndiaPayrollRateTable table = IndiaRateTestData.Table("IN-2026-27");
        table.LabourWelfareFund["KL"] = [factories, shops];
        var inShops = new IndiaStateLevyContext { WelfareFunds = new Dictionary<string, string> { ["KL"] = "shops" } };

        IndiaStatutoryLine? december = Month(table, Person("KL"), new DateTime(2026, 12, 1), 20_000m).LwfLine;
        IndiaStatutoryLine? november = Month(table, Person("KL"), new DateTime(2026, 11, 1), 20_000m, context: inShops).LwfLine;

        Assert.Equal((45m, "lwf:KL/factories"), (december!.Employee, december.AgencyId));
        Assert.Equal((50m, "lwf:KL/shops"), (november!.Employee, november.AgencyId));
    }

    [Fact]
    public void SmallBusinessesAndMicroEnterprisesAreOutsideTheFundButFactoriesAreIn()
    {
        var lwf = IndiaRateTestData.Lwf("MP");
        lwf.MinimumEmployees = 10;
        lwf.FactoriesAlwaysCovered = true;
        lwf.ExcludesMicroEnterprises = true;
        IndiaPayrollRateTable table = Table(lwf: lwf);
        DateTime june = new(2026, 6, 1);
        var staff = new Dictionary<string, int> { ["MP"] = 5 };

        Assert.Equal((0m, 0m), Lwf(Month(table, Person("MP"), june, 20_000m, context: new IndiaStateLevyContext { StaffByState = staff })));
        Assert.Equal((25m, 75m), Lwf(Month(table, Person("MP"), june, 20_000m, context: new IndiaStateLevyContext { StaffByState = staff, EstablishmentKind = IndiaEstablishmentKind.Factory })));
        Assert.Equal((0m, 0m), Lwf(Month(table, Person("MP"), june, 20_000m, context: new IndiaStateLevyContext { MicroEnterprise = true })));
    }

    [Fact]
    public void EachKindOfEstablishmentHasItsOwnHeadcount()
    {
        var lwf = IndiaRateTestData.Lwf("PB");
        lwf.MinimumEmployees = 20;
        lwf.MinimumEmployeesByKind = new Dictionary<IndiaEstablishmentKind, int> { [IndiaEstablishmentKind.Factory] = 0, [IndiaEstablishmentKind.MotorTransport] = 10 };
        IndiaPayrollRateTable table = Table(lwf: lwf);
        DateTime june = new(2026, 6, 1);
        IndiaStateLevyContext Of(IndiaEstablishmentKind kind, int staff) => new() { EstablishmentKind = kind, StaffByState = new Dictionary<string, int> { ["PB"] = staff } };

        Assert.Equal((25m, 75m), Lwf(Month(table, Person("PB"), june, 20_000m, context: Of(IndiaEstablishmentKind.Factory, 1))));
        Assert.Equal((25m, 75m), Lwf(Month(table, Person("PB"), june, 20_000m, context: Of(IndiaEstablishmentKind.MotorTransport, 10))));
        Assert.Equal((0m, 0m), Lwf(Month(table, Person("PB"), june, 20_000m, context: Of(IndiaEstablishmentKind.SocietyOrTrust, 19))));
        Assert.Equal((25m, 75m), Lwf(Month(table, Person("PB"), june, 20_000m, context: Of(IndiaEstablishmentKind.Shop, 20))));
    }

    [Fact]
    public void ASetupSavedWithTheFactoryTickReadsAsAFactory()
    {
        var setup = System.Text.Json.JsonSerializer.Deserialize<IndiaStateLevySetup>("""{"factory": true}""")!;

        Assert.Equal(IndiaEstablishmentKind.Factory, setup.EstablishmentKind);
        Assert.DoesNotContain("factory\"", System.Text.Json.JsonSerializer.Serialize(setup));
    }

    [Fact]
    public void TheRegisterDayDecidesWhoPaysTheMonth()
    {
        var lastDay = IndiaRateTestData.Lwf("CH");
        var lastWorkingDay = IndiaRateTestData.Lwf("CH");
        lastWorkingDay.RegisterDay = IndiaLwfRegisterDay.LastWorkingDay;
        var anyDay = IndiaRateTestData.Lwf("CH");
        anyDay.RegisterDay = IndiaLwfRegisterDay.AnyDayInMonth;
        DateTime january = new(2027, 1, 1);
        Employee leftSaturday = Person("CH");
        leftSaturday.EndDate = new DateTime(2027, 1, 30);
        Employee leftMidMonth = Person("CH");
        leftMidMonth.EndDate = new DateTime(2027, 1, 12);
        foreach (IndiaLabourWelfareFundRates lwf in new[] { lastDay, lastWorkingDay, anyDay })
        {
            lwf.DeductionMonths = [7, 1];
        }

        Assert.Equal((0m, 0m), Lwf(Month(Table(lwf: lastDay), leftSaturday, january, 20_000m)));
        Assert.Equal((25m, 75m), Lwf(Month(Table(lwf: lastWorkingDay), leftSaturday, january, 20_000m)));
        Assert.Equal((0m, 0m), Lwf(Month(Table(lwf: lastWorkingDay), leftMidMonth, january, 20_000m)));
        Assert.Equal((25m, 75m), Lwf(Month(Table(lwf: anyDay), leftMidMonth, january, 20_000m)));
    }

    [Fact]
    public void OnlyMembersOfTheFundsAgesPay()
    {
        var lwf = IndiaRateTestData.Lwf("KL");
        lwf.FromAge = 18;
        lwf.BelowAge = 55;
        IndiaPayrollRateTable table = Table(lwf: lwf);
        DateTime june = new(2026, 6, 1);
        Employee Born(DateTime born)
        {
            Employee person = Person("KL");
            person.India!.DateOfBirth = born;
            return person;
        }

        Assert.Equal((25m, 75m), Lwf(Month(table, Born(new DateTime(1971, 7, 1)), june, 20_000m)));
        Assert.Equal((0m, 0m), Lwf(Month(table, Born(new DateTime(1971, 6, 30)), june, 20_000m)));
        Assert.Equal((0m, 0m), Lwf(Month(table, Born(new DateTime(2008, 7, 1)), june, 20_000m)));
        Assert.Equal((25m, 75m), Lwf(Month(table, Person("KL"), june, 20_000m)));
    }

    [Fact]
    public void ManagersAndSupervisorsAreLeftOutOnlyWhereTheStateSays()
    {
        var lwf = IndiaRateTestData.Lwf("AP");
        lwf.ExcludesManagers = true;
        IndiaPayrollRateTable table = Table(lwf: lwf);
        DateTime june = new(2026, 6, 1);

        Assert.Equal((0m, 0m), Lwf(Month(table, Person("AP", role: IndiaLwfRole.Manager), june, 50_000m)));
        Assert.Equal((25m, 75m), Lwf(Month(table, Person("AP", role: IndiaLwfRole.Supervisor), june, 50_000m)));
        Assert.Equal((0m, 0m), Lwf(Month(table, Person("AP", lwfExempt: true), june, 50_000m)));
    }

    [Fact]
    public void TheVersionInForceIsTheWagePeriodsAndAPendingOneWaits()
    {
        var raised = Rates("KA", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 250m), new DateTime(2026, 10, 1));
        var pending = Rates("KA", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 100m));
        pending.Pending = true;
        IndiaPayrollRateTable table = Table(Rates("KA", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m)));
        table.ProfessionalTax["KA"].AddRange([raised, pending]);

        Assert.Equal(200m, Month(table, Person("KA"), new DateTime(2026, 9, 1), 20_000m, payDate: new DateTime(2026, 10, 5)).Pt);
        Assert.Equal(250m, Month(table, Person("KA"), new DateTime(2026, 10, 1), 20_000m).Pt);
        Assert.Equal(250m, Month(table, Person("KA"), new DateTime(2027, 3, 1), 20_000m).Pt);
    }

    [Fact]
    public void NoOneIsChargedMoreThanTheConstitutionAllowsInAYear()
    {
        IndiaPayrollRateTable table = Table(Rates("KA", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m)));
        PayRunLine paid = Paid("pt:KA", 2_400m);

        Assert.Equal(100m, Month(table, Person("KA"), new DateTime(2027, 3, 1), 20_000m, earlier: [paid]).Pt);
    }

    [Fact]
    public void ARiseKnownLateIsCaughtUpFromTheMonthsAlreadyPaid()
    {
        var lwf = new IndiaLabourWelfareFundRates
        {
            State = "HR", Shape = IndiaLwfShape.MonthlyPercentageWithCap, EmployeeRate = 0.002m, EmployeeCap = 35m, EmployerMultiple = 2m, CatchUpWhenRaised = true,
            Sources = [IndiaRateTestData.Source()], Dues = Due(),
        };
        var earlier = Enumerable.Range(4, 3)
            .Select(m => (new DateTime(2026, m, 1).AddMonths(1).AddDays(-1), new IndiaStatutoryLine { Code = "lwf:HR", Employee = 34m, Employer = 68m, Wages = 20_000m }))
            .ToList();

        Assert.Equal((3m, 6m), IndiaStateLevies.LabourWelfareFundCatchUp(earlier, _ => lwf, new DateTime(2026, 7, 31)));
    }

    [Fact]
    public void TheEmployerTopsUpToTheEstablishmentsMinimum()
    {
        var lwf = IndiaRateTestData.Lwf("MP");
        lwf.EmployerMinimum = 2_500m;

        Assert.Equal(1_000m, IndiaStateLevies.EmployerTopUp(lwf, 1_500m));
        Assert.Equal(0m, IndiaStateLevies.EmployerTopUp(lwf, 3_000m));
        Assert.Equal(0m, IndiaStateLevies.EmployerTopUp(lwf, 0m));
    }

    [Fact]
    public void TheBusinessesOwnTaxFollowsItsStaff()
    {
        var business = new IndiaPtBusinessTax
        {
            Name = "Own tax",
            ByStaff = [new IndiaStaffBand { UpToStaff = 5, Amount = 150m }, new IndiaStaffBand { UpToStaff = 20, Amount = 1_000m }, new IndiaStaffBand { Amount = 2_500m }],
        };

        Assert.Equal((150m, 1_000m, 2_500m), (business.AmountFor(5), business.AmountFor(6), business.AmountFor(21)));
    }

    [Fact]
    public void TheBusinessPaysTheHighestEntryItsKindFallsUnder()
    {
        var business = new IndiaPtBusinessTax
        {
            Name = "Own tax",
            Entries =
            [
                new IndiaPtBusinessEntry { Kinds = [IndiaBusinessKind.Company], Amount = 2_500m },
                new IndiaPtBusinessEntry { Kinds = [IndiaBusinessKind.Dealer, IndiaBusinessKind.Factory], ByTurnover = Bands(1_000_000m, 0m, 5_000_000m, 1_250m, null, 2_500m) },
                new IndiaPtBusinessEntry { Kinds = [IndiaBusinessKind.ShopOrEstablishment, IndiaBusinessKind.Factory], ByStaff = [new IndiaStaffBand { UpToStaff = 10, Amount = 1_500m }, new IndiaStaffBand { Amount = 2_000m }] },
            ],
        };

        Assert.Equal(2_500m, business.AmountFor(3, IndiaBusinessKind.Company));
        Assert.Equal(0m, business.AmountFor(3, IndiaBusinessKind.Dealer, 900_000m));
        Assert.Equal(1_250m, business.AmountFor(3, IndiaBusinessKind.Dealer, 2_000_000m));
        Assert.Equal(1_500m, business.AmountFor(3, IndiaBusinessKind.Factory, 900_000m));
        Assert.Equal(2_500m, business.AmountFor(30, IndiaBusinessKind.Factory, 6_000_000m));
        Assert.Equal(0m, business.AmountFor(3, IndiaBusinessKind.Firm, 9_000_000m));
        Assert.Equal(2_500m, business.AmountFor(3));
    }

    [Fact]
    public void ALateEnrolmentPaysWithinItsTime()
    {
        var business = new IndiaPtBusinessTax
        {
            Name = "Own tax",
            YearlyAmount = 2_500m,
            Due = new IndiaLevyDue { Task = IndiaDueTask.Pay, PeriodEndMonths = [9], Day = 30 },
            LateEnrolment = new IndiaPtLateEnrolment { EnrolledFromMonth = 9, EnrolledFromDay = 1, WithinMonths = 1 },
        };

        Assert.Equal(new DateTime(2026, 9, 30), business.DueDate(new DateTime(2026, 4, 30), new DateTime(2026, 8, 31)));
        Assert.Equal(new DateTime(2026, 10, 15), business.DueDate(new DateTime(2026, 9, 30), new DateTime(2026, 9, 15)));
        Assert.Equal(new DateTime(2027, 3, 10), business.DueDate(new DateTime(2027, 2, 28), new DateTime(2027, 2, 10)));
        Assert.Equal(new DateTime(2027, 9, 30), business.DueDate(new DateTime(2027, 4, 30), new DateTime(2026, 9, 15)));
    }

    [Fact]
    public void DuesCountFromThePayDateOrTheDayBeforeAndShowTheMonthsTheyCover()
    {
        var withinThirty = new IndiaLevyDue { Task = IndiaDueTask.Pay, DaysAfterPayDate = 30 };
        var beforeMonthEnd = new IndiaLevyDue { Task = IndiaDueTask.Pay, PeriodEndMonths = [9, 3], Day = 31, Before = true };
        var septemberDeduction = new IndiaLevyDue { Task = IndiaDueTask.Pay, PeriodEndMonths = [9, 2], Day = 15, MonthsAfter = 1, Covers = IndiaDuePeriod.DeductionMonth };
        var smallEmployer = new IndiaLevyDue { Task = IndiaDueTask.Pay, PeriodEndMonths = [6, 9, 12, 3], Day = 15, MonthsAfter = 1, StaffUpTo = 20 };

        Assert.Equal(new DateTime(2026, 8, 4), withinThirty.DueDate(new DateTime(2026, 6, 30), new DateTime(2026, 7, 5)));
        Assert.Equal(new DateTime(2026, 7, 30), withinThirty.DueDate(new DateTime(2026, 6, 30)));
        Assert.Equal((new DateTime(2026, 9, 29), new DateTime(2027, 3, 30)), (beforeMonthEnd.DueDate(new DateTime(2026, 8, 31)), beforeMonthEnd.DueDate(new DateTime(2027, 1, 31))));
        Assert.Equal((new DateTime(2026, 9, 1), new DateTime(2026, 9, 30)), (septemberDeduction.PeriodStart(new DateTime(2026, 5, 31)), septemberDeduction.PeriodEnd(new DateTime(2026, 5, 31))));
        Assert.Equal((true, false), (smallEmployer.AppliesTo(staff: 20), smallEmployer.AppliesTo(staff: 21)));
    }

    [Fact]
    public void TheEmployersOwnBandsArePaidToTheBodyItPicked()
    {
        var pt = Rates("PY", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m));
        pt.CustomBandsAllowed = true;
        pt.DefaultLocalBody = "puducherry";
        pt.LocalBodies =
        [
            new IndiaPtLocalBody { Id = "puducherry", Name = "Puducherry", Payee = "Puducherry Municipality" },
            new IndiaPtLocalBody { Id = "karaikal", Name = "Karaikal", Payee = "Karaikal Municipality" },
        ];
        var context = new IndiaStateLevyContext
        {
            LocalBodies = new Dictionary<string, string> { ["PY"] = "karaikal" },
            CustomBands = new Dictionary<string, IReadOnlyList<IndiaPtBand>> { ["PY"] = Bands(10_000m, 0m, null, 150m) },
        };
        DateTime december = new(2026, 12, 1);

        MonthResult picked = Month(Table(pt), Person("PY"), december, 20_000m, context: context);
        MonthResult elsewhere = Month(Table(pt), Person("PY", localBody: "puducherry"), december, 20_000m, context: context);

        Assert.Equal((150m, "pt:PY/karaikal"), (picked.Pt, picked.PtLine!.AgencyId));
        Assert.Equal((200m, "pt:PY/puducherry"), (elsewhere.Pt, elsewhere.PtLine!.AgencyId));
    }

    [Fact]
    public void UncheckedFiguresAreListedForTheWarning()
    {
        IndiaPayrollRateTable table = Table(Rates("ML", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m)), IndiaRateTestData.Lwf("ML"));
        table.LabourWelfareFund["ML"][0].Checked = true;
        table.LabourWelfareFund["ML"][0].Dues.ForEach(d => d.Checked = true);

        IndiaUncheckedLevy only = Assert.Single(IndiaStateLevies.Unchecked(table, "ML", new DateTime(2026, 12, 31)));
        Assert.Equal([IndiaUncheckedPart.Figures, IndiaUncheckedPart.Due], only.Parts);
    }

    [Fact]
    public void ACheckedVersionWarnsForThePartsNotRead()
    {
        var pt = Rates("MP", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m));
        pt.Checked = true;
        pt.Dues.ForEach(d => d.Checked = true);
        pt.ExemptionReasons = [IndiaPtExemptReason.ArmedForces, IndiaPtExemptReason.Disability];
        pt.UncheckedReasons = [IndiaPtExemptReason.Disability];
        var pending = Rates("MP", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 250m));
        pending.Pending = true;
        IndiaPayrollRateTable table = Table(pt);
        Employee ticked = Person("MP", reason: IndiaPtExemptReason.Disability);
        Employee esiOnly = Person("MP");
        esiOnly.India!.HasDisability = true;
        DateTime december = new(2026, 12, 31);

        Assert.Empty(IndiaStateLevies.Unchecked(table, "MP", december, Person("MP", reason: IndiaPtExemptReason.ArmedForces)));
        Assert.Equal([IndiaUncheckedPart.ExemptionReason], Assert.Single(IndiaStateLevies.Unchecked(table, "MP", december, ticked)).Parts);
        Assert.Equal((0m, 200m), (Month(table, ticked, new DateTime(2026, 12, 1), 20_000m).Pt, Month(table, esiOnly, new DateTime(2026, 12, 1), 20_000m).Pt));

        table.ProfessionalTax["MP"].Add(pending);
        Assert.Equal([IndiaUncheckedPart.PendingVersion], Assert.Single(IndiaStateLevies.Unchecked(table, "MP", december, Person("MP"))).Parts);
    }

    [Fact]
    public void TheContextTakesPayKindsFromTheComponentsAndChoicesFromTheSetup()
    {
        var codeWages = new IndiaCodeWages(0m, 0m, 0m, 0m);
        var wages = new IndiaWageBreakdown(new DateTime(2026, 12, 1), 31, 31, 31m,
        [
            new IndiaEarning { CodeWages = IndiaCodeWagesTreatment.Basic, Amount = 30_000m },
            new IndiaEarning { CodeWages = IndiaCodeWagesTreatment.HouseRentAllowance, Amount = 12_000m },
            new IndiaEarning { CodeWages = IndiaCodeWagesTreatment.Conveyance, Amount = 2_000m },
        ], codeWages, codeWages);
        var setup = new IndiaPayrollSetup();
        setup.StateLevies.WelfareFunds["KL"] = "shops";
        setup.StateLevies.ProfessionalTaxLumpSumStates.Add("PB");
        var input = new IndiaPayInput(Person("KL"), new PayRunLine(), new DateTime(2026, 12, 31), new DateTime(2026, 12, 1), new DateTime(2026, 12, 31),
            Table(), []) { Setup = setup };

        IndiaStateLevyContext context = IndiaStateLevies.ContextFor(input, wages);

        Assert.Equal(12_000m, context.PayByKind[IndiaPayKind.HouseRentAllowance]);
        Assert.Equal(2_000m, context.PayByKind[IndiaPayKind.Conveyance]);
        Assert.Equal(2, context.PayByKind.Count);
        Assert.Equal("shops", context.WelfareFunds["KL"]);
        Assert.Contains("PB", context.LumpSumStates);
    }

    [Fact]
    public void ADisabilityRecordedForEsiExemptsWhereTheStateListsIt()
    {
        var listed = Rates("MH", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m));
        listed.ExemptionReasons = [IndiaPtExemptReason.Disability];
        Employee disabled = Person("MH");
        disabled.India!.HasDisability = true;

        Assert.Equal(0m, Month(Table(listed), disabled, new DateTime(2026, 12, 1), 20_000m).Pt);
        Assert.Equal(200m, Month(Table(Rates("MH", IndiaPtShape.MonthlyBands, Bands(10_000m, 0m, null, 200m))), disabled, new DateTime(2026, 12, 1), 20_000m).Pt);
    }

    private static IndiaPayrollRateTable Table(IndiaProfessionalTaxRates? pt = null, IndiaLabourWelfareFundRates? lwf = null)
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table("IN-2026-27");
        if (pt != null)
        {
            table.ProfessionalTax[pt.State] = [pt];
        }

        if (lwf != null)
        {
            table.LabourWelfareFund[lwf.State] = [lwf];
        }

        return table;
    }

    private static IndiaProfessionalTaxRates Rates(string state, IndiaPtShape shape, List<IndiaPtBand> bands, DateTime? from = null) => new()
    {
        State = state,
        EffectiveFrom = from,
        Shape = shape,
        Bands = bands,
        Sources = [IndiaRateTestData.Source()],
        Dues = Due(),
    };

    private static IndiaProfessionalTaxRates Yearly(string state, IndiaPtSpread spread, List<int> months, params decimal?[] edgesAndAmounts)
    {
        IndiaProfessionalTaxRates pt = Rates(state, IndiaPtShape.YearlyBandsTakenMonthly, Bands(edgesAndAmounts));
        pt.Spread = spread;
        pt.DeductionMonths = months;
        return pt;
    }

    private static IndiaProfessionalTaxRates Punjab()
    {
        IndiaProfessionalTaxRates pt = Rates("PB", IndiaPtShape.MonthlyFlatWithExemption, []);
        pt.MonthlyAmount = 200m;
        pt.IncomeTaxPayersOnly = IncomeTest(400_000m);
        pt.CatchUpMonth = 2;
        pt.LumpSum = new IndiaPtLumpSum { Amount = 2_200m, Month = 4, Sources = [IndiaRateTestData.Source()] };
        return pt;
    }

    private static IndiaPtIncomeTest IncomeTest(decimal newRegimeNilSlab) => new()
    {
        NewRegimeNilSlab = newRegimeNilSlab,
        NewRegimeStandardDeduction = 75_000m,
        OldRegimeNilSlabs = [new IndiaPtAgeSlab { FromAge = 0, NilSlab = 250_000m }, new IndiaPtAgeSlab { FromAge = 60, NilSlab = 300_000m }],
        OldRegimeStandardDeduction = 50_000m,
        Sources = [IndiaRateTestData.Source()],
    };

    // Pairs of the band's top, null for the top band, and its amount.
    private static List<IndiaPtBand> Bands(params decimal?[] edgesAndAmounts) =>
        edgesAndAmounts.Chunk(2).Select(pair => new IndiaPtBand { UpTo = pair[0], Amount = pair[1]!.Value }).ToList();

    private static List<IndiaLevyDue> Due() => [new IndiaLevyDue { Task = IndiaDueTask.Pay, MonthsAfter = 1, Day = 15, Sources = [IndiaRateTestData.Source()] }];

    private static Dictionary<IndiaPayKind, decimal> Hra(decimal amount) => new() { [IndiaPayKind.HouseRentAllowance] = amount };

    private static Employee Person(string state, DateTime? joined = null, string? localBody = null, IndiaPtExemptReason? reason = null,
        IndiaLwfRole role = IndiaLwfRole.Worker, bool lwfExempt = false) => new()
    {
        Id = "EMP-1",
        Name = "Worker",
        Province = state,
        PayType = PayType.Salary,
        PayFrequency = PayFrequency.Monthly,
        StartDate = joined ?? new DateTime(2024, 4, 1),
        India = new IndiaEmployee
        {
            StateLevies = new IndiaStateLevyChoices
            {
                ProfessionalTaxExempt = reason != null,
                ProfessionalTaxExemptReason = reason,
                ProfessionalTaxLocalBody = localBody,
                Role = role,
                LabourWelfareFundExempt = lwfExempt,
            },
        },
    };

    private static PayRunLine Paid(string code, decimal employee) => new()
    {
        GrossPay = 20_000m,
        India = new IndiaPayLine { Statutory = [new IndiaStatutoryLine { Code = code, Employee = employee }] },
    };

    private sealed record MonthResult(decimal Pt, decimal LwfEmployee, decimal LwfEmployer, IndiaStatutoryLine? PtLine, IndiaStatutoryLine? LwfLine);

    private static MonthResult Month(IndiaPayrollRateTable table, Employee employee, DateTime month,
        decimal gross, Dictionary<IndiaPayKind, decimal>? payByKind = null, IndiaStateLevyContext? context = null, DateTime? payDate = null, List<PayRunLine>? earlier = null)
    {
        List<IndiaStatutoryLine> lines = Lines(table, employee, month, gross, payByKind, context, payDate, earlier ?? []);
        IndiaStatutoryLine? pt = lines.FirstOrDefault(l => l.Code.StartsWith("pt:", StringComparison.Ordinal));
        IndiaStatutoryLine? lwf = lines.FirstOrDefault(l => l.Code.StartsWith("lwf:", StringComparison.Ordinal));
        return new MonthResult(pt?.Employee ?? 0m, lwf?.Employee ?? 0m, lwf?.Employer ?? 0m, pt, lwf);
    }

    private static List<IndiaStatutoryLine> Lines(IndiaPayrollRateTable table, Employee employee, DateTime month, decimal gross,
        Dictionary<IndiaPayKind, decimal>? payByKind, IndiaStateLevyContext? context, DateTime? payDate, List<PayRunLine> earlier)
    {
        DateTime end = month.AddMonths(1).AddDays(-1);
        var line = new PayRunLine { Province = employee.Province, BasePay = gross, GrossPay = gross };
        var input = new IndiaPayInput(employee, line, payDate ?? end, month, end, table, earlier);
        return IndiaStateLevies.Calculate(input, gross, (context ?? new IndiaStateLevyContext()) with { PayByKind = payByKind ?? new Dictionary<IndiaPayKind, decimal>() }).ToList();
    }

    private static (decimal, decimal) Lwf(MonthResult month) => (month.LwfEmployee, month.LwfEmployer);

    // Runs April to March, each month seeing the earlier months' lines as a pay run would.
    private static List<decimal> Year(IndiaPayrollRateTable table, Employee employee, Func<DateTime, decimal> gross, IndiaStateLevyContext? context = null)
    {
        var earlier = new List<PayRunLine>();
        var taken = new List<decimal>();
        for (DateTime month = April; month < April.AddYears(1); month = month.AddMonths(1))
        {
            List<IndiaStatutoryLine> lines = Lines(table, employee, month, gross(month), null, context, null, [.. earlier]);
            taken.Add(lines.Where(l => l.Code.StartsWith("pt:", StringComparison.Ordinal)).Sum(l => l.Employee));
            earlier.Add(new PayRunLine { GrossPay = gross(month), India = new IndiaPayLine { Statutory = lines, WageMonth = month } });
        }

        return taken;
    }
}
