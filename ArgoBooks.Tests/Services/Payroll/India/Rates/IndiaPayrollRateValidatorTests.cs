using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

public class IndiaPayrollRateValidatorTests
{
    [Fact]
    public void AWellFormedEditionPasses() =>
        Assert.Empty(IndiaPayrollRateValidator.Validate(IndiaRateTestData.Table(states: ["MH", "KA"])));

    [Theory]
    [InlineData("IN-2098")]
    [InlineData("US-2098-99")]
    [InlineData("IN-2098-00")]
    public void AnEditionIdThatIsNotOneTaxYearFails(string id)
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.EditionId = id;

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void DatesOutsideAprilToMarchFail()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.EffectiveFrom = new DateTime(2098, 1, 1);

        Assert.Contains(IndiaPayrollRateValidator.Validate(table), p => p.Contains("1 April 2098 to 31 March 2099"));
    }

    [Fact]
    public void ANewerFormatVersionFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.FormatVersion = IndiaPayrollRateTable.CurrentFormatVersion + 1;

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AStateKeyedByNameFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProfessionalTax["Maharashtra"] = [IndiaRateTestData.Pt("Maharashtra")];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AStateFiledUnderAnotherStatesKeyFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProfessionalTax["MH"] = [IndiaRateTestData.Pt("KA")];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AStateVersionDatedOutsideTheEditionFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProfessionalTax["MH"] = [IndiaRateTestData.Pt("MH"), IndiaRateTestData.Pt("MH", new DateTime(2099, 4, 1))];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void StateVersionsOutOfOrderFail()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.LabourWelfareFund["MH"] =
        [
            IndiaRateTestData.Lwf("MH"),
            IndiaRateTestData.Lwf("MH", new DateTime(2098, 10, 1)),
            IndiaRateTestData.Lwf("MH", new DateTime(2098, 7, 1)),
        ];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void OnlyTheFirstStateVersionMayLackADate()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProfessionalTax["MH"] = [IndiaRateTestData.Pt("MH"), IndiaRateTestData.Pt("MH")];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Theory]
    [InlineData("pending with a date")]
    [InlineData("pending first")]
    [InlineData("both band edges")]
    [InlineData("spread on monthly bands")]
    [InlineData("catch-up on bands")]
    [InlineData("band lump sum without a lump sum")]
    [InlineData("over the constitutional limit")]
    [InlineData("reason needing no income tax without a test")]
    [InlineData("employer multiple beside an employer rate")]
    [InlineData("supervisor limit without the exclusion")]
    [InlineData("fund mixed with a blank fund")]
    [InlineData("employee id that misses its own example")]
    [InlineData("due counted from the pay date with a day")]
    [InlineData("staff limits that leave no headcount")]
    [InlineData("business entry with turnover and staff bands")]
    [InlineData("business entries beside a yearly amount")]
    [InlineData("late enrolment in months and days")]
    [InlineData("unchecked reason not offered")]
    [InlineData("welfare fund ages reversed")]
    [InlineData("factory tick beside kinds")]
    public void ABrokenStateRuleFails(string broken)
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        IndiaProfessionalTaxRates pt = IndiaRateTestData.Pt("MH");
        IndiaLabourWelfareFundRates lwf = IndiaRateTestData.Lwf("MH");
        table.ProfessionalTax["MH"] = [pt];
        table.LabourWelfareFund["MH"] = [lwf];
        switch (broken)
        {
            case "pending with a date":
                table.ProfessionalTax["MH"].Add(Pending(IndiaRateTestData.Pt("MH", new DateTime(2098, 10, 1))));
                break;
            case "pending first":
                pt.Pending = true;
                break;
            case "both band edges":
                pt.Bands[0].Below = 10_000m;
                break;
            case "spread on monthly bands":
                pt.Spread = IndiaPtSpread.EvenOverEachQuarter;
                break;
            case "catch-up on bands":
                pt.CatchUpMonth = 2;
                break;
            case "band lump sum without a lump sum":
                pt.Bands[1].LumpSum = 2_400m;
                break;
            case "over the constitutional limit":
                pt.Bands[1].Amount = 250m;
                break;
            case "reason needing no income tax without a test":
                pt.ReasonsNeedNoIncomeTax = [IndiaPtExemptReason.Disability];
                break;
            case "employer multiple beside an employer rate":
                lwf.Shape = IndiaLwfShape.MonthlyPercentageWithCap;
                lwf.DeductionMonths = [];
                lwf.EmployeeRate = 0.002m;
                lwf.EmployeeCap = 35m;
                lwf.EmployerRate = 0.004m;
                lwf.EmployerCap = 70m;
                lwf.EmployerMultiple = 2m;
                break;
            case "supervisor limit without the exclusion":
                lwf.SupervisorWageLimit = 3_500m;
                break;
            case "fund mixed with a blank fund":
                var shops = IndiaRateTestData.Lwf("MH");
                shops.Fund = "shops";
                table.LabourWelfareFund["MH"].Add(shops);
                break;
            case "employee id that misses its own example":
                lwf.EmployeeId = new IndiaIdFormat { Name = "Samagra ID", Pattern = "^[0-9]{9}$", Example = "12345", Sources = [IndiaRateTestData.Source()] };
                break;
            case "due counted from the pay date with a day":
                pt.Dues[0].DaysAfterPayDate = 30;
                break;
            case "staff limits that leave no headcount":
                pt.Dues[0].StaffUpTo = 20;
                pt.Dues[0].StaffOver = 20;
                break;
            case "business entry with turnover and staff bands":
                pt.BusinessOwnTax = Business();
                pt.BusinessOwnTax.Entries[1].ByStaff = [new IndiaStaffBand { Amount = 2_500m }];
                break;
            case "business entries beside a yearly amount":
                pt.BusinessOwnTax = Business();
                pt.BusinessOwnTax.YearlyAmount = 2_500m;
                break;
            case "late enrolment in months and days":
                pt.BusinessOwnTax = Business();
                pt.BusinessOwnTax.LateEnrolment!.WithinDays = 30;
                break;
            case "unchecked reason not offered":
                pt.ExemptionReasons = [IndiaPtExemptReason.ArmedForces];
                pt.UncheckedReasons = [IndiaPtExemptReason.Disability];
                break;
            case "welfare fund ages reversed":
                lwf.FromAge = 55;
                lwf.BelowAge = 18;
                break;
            case "factory tick beside kinds":
                lwf.MinimumEmployees = 10;
                lwf.FactoriesAlwaysCovered = true;
                lwf.MinimumEmployeesByKind[IndiaEstablishmentKind.Factory] = 0;
                break;
        }

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Theory]
    [InlineData("yearly rate on monthly bands")]
    [InlineData("yearly rate taken all at once")]
    [InlineData("fixed monthly amounts that miss the year's")]
    [InlineData("fixed monthly on the year's pay so far")]
    [InlineData("monthly amount without the fixed spread")]
    [InlineData("bonus spread with bonus left out")]
    [InlineData("half-year joiner rule on monthly bands")]
    [InlineData("leaver by days on yearly bands")]
    [InlineData("short engagement of no days")]
    [InlineData("missed share taken later on a percentage")]
    public void AnOptionOnTheWrongWayOfChargingFails(string broken)
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        IndiaProfessionalTaxRates pt = IndiaRateTestData.Pt("MH");
        IndiaLabourWelfareFundRates lwf = IndiaRateTestData.Lwf("MH");
        table.ProfessionalTax["MH"] = [pt];
        table.LabourWelfareFund["MH"] = [lwf];
        var yearly = new List<IndiaPtBand> { new() { UpTo = 160_000m, Amount = 0m }, new() { Amount = 2_500m, Monthly = 200m, February = 300m } };
        switch (broken)
        {
            case "yearly rate on monthly bands":
                pt.YearlyPay = IndiaPtYearlyPay.MonthlyRate;
                break;
            case "yearly rate taken all at once":
                pt.Shape = IndiaPtShape.YearlyBandsTakenMonthly;
                pt.Spread = IndiaPtSpread.AllOwedEachDeductionMonth;
                pt.DeductionMonths = [9, 2];
                pt.YearlyPay = IndiaPtYearlyPay.MonthlyRate;
                break;
            case "fixed monthly amounts that miss the year's":
                pt.Shape = IndiaPtShape.YearlyBandsTakenMonthly;
                pt.Spread = IndiaPtSpread.FixedMonthly;
                pt.YearlyPay = IndiaPtYearlyPay.MonthlyRate;
                pt.Bands = yearly;
                yearly[1].February = null;
                break;
            case "fixed monthly on the year's pay so far":
                pt.Shape = IndiaPtShape.YearlyBandsTakenMonthly;
                pt.Spread = IndiaPtSpread.FixedMonthly;
                pt.Bands = yearly;
                break;
            case "monthly amount without the fixed spread":
                pt.Bands[1].Monthly = 200m;
                break;
            case "bonus spread with bonus left out":
                pt.BonusSpreadOverYear = true;
                pt.WageExcludes = [IndiaPayKind.Bonus];
                break;
            case "half-year joiner rule on monthly bands":
                pt.JoinerPaysFromNextPay = true;
                break;
            case "leaver by days on yearly bands":
                pt.Shape = IndiaPtShape.YearlyBandsTakenMonthly;
                pt.LeaverLastMonthByDays = true;
                break;
            case "short engagement of no days":
                pt.ShortEngagementDays = 0;
                break;
            case "missed share taken later on a percentage":
                lwf.Shape = IndiaLwfShape.MonthlyPercentageWithCap;
                lwf.DeductionMonths = [];
                lwf.EmployeeRate = 0.002m;
                lwf.EmployeeCap = 35m;
                lwf.EmployerMultiple = 2m;
                lwf.MissedTakenFromNextPay = true;
                break;
        }

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AYearlyBandTakenInFixedMonthlyAmountsPasses()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        IndiaProfessionalTaxRates pt = IndiaRateTestData.Pt("OD");
        pt.Shape = IndiaPtShape.YearlyBandsTakenMonthly;
        pt.Spread = IndiaPtSpread.FixedMonthly;
        pt.YearlyPay = IndiaPtYearlyPay.MonthlyRate;
        pt.Bands = [new IndiaPtBand { UpTo = 160_000m, Amount = 0m }, new IndiaPtBand { UpTo = 300_000m, Amount = 1_500m, Monthly = 125m }, new IndiaPtBand { Amount = 2_500m, Monthly = 200m, February = 300m }];
        table.ProfessionalTax["OD"] = [pt];

        Assert.Empty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void HistoryBeforeTheEditionAPendingRiseAndTwoFundsPass()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProfessionalTax["MH"] = [IndiaRateTestData.Pt("MH", new DateTime(2010, 8, 1)), IndiaRateTestData.Pt("MH", new DateTime(2098, 10, 1))];
        var factories = IndiaRateTestData.Lwf("MH");
        factories.Fund = "factories";
        var shops = IndiaRateTestData.Lwf("MH");
        shops.Fund = "shops";
        var raised = IndiaRateTestData.Lwf("MH");
        raised.Fund = "shops";
        raised.Employee = 50m;
        table.LabourWelfareFund["MH"] = [factories, shops, Pending(raised)];

        Assert.Empty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void BusinessEntriesDuesByPayDateAndEstablishmentKindsPass()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        IndiaProfessionalTaxRates pt = IndiaRateTestData.Pt("MH");
        pt.BusinessOwnTax = Business();
        pt.Dues.Add(new IndiaLevyDue { Task = IndiaDueTask.Pay, DaysAfterPayDate = 30, StaffOver = 20, Sources = [IndiaRateTestData.Source()] });
        pt.ExemptionReasons = [IndiaPtExemptReason.ArmedForces, IndiaPtExemptReason.Disability];
        pt.UncheckedReasons = [IndiaPtExemptReason.Disability];
        IndiaProfessionalTaxRates single = IndiaRateTestData.Pt("KA");
        single.BusinessOwnTax = new IndiaPtBusinessTax
        {
            Name = "Own tax", YearlyAmount = 2_500m, Sources = [IndiaRateTestData.Source()],
            Due = new IndiaLevyDue { Task = IndiaDueTask.Pay, PeriodEndMonths = [4], Day = 29, Sources = [IndiaRateTestData.Source()] },
        };
        IndiaLabourWelfareFundRates lwf = IndiaRateTestData.Lwf("MH");
        lwf.MinimumEmployees = 20;
        lwf.MinimumEmployeesByKind = new Dictionary<IndiaEstablishmentKind, int> { [IndiaEstablishmentKind.Factory] = 0, [IndiaEstablishmentKind.MotorTransport] = 10 };
        lwf.FromAge = 18;
        lwf.BelowAge = 55;
        lwf.RegisterDay = IndiaLwfRegisterDay.LastWorkingDay;
        table.ProfessionalTax["MH"] = [pt];
        table.ProfessionalTax["KA"] = [single];
        table.LabourWelfareFund["MH"] = [lwf];

        Assert.Empty(IndiaPayrollRateValidator.Validate(table));
    }

    private static IndiaPtBusinessTax Business() => new()
    {
        Name = "Own tax",
        Entries =
        [
            new IndiaPtBusinessEntry { Kinds = [IndiaBusinessKind.Company], Amount = 2_500m, Sources = [IndiaRateTestData.Source()] },
            new IndiaPtBusinessEntry
            {
                Kinds = [IndiaBusinessKind.Dealer], Sources = [IndiaRateTestData.Source()],
                ByTurnover = [new IndiaPtBand { Below = 1_000_000m, Amount = 0m }, new IndiaPtBand { Amount = 2_500m }],
            },
        ],
        Due = new IndiaLevyDue { Task = IndiaDueTask.Pay, PeriodEndMonths = [6], Covers = IndiaDuePeriod.TaxYear, Day = 29, Sources = [IndiaRateTestData.Source()] },
        LateEnrolment = new IndiaPtLateEnrolment { EnrolledFromMonth = 6, EnrolledFromDay = 1, WithinMonths = 1, Sources = [IndiaRateTestData.Source()] },
        Sources = [IndiaRateTestData.Source()],
    };

    private static T Pending<T>(T version) where T : IndiaStateRates
    {
        version.Pending = true;
        return version;
    }
}
