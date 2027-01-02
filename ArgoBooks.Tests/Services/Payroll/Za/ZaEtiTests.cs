using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The Employment Tax Incentive per employee and month, and the month's balance for the EMP201, on Fynbos Bakery's 2026 pay.</summary>
public class ZaEtiTests
{
    private static readonly Func<DateTime, ZaPayrollRateTable?> EditionFor = ZaPayrollRateService.Shared.GetForDate;

    private static ZaEtiRates Rates(int year, int month, int day) =>
        (EditionFor(new DateTime(year, month, day)) ?? throw new Xunit.Sdk.XunitException($"No edition covers {year}-{month:D2}-{day:D2}.")).Eti;

    private static ZaEtiRates Rates2027 => Rates(2026, 12, 24);

    private static ZaEtiEmployeeMonth Month(
        int year, int month, decimal pay, decimal hours, int before, int age = 24, bool idOrPermit = true, bool excluded = false,
        bool paid = true, bool belowMinimumWage = false, DateTime? employedFrom = null, bool domesticWorker = false) =>
        new(new DateTime(year, month, 1), age, idOrPermit, excluded, employedFrom ?? new DateTime(2025, 8, 1), paid, pay, hours,
            belowMinimumWage, before, domesticWorker);

    #region One employee's month

    [Fact]
    public void SiphoClaimsTheFullAmountInHisTenthMonth()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 9), Rates2027, true);

        Assert.Equal(new ZaEtiResult(1_500.00m, true, 10, null), result);
    }

    [Fact]
    public void ThabosPayIsInTheTaperedBand()
    {
        ZaEtiResult march = ZaEti.ForMonth(Month(2026, 3, 7_200m, 195m, 7, age: 26), Rates2027, true);
        ZaEtiResult august = ZaEti.ForMonth(Month(2026, 8, 7_200m, 195m, 12, age: 26), Rates2027, true);

        Assert.Equal(new ZaEtiResult(225.00m, true, 8, null), march);
        Assert.Equal(new ZaEtiResult(112.50m, true, 13, null), august);
    }

    [Fact]
    public void ThabosDecemberOvertimeTakesHimToR7500AndTheMonthDoesNotCount()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2026, 12, 7_532.31m, 195m, 16, age: 27), Rates2027, true);

        Assert.Equal(0.00m, result.Amount);
        Assert.False(result.Counts);
        Assert.Equal(0, result.MonthNumber);
        Assert.Equal(ZaEtiReasons.PayTooHigh, result.Reason);
    }

    [Fact]
    public void LeratosFivePayMonthsAreTapered()
    {
        Assert.Equal(825.00m, ZaEti.ForMonth(Month(2026, 7, 6_400m, 200m, 0, age: 21), Rates2027, true).Amount);
        Assert.Equal(585.00m, ZaEti.ForMonth(Month(2026, 12, 6_720m, 200m, 5, age: 21), Rates2027, true).Amount);
    }

    [Fact]
    public void FewerThan160HoursIsGrossedUpAndScaledBack()
    {
        Assert.Equal(750.00m, ZaEti.ForMonth(Month(2026, 12, 2_560m, 80m, 0), Rates2027, true).Amount);
    }

    [Fact]
    public void PayUnderR2500EarnsSixtyPercent()
    {
        Assert.Equal(1_200.00m, ZaEti.ForMonth(Month(2026, 12, 2_000m, 160m, 0), Rates2027, true).Amount);
    }

    [Fact]
    public void TheSecondYearPaysHalf()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2026, 12, 4_000m, 160m, 12), Rates2027, true);

        Assert.Equal(750.00m, result.Amount);
        Assert.Equal(13, result.MonthNumber);
    }

    [Fact]
    public void ThirtyIsTooOld()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 3, age: 30), Rates2027, true);

        Assert.Equal(new ZaEtiResult(0.00m, false, 0, ZaEtiReasons.Over29), result);
    }

    [Fact]
    public void SeventeenIsTooYoung()
    {
        Assert.Equal(ZaEtiReasons.Under18, ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 0, age: 17), Rates2027, true).Reason);
    }

    [Fact]
    public void PayBelowTheMinimumWageCancelsTheMonth()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2026, 12, 5_000m, 195m, 3, belowMinimumWage: true), Rates2027, true);

        Assert.Equal(new ZaEtiResult(0.00m, false, 0, ZaEtiReasons.BelowMinimumWage), result);
    }

    [Fact]
    public void TheTwentyFifthMonthEarnsNothing()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 24), Rates2027, true);

        Assert.Equal(new ZaEtiResult(0.00m, false, 0, ZaEtiReasons.MonthsUsed), result);
    }

    [Fact]
    public void ABusinessThatCannotClaimGetsNothingButTheMonthStillCounts()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 9), Rates2027, false);

        Assert.Equal(new ZaEtiResult(0.00m, true, 10, ZaEtiReasons.NotClaimed), result);
    }

    [Fact]
    public void TheTableBeforeApril2025PaysSeventyFivePercentUnderR2000()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2025, 3, 1_800m, 160m, 0), Rates(2025, 3, 31), true);

        Assert.Equal(1_350.00m, result.Amount);
    }

    [Fact]
    public void EachRuleThatRulesTheEmployeeOutGivesItsReason()
    {
        Assert.Equal(ZaEtiReasons.NoId, ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 0, idOrPermit: false), Rates2027, true).Reason);
        Assert.Equal(ZaEtiReasons.Connected, ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 0, excluded: true), Rates2027, true).Reason);
        Assert.Equal(ZaEtiReasons.DomesticWorker,
            ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 0, excluded: true, domesticWorker: true), Rates2027, true).Reason);
        Assert.Equal(ZaEtiReasons.NotPaid, ZaEti.ForMonth(Month(2026, 12, 0m, 0m, 0, paid: false), Rates2027, true).Reason);
        Assert.Equal(ZaEtiReasons.EmployedBefore,
            ZaEti.ForMonth(Month(2026, 12, 5_400m, 173.33m, 0, employedFrom: new DateTime(2013, 9, 30)), Rates2027, true).Reason);
    }

    [Fact]
    public void NoMonthAfterTheIncentiveEndsEarnsAnything()
    {
        ZaEtiResult result = ZaEti.ForMonth(Month(2029, 3, 5_400m, 173.33m, 0), Rates2027, true);

        Assert.Equal(new ZaEtiResult(0.00m, false, 0, ZaEtiReasons.Ended), result);
    }

    #endregion

    #region The sample company's year

    private static readonly DateTime[] MonthlyPayDays =
    [
        new(2026, 3, 25), new(2026, 4, 24), new(2026, 5, 25), new(2026, 6, 25), new(2026, 7, 24),
        new(2026, 8, 25), new(2026, 9, 25), new(2026, 10, 23), new(2026, 11, 25), new(2026, 12, 24),
    ];

    private static readonly DateTime[] LeratoPayDays =
    [
        new(2026, 7, 3), new(2026, 7, 10), new(2026, 7, 17), new(2026, 7, 24), new(2026, 7, 31),
        new(2026, 8, 7), new(2026, 8, 14), new(2026, 8, 21), new(2026, 8, 28),
        new(2026, 9, 4), new(2026, 9, 11), new(2026, 9, 18), new(2026, 9, 25),
        new(2026, 10, 2), new(2026, 10, 9), new(2026, 10, 16), new(2026, 10, 23), new(2026, 10, 30),
        new(2026, 11, 6), new(2026, 11, 13), new(2026, 11, 20), new(2026, 11, 27),
        new(2026, 12, 4), new(2026, 12, 11), new(2026, 12, 18), new(2026, 12, 24), new(2026, 12, 31),
    ];

    /// <summary>The sample bakery's ETI calculated by month, every month fully utilised.</summary>
    private static readonly Dictionary<int, decimal> CalculatedByMonth = new()
    {
        [3] = 1_725.00m, [4] = 1_725.00m, [5] = 1_725.00m, [6] = 1_725.00m, [7] = 2_550.00m,
        [8] = 3_112.50m, [9] = 3_112.50m, [10] = 2_437.50m, [11] = 3_112.50m, [12] = 2_085.00m,
    };

    private static Employee Find(CompanyData data, string firstName) => data.Employees.Single(e => e.Za!.FirstNames == firstName);

    private static PayRun AddRun(CompanyData data, DateTime payDate, params PayRunLine[] lines)
    {
        var run = new PayRun
        {
            Id = $"PR-{data.PayRuns.Count + 1:D3}",
            PayDate = payDate,
            PeriodStart = payDate,
            PeriodEnd = payDate,
            Status = PayRunStatus.Approved,
            Lines = [.. lines],
        };
        data.PayRuns.Add(run);
        return run;
    }

    private static PayRunLine Line(Employee employee, decimal remuneration, decimal hours, params PayrollStatutoryLine[] statutory) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        GrossPay = remuneration,
        Za = new ZaPayLine { Tax = new ZaTaxWorking { Remuneration = remuneration }, OrdinaryHours = hours, Statutory = [.. statutory] },
    };

    private static PayrollStatutoryLine Eti(decimal employer) => new()
    {
        Code = ZaStatutoryCodes.Eti,
        Name = ZaStatutoryCodes.EtiName,
        AgencyId = ZaStatutoryCodes.SarsAgency,
        AgencyName = ZaStatutoryCodes.SarsName,
        Employer = employer,
    };

    private static PayrollStatutoryLine Paye(decimal employee) => new()
    {
        Code = ZaStatutoryCodes.Paye,
        Name = ZaStatutoryCodes.PayeName,
        AgencyId = ZaStatutoryCodes.SarsAgency,
        AgencyName = ZaStatutoryCodes.SarsName,
        Employee = employee,
    };

    /// <summary>The monthly runs for Naledi, Sipho and Thabo and Lerato's weekly runs, March to December 2026, with December's ETI lines and each earlier month's ETI utilised in full on Naledi's line.</summary>
    private static CompanyData SampleYear(bool withLastWeeklyRun = true)
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee naledi = Find(data, "Naledi"), sipho = Find(data, "Sipho"), thabo = Find(data, "Thabo"), lerato = Find(data, "Lerato");

        foreach (DateTime payDay in MonthlyPayDays)
        {
            bool december = payDay.Month == 12;
            AddRun(data, payDay,
                Line(naledi, 78_125m, 195m, Paye(16_996.33m), Eti(december ? -3_000m : -CalculatedByMonth[payDay.Month])),
                Line(sipho, 5_400m, 173.33m),
                Line(thabo, december ? 7_532.31m : 7_200m, 195m));
        }

        foreach (DateTime payDay in LeratoPayDays.Where(d => withLastWeeklyRun || d != new DateTime(2026, 12, 31)))
        {
            bool lastOfYear = payDay == new DateTime(2026, 12, 31);
            AddRun(data, payDay, lastOfYear ? Line(lerato, 1_280m, 40m, Eti(915m)) : Line(lerato, payDay == new DateTime(2026, 12, 18) ? 1_600m : 1_280m, 40m));
        }

        return data;
    }

    [Fact]
    public void EachMonthsCalculatedEtiMatchesTheDesign()
    {
        CompanyData data = SampleYear();

        Dictionary<int, decimal> calculated = Enumerable.Range(3, 10)
            .ToDictionary(m => m, m => ZaEti.ForCompanyMonth(data, new DateTime(2026, m, 1), EditionFor).Sum(l => l.Result.Amount));

        Assert.Equal(CalculatedByMonth, calculated);
    }

    [Fact]
    public void LeratosDecemberAddsUpHerFiveWeeklyPays()
    {
        CompanyData data = SampleYear();

        ZaEtiEmployeeMonth month = ZaEti.MonthFor(data, Find(data, "Lerato"), new DateTime(2026, 12, 1), EditionFor);

        Assert.Equal(6_720.00m, month.Remuneration);
        Assert.Equal(200.00m, month.OrdinaryHours);
        Assert.Equal(5, month.QualifyingMonthsBefore);
        Assert.Equal(21, month.AgeAtMonthEnd);
        Assert.True(month.Paid);
        Assert.True(month.IdOrPermit);
        Assert.False(month.Excluded);
        Assert.Equal(new DateTime(2026, 6, 29), month.EmployedFrom);
    }

    [Theory]
    [InlineData("ZAF", true)]
    [InlineData("ZWE", false)]
    public void ASouthAfricanOnHisPassportWithHisIdStoredHoldsAnId(string country, bool holdsId)
    {
        CompanyData data = SampleYear();
        Employee sipho = Find(data, "Sipho");
        Assert.True(ZaIdNumbers.IsValidIdNumber(sipho.Za!.IdNumber));
        sipho.Za.Identity = ZaIdentityKind.Passport;
        sipho.Za.PassportNumber = "M00123456";
        sipho.Za.PassportCountry = country;

        Assert.Equal(holdsId, ZaEti.MonthFor(data, sipho, new DateTime(2026, 12, 1), EditionFor).IdOrPermit);
    }

    [Fact]
    public void ThabosMonthsBeforeArgoBooksCountWithTheMonthsInIt()
    {
        CompanyData data = SampleYear();

        Assert.Equal(16, ZaEti.MonthFor(data, Find(data, "Thabo"), new DateTime(2026, 12, 1), EditionFor).QualifyingMonthsBefore);
    }

    [Fact]
    public void AMonthThatDoesNotQualifyDoesNotUseOneOfTheTwentyFour()
    {
        CompanyData data = SampleYear();
        AddRun(data, new DateTime(2027, 1, 25), Line(Find(data, "Thabo"), 7_200m, 195m));

        Assert.Equal(16, ZaEti.MonthFor(data, Find(data, "Thabo"), new DateTime(2027, 1, 1), EditionFor).QualifyingMonthsBefore);
    }

    [Fact]
    public void SiphoIsInHisTenthMonthInDecember()
    {
        CompanyData data = SampleYear();

        ZaEtiEmployeeLine sipho = ZaEti.ForCompanyMonth(data, new DateTime(2026, 12, 1), EditionFor).Single(l => l.Employee.Za!.FirstNames == "Sipho");

        Assert.Equal(new ZaEtiResult(1_500.00m, true, 10, null), sipho.Result);
        Assert.Equal(5_400.00m, sipho.Remuneration);
        Assert.Equal(173.33m, sipho.Hours);
    }

    [Fact]
    public void ARunBeingApprovedCountsWithTheRecordedOnes()
    {
        CompanyData data = SampleYear(withLastWeeklyRun: false);
        Employee lerato = Find(data, "Lerato");
        DateTime december = new(2026, 12, 1);

        decimal recordedOnly = ZaEti.ForCompanyMonth(data, december, EditionFor).Single(l => l.Employee == lerato).Result.Amount;
        decimal withTheNewRun = ZaEti.ForCompanyMonth(data, december, EditionFor, [Line(lerato, 1_280m, 40m)]).Single(l => l.Employee == lerato).Result.Amount;

        Assert.Equal(1_500.00m, recordedOnly);
        Assert.Equal(585.00m, withTheNewRun);
    }

    [Fact]
    public void EveryoneOverTwentyNineIsListedWithTheReason()
    {
        CompanyData data = SampleYear();

        ZaEtiEmployeeLine naledi = ZaEti.ForCompanyMonth(data, new DateTime(2026, 12, 1), EditionFor).Single(l => l.Employee.Za!.FirstNames == "Naledi");

        Assert.Equal(new ZaEtiResult(0.00m, false, 0, ZaEtiReasons.Over29), naledi.Result);
    }

    [Fact]
    public void ABusinessInGovernmentGivesTheIndustryReason()
    {
        CompanyData data = SampleYear();
        data.Settings.Company.ZaPayroll!.Sic7Code = "84113";

        ZaEtiEmployeeLine sipho = ZaEti.ForCompanyMonth(data, new DateTime(2026, 12, 1), EditionFor).Single(l => l.Employee.Za!.FirstNames == "Sipho");

        Assert.Equal(new ZaEtiResult(0.00m, true, 10, ZaEtiReasons.Industry), sipho.Result);
    }

    [Fact]
    public void ABusinessThatTurnedEtiOffGivesThatReason()
    {
        CompanyData data = SampleYear();
        data.Settings.Company.ZaPayroll!.ClaimEti = false;

        ZaEtiEmployeeLine sipho = ZaEti.ForCompanyMonth(data, new DateTime(2026, 12, 1), EditionFor).Single(l => l.Employee.Za!.FirstNames == "Sipho");

        Assert.Equal(new ZaEtiResult(0.00m, true, 10, ZaEtiReasons.NotClaimed), sipho.Result);
    }

    [Fact]
    public void AVoidedLineBelowTheMinimumWageNoLongerCancelsTheMonth()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee sipho = Find(data, "Sipho");
        PayRunLine underpaid = Line(sipho, 5_000m, 173.33m);
        underpaid.Za!.BelowMinimumWage = true;
        PayRun voided = AddRun(data, new DateTime(2026, 3, 25), underpaid);
        voided.Status = PayRunStatus.Void;
        PayRunLine reversal = Line(sipho, -5_000m, -173.33m);
        reversal.Za!.BelowMinimumWage = true;
        AddRun(data, new DateTime(2026, 3, 25), reversal).VoidsPayRunId = voided.Id;
        AddRun(data, new DateTime(2026, 3, 26), Line(sipho, 5_400m, 173.33m));

        ZaEtiEmployeeMonth month = ZaEti.MonthFor(data, sipho, new DateTime(2026, 3, 1), EditionFor);

        Assert.False(month.BelowMinimumWage);
        Assert.Equal(5_400.00m, month.Remuneration);
        Assert.Equal(173.33m, month.OrdinaryHours);
    }

    [Fact]
    public void AStandingLineBelowTheMinimumWageCancelsTheMonth()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee sipho = Find(data, "Sipho");
        PayRunLine underpaid = Line(sipho, 5_000m, 195m);
        underpaid.Za!.BelowMinimumWage = true;
        AddRun(data, new DateTime(2026, 3, 25), underpaid);

        Assert.True(ZaEti.MonthFor(data, sipho, new DateTime(2026, 3, 1), EditionFor).BelowMinimumWage);
    }

    [Fact]
    public void WithNoMinimumWageThePayIsCheckedAgainstTheEtiFloor()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee sipho = Find(data, "Sipho");
        sipho.Za!.Minimum = new ZaWageMeasure { Kind = ZaWageMeasureKind.Own, OwnHourly = 0m };
        AddRun(data, new DateTime(2026, 3, 25), Line(sipho, 2_000m, 160m));
        AddRun(data, new DateTime(2026, 4, 24), Line(sipho, 1_200m, 70m));

        Assert.True(ZaEti.MonthFor(data, sipho, new DateTime(2026, 3, 1), EditionFor).BelowMinimumWage);
        Assert.False(ZaEti.MonthFor(data, sipho, new DateTime(2026, 4, 1), EditionFor).BelowMinimumWage);
    }

    #endregion

    #region The month's balance

    [Fact]
    public void DecembersEmp201FiguresMatchTheDesign()
    {
        ZaEtiBalance balance = ZaEti.Balance(SampleYear(), new DateTime(2026, 12, 1), EditionFor);

        Assert.Equal(0.00m, balance.BroughtForward);
        Assert.Equal(2_085.00m, balance.Calculated);
        Assert.Equal(2_085.00m, balance.Utilised);
        Assert.Equal(0.00m, balance.CarriedForward);
    }

    [Fact]
    public void TheDecemberLinesUtiliseTheMonthsEtiLessThe915TakenBack()
    {
        Assert.Equal(2_085.00m, ZaEti.UtilisedOnLines(SampleYear(), new DateTime(2026, 12, 1)));
    }

    private static CompanyData PayeShortOfEti()
    {
        CompanyData data = ZaSampleStaff.Company();
        AddRun(data, new DateTime(2026, 7, 24),
            Line(Find(data, "Sipho"), 5_400m, 173.33m, Paye(450m), Eti(-900m)),
            Line(Find(data, "Lerato"), 5_120m, 160m, Paye(450m)));
        return data;
    }

    [Fact]
    public void EtiAbovePayeIsCarriedForward()
    {
        ZaEtiBalance july = ZaEti.Balance(PayeShortOfEti(), new DateTime(2026, 7, 1), EditionFor);

        Assert.Equal(0.00m, july.BroughtForward);
        Assert.Equal(3_000.00m, july.Calculated);
        Assert.Equal(900.00m, july.Utilised);
        Assert.Equal(2_100.00m, july.CarriedForward);
    }

    [Fact]
    public void TheNextMonthBringsTheCarriedForwardAmount()
    {
        ZaEtiBalance august = ZaEti.Balance(PayeShortOfEti(), new DateTime(2026, 8, 1), EditionFor);

        Assert.Equal(2_100.00m, august.BroughtForward);
        Assert.Equal(2_100.00m, august.CarriedForward);
    }

    [Fact]
    public void SeptemberStartsANewPeriodWithNothingBroughtForward()
    {
        Assert.Equal(0.00m, ZaEti.Balance(PayeShortOfEti(), new DateTime(2026, 9, 1), EditionFor).BroughtForward);
    }

    [Fact]
    public void ASubmittedMonthKeepsWhatItsEmp201Declared()
    {
        CompanyData data = PayeShortOfEti();
        data.ZaPayrollFilings = new ZaPayrollFilingRecords();
        data.ZaPayrollFilings.EtiMonths.Add(new ZaEtiMonth
        {
            Month = new DateTime(2026, 7, 1), BroughtForward = 0m, Calculated = 1_900m, Utilised = 900m, CarriedForward = 1_000m,
        });

        ZaEtiBalance july = ZaEti.Balance(data, new DateTime(2026, 7, 1), EditionFor);
        ZaEtiBalance august = ZaEti.Balance(data, new DateTime(2026, 8, 1), EditionFor);

        Assert.Equal(1_900.00m, july.Calculated);
        Assert.Equal(1_000.00m, july.CarriedForward);
        Assert.Equal(1_000.00m, august.BroughtForward);
    }

    [Fact]
    public void AVoidedRunsEtiIsCancelledByItsReversal()
    {
        CompanyData data = PayeShortOfEti();
        PayRun original = data.PayRuns[0];
        original.Status = PayRunStatus.Void;
        AddRun(data, original.PayDate, Line(Find(data, "Sipho"), -5_400m, -173.33m, Paye(-450m), Eti(900m))).VoidsPayRunId = original.Id;

        Assert.Equal(0.00m, ZaEti.UtilisedOnLines(data, new DateTime(2026, 7, 1)));
    }

    #endregion
}
