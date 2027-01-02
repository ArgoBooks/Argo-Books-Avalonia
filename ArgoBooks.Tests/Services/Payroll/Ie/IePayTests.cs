using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IePayStaff;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Period pay, part periods, hours, overtime, other pay and the four pay figures (design 4.1, 4.2, 4.11, 6.5, 8.2), with the sample company's gross pay (3.2, 3.3).</summary>
public class IePayTests
{
    [Fact]
    public void Siobhan_Week5_Is650()
    {
        IePayFigures pay = IePay.Work(Weekly(Siobhan()));

        IePayItemLine basic = Assert.Single(pay.Items);
        Assert.Equal((IePayItemKind.Salary, IePay.BasicPay, 650.00m), (basic.Kind, basic.Name, basic.Amount));
        Assert.Equal((650.00m, 650.00m, 650.00m, 650.00m, 650.00m), (pay.CashPay, pay.GrossPay, pay.PayForIncomeTax, pay.PayForUsc, pay.PayForPrsi));
        Assert.Equal((5m, 5m, 650.00m), (pay.WorkingDays, pay.DaysPaid, pay.PeriodSalary));
        Assert.Empty(pay.Notes);
    }

    [Fact]
    public void Darragh_24HoursAt15_50_Is372()
    {
        IePayFigures pay = IePay.Work(Weekly(Darragh(), new IePayLine { Hours = 24m }));

        IePayItemLine hours = Assert.Single(pay.Items);
        Assert.Equal((IePayItemKind.Hours, 372.00m), (hours.Kind, hours.Amount));
        Assert.Equal((372.00m, 15.50m), (pay.GrossPay, pay.HourlyRate));
        Assert.Equal(0m, pay.DaysPaid);
    }

    [Fact]
    public void Tomas_FinalPay_Is560AndThreeDaysLeaveAt112()
    {
        IePayFigures pay = IePay.Work(Weekly(Tomas(), new IePayLine { IsFinal = true }));

        Assert.Equal([(IePayItemKind.Salary, 560.00m), (IePayItemKind.UntakenLeave, 336.00m)], pay.Items.Select(i => (i.Kind, i.Amount)));
        Assert.Equal(IePay.UntakenLeave, pay.Items[1].Name);
        Assert.Equal((3m, 112.00m, 336.00m, 1), (pay.UntakenLeaveDays, pay.UntakenLeaveRate, pay.UntakenLeavePay, pay.UntakenLeaveWeeks));
        Assert.Equal(896.00m, pay.GrossPay);
    }

    [Fact]
    public void Tomas_UntakenLeaveTypedOnTheLine_WinsOverTheLeavingWindow()
    {
        IePayFigures days = IePay.Work(Weekly(Tomas(), new IePayLine { IsFinal = true, UntakenLeaveDays = 2.5m }));
        IePayFigures amount = IePay.Work(Weekly(Tomas(), new IePayLine { IsFinal = true, UntakenLeavePay = 300m }));

        Assert.Equal(280.00m, days.UntakenLeavePay);
        Assert.Equal((300m, 1), (amount.UntakenLeavePay, amount.UntakenLeaveWeeks));
    }

    [Fact]
    public void Aoife_IsPaid5000Cash_AndHerCarIsNotionalPay()
    {
        IePayFigures cashOnly = IePay.Work(Monthly(Aoife()));
        IePayFigures pay = IePay.Work(Monthly(Aoife()) with { Benefits = [new IeBenefitLine { Kind = IeBenefitKind.CompanyCar, Name = "Company car", Amount = 337.50m }] });

        Assert.Equal(5_000.00m, cashOnly.GrossPay);
        Assert.Equal((5_000.00m, 337.50m, 5_337.50m), (pay.CashPay, pay.NotionalPay, pay.GrossPay));
        Assert.Equal((5_337.50m, 5_337.50m, 5_337.50m), (pay.PayForIncomeTax, pay.PayForUsc, pay.PayForPrsi));
        IePayItemLine car = Assert.Single(pay.Items, i => i.IsNotional);
        Assert.Equal((IePayItemKind.Benefit, "Company car", 337.50m), (car.Kind, car.Name, car.Amount));
    }

    [Fact]
    public void Cian_PayForIncomeTax_IsLessHisPensionUnderTheNetPayArrangement()
    {
        IePayFigures pay = IePay.Work(Monthly(Cian()) with { PensionRelief = 187.50m });

        Assert.Equal((3_750.00m, 3_562.50m, 3_750.00m, 3_750.00m), (pay.GrossPay, pay.PayForIncomeTax, pay.PayForUsc, pay.PayForPrsi));
        Assert.Equal(3_562.50m, IePay.Work(Monthly(Cian())).WithPensionRelief(187.50m).PayForIncomeTax);
    }

    [Fact]
    public void Niamh_15Of21Days_Is2142_86()
    {
        IePayFigures worked = IePay.Work(Monthly(Niamh()));
        IePayFigures typed = IePay.Work(Monthly(Niamh(), new IePayLine { DaysPaid = 15m }));

        Assert.Equal((2_142.86m, 21m, 15m, 3_000.00m), (worked.GrossPay, worked.WorkingDays, worked.DaysPaid, worked.PeriodSalary));
        Assert.Equal(2_142.86m, typed.GrossPay);
    }

    [Fact]
    public void TheSampleRuns_GrossAsTheDesignGives()
    {
        decimal weekly = IePay.Work(Weekly(Siobhan())).GrossPay
            + IePay.Work(Weekly(Darragh(), new IePayLine { Hours = 24m })).GrossPay
            + IePay.Work(Weekly(Tomas(), new IePayLine { IsFinal = true })).GrossPay;
        decimal monthly = IePay.Work(Monthly(Aoife()) with { Benefits = [new IeBenefitLine { Name = "Company car", Amount = 337.50m }] }).GrossPay
            + IePay.Work(Monthly(Cian())).GrossPay
            + IePay.Work(Monthly(Niamh())).GrossPay;

        Assert.Equal(1_918.00m, weekly);
        Assert.Equal(11_230.36m, monthly);
    }

    [Theory]
    [InlineData(PayFrequency.Weekly, 600.00)]
    [InlineData(PayFrequency.Biweekly, 1_200.00)]
    [InlineData(PayFrequency.FourWeekly, 2_400.00)]
    [InlineData(PayFrequency.Monthly, 2_600.00)]
    public void APeriodsSalary_IsTheYearlySalaryOverThePeriodsInAYear(PayFrequency frequency, decimal expected)
    {
        Employee employee = Siobhan();
        employee.Ie!.Salaries = [new IeSalary { From = new DateTime(2020, 1, 1), Amount = 31_200m }];
        DateTime start = new(2027, 2, 1);
        DateTime end = frequency switch
        {
            PayFrequency.Weekly => start.AddDays(6),
            PayFrequency.Biweekly => start.AddDays(13),
            PayFrequency.FourWeekly => start.AddDays(27),
            _ => new DateTime(2027, 2, 28),
        };

        IePayFigures pay = IePay.Work(new IePayRequest(employee, new IePayLine(), frequency, start, end, end, IeTestRates.Edition2027()));

        Assert.Equal((expected, expected), (pay.PeriodSalary, pay.GrossPay));
    }

    [Fact]
    public void TwiceMonthlyPay_IsNotIrish()
    {
        var request = new IePayRequest(Siobhan(), new IePayLine(), PayFrequency.SemiMonthly, January, new DateTime(2027, 1, 15), new DateTime(2027, 1, 15), IeTestRates.Edition2027());

        Assert.Throws<NotSupportedException>(() => IePay.Work(request));
    }

    [Fact]
    public void ARaiseInsideTheMonth_PaysEachPartAtItsOwnSalary()
    {
        Employee cian = Cian();
        cian.Ie!.Salaries.Add(new IeSalary { From = new DateTime(2027, 1, 18), Amount = 48_000m });

        IePayFigures pay = IePay.Work(Monthly(cian));

        // 11 working days at 3,750.00 and 10 at 4,000.00, over January's 21.
        Assert.Equal(3_869.05m, pay.GrossPay);
        Assert.Equal(4_000.00m, pay.PeriodSalary);
    }

    [Fact]
    public void ARaiseBeforeThePeriod_PaysTheNewSalary()
    {
        Employee cian = Cian();
        cian.Ie!.Salaries.Add(new IeSalary { From = new DateTime(2026, 12, 1), Amount = 48_000m });

        Assert.Equal(4_000.00m, IePay.Work(Monthly(cian)).GrossPay);
    }

    [Fact]
    public void NoDatedSalary_FallsBackOnTheSharedPayRate()
    {
        Employee cian = Cian();
        cian.Ie!.Salaries.Clear();

        Assert.Equal(3_750.00m, IePay.Work(Monthly(cian)).GrossPay);
    }

    [Fact]
    public void DaysPaidTyped_AreKeptWithinThePeriodsWorkingDays()
    {
        Assert.Equal(3_750.00m, IePay.Work(Monthly(Cian(), new IePayLine { DaysPaid = 25m })).GrossPay);
        Assert.Equal(0m, IePay.Work(Monthly(Cian(), new IePayLine { DaysPaid = 0m })).GrossPay);
        Assert.Equal(1_785.71m, IePay.Work(Monthly(Cian(), new IePayLine { DaysPaid = 10m })).GrossPay);
    }

    [Fact]
    public void Overtime_IsTimeAndAHalfOfTheHourlyRateByDefault()
    {
        IePayFigures darragh = IePay.Work(Weekly(Darragh(), new IePayLine { Hours = 24m, OvertimeHours = 3m }));
        IePayFigures cian = IePay.Work(Monthly(Cian(), new IePayLine { OvertimeHours = 4m }));

        Assert.Equal((23.25m, 69.75m, 441.75m), (darragh.OvertimeRate, darragh.Items.Single(i => i.Kind == IePayItemKind.Overtime).Amount, darragh.GrossPay));
        // 45,000 / 52 / 39 hours = 22.1893 an hour, at time and a half 33.28.
        Assert.Equal((33.28m, 133.12m, 3_883.12m), (cian.OvertimeRate, cian.Items.Single(i => i.Kind == IePayItemKind.Overtime).Amount, cian.GrossPay));
    }

    [Fact]
    public void Overtime_UsesTheEmployeesOwnRateWhenSet()
    {
        Employee cian = Cian();
        cian.Ie!.OvertimeRate = 30m;

        IePayFigures pay = IePay.Work(Monthly(cian, new IePayLine { OvertimeHours = 4m }));

        Assert.Equal((30m, 3_870.00m), (pay.OvertimeRate, pay.GrossPay));
        Assert.Equal(30m, IePay.OvertimeRateOn(cian, PayDate));
    }

    [Fact]
    public void Overtime_ForASalariedEmployeeWithNoHoursOrRate_BlocksWithANote()
    {
        IePayFigures pay = IePay.Work(Monthly(Aoife(), new IePayLine { OvertimeHours = 2m }));

        Assert.Equal(5_000.00m, pay.GrossPay);
        IeNote note = Assert.Single(pay.Notes);
        Assert.Equal((IeNoteKind.OvertimeWithoutRate, "EMP-AOIFE", true, 2m), (note.Kind, note.EmployeeId, note.Blocks, note.Amount));
    }

    [Fact]
    public void BonusCommissionBackPayAndOtherPay_AreCashPay()
    {
        var entered = new IePayLine
        {
            OtherPay =
            [
                new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Amount = 200m },
                new IeOtherPayItem { Kind = IeOtherPayKind.Commission, Amount = 75.25m, Description = "January sales" },
                new IeOtherPayItem { Kind = IeOtherPayKind.BackPay, Amount = 40m },
                new IeOtherPayItem { Kind = IeOtherPayKind.OtherPay, Amount = 10m },
            ],
        };

        IePayFigures pay = IePay.Work(Weekly(Siobhan(), entered));

        Assert.Equal(
            [(IePayItemKind.Salary, IePay.BasicPay, 650m), (IePayItemKind.Bonus, IePay.Bonus, 200m), (IePayItemKind.Commission, "January sales", 75.25m), (IePayItemKind.BackPay, IePay.BackPay, 40m), (IePayItemKind.OtherPay, IePay.OtherPay, 10m)],
            pay.Items.Select(i => (i.Kind, i.Name, i.Amount)));
        Assert.Equal((975.25m, 975.25m, 975.25m), (pay.GrossPay, pay.PayForIncomeTax, pay.PayForPrsi));
    }

    [Fact]
    public void HolidayPayInAdvance_IsTheWeeksAtAWeeksPay_AndCarriesTheWeeks()
    {
        var entered = new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.HolidayPayInAdvance, Weeks = 2m }] };

        IePayFigures pay = IePay.Work(Weekly(Siobhan(), entered));

        Assert.Equal(1_300.00m, pay.Items.Single(i => i.Kind == IePayItemKind.HolidayPayInAdvance).Amount);
        Assert.Equal((2m, 650.00m, 1_950.00m), (pay.HolidayWeeks, pay.WeekPay, pay.GrossPay));
    }

    [Fact]
    public void HolidayPayInAdvance_OnAFinalPay_CarriesNoWeeks()
    {
        var entered = new IePayLine { IsFinal = true, OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.HolidayPayInAdvance, Weeks = 1m, Amount = 560m }] };

        IePayFigures pay = IePay.Work(Weekly(Tomas(), entered));

        Assert.Equal((0m, 1_456.00m), (pay.HolidayWeeks, pay.GrossPay));
    }

    [Fact]
    public void SickPay_IsTheDaysAtSeventyPercent_AndTheSalaryPaysTheOtherDays()
    {
        var entered = new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.SickPay, Days = 2m }] };

        IePayFigures pay = IePay.Work(Weekly(Siobhan(), entered));

        Assert.Equal([(IePayItemKind.Salary, 390.00m), (IePayItemKind.SickPay, 182.00m)], pay.Items.Select(i => (i.Kind, i.Amount)));
        Assert.Equal((2m, 3m, 91.00m, 572.00m), (pay.SickDays, pay.DaysPaid, pay.SickDailyRate, pay.GrossPay));
        Assert.Empty(pay.Notes);
    }

    [Fact]
    public void SickPay_IsCappedAt110ADay()
    {
        IePayFigures pay = IePay.Work(Monthly(Cian(), new IePayLine { SickDays = 2m }));

        Assert.Equal((110m, 220.00m), (pay.SickDailyRate, pay.Items.Single(i => i.Kind == IePayItemKind.SickPay).Amount));
        Assert.Equal(3_392.86m, pay.Items.Single(i => i.Kind == IePayItemKind.Salary).Amount);
    }

    [Fact]
    public void SickPay_TypedAmountAndDaysPaid_AreKept()
    {
        var entered = new IePayLine { DaysPaid = 5m, OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.SickPay, Days = 1m, Amount = 130m, Description = "Company sick pay" }] };

        IePayFigures pay = IePay.Work(Weekly(Siobhan(), entered));

        Assert.Equal([(IePayItemKind.Salary, 650m), (IePayItemKind.SickPay, 130m)], pay.Items.Select(i => (i.Kind, i.Amount)));
        Assert.Equal("Company sick pay", pay.Items[1].Name);
    }

    [Fact]
    public void SickPay_PastFiveDaysOrBeforeThirteenWeeks_GivesReviewWarnings()
    {
        IeDatedLine earlier = new(new DateTime(2027, 1, 15), new IePayLine { SickDays = 4m });
        var entered = new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.SickPay, Days = 2m }] };

        IePayFigures over = IePay.Work(Weekly(Siobhan(), entered) with { EarlierLines = [earlier] });
        IePayFigures newStarter = IePay.Work(Monthly(Niamh(), new IePayLine { SickDays = 1m }));

        IeNote past = Assert.Single(over.Notes);
        Assert.Equal((IeNoteKind.SickPayOverFiveDays, false, 6m), (past.Kind, past.Blocks, past.Amount));
        IeNote service = Assert.Single(newStarter.Notes);
        Assert.Equal((IeNoteKind.SickPayBeforeThirteenWeeks, false, new DateTime(2027, 4, 12)), (service.Kind, service.Blocks, service.Date));
    }

    [Fact]
    public void PublicHolidayPay_IsADaysPay_OrAFifthOfAWeekForAPartTimer()
    {
        var holiday = new IePayLine { Hours = 24m, OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.PublicHolidayPay, Days = 1m }] };
        var fullTime = new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.PublicHolidayPay, Days = 1m }] };

        IePayFigures darragh = IePay.Work(Weekly(Darragh(), holiday));
        IePayFigures siobhan = IePay.Work(Weekly(Siobhan(), fullTime));

        // Darragh works 24 hours over 3 days: a fifth of his 372.00 week, which is less than a day's 124.00.
        Assert.Equal(74.40m, darragh.Items.Single(i => i.Kind == IePayItemKind.PublicHolidayPay).Amount);
        Assert.Equal(130.00m, siobhan.Items.Single(i => i.Kind == IePayItemKind.PublicHolidayPay).Amount);
        Assert.Equal(IePay.PublicHolidayPay, siobhan.Items.Single(i => i.Kind == IePayItemKind.PublicHolidayPay).Name);
    }

    [Fact]
    public void RemoteWorkingDays_AreTaxFreeUpTo3_20ADay_AndTheRestIsPay()
    {
        var withinLimit = new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.RemoteWorkingDays, Days = 10m }] };
        var overLimit = new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.RemoteWorkingDays, Days = 10m, Amount = 40m }] };

        IePayFigures within = IePay.Work(Monthly(Cian(), withinLimit));
        IePayFigures over = IePay.Work(Monthly(Cian(), overLimit));

        Assert.Equal((32.00m, 3_750.00m, 3_750.00m), (within.TaxFree, within.GrossPay, within.PayForIncomeTax));
        Assert.Equal((32.00m, 3_758.00m, 3_758.00m, 3_758.00m), (over.TaxFree, over.GrossPay, over.PayForUsc, over.CashPay));
        Assert.Equal(
            [(IePayItemKind.Salary, IePay.BasicPay, 3_750m), (IePayItemKind.RemoteWorking, IePay.RemoteWorking, 32m), (IePayItemKind.OtherPay, IePay.RemoteWorkingTaxed, 8m)],
            over.Items.Select(i => (i.Kind, i.Name, i.Amount)));
    }

    [Fact]
    public void TravelAndSubsistence_IsTaxFree_AndOnTheLineForEnhancedReporting()
    {
        var entered = new IePayLine
        {
            OtherPay =
            [
                new IeOtherPayItem { Kind = IeOtherPayKind.TravelAndSubsistence, Amount = 85.40m, Category = IeTravelCategory.TravelVouched, Description = "Galway to Dublin" },
                new IeOtherPayItem { Kind = IeOtherPayKind.RemoteWorkingDays, Days = 5m, Amount = 20m },
                new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Amount = 50m },
            ],
        };

        IePayFigures pay = IePay.Work(Weekly(Siobhan(), entered));

        Assert.Equal((101.40m, 704.00m, 704.00m), (pay.TaxFree, pay.GrossPay, pay.PayForPrsi));
        Assert.True(IePay.IsTaxFree(pay.Items.Single(i => i.Kind == IePayItemKind.TravelAndSubsistence)));
        Assert.Equal(
            [(IeOtherPayKind.TravelAndSubsistence, (IeTravelCategory?)IeTravelCategory.TravelVouched, 0m, 85.40m), (IeOtherPayKind.RemoteWorkingDays, null, 5m, 16.00m)],
            IePay.TaxFreeItems(entered.OtherPay, IeTestRates.Edition2027().Benefits).Select(t => (t.Kind, t.Category, t.Days, t.Amount)));
    }

    [Fact]
    public void SalarySacrifice_ComesOffEveryPayFigure_ButNotGrossPay()
    {
        var entered = new IePayLine
        {
            OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.SalarySacrifice, Amount = 100m, Sacrifice = IeSacrificeKind.TravelPass }],
        };

        IePayFigures pay = IePay.Work(Monthly(Cian(), entered) with { PensionRelief = 187.50m });

        Assert.Equal((3_750.00m, 3_462.50m, 3_650.00m, 3_650.00m), (pay.GrossPay, pay.PayForIncomeTax, pay.PayForUsc, pay.PayForPrsi));
        Assert.Equal((100m, 0m), (pay.SalarySacrifice, pay.OtherDeductions));
        IeDeductionLine sacrifice = Assert.Single(pay.Deductions);
        Assert.Equal((IeOtherPayKind.SalarySacrifice, IePay.TravelPassSacrifice), (sacrifice.Kind, sacrifice.Name));
    }

    [Fact]
    public void Deductions_ComeOffNetPayOnly()
    {
        var entered = new IePayLine
        {
            OtherPay =
            [
                new IeOtherPayItem { Kind = IeOtherPayKind.Advance, Amount = 100m },
                new IeOtherPayItem { Kind = IeOtherPayKind.Loan, Amount = 50m },
                new IeOtherPayItem { Kind = IeOtherPayKind.Union, Amount = 12.50m },
                new IeOtherPayItem { Kind = IeOtherPayKind.OtherDeduction, Amount = 5m, Description = "Uniform" },
                new IeOtherPayItem { Kind = IeOtherPayKind.SalarySacrifice, Amount = 40m, Sacrifice = IeSacrificeKind.CycleToWork },
            ],
        };

        IePayFigures pay = IePay.Work(Weekly(Siobhan(), entered));

        Assert.Equal((650m, 610m, 610m), (pay.GrossPay, pay.PayForIncomeTax, pay.PayForUsc));
        Assert.Equal((167.50m, 40m), (pay.OtherDeductions, pay.SalarySacrifice));
        Assert.Equal([IePay.AdvanceRepaid, IePay.LoanRepayment, IePay.UnionFee, "Uniform", IePay.CycleToWorkSacrifice], pay.Deductions.Select(d => d.Name));
    }

    [Fact]
    public void ABelowMinimumRate_IsAWarningNotABlock()
    {
        Employee darragh = Darragh();
        darragh.Ie!.Salaries = [new IeSalary { From = new DateTime(2025, 6, 2), Amount = 14.00m }];

        IePayFigures pay = IePay.Work(Weekly(darragh, new IePayLine { Hours = 24m }));

        IeNote note = Assert.Single(pay.Notes);
        Assert.Equal((IeNoteKind.BelowMinimumWage, false, 14.94m), (note.Kind, note.Blocks, note.Amount));
        Assert.Equal((20, 14.00m), (pay.MinimumWage!.Age, pay.MinimumWage.HourlyPay));
        Assert.Equal(336.00m, pay.GrossPay);
    }

    [Fact]
    public void ASalariedRate_IsCheckedOverTheContractedHours()
    {
        Employee siobhan = Siobhan();
        siobhan.Ie!.Salaries = [new IeSalary { From = new DateTime(2021, 9, 6), Amount = 30_000m }];

        IePayFigures pay = IePay.Work(Weekly(siobhan));

        // 30,000 / 52 / 39 hours is 14.79 an hour.
        Assert.True(pay.MinimumWage!.IsBelow);
        Assert.Contains(pay.Notes, n => n.Kind == IeNoteKind.BelowMinimumWage);
        Assert.Null(IePay.Work(Monthly(Aoife())).MinimumWage);
    }

    [Fact]
    public void ApplyTo_WritesTheFiguresAndKeepsWhatWasEntered()
    {
        var line = new IePayLine { Frequency = PayFrequency.Monthly, OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.Union, Amount = 12m }] };
        IePayFigures pay = IePay.Work(Monthly(Niamh(), line));

        pay.ApplyTo(line);

        Assert.Equal((21m, 2_142.86m, 0m, 2_142.86m, 2_142.86m, 2_142.86m, 2_142.86m), (line.WorkingDays, line.CashPay, line.NotionalPay, line.GrossPay, line.PayForIncomeTax, line.PayForUsc, line.PayForPrsi));
        Assert.Equal([(IePayItemKind.Salary, 2_142.86m)], line.Items.Select(i => (i.Kind, i.Amount)));
        Assert.Equal((IeOtherPayKind.Union, 12m), (Assert.Single(line.Deductions).Kind, line.Deductions[0].Amount));
        Assert.Null(line.DaysPaid);
        Assert.Single(line.OtherPay);
    }

    [Fact]
    public void WithBenefits_ReplacesTheNotionalPay()
    {
        IePayFigures pay = IePay.Work(Monthly(Aoife()) with { Benefits = [new IeBenefitLine { Name = "Company car", Amount = 300m }] })
            .WithBenefits([new IeBenefitLine { Name = "Company car", Amount = 337.50m }]);

        Assert.Equal((337.50m, 5_337.50m), (pay.NotionalPay, pay.GrossPay));
        Assert.Equal(2, pay.Items.Count);
    }

    [Fact]
    public void TheEnginesInput_GivesTheRequestOverTheRunsPeriod()
    {
        var entered = new IePayLine { DaysPaid = 15m };
        var run = new PayRun { PayDate = PayDate, PeriodStart = January, PeriodEnd = JanuaryEnd };
        var input = new IePayInput(Niamh(), new PayRunLine { Ie = entered }, PayFrequency.Monthly, 1, PayDate, run, IeTestRates.Edition2027());

        IePayRequest request = IePayRequest.For(input);

        Assert.Equal((January, JanuaryEnd, PayDate), (request.PeriodStart, request.PeriodEnd, request.PayDate));
        Assert.Same(entered, request.Entered);
        Assert.Equal(2_142.86m, IePay.Work(request).GrossPay);
    }

    [Fact]
    public void DatedLines_ComeFromRunsPastDraft()
    {
        PayRun Run(DateTime payDate, PayRunStatus status, decimal gross) => new()
        {
            PayDate = payDate,
            Status = status,
            Lines = [new PayRunLine { EmployeeId = "EMP-CIAN", Ie = new IePayLine { GrossPay = gross } }, new PayRunLine { EmployeeId = "EMP-AOIFE", Ie = new IePayLine() }],
        };

        IReadOnlyList<IeDatedLine> lines = IeDatedLine.For(
            [Run(new DateTime(2027, 2, 26), PayRunStatus.Approved, 2m), Run(new DateTime(2027, 1, 29), PayRunStatus.Void, 1m), Run(new DateTime(2027, 3, 26), PayRunStatus.Draft, 3m)],
            "EMP-CIAN");

        Assert.Equal([(new DateTime(2027, 1, 29), 1m), (new DateTime(2027, 2, 26), 2m)], lines.Select(l => (l.PayDate, l.Line.GrossPay)));
    }
}
