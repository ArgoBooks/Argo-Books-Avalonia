using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>Each month's TDS for the sample company's staff, projected over the rest of 2026-27.</summary>
public class IndiaSalaryTdsTests
{
    private static readonly DateTime December = new(2026, 12, 31);

    private static List<PayRunLine> PaidEachMonthBefore(Employee employee, DateTime payDate, decimal gross, decimal tds, decimal pf = 0m, Func<DateTime, decimal>? pt = null) =>
        IndiaTaxTestData.MonthsBefore(payDate).Select(month => IndiaTaxTestData.Paid(employee, gross, tds, pf, pt?.Invoke(month) ?? 0m)).ToList();

    private static IReadOnlyList<IndiaStatutoryLine> Tds(IndiaPayInput input, IReadOnlyList<IndiaStatutoryLine>? otherStatutory = null) =>
        IndiaSalaryTds.Calculate(input, IndiaWages.For(input), otherStatutory ?? []);

    private static IndiaTaxWorking WorkDecember(Employee employee, List<PayRunLine> earlier, decimal bonus = 0m)
    {
        IndiaPayInput input = IndiaTaxTestData.Input(employee, December, earlier, bonus);
        Tds(input);
        return input.Line.India!.IncomeTax!;
    }

    [Fact]
    public void PriyasDecemberTdsIsTheDesigns8125()
    {
        Employee priya = IndiaTaxTestData.Priya();
        IndiaPayInput input = IndiaTaxTestData.Input(priya, December, PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m));

        IndiaStatutoryLine tds = Assert.Single(Tds(input));

        Assert.Equal(IndiaStatutoryCodes.Tds, tds.Code);
        Assert.Equal(IndiaStatutoryCodes.IncomeTax, tds.AgencyId);
        Assert.Equal(IndiaStatutoryCodes.IncomeTax, IndiaStatutoryCodes.AgencyFor(tds.Code));
        Assert.Equal("Income tax (TDS)", tds.Name);
        Assert.Equal(8_125m, tds.Employee);
        Assert.Equal(0m, tds.Employer);
        Assert.Equal(1_25_000m, tds.Wages);
    }

    [Fact]
    public void TheEngineAddsTheTdsLineToTheMonth()
    {
        Employee priya = IndiaTaxTestData.Priya();
        IndiaPayInput input = IndiaTaxTestData.Input(priya, December, PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m));

        IndiaPayResult result = new IndiaPayrollEngine().Calculate(input);

        Assert.Equal(8_125m, Assert.Single(result.Statutory, s => s.Code == IndiaStatutoryCodes.Tds).Employee);
        Assert.Equal(97_500m, input.Line.India!.IncomeTax!.TaxForYear);
    }

    [Fact]
    public void PriyasDecemberWorkingIsKeptOnTheLineForHerPayslip()
    {
        Employee priya = IndiaTaxTestData.Priya();
        IndiaTaxWorking working = WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m));

        Assert.Equal("2026-27", working.TaxYear);
        Assert.Equal(IndiaTaxRegime.New, working.Regime);
        Assert.Equal(15_00_000m, working.Salary);
        Assert.Equal(97_500m, working.TaxForYear);
        Assert.Equal(65_000m, working.TakenBefore);
        Assert.Equal(73_125m, working.TakenSoFar);
        Assert.Equal(3, working.MonthsAfter);
        Assert.Equal(8_125m, working.EachMonthAfter);
        Assert.False(working.NoPan);
        Assert.Empty(working.Unchecked);
    }

    [Fact]
    public void AprilSpreadsTheYearsTaxOverTwelveMonths()
    {
        var april = new DateTime(2026, 4, 30);
        IndiaPayInput input = IndiaTaxTestData.Input(IndiaTaxTestData.Priya(), april, []);

        Assert.Equal(8_125m, Assert.Single(Tds(input)).Employee);
        Assert.Equal(11, input.Line.India!.IncomeTax!.MonthsAfter);
    }

    [Theory]
    [InlineData(52_000)]
    [InlineData(19_500)]
    [InlineData(14_000)]
    public void TheRestOfTheStaffOweNoTaxUnderTheRebate(int monthly)
    {
        Employee employee = IndiaTaxTestData.Priya();
        employee.PayRate = monthly * 12m;
        IndiaPayInput input = IndiaTaxTestData.Input(employee, December, PaidEachMonthBefore(employee, December, monthly, 0m));

        Assert.Empty(Tds(input));
        Assert.Equal(0m, input.Line.India!.IncomeTax!.TaxForYear);
    }

    [Fact]
    public void ABonusIsTaxedInFullInTheMonthItIsPaid()
    {
        Employee priya = IndiaTaxTestData.Priya();
        IndiaTaxWorking working = WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m), bonus: 1_00_000m);

        // ₹16,00,000 for the year is ₹1,13,100 of tax: ₹15,600 more than without the bonus, all of it taken in December.
        Assert.Equal(1_13_100m, working.TaxForYear);
        Assert.Equal(8_125m + 15_600m, working.ThisMonth);
        Assert.Equal(8_125m, working.EachMonthAfter);
    }

    [Fact]
    public void WithoutAPanTwentyPercentOfPayIsTaken()
    {
        Employee priya = IndiaTaxTestData.Priya(pan: "");
        IndiaTaxWorking working = WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 25_000m));

        Assert.True(working.NoPan);
        Assert.Equal(25_000m, working.ThisMonth);
        Assert.Equal(25_000m, working.EachMonthAfter);
        Assert.Contains("noPanRate", working.Unchecked);
    }

    [Fact]
    public void AnInvalidPanCountsAsNone()
    {
        Employee priya = IndiaTaxTestData.Priya(pan: "BQKPK7723");

        Assert.True(WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m)).NoPan);
    }

    [Fact]
    public void WithoutAPanNothingIsTakenWhenThereIsNoTaxToTake()
    {
        Employee meena = IndiaTaxTestData.Priya(pan: "");
        meena.PayRate = 14_000m * 12;
        IndiaPayInput input = IndiaTaxTestData.Input(meena, December, PaidEachMonthBefore(meena, December, 14_000m, 0m));

        Assert.Empty(Tds(input));
        Assert.False(input.Line.India!.IncomeTax!.NoPan);
    }

    [Fact]
    public void EarlierEmployersSalaryAndTdsCountTowardsTheYear()
    {
        Employee joiner = IndiaTaxTestData.Priya();
        joiner.StartDate = new DateTime(2026, 10, 1);
        joiner.PayRate = 1_50_000m * 12;
        joiner.India!.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            EarlierEmployers = new IndiaEarlierEmployers { Salary = 6_00_000m, Tds = 30_000m },
        });
        var october = new DateTime(2026, 10, 31);
        IndiaPayInput input = IndiaTaxTestData.Input(joiner, october, []);

        // ₹6,00,000 earlier plus six months at ₹1,50,000 is ₹15,00,000 for the year, ₹97,500 of tax, ₹30,000 of it already taken.
        Assert.Equal(11_250m, Assert.Single(Tds(input)).Employee);
        Assert.Equal(30_000m, input.Line.India!.IncomeTax!.TakenBefore);
    }

    [Fact]
    public void PayBeforeArgoBooksCountsTowardsTheYear()
    {
        Employee priya = IndiaTaxTestData.Priya();
        var details = new IndiaTaxYearDetails { TaxYear = "2026-27" };
        for (int month = 4; month <= 9; month++)
            details.PaidBeforeArgo.Add(new IndiaEarlierMonth { Month = new DateTime(2026, month, 1), Gross = 1_25_000m, Tds = 8_125m });
        priya.India!.TaxYears.Add(details);
        IndiaPayInput input = IndiaTaxTestData.Input(priya, new DateTime(2026, 10, 31), []);

        Assert.Equal(8_125m, Assert.Single(Tds(input)).Employee);
        Assert.Equal(48_750m, input.Line.India!.IncomeTax!.TakenBefore);
    }

    [Fact]
    public void AnotherTaxYearsDetailsAreLeftOut()
    {
        Employee priya = IndiaTaxTestData.Priya();
        priya.India!.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2025-26",
            EarlierEmployers = new IndiaEarlierEmployers { Salary = 6_00_000m, Tds = 30_000m },
        });

        Assert.Equal(65_000m, WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m)).TakenBefore);
    }

    [Fact]
    public void MarchTakesWhateverTheOldRegimeYearStillOwes()
    {
        Employee priya = IndiaTaxTestData.Priya(IndiaTaxRegime.Old);
        priya.India!.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            Declarations = new IndiaTaxDeclarations
            {
                Savings = new IndiaTaxDeclaration { Amount = 50_000m, ProofReceived = true },
                HealthInsurance = new IndiaTaxDeclaration { Amount = 25_000m, ProofReceived = true },
            },
        });
        var march = new DateTime(2027, 3, 31);
        List<PayRunLine> earlier = PaidEachMonthBefore(priya, march, 1_25_000m, 18_000m, pf: 3_000m, pt: m => m.Month == 2 ? 300m : 200m);
        IndiaPayInput input = IndiaTaxTestData.Input(priya, march, earlier);
        List<IndiaStatutoryLine> marchStatutory =
        [
            new() { Code = IndiaStatutoryCodes.ProvidentFund, Employee = 3_000m },
            new() { Code = IndiaStatutoryCodes.ProfessionalTax("MH"), Employee = 200m },
        ];

        IndiaStatutoryLine tds = Assert.Single(Tds(input, marchStatutory));

        Assert.Equal(2_21_990m, input.Line.India!.IncomeTax!.TaxForYear);
        Assert.Equal(2_21_990m - 11 * 18_000m, tds.Employee);
        Assert.Equal(0, input.Line.India.IncomeTax.MonthsAfter);
    }

    [Theory]
    [InlineData("BR", 4)]
    [InlineData("BR", 9)]
    [InlineData("ML", 4)]
    [InlineData("ML", 12)]
    public void TheOldRegimeCountsTheYearsProfessionalTaxOnceWhereEachMonthDependsOnTheLast(string state, int month)
    {
        Employee priya = IndiaTaxTestData.Priya(IndiaTaxRegime.Old);
        priya.Province = state;
        var engine = new IndiaPayrollEngine();
        var earlier = new List<PayRunLine>();
        for (var start = new DateTime(2026, 4, 1); ; start = start.AddMonths(1))
        {
            IndiaPayInput input = IndiaTaxTestData.Input(priya, start.AddMonths(1).AddDays(-1), [.. earlier]);
            IndiaPayResult result = engine.Calculate(input);
            if (start.Month == month)
            {
                Assert.Equal(2_500m, input.Line.India!.IncomeTax!.ProfessionalTax);
                return;
            }

            input.Line.GrossPay = result.GrossPay;
            input.Line.India!.WageMonth = start;
            input.Line.India.Statutory = [.. result.Statutory];
            earlier.Add(input.Line);
        }
    }

    [Fact]
    public void FromJanuaryDeclarationsWithoutProofAreLeftOut()
    {
        Employee priya = IndiaTaxTestData.Priya(IndiaTaxRegime.Old);
        priya.India!.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            Declarations = new IndiaTaxDeclarations { Savings = new IndiaTaxDeclaration { Amount = 50_000m } },
        });

        IndiaTaxWorking december = WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 18_000m));
        var january = new DateTime(2027, 1, 31);
        IndiaPayInput input = IndiaTaxTestData.Input(priya, january, PaidEachMonthBefore(priya, january, 1_25_000m, 18_000m));
        Tds(input);

        Assert.Equal(0m, december.UnprovenIgnored);
        Assert.Equal(50_000m, input.Line.India!.IncomeTax!.UnprovenIgnored);
    }

    [Fact]
    public void SomeoneLeavingIsProjectedOnlyUpToTheirLastDay()
    {
        Employee priya = IndiaTaxTestData.Priya();
        priya.EndDate = new DateTime(2027, 1, 15);

        IndiaTaxWorking working = WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m));

        // January pays 15 of its 31 days: ₹60,484 on top of nine full months.
        Assert.Equal(1, working.MonthsAfter);
        Assert.Equal(11_85_484m, working.Salary);
    }

    [Fact]
    public void HouseRentAllowanceFromASalaryComponentLowersTheOldRegimeTaxWhenRentIsDeclared()
    {
        IndiaTaxWorking withHra = AprilOnSalary(IndiaTaxRegime.Old, ("basic", 62_500m), ("hra", 25_000m), ("special", 37_500m));
        IndiaTaxWorking withoutHra = AprilOnSalary(IndiaTaxRegime.Old, ("basic", 62_500m), ("special", 62_500m));

        // Pune exempts up to half of basic, so the exemption is the ₹3,00,000 of rent less a tenth of ₹7,50,000 basic, taxed at 30% plus cess.
        Assert.Equal(2_25_000m, withHra.HraExempt);
        Assert.Equal(0m, withoutHra.HraExempt);
        Assert.Equal(withoutHra.TaxableIncome - 2_25_000m, withHra.TaxableIncome);
        Assert.Equal(70_200m, withoutHra.TaxForYear - withHra.TaxForYear);
        Assert.Equal(5_850m, withoutHra.ThisMonth - withHra.ThisMonth);
    }

    [Fact]
    public void TheNewRegimeGivesNoHouseRentExemption()
    {
        IndiaTaxWorking working = AprilOnSalary(IndiaTaxRegime.New, ("basic", 62_500m), ("hra", 25_000m), ("special", 37_500m));

        Assert.Equal(0m, working.HraExempt);
        Assert.Equal(8_125m, working.ThisMonth);
    }

    [Fact]
    public void AComponentMarkedExemptIsLeftOffTaxableSalary()
    {
        var setup = new IndiaPayrollSetup();
        setup.Components.Add(new IndiaSalaryComponent { Id = "meal", Name = "Meal card", Taxable = IndiaTaxTreatment.Exempt });

        IndiaTaxWorking working = AprilOnSalary(IndiaTaxRegime.New, setup, ("basic", 62_500m), ("hra", 25_000m), ("special", 37_500m), ("meal", 2_200m));

        Assert.Equal(15_00_000m, working.Salary);
        Assert.Equal(8_125m, working.ThisMonth);
    }

    private static IndiaTaxWorking AprilOnSalary(IndiaTaxRegime regime, params (string Id, decimal Amount)[] parts) =>
        AprilOnSalary(regime, new IndiaPayrollSetup(), parts);

    /// <summary>Priya's April on a salary of the components given, with ₹25,000 of rent a month declared and proved.</summary>
    private static IndiaTaxWorking AprilOnSalary(IndiaTaxRegime regime, IndiaPayrollSetup setup, params (string Id, decimal Amount)[] parts)
    {
        Employee priya = IndiaTaxTestData.Priya(regime);
        priya.India!.Salaries.Add(IndiaSampleStaff.Salary(new DateTime(2026, 4, 1), parts));
        priya.India.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            Declarations = new IndiaTaxDeclarations { RentPerMonth = new IndiaTaxDeclaration { Amount = 25_000m, ProofReceived = true } },
        });
        IndiaPayInput input = IndiaTaxTestData.Input(priya, new DateTime(2026, 4, 30), []) with { Setup = setup };

        Tds(input);
        return input.Line.India!.IncomeTax!;
    }

    [Fact]
    public void TaxTakenTooEarlyIsNotGivenBackThroughPay()
    {
        Employee priya = IndiaTaxTestData.Priya();

        Assert.Equal(0m, WorkDecember(priya, PaidEachMonthBefore(priya, December, 1_25_000m, 20_000m)).ThisMonth);
    }

    [Fact]
    public void AVoidedRunAndItsReversalCancelOut()
    {
        Employee priya = IndiaTaxTestData.Priya();
        List<PayRunLine> earlier = PaidEachMonthBefore(priya, December, 1_25_000m, 8_125m);
        earlier.Add(IndiaTaxTestData.Paid(priya, 1_25_000m, 8_125m));
        earlier.Add(IndiaTaxTestData.Paid(priya, -1_25_000m, -8_125m));

        Assert.Equal(8_125m, WorkDecember(priya, earlier).ThisMonth);
    }

    [Fact]
    public void AnEmployeeWithoutIndianDetailsGetsNoTds()
    {
        Employee employee = IndiaTaxTestData.Priya();
        employee.India = null;

        Assert.Empty(Tds(IndiaTaxTestData.Input(employee, December, [])));
    }

    [Fact]
    public void AnEditionWithoutIncomeTaxFiguresIsRefused()
    {
        var rates = IndiaTaxTestData.Edition();
        rates.IncomeTax = new();

        Assert.Throws<IndiaPayrollNotSupportedException>(() =>
            Tds(IndiaTaxTestData.Input(IndiaTaxTestData.Priya(), December, [], rates: rates)));
    }

    [Fact]
    public void TheEmployeeWindowEstimateShowsTheYearAfterDecember()
    {
        Employee priya = IndiaTaxTestData.Priya();
        CompanyData data = WithRuns(priya, December, _ => (8_125m, 0m, 0m));

        IndiaTaxWorking working = IndiaSalaryTds.Estimate(data, priya, IndiaTaxTestData.Edition(), new DateTime(2027, 1, 15));

        Assert.Equal(97_500m, working.TaxForYear);
        Assert.Equal(73_125m, working.TakenSoFar);
        Assert.Equal(3, working.MonthsAfter);
        Assert.Equal(8_125m, working.EachMonthAfter);
    }

    [Fact]
    public void TheEstimateComparesTheOldRegimeOverAFullYear()
    {
        Employee priya = IndiaTaxTestData.Priya();
        priya.India!.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            Declarations = new IndiaTaxDeclarations
            {
                Savings = new IndiaTaxDeclaration { Amount = 50_000m, ProofReceived = true },
                HealthInsurance = new IndiaTaxDeclaration { Amount = 25_000m, ProofReceived = true },
            },
        });
        CompanyData data = WithRuns(priya, new DateTime(2027, 3, 31), month => (8_125m, 3_000m, month.Month == 2 ? 300m : 200m));

        IndiaTaxWorking old = IndiaSalaryTds.Estimate(data, priya, IndiaTaxTestData.Edition(), new DateTime(2027, 3, 31), IndiaTaxRegime.Old);

        Assert.Equal(IndiaTaxRegime.Old, old.Regime);
        Assert.Equal(2_21_990m, old.TaxForYear);
        Assert.Equal(0, old.MonthsAfter);
    }

    [Fact]
    public void DraftRunsAreLeftOutOfTheEstimate()
    {
        Employee priya = IndiaTaxTestData.Priya();
        CompanyData data = WithRuns(priya, December, _ => (8_125m, 0m, 0m));
        data.PayRuns[^1].Status = PayRunStatus.Draft;

        IndiaTaxWorking working = IndiaSalaryTds.Estimate(data, priya, IndiaTaxTestData.Edition(), new DateTime(2027, 1, 15));

        Assert.Equal(65_000m, working.TakenSoFar);
        Assert.Equal(4, working.MonthsAfter);
    }

    /// <summary>Recorded monthly runs from April through the month of the date given, each with the TDS, PF and Professional Tax the function gives.</summary>
    private static CompanyData WithRuns(Employee employee, DateTime through, Func<DateTime, (decimal Tds, decimal Pf, decimal Pt)> amounts)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Employees.Add(employee);
        int number = 0;
        foreach (DateTime payDate in IndiaTaxTestData.MonthsBefore(through).Append(through))
        {
            number++;
            (decimal tds, decimal pf, decimal pt) = amounts(payDate);
            data.PayRuns.Add(new PayRun
            {
                Id = $"PR-{number:D4}",
                PayDate = payDate,
                PeriodStart = new DateTime(payDate.Year, payDate.Month, 1),
                PeriodEnd = payDate,
                RateEditionId = "IN-2026-27",
                Status = PayRunStatus.Approved,
                Lines = [IndiaTaxTestData.Paid(employee, 1_25_000m, tds, pf, pt)],
            });
        }

        return data;
    }
}
