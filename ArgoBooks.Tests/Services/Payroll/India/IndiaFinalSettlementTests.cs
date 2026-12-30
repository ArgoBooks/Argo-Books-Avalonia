using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>Section 3's final settlement for Amit Shinde, and the bonus and gratuity the sample shop's staff have earned by 31 December 2026.</summary>
public class IndiaFinalSettlementTests : IDisposable
{
    private static readonly DateTime LastDay = new(2027, 1, 15);
    private static readonly DateTime YearEnd = new(2026, 12, 31);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-leaving-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IndiaPayrollRateService Rates() => new(new UsCachePlatformService(_cache));

    /// <summary>The sample shop with its pay runs from April, December's with section 3's attendance, and Amit's 6 days of leave.</summary>
    private static CompanyData Shop(IndiaPayrollService service, DateTime until)
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Settings.Company.IndiaPayroll!.MinimumWage = 13_450m;
        Amit(data).India!.UnusedLeaveDays = 6m;
        for (var month = new DateTime(2026, 4, 1); month < until; month = month.AddMonths(1))
        {
            DateTime end = month.AddMonths(1).AddDays(-1);
            PayRun run = service.CreateDraft(data, end, month, end)!;
            if (month.Month == 12)
            {
                IndiaSampleStaff.EnterDecember(run);
                service.Recalculate(data, run);
            }

            run.Status = PayRunStatus.Approved;
            data.PayRuns.Add(run);
        }

        return data;
    }

    private (CompanyData Data, IndiaFinalSettlement Settlement, IndiaPayrollRateTable Table) Setup(DateTime? until = null)
    {
        IndiaPayrollRateService rates = Rates();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), rates);
        CompanyData data = Shop(service, until ?? new DateTime(2027, 1, 1));
        return (data, new IndiaFinalSettlement(rates), rates.GetForDate(YearEnd)!);
    }

    private static Employee Amit(CompanyData data) => data.Employees.Single(e => e.Id == "EMP-004");

    private static IndiaSettlementRequest Request(IndiaLeavingReason reason = IndiaLeavingReason.Resigned, decimal noticeShort = 0m, decimal advances = 0m,
        bool gratuityLater = false, DateTime? lastDay = null) => new()
    {
        LastWorkingDay = lastDay ?? LastDay,
        Reason = reason,
        NoticeShortDays = noticeShort,
        Advances = advances,
        GratuityLater = gratuityLater,
        Today = LastDay,
    };

    private static decimal Employee(PayRunLine line, string code) => line.India!.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);

    private static List<string> Labels(IndiaSettlementStatement statement) =>
        [.. statement.Earnings.Select(r => r.Label(DefaultTranslationProvider.Instance))];

    [Fact]
    public void AmitsSettlementMatchesSectionThree()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();

        IndiaSettlementDraft draft = settlement.Draft(data, Amit(data), Request())!;
        PayRun run = draft.Run!;
        PayRunLine line = draft.Line!;

        Assert.Equal(new DateTime(2027, 1, 1), run.PeriodStart);
        Assert.Equal(LastDay, run.PeriodEnd);
        Assert.Equal(new DateTime(2027, 1, 18), run.PayDate);
        Assert.Equal(new DateTime(2027, 1, 18), draft.Settlement.PayBy);
        Assert.Equal(8_710m, draft.PayForDays);
        Assert.Equal(2_862m, draft.LeavePay);
        Assert.Equal(1_17_600m, draft.Bonus.Wages);
        Assert.Equal(9_800m, draft.Bonus.Owed);
        Assert.Equal(IndiaGratuityStatus.TooSoon, draft.Gratuity.Status);
        Assert.Equal(21_372m, line.GrossPay);
        Assert.Equal(720m, Employee(line, IndiaStatutoryCodes.ProvidentFund));
        Assert.Equal(45m, Employee(line, IndiaStatutoryCodes.Esi));
        Assert.Equal(200m, Employee(line, "pt:MH"));
        Assert.Equal(0m, Employee(line, IndiaStatutoryCodes.Tds));
        Assert.Equal(20_407m, line.NetPay);
        Assert.Null(Amit(data).EndDate);

        IndiaSettlementStatement statement = IndiaSettlementStatements.For(data, run, line);
        Assert.Equal(
        [
            "Pay for 1–15 January (15 of 31 days)",
            "Leave not taken (6 days)",
            "Bonus for 2026-27 so far (8.33%)",
            "Gratuity: not due. He has 3 years 10 months; it needs 5.",
        ], Labels(statement));
        Assert.Equal([720m, 45m, 200m, 0m], statement.Deductions.Select(d => d.Amount));
        Assert.Contains("NET PAY | ₹20,407.00", IndiaSettlementPdfRenderer.Lines(statement));
        Assert.NotEmpty(IndiaSettlementPdfRenderer.Render(statement));
    }

    [Fact]
    public void LeavePayIsPartlyFreeOfTaxAndTheRestIsTaxed()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();

        IndiaSettlementDraft draft = settlement.Draft(data, Amit(data), Request())!;

        // Six days at the 9,000 basic a month over 30 days, well under the 2,862 paid.
        Assert.Equal(1_800m, draft.Line!.India!.Earnings.Single(e => e.ComponentId == IndiaSalaryComponent.LeaveNotTakenId).TaxExempt);
    }

    [Fact]
    public void NoticeNotServedAndAdvancesComeOffNetPayButNotTaxablePay()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();

        IndiaSettlementDraft draft = settlement.Draft(data, Amit(data), Request(noticeShort: 10m, advances: 1_000m))!;

        Assert.Equal(6_000m, draft.NoticeRecovered);
        Assert.Equal(21_372m, draft.Line!.GrossPay);
        Assert.Equal(20_407m - 6_000m - 1_000m, draft.Line.NetPay);
        Assert.Equal(7_000m, draft.Line.India!.TotalRecovered);
    }

    [Fact]
    public void ApprovingArchivesTheEmployeeAndUndoPutsEverythingBack()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();
        Employee amit = Amit(data);
        int runs = data.PayRuns.Count;
        int expenses = data.Expenses.Count;
        PayRun run = settlement.Draft(data, amit, Request())!.Run!;

        IndiaSettlementApproval approval = settlement.Approve(data, run, amit);

        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.True(amit.IsArchived);
        Assert.Equal(LastDay, amit.EndDate);
        Assert.Equal(0m, amit.India!.UnusedLeaveDays);
        Assert.Equal(expenses + 1, data.Expenses.Count);
        Assert.Equal(9_800m, IndiaLeaving.PaidFor(data, amit.Id, "2026-27"));

        approval.Undo();

        Assert.Equal(runs, data.PayRuns.Count);
        Assert.Equal(expenses, data.Expenses.Count);
        Assert.False(amit.IsArchived);
        Assert.Null(amit.EndDate);
        Assert.Equal(6m, amit.India.UnusedLeaveDays);

        approval.Redo();

        Assert.True(amit.IsArchived);
        Assert.Contains(run, data.PayRuns);
    }

    [Fact]
    public void AMonthNotYetPaidHasToBePaidFirst()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup(until: new DateTime(2026, 12, 1));

        IndiaSettlementDraft draft = settlement.Draft(data, Amit(data), Request())!;

        Assert.Null(draft.Run);
        Assert.Equal(new DateTime(2026, 12, 1), draft.UnpaidMonth);
    }

    [Theory]
    [InlineData(IndiaLeavingReason.Resigned, IndiaWorkingDays.MondayToSaturday, "2027-01-18")]
    [InlineData(IndiaLeavingReason.Dismissed, IndiaWorkingDays.MondayToFriday, "2027-01-19")]
    [InlineData(IndiaLeavingReason.Retrenched, IndiaWorkingDays.EveryDay, "2027-01-17")]
    [InlineData(IndiaLeavingReason.Retired, IndiaWorkingDays.MondayToSaturday, "2027-02-07")]
    [InlineData(IndiaLeavingReason.ContractEnded, IndiaWorkingDays.MondayToSaturday, "2027-02-07")]
    public void FinalPayIsDueWithinTwoWorkingDaysOrByTheSeventh(IndiaLeavingReason reason, IndiaWorkingDays days, string due)
    {
        Assert.Equal(DateTime.Parse(due), IndiaLeaving.PayBy(LastDay, reason, days, IndiaRateTestData.Leaving()));
    }

    [Fact]
    public void BonusSoFarMatchesSectionThree()
    {
        (CompanyData data, _, var table) = Setup();

        var quotes = data.Employees.ToDictionary(e => e.Name, e => IndiaLeaving.Bonus(data, e, table, YearEnd, new IndiaPayrollSetup().BonusPercent));

        Assert.Equal(IndiaBonusStatus.WagesOver, quotes["Rahul Patil"].Status);
        Assert.Equal(IndiaBonusStatus.WagesOver, quotes["Priya Kulkarni"].Status);
        Assert.Equal((1_21_050m, 10_088m), (quotes["Sneha Joshi"].Wages, quotes["Sneha Joshi"].Owed));
        Assert.Equal((1_11_600m, 9_300m), (quotes["Amit Shinde"].Wages, quotes["Amit Shinde"].Owed));
        Assert.Equal((1_21_050m, 10_088m), (quotes["Vikas More"].Wages, quotes["Vikas More"].Owed));
        Assert.Equal((1_03_500m, 8_625m), (quotes["Meena Gaikwad"].Wages, quotes["Meena Gaikwad"].Owed));
        Assert.Equal(38_101m, quotes.Values.Sum(q => q.Owed));
        Assert.Equal(new DateTime(2027, 11, 30), IndiaLeaving.BonusPayBy(YearEnd, table.Leaving));
    }

    [Theory]
    [InlineData("8.33")]
    [InlineData("8.333333")]
    public void TheMinimumBonusIsATwelfthOfWages(string percent)
    {
        // A twelfth of 1,21,050 is 10,087.50, where 8.33% would give 10,083.
        Assert.Equal(10_088m, IndiaLeaving.BonusOn(1_21_050m, decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(IndiaLeaving.OneTwelfthPercent, new IndiaPayrollSetup().BonusPercent);
        Assert.Equal(12_105m, IndiaLeaving.BonusOn(1_21_050m, 10m));
    }

    [Fact]
    public void ABonusPaidForTheYearComesOffWhatIsOwedAndAVoidPutsItBack()
    {
        IndiaPayrollRateService rates = Rates();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), rates);
        CompanyData data = Shop(service, new DateTime(2027, 1, 1));
        var table = rates.GetForDate(YearEnd)!;
        Employee sneha = data.Employees.Single(e => e.Name == "Sneha Joshi");
        PayRun january = service.CreateDraft(data, new DateTime(2027, 1, 31), new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), [sneha.Id])!;
        january.Lines[0].Bonus = 4_000m;
        january.Lines[0].India!.BonusYear = "2026-27";
        service.Recalculate(data, january);
        data.PayRuns.Add(january);
        service.ApproveAndRecord(data, january);

        Assert.Equal(4_000m, IndiaLeaving.Bonus(data, sneha, table, YearEnd, IndiaLeaving.OneTwelfthPercent).Paid);
        Assert.Equal(6_088m, IndiaLeaving.Bonus(data, sneha, table, YearEnd, IndiaLeaving.OneTwelfthPercent).Owed);

        Assert.NotNull(service.Void(data, january));

        Assert.Equal(10_088m, IndiaLeaving.Bonus(data, sneha, table, YearEnd, IndiaLeaving.OneTwelfthPercent).Owed);
    }

    [Fact]
    public void GratuityIfEveryoneLeftOnTheLastDayOfDecemberMatchesSectionThree()
    {
        (CompanyData data, _, var table) = Setup();

        var quotes = data.Employees.ToDictionary(e => e.Name, e => IndiaLeaving.Gratuity(data, e, table, YearEnd));

        Assert.Equal((new IndiaServiceLength(7, 7, 0), 8, 39_000m, 1_80_000m), (quotes["Rahul Patil"].Service, quotes["Rahul Patil"].Years, quotes["Rahul Patil"].CodeWages, quotes["Rahul Patil"].Amount));
        Assert.Equal((5, 4, 5, 17_600m, 50_769m), (quotes["Vikas More"].Service.Years, quotes["Vikas More"].Service.Months, quotes["Vikas More"].Years, quotes["Vikas More"].CodeWages, quotes["Vikas More"].Amount));
        Assert.Equal((IndiaGratuityStatus.TooSoon, 3, 9, 5), (quotes["Amit Shinde"].Status, quotes["Amit Shinde"].Service.Years, quotes["Amit Shinde"].Service.Months, quotes["Amit Shinde"].MinimumYears));
        Assert.Equal((2, 5), (quotes["Priya Kulkarni"].Service.Years, quotes["Priya Kulkarni"].Service.Months));
        Assert.Equal((1, 11), (quotes["Sneha Joshi"].Service.Years, quotes["Sneha Joshi"].Service.Months));
        Assert.Equal((0, 9), (quotes["Meena Gaikwad"].Service.Years, quotes["Meena Gaikwad"].Service.Months));
        Assert.Equal(2_30_769m, quotes.Values.Sum(q => q.Amount));
    }

    [Fact]
    public void FixedTermStaffQualifyAfterOneYearAndDeathNeedsNoMinimum()
    {
        (CompanyData data, _, var table) = Setup();
        Employee sneha = data.Employees.Single(e => e.Name == "Sneha Joshi");
        Employee meena = data.Employees.Single(e => e.Name == "Meena Gaikwad");

        Assert.Equal(IndiaGratuityStatus.TooSoon, IndiaLeaving.Gratuity(data, sneha, table, YearEnd).Status);
        sneha.India!.Employment = IndiaEmploymentKind.FixedTerm;

        // 1 year 11 months counts as 2 years: 15,500 × 15 ÷ 26 × 2.
        Assert.Equal(17_885m, IndiaLeaving.Gratuity(data, sneha, table, YearEnd).Amount);

        // Meena's 9 months count as a year when she dies in service.
        Assert.Equal(6_635m, IndiaLeaving.Gratuity(data, meena, table, YearEnd, IndiaLeavingReason.Death).Amount);
        Assert.Equal(IndiaGratuityStatus.Forfeited, IndiaLeaving.Gratuity(data, data.Employees[0], table, YearEnd, IndiaLeavingReason.Dismissed, misconduct: true).Status);
    }

    [Fact]
    public void GratuityStopsAtTheCeiling()
    {
        (CompanyData data, _, var table) = Setup();
        Employee rahul = data.Employees.Single(e => e.Name == "Rahul Patil");
        rahul.StartDate = new DateTime(1990, 1, 1);
        rahul.India!.Salaries[0].From = new DateTime(1990, 1, 1);
        rahul.India.Salaries[0].Components[0].Amount = 3_00_000m;

        IndiaGratuityQuote quote = IndiaLeaving.Gratuity(data, rahul, table, YearEnd);

        Assert.True(quote.Capped);
        Assert.Equal(20_00_000m, quote.Amount);
    }

    [Fact]
    public void GratuityIsFreeOfTaxOnTheOldLawsWagesOrHalfAMonthForEachYear()
    {
        (CompanyData data, _, var table) = Setup();
        Employee rahul = data.Employees.Single(e => e.Name == "Rahul Patil");

        // Six staff is under the ten the gratuity law covers, so the Income-tax Act's other test applies: 26,000 ÷ 2 × 7 completed years.
        Assert.Equal(91_000m, IndiaLeaving.GratuityTaxFree(data, rahul, table, YearEnd, 1_80_000m));

        for (int i = 0; i < 4; i++)
        {
            data.Employees.Add(IndiaSampleStaff.Person($"EMP-10{i}", $"Helper {i}", new DateTime(2026, 6, 1), pension: true,
                IndiaSampleStaff.Salary(new DateTime(2026, 6, 1), ("basic", 9_000m))));
        }

        // Ten staff bring in the gratuity law, so the tax-free part is 15 days of basic pay for each year counted: 26,000 × 15 ÷ 26 × 8, not his 39,000 Code wages.
        Assert.Equal(1_20_000m, IndiaLeaving.GratuityTaxFree(data, rahul, table, YearEnd, 1_80_000m));
        Assert.Equal(50_000m, IndiaLeaving.GratuityTaxFree(data, rahul, table, YearEnd, 50_000m));
    }

    [Fact]
    public void AGratuityLeftForLaterIsOwedUntilItIsPaid()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();
        Employee rahul = data.Employees.Single(e => e.Name == "Rahul Patil");

        IndiaSettlementDraft draft = settlement.Draft(data, rahul, Request(gratuityLater: true))!;

        Assert.True(draft.Gratuity.IsDue);
        Assert.DoesNotContain(draft.Line!.India!.Earnings, e => e.ComponentId == IndiaSalaryComponent.GratuityId);
        Assert.Equal(new DateTime(2027, 2, 14), draft.Settlement.GratuityPayBy);
        settlement.Approve(data, draft.Run!, rahul);

        var owed = IndiaFinalSettlement.GratuityOwed(data);
        Assert.Equal(rahul, Assert.Single(owed).Employee);

        PayRun later = settlement.GratuityLater(data, rahul, owed[0].Line, new DateTime(2027, 2, 1))!;
        Assert.Equal(draft.Settlement.Gratuity, later.Lines[0].GrossPay);
        Assert.Equal(0m, Employee(later.Lines[0], IndiaStatutoryCodes.ProvidentFund));
        settlement.Approve(data, later, rahul);

        Assert.Empty(IndiaFinalSettlement.GratuityOwed(data));
        Assert.True(rahul.IsArchived);
    }

    [Fact]
    public void ARetrenchedWorkerGetsFifteenDaysAveragePayForEachYear()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();
        Employee rahul = data.Employees.Single(e => e.Name == "Rahul Patil");

        IndiaSettlementDraft draft = settlement.Draft(data, rahul, Request(IndiaLeavingReason.Retrenched))!;

        // 7 years 7 months count as 8, each paid at half his 39,000 a month of Code wages, all of it free of tax.
        IndiaEarning paid = draft.Line!.India!.Earnings.Single(e => e.ComponentId == IndiaSalaryComponent.RetrenchmentId);
        Assert.Equal(1_56_000m, paid.Amount);
        Assert.Equal(1_56_000m, paid.TaxExempt);
        Assert.Equal(8, draft.Settlement.RetrenchmentYears);
        Assert.Contains("Retrenchment compensation for 8 years of service", Labels(IndiaSettlementStatements.For(data, draft.Run!, draft.Line)));
        Assert.DoesNotContain(settlement.Draft(data, rahul, Request())!.Line!.India!.Earnings, e => e.ComponentId == IndiaSalaryComponent.RetrenchmentId);
    }

    [Fact]
    public void RetrenchmentCompensationNeedsAYearAndIsFreeOfTaxUpToTheLimit()
    {
        (CompanyData data, IndiaFinalSettlement settlement, var table) = Setup();
        Employee meena = data.Employees.Single(e => e.Name == "Meena Gaikwad");

        IndiaSettlementDraft draft = settlement.Draft(data, meena, Request(IndiaLeavingReason.Retrenched))!;

        Assert.DoesNotContain(draft.Line!.India!.Earnings, e => e.ComponentId == IndiaSalaryComponent.RetrenchmentId);
        Assert.Contains("Retrenchment compensation: none, as it needs a year of service", Labels(IndiaSettlementStatements.For(data, draft.Run!, draft.Line)));
        Assert.Equal(5_00_000m, IndiaLeaving.RetrenchmentTaxFree(table.Leaving, 6_00_000m));
        Assert.Equal(1_56_000m, IndiaLeaving.RetrenchmentTaxFree(table.Leaving, 1_56_000m));
    }

    [Fact]
    public void ASettlementCantBeVoidedWhileItsGratuityPaidLaterStands()
    {
        IndiaPayrollRateService rates = Rates();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), rates);
        CompanyData data = Shop(service, new DateTime(2027, 1, 1));
        var settlement = new IndiaFinalSettlement(rates);
        Employee rahul = data.Employees.Single(e => e.Name == "Rahul Patil");
        PayRun first = settlement.Draft(data, rahul, Request(gratuityLater: true))!.Run!;
        settlement.Approve(data, first, rahul);
        PayRun later = settlement.GratuityLater(data, rahul, IndiaFinalSettlement.GratuityOwed(data)[0].Line, new DateTime(2027, 2, 1))!;
        settlement.Approve(data, later, rahul);

        Assert.Same(later, IndiaFinalSettlement.GratuityPaidLater(data, first));
        Assert.Null(service.Void(data, first));
        Assert.Equal(PayRunStatus.Approved, first.Status);

        Assert.NotNull(service.Void(data, later));

        Assert.Null(IndiaFinalSettlement.GratuityPaidLater(data, first));
        Assert.NotNull(service.Void(data, first));
    }

    [Fact]
    public void ARunAlreadyPaidPastTheLastDayLeavesOnlyTheSettlementAmounts()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();

        IndiaSettlementDraft draft = settlement.Draft(data, Amit(data), Request(lastDay: new DateTime(2026, 12, 20)))!;

        Assert.Equal(new DateTime(2027, 1, 1), draft.Run!.PeriodStart);
        Assert.Equal(0m, draft.PayForDays);
        Assert.Equal(2_862m, draft.LeavePay);
    }

    [Fact]
    public void ASettlementInAMonthWithNoDayEmployedTakesNoProfessionalTaxOrWelfareFund()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();

        IndiaSettlementDraft draft = settlement.Draft(data, Amit(data), Request(lastDay: YearEnd))!;

        // December is paid in full, so the leave and bonus are paid in a run for 1 January, a month Amit never worked.
        Assert.Equal(new DateTime(2027, 1, 1), draft.Run!.PeriodStart);
        Assert.True(draft.Line!.GrossPay > 0m);
        Assert.DoesNotContain(draft.Line.India!.Statutory, s => s.Code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal)
                                                               || s.Code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void ASecondSettlementIsRefusedWhileTheFirstStands()
    {
        (CompanyData data, IndiaFinalSettlement settlement, _) = Setup();
        Employee rahul = data.Employees.Single(e => e.Name == "Rahul Patil");
        PayRun first = settlement.Draft(data, rahul, Request())!.Run!;
        settlement.Approve(data, first, rahul);

        IndiaSettlementDraft again = settlement.Draft(data, rahul, Request())!;

        Assert.Null(again.Run);
        Assert.Same(first, again.SettledBy);
    }

    [Fact]
    public void ASettlementDoneAgainAfterAVoidStillPaysTheLeave()
    {
        IndiaPayrollRateService rates = Rates();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), rates);
        CompanyData data = Shop(service, new DateTime(2027, 1, 1));
        var settlement = new IndiaFinalSettlement(rates);
        Employee amit = Amit(data);
        PayRun first = settlement.Draft(data, amit, Request())!.Run!;
        settlement.Approve(data, first, amit);
        Assert.NotNull(service.Void(data, first));

        IndiaSettlementDraft again = settlement.Draft(data, amit, Request())!;

        Assert.Null(again.SettledBy);
        Assert.Equal(2_862m, again.LeavePay);
        Assert.Equal(6m, again.Settlement.LeaveDays);
        Assert.Equal(20_407m, again.Line!.NetPay);
    }

    [Fact]
    public void BonusCountsTheMonthsPaidBeforeArgoBooks()
    {
        IndiaPayrollRateService rates = Rates();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), rates);
        CompanyData data = IndiaSampleStaff.Company();
        data.Settings.Company.IndiaPayroll!.MinimumWage = 13_450m;
        foreach (Employee employee in data.Employees)
        {
            var year = new IndiaTaxYearDetails { TaxYear = "2026-27" };
            for (var month = new DateTime(2026, 4, 1); month < new DateTime(2026, 12, 1); month = month.AddMonths(1))
            {
                if (employee.StartDate <= month)
                    year.PaidBeforeArgo.Add(new IndiaEarlierMonth { Month = month, Gross = employee.India!.SalaryOn(month)!.MonthlyGross });
            }

            employee.India!.TaxYears.Add(year);
        }

        PayRun december = service.CreateDraft(data, YearEnd, new DateTime(2026, 12, 1), YearEnd)!;
        IndiaSampleStaff.EnterDecember(december);
        service.Recalculate(data, december);
        december.Status = PayRunStatus.Approved;
        data.PayRuns.Add(december);
        var table = rates.GetForDate(YearEnd)!;

        var owed = data.Employees.ToDictionary(e => e.Name, e => IndiaLeaving.Bonus(data, e, table, YearEnd, IndiaLeaving.OneTwelfthPercent).Owed);

        Assert.Equal(10_088m, owed["Sneha Joshi"]);
        Assert.Equal(9_300m, owed["Amit Shinde"]);
        Assert.Equal(10_088m, owed["Vikas More"]);
        Assert.Equal(8_625m, owed["Meena Gaikwad"]);
    }

    [Fact]
    public void LeavingBeforeLastYearsBonusIsPaidPaysItInTheSettlement()
    {
        IndiaPayrollRateTable next = IndiaTaxTestData.Edition();
        next.EditionId = "IN-2027-28";
        next.EffectiveFrom = new DateTime(2027, 4, 1);
        next.EffectiveTo = new DateTime(2028, 3, 31);
        var rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache), IndiaRateTestData.Embedded(IndiaTaxTestData.Edition(), next), _ => []);
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), rates);
        CompanyData data = Shop(service, new DateTime(2027, 5, 1));
        var settlement = new IndiaFinalSettlement(rates);
        Employee amit = Amit(data);
        var lastDay = new DateTime(2027, 5, 14);

        IndiaSettlementDraft draft = settlement.Draft(data, amit, Request(lastDay: lastDay))!;

        // Twelve months of 12,400 in 2026-27 are 1,48,800, a twelfth of which is 12,400; April and half of May 2027 give this year's bonus.
        PayRunLine line = draft.Line!;
        Assert.Equal(12_400m, line.India!.Earnings.Where(e => e.ComponentId == IndiaSalaryComponent.SettlementPreviousBonusId).Sum(e => e.Amount));
        Assert.Equal("2026-27", draft.Settlement.PreviousBonusYear);
        Assert.Contains("Bonus for 2026-27 (8.33%)", Labels(IndiaSettlementStatements.For(data, draft.Run!, line)));

        settlement.Approve(data, draft.Run!, amit);

        Assert.Equal(0m, IndiaLeaving.Bonus(data, amit, rates.GetForDate(new DateTime(2027, 3, 31))!, new DateTime(2027, 3, 31), IndiaLeaving.OneTwelfthPercent).Owed);
    }

    [Fact]
    public void ServiceCountsTheLastDay()
    {
        Assert.Equal(new IndiaServiceLength(3, 10, 6), IndiaLeaving.ServiceBetween(new DateTime(2023, 3, 10), LastDay));
        Assert.Equal(8, IndiaLeaving.GratuityYears(new IndiaServiceLength(7, 7, 0)));
        Assert.Equal(7, IndiaLeaving.GratuityYears(new IndiaServiceLength(7, 6, 0)));
        Assert.Equal(8, IndiaLeaving.GratuityYears(new IndiaServiceLength(7, 6, 1)));
    }
}
