using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Benefits in kind as notional pay (design 4.8, research 8): the company car (T17, T18 and Revenue's examples), medical insurance, vans, loans, other benefits, small benefits, the 1,905 test and tax not repaid.</summary>
public class IeBenefitsTests
{
    private static readonly IePayDays Thursdays = new() { Frequency = PayFrequency.Weekly, On = true, Weekday = DayOfWeek.Thursday };

    private static IeCompanyCar AoifesCar() => new()
    {
        Fuel = IeCarFuel.BatteryElectric,
        Co2GramsPerKm = 0,
        OriginalMarketValue = 42_000m,
        AvailableFrom = new DateTime(2027, 1, 1),
        BusinessKm = IeBusinessKm.UpTo26000,
    };

    private static Employee Aoife()
    {
        Employee aoife = IePayStaff.Aoife();
        aoife.Ie!.CompanyCar = AoifesCar();
        return aoife;
    }

    private static IeBenefitsResult Monthly(Employee employee, int month = 1, IePayrollRateTable? rates = null, IReadOnlyList<IePayLine>? earlier = null) =>
        IeBenefits.Calculate(new IeBenefitInput(employee, IeTaxTestRpns.Monthly(month), rates ?? IeTestRates.Edition2027()) { EarlierThisYear = earlier ?? [] });

    private static IeBenefitsResult Weekly(Employee employee, int week, IReadOnlyList<IePayLine>? earlier = null, decimal owedLastYear = 0m) =>
        IeBenefits.Calculate(new IeBenefitInput(employee, IeTaxTestRpns.Weekly(week), IeTestRates.Edition2027())
        {
            EarlierThisYear = earlier ?? [],
            OwedAtLastYearEnd = owedLastYear,
        });

    /// <summary>A 2026 table: the 10,000 category reduction and the 20,000 electric car reduction, for Revenue's 2025 and 2026 examples.</summary>
    private static IeCarRates Rates2026()
    {
        IeCarRates car = IeTestRates.Edition2027().Benefits.Car;
        car.CategoryReduction = 10_000m;
        car.ElectricReduction = 20_000m;
        return car;
    }

    private static (DateTime From, DateTime To) WholeYear(int year = 2027) => (new DateTime(year, 1, 1), new DateTime(year, 12, 31));

    [Fact]
    public void Aoife_ElectricCar_Is4050AYearAnd337_50AMonth()
    {
        IeBenefitsResult result = Monthly(Aoife());

        IeCarValue car = Assert.IsType<IeCarValue>(result.Car);
        Assert.Equal(("A1", 15m), (car.Category, car.Percent));
        Assert.Equal((42_000m, 5_000m, 10_000m, 27_000m), (car.OriginalMarketValue, car.CategoryReduction, car.ElectricReduction, car.ReducedValue));
        Assert.Equal((4_050.00m, 365, 365, 4_050.00m), (car.FullYear, car.DaysAvailable, car.DaysInYear, car.Yearly));

        IeBenefitLine line = Assert.Single(result.Lines);
        Assert.Equal((IeBenefitKind.CompanyCar, IeBenefits.CompanyCar, 337.50m), (line.Kind, line.Name, line.Amount));
        Assert.Equal(337.50m, result.NotionalPay);
        Assert.True(result.Taxable);

        IeNote note = Assert.Single(result.Notes);
        Assert.Equal((IeNoteKind.CompanyCarNotionalPay, "EMP-AOIFE", false, 337.50m), (note.Kind, note.EmployeeId, note.Blocks, note.Amount));
    }

    [Fact]
    public void Aoife_GrossIs5337_50AndCashPay5000()
    {
        Employee aoife = Aoife();
        IeBenefitsResult benefits = Monthly(aoife);

        IePayFigures pay = IePay.Work(IePayStaff.Monthly(aoife)).WithBenefits(benefits.Lines);

        Assert.Equal((5_000.00m, 337.50m, 5_337.50m), (pay.CashPay, pay.NotionalPay, pay.GrossPay));
        Assert.Equal((5_337.50m, 5_337.50m, 5_337.50m), (pay.PayForIncomeTax, pay.PayForUsc, pay.PayForPrsi));
    }

    [Fact]
    public void T17_CategoryC_2026_Is6000AYear_115_38AWeek_500AMonth()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.Petrol, Co2GramsPerKm = 105, OriginalMarketValue = 30_000m, BusinessKm = IeBusinessKm.UpTo26000 };

        IeCarValue value = IeBenefits.CarValue(car, WholeYear(), 2027, Rates2026());

        Assert.Equal(("C", 30m, 6_000.00m), (value.Category, value.Percent, value.Yearly));
        IePayPeriod thursdayWeek = IePeriods.For(PayFrequency.Weekly, new DateTime(2027, 3, 4), Thursdays, IeTaxTestRpns.LongServing);
        Assert.Equal(52, thursdayWeek.PeriodsInYear);
        Assert.Equal(115.38m, IeBenefits.PeriodShare(value.Yearly, WholeYear(), thursdayWeek));
        Assert.Equal(500.00m, IeBenefits.PeriodShare(value.Yearly, WholeYear(), IeTaxTestRpns.Monthly(3)));
    }

    [Fact]
    public void T18_2027_CategoryC_LessWhatTheEmployeePays_Is6200()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.Diesel, Co2GramsPerKm = 120, OriginalMarketValue = 29_000m, BusinessKm = IeBusinessKm.UpTo26000, EmployeePaysYearly = 1_000m };

        IeCarValue value = IeBenefits.CarValue(car, WholeYear(), 2027, IeTestRates.Edition2027().Benefits.Car);

        Assert.Equal((24_000m, 7_200.00m, 6_200.00m), (value.ReducedValue, value.FullYear, value.Yearly));
    }

    [Fact]
    public void RevenueExample6_ElectricCar2026_Is3150()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.BatteryElectric, Co2GramsPerKm = 0, OriginalMarketValue = 55_000m, BusinessKm = IeBusinessKm.UpTo26000, EmployeePaysYearly = 600m };

        IeCarValue value = IeBenefits.CarValue(car, WholeYear(), 2027, Rates2026());

        Assert.Equal((25_000m, 3_750.00m, 3_150.00m), (value.ReducedValue, value.FullYear, value.Yearly));
    }

    [Fact]
    public void RevenueExample5_CategoryE_GetsNoReduction()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.Petrol, Co2GramsPerKm = 195, OriginalMarketValue = 50_000m, BusinessKm = IeBusinessKm.UpTo26000 };

        IeCarValue value = IeBenefits.CarValue(car, WholeYear(), 2027, Rates2026());

        Assert.Equal(("E", 0m, 18_750.00m), (value.Category, value.CategoryReduction, value.Yearly));
        Assert.Equal(1_562.50m, IeBenefits.PeriodShare(value.Yearly, WholeYear(), IeTaxTestRpns.Monthly(6)));
    }

    [Fact]
    public void LowBusinessKilometres_TakesOff20Percent_4200AYear()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.Hybrid, Co2Category = IeCo2Category.B, OriginalMarketValue = 30_000m, BusinessKm = IeBusinessKm.UpTo26000, LowKmRelief = true };

        IeCarValue value = IeBenefits.CarValue(car, WholeYear(), 2027, Rates2026());

        Assert.Equal((5_250.00m, 1_050.00m, 4_200.00m), (value.FullYear, value.LowKmRelief, value.Yearly));
        Assert.Equal(350.00m, IeBenefits.PeriodShare(value.Yearly, WholeYear(), IeTaxTestRpns.Monthly(4)));
    }

    [Fact]
    public void LowBusinessKilometres_NeedsTheFirstBand()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.Petrol, Co2Category = IeCo2Category.B, OriginalMarketValue = 30_000m, BusinessKm = IeBusinessKm.From26001To39000, LowKmRelief = true };

        IeCarValue value = IeBenefits.CarValue(car, WholeYear(), 2027, Rates2026());

        Assert.Equal((0m, 4_200.00m), (value.LowKmRelief, value.Yearly));
    }

    [Fact]
    public void PartYear_153Days_IsProRataLessWhatWasPaid()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.Petrol, Co2Category = IeCo2Category.C, OriginalMarketValue = 28_000m, BusinessKm = IeBusinessKm.From26001To39000, EmployeePaysYearly = 750m };

        IeCarValue value = IeBenefits.CarValue(car, (new DateTime(2027, 8, 1), new DateTime(2027, 12, 31)), 2027, Rates2026());

        Assert.Equal(153, value.DaysAvailable);
        // Revenue's example prints whole euros: 1,810 less 750 is 1,060.
        Assert.Equal(1_060m, Math.Truncate(value.Yearly));
        Assert.Equal(1_060.85m, value.Yearly);
    }

    [Fact]
    public void CarFromJuly_IsSpreadOverTheSixMonthsItIsAvailable()
    {
        Employee aoife = Aoife();
        aoife.Ie!.CompanyCar!.AvailableFrom = new DateTime(2027, 7, 1);

        Assert.Empty(Monthly(aoife, 1).Lines);
        IeBenefitsResult july = Monthly(aoife, 7);

        Assert.Equal((184, 2_041.64m), (july.Car!.DaysAvailable, july.Car.Yearly));
        Assert.Equal(340.27m, Assert.Single(july.Lines).Amount);
    }

    [Fact]
    public void CarAfterTheLastDay_IsNotCharged()
    {
        Employee tomas = IePayStaff.Tomas();
        tomas.Ie!.CompanyCar = AoifesCar();

        Assert.NotEmpty(Weekly(tomas, 5).Lines);
        Assert.Empty(Weekly(tomas, 6).Lines);
    }

    [Fact]
    public void CarCategory_DefaultsToA1ForAnElectricCarAndEOtherwise()
    {
        IeCarRates rates = IeTestRates.Edition2027().Benefits.Car;

        Assert.Equal("A1", IeBenefits.CarValue(new IeCompanyCar { Fuel = IeCarFuel.BatteryElectric, OriginalMarketValue = 20_000m }, WholeYear(), 2027, rates).Category);
        Assert.Equal("E", IeBenefits.CarValue(new IeCompanyCar { Fuel = IeCarFuel.Diesel, OriginalMarketValue = 20_000m }, WholeYear(), 2027, rates).Category);
    }

    [Fact]
    public void ElectricCar_WhoseReductionsCoverItsValue_HasNoBenefit()
    {
        var car = new IeCompanyCar { Fuel = IeCarFuel.BatteryElectric, Co2GramsPerKm = 0, OriginalMarketValue = 14_000m };

        IeCarValue value = IeBenefits.CarValue(car, WholeYear(), 2027, IeTestRates.Edition2027().Benefits.Car);

        Assert.Equal((0m, 0m), (value.ReducedValue, value.Yearly));
    }

    [Fact]
    public void MedicalInsurance_IsSpreadOverThePolicyYear_AndReportedAsGrossMedicalInsurance()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.MedicalInsurance = new IeMedicalInsurance { YearlyPremium = 1_200m };

        IeBenefitsResult result = Monthly(cian);

        IeBenefitLine line = Assert.Single(result.Lines);
        Assert.Equal((IeBenefitKind.MedicalInsurance, 100.00m), (line.Kind, line.Amount));
        Assert.Equal(100.00m, result.GrossMedicalInsurance);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void MedicalInsurance_Weekly_IsSpreadOverThe53FridaysOf2027()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.MedicalInsurance = new IeMedicalInsurance { YearlyPremium = 1_200m, PolicyStart = new DateTime(2027, 1, 1) };

        Assert.Equal(22.64m, Assert.Single(Weekly(siobhan, 5).Lines).Amount);
    }

    [Fact]
    public void MedicalInsurance_StartsWithThePolicy()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.MedicalInsurance = new IeMedicalInsurance { YearlyPremium = 1_200m, PolicyStart = new DateTime(2027, 3, 1) };

        Assert.Empty(Monthly(cian, 2).Lines);
        Assert.Equal(100.00m, Assert.Single(Monthly(cian, 3).Lines).Amount);
        Assert.Equal(100.00m, Assert.Single(Monthly(cian, 12).Lines).Amount);
    }

    [Fact]
    public void Van_IsSpreadOverTheYear()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.OtherBenefits = [new IeOtherBenefit { Kind = IeOtherBenefitKind.Van, YearlyValue = 5_000m, SpreadOverYear = true }];

        IeBenefitLine line = Assert.Single(Monthly(cian).Lines);
        Assert.Equal((IeBenefitKind.Van, IeBenefits.Van, 416.67m), (line.Kind, line.Name, line.Amount));
    }

    [Fact]
    public void OtherBenefit_NotSpread_IsChargedInThePeriodGiven()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.OtherBenefits = [new IeOtherBenefit { Kind = IeOtherBenefitKind.Other, Description = "Gym membership", YearlyValue = 600m, From = new DateTime(2027, 3, 15) }];

        Assert.Empty(Monthly(cian, 2).Lines);
        IeBenefitLine march = Assert.Single(Monthly(cian, 3).Lines);
        Assert.Equal((IeBenefitKind.Other, "Gym membership", 600m), (march.Kind, march.Name, march.Amount));
        Assert.Empty(Monthly(cian, 4).Lines);
    }

    [Fact]
    public void OtherBenefit_NotSpread_Weekly_IsChargedInTheWeekHoldingItsDate()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.OtherBenefits = [new IeOtherBenefit { Kind = IeOtherBenefitKind.Other, YearlyValue = 600m, From = new DateTime(2027, 3, 15) }];

        Assert.Empty(Weekly(siobhan, 11).Lines);
        IeBenefitLine line = Assert.Single(Weekly(siobhan, 12).Lines);
        Assert.Equal((IeBenefits.OtherBenefit, 600m), (line.Name, line.Amount));
        Assert.Empty(Weekly(siobhan, 13).Lines);
    }

    [Fact]
    public void PreferentialLoans_AreInterestAtTheSpecifiedRateLessInterestPaid()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.OtherBenefits =
        [
            new IeOtherBenefit { Kind = IeOtherBenefitKind.PreferentialLoan, LoanKind = IeLoanKind.QualifyingHomeLoan, LoanBalance = 20_000m, SpreadOverYear = true },
            new IeOtherBenefit { Kind = IeOtherBenefitKind.PreferentialLoan, LoanKind = IeLoanKind.Other, LoanBalance = 40_000m, InterestPaid = 2_000m, SpreadOverYear = true },
        ];

        IeBenefitsResult result = Monthly(cian);

        Assert.Equal([66.67m, 283.33m], result.Lines.Select(l => l.Amount));
        Assert.All(result.Lines, l => Assert.Equal((IeBenefitKind.PreferentialLoan, IeBenefits.PreferentialLoan), (l.Kind, l.Name)));
    }

    [Fact]
    public void SmallBenefits_FiveWorth1500AreTaxFree_TheSixthIsTaxedInTheNextPay()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.SmallBenefits =
        [
            .. Enumerable.Range(4, 5).Select(d => new IeSmallBenefit { Date = new DateTime(2027, 1, d), Description = "Voucher", Amount = 300m }),
            new IeSmallBenefit { Date = new DateTime(2027, 1, 20), Description = "Hamper", Amount = 100m },
        ];

        IeBenefitsResult result = Weekly(siobhan, 5);

        Assert.Equal(
            [IeSmallBenefitReason.TaxFree, IeSmallBenefitReason.TaxFree, IeSmallBenefitReason.TaxFree, IeSmallBenefitReason.TaxFree, IeSmallBenefitReason.TaxFree, IeSmallBenefitReason.AfterFifth],
            result.SmallBenefits.Select(c => c.Reason));
        IeBenefitLine line = Assert.Single(result.Lines);
        Assert.Equal((IeBenefitKind.SmallBenefit, "Hamper", 100m), (line.Kind, line.Name, line.Amount));
        IeNote note = Assert.Single(result.Notes);
        Assert.Equal((IeNoteKind.SmallBenefitTaxed, 100m, new DateTime(2027, 1, 20)), (note.Kind, note.Amount, note.Date));
        Assert.Equal(IeBenefits.SmallBenefitAfterFifthSentence, IeBenefits.SmallBenefitSentence(note));
    }

    [Fact]
    public void SmallBenefits_AlreadyCharged_AreNotChargedAgain()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.SmallBenefits = [new IeSmallBenefit { Date = new DateTime(2027, 1, 4), Amount = 1_600m }];
        IePayLine week1 = new() { Benefits = [new IeBenefitLine { Kind = IeBenefitKind.SmallBenefit, Name = IeBenefits.SmallBenefit, Amount = 1_600m }] };

        Assert.Equal(1_600m, Assert.Single(Weekly(siobhan, 1).Lines.Concat(Weekly(siobhan, 2).Lines)).Amount);
        Assert.Empty(Weekly(siobhan, 2, [week1]).Lines);
        Assert.Single(Weekly(siobhan, 3, [week1, week1.Negated()]).Lines);
    }

    [Fact]
    public void SmallBenefit_Over1500OnItsOwn_IsTaxedInFull()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.SmallBenefits = [new IeSmallBenefit { Date = new DateTime(2027, 1, 18), Description = "Weekend away", Amount = 1_600m }];

        IeBenefitsResult result = Weekly(siobhan, 5);

        Assert.Equal(IeSmallBenefitReason.OverLimit, Assert.Single(result.SmallBenefits).Reason);
        Assert.Equal(1_600m, Assert.Single(result.Lines).Amount);
        Assert.Equal(IeBenefits.SmallBenefitOverLimitSentence, IeBenefits.SmallBenefitSentence(Assert.Single(result.Notes)));
    }

    [Fact]
    public void SmallBenefit_ThatTakesTheTotalOver1500_IsTaxed_ALaterSmallerOneIsNot()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.SmallBenefits =
        [
            new IeSmallBenefit { Date = new DateTime(2027, 1, 4), Amount = 1_000m },
            new IeSmallBenefit { Date = new DateTime(2027, 1, 5), Amount = 600m },
            new IeSmallBenefit { Date = new DateTime(2027, 1, 6), Amount = 400m },
        ];

        IeBenefitsResult result = Weekly(siobhan, 5);

        Assert.Equal([IeSmallBenefitReason.TaxFree, IeSmallBenefitReason.TakesTotalOver, IeSmallBenefitReason.TaxFree], result.SmallBenefits.Select(c => c.Reason));
        IeBenefitLine line = Assert.Single(result.Lines);
        Assert.Equal((IeBenefits.SmallBenefit, 600m), (line.Name, line.Amount));
    }

    [Fact]
    public void Cash_NeverQualifies_AndUsesNoneOfTheFive()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.SmallBenefits =
        [
            new IeSmallBenefit { Date = new DateTime(2027, 1, 4), Description = "Christmas cash", Amount = 50m, IsCash = true },
            .. Enumerable.Range(5, 5).Select(d => new IeSmallBenefit { Date = new DateTime(2027, 1, d), Amount = 300m }),
        ];

        IeBenefitsResult result = Weekly(siobhan, 5);

        Assert.Equal(IeSmallBenefitReason.Cash, result.SmallBenefits[0].Reason);
        Assert.Equal(5, result.SmallBenefits.Count(c => c.IsTaxFree));
        Assert.Equal(50m, Assert.Single(result.Lines).Amount);
        Assert.Equal(IeBenefits.SmallBenefitCashSentence, IeBenefits.SmallBenefitSentence(Assert.Single(result.Notes)));
    }

    [Fact]
    public void SmallBenefit_GivenAfterThePayDay_WaitsForTheNextPay()
    {
        Employee siobhan = IePayStaff.Siobhan();
        siobhan.Ie!.SmallBenefits = [new IeSmallBenefit { Date = new DateTime(2027, 2, 2), Amount = 1_600m }];

        Assert.Empty(Weekly(siobhan, 5).Lines);
        Assert.Single(Weekly(siobhan, 6).Lines);
    }

    [Fact]
    public void Benefits_AreTaxableFrom1905AYear_AndAlwaysForADirector()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.MedicalInsurance = new IeMedicalInsurance { YearlyPremium = 600m };
        IePayrollRateTable rates = IeTestRates.Edition2027();
        IeBenefitsResult Run(decimal yearlyPay) =>
            IeBenefits.Calculate(new IeBenefitInput(cian, IeTaxTestRpns.Monthly(1), rates) { YearlyPay = yearlyPay });

        IeBenefitsResult under = Run(1_304.99m);
        Assert.False(under.Taxable);
        Assert.Empty(under.Lines);
        Assert.True(Run(1_305m).Taxable);

        cian.Ie.Director = IeDirector.NonProprietary;
        Assert.Equal(50.00m, Assert.Single(Run(0m).Lines).Amount);
    }

    [Fact]
    public void ExpectedYearlyPay_IsWhatWasPaidAndThisPayForEachPeriodLeft()
    {
        Assert.Equal(1_400m + 100m * 12, IeBenefits.ExpectedYearlyPay(1_400m, 100m, 12));
    }

    [Fact]
    public void OwedAt31December_IsABenefitInThePayPeriodHolding28February()
    {
        Employee siobhan = IePayStaff.Siobhan();

        Assert.Empty(Weekly(siobhan, 9, owedLastYear: 120m).Lines);
        IeBenefitsResult march5 = Weekly(siobhan, 10, owedLastYear: 120m);

        IeBenefitLine line = Assert.Single(march5.Lines);
        Assert.Equal((IeBenefitKind.UnrecoveredDeductions, IeBenefits.UnrecoveredTax, 120m), (line.Kind, line.Name, line.Amount));
        IeNote note = Assert.Single(march5.Notes);
        Assert.Equal((IeNoteKind.OwedBecomesBenefit, 120m, new DateTime(2026, 12, 31)), (note.Kind, note.Amount, note.Date));

        IePayLine charged = new() { Benefits = [line] };
        Assert.Empty(Weekly(siobhan, 11, [charged], owedLastYear: 120m).Lines);
    }

    [Fact]
    public void OwedAt31December_Monthly_IsChargedOnTheFebruaryPay()
    {
        IeBenefitsResult february = IeBenefits.Calculate(new IeBenefitInput(IePayStaff.Cian(), IeTaxTestRpns.Monthly(2), IeTestRates.Edition2027()) { OwedAtLastYearEnd = 75m });
        IeBenefitsResult january = IeBenefits.Calculate(new IeBenefitInput(IePayStaff.Cian(), IeTaxTestRpns.Monthly(1), IeTestRates.Edition2027()) { OwedAtLastYearEnd = 75m });

        Assert.Equal(75m, Assert.Single(february.Lines).Amount);
        Assert.Empty(january.Lines);
    }

    [Fact]
    public void NoBenefits_GiveNothing()
    {
        IeBenefitsResult result = Monthly(IePayStaff.Cian());

        Assert.Empty(result.Lines);
        Assert.Empty(result.Notes);
        Assert.Null(result.Car);
        Assert.Equal(0m, result.NotionalPay);
    }
}
