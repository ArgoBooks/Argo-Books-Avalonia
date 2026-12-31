using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// What Corrib Bakehouse owes Revenue, NAERSA and Cian's PRSA provider for January 2027 (design 2 Books, 3.4, 6.4, 7.4), and recording that it paid them.
public class IeRemittancesTests
{
    private static readonly DateTime January = new(2027, 1, 1);
    private static readonly DateTime January31 = new(2027, 1, 31);
    private static readonly DateTime February23 = new(2027, 2, 23);

    private static IeDue Owed(IeBooksScene scene, IePayee payee, DateTime periodStart) =>
        IeRemittances.Dues(scene.Data, periodStart.Year, scene.Rates).Single(d => d.Payee == payee && d.PeriodStart == periodStart && !d.IsPaid);

    private static decimal ToAgency(PayRun run, string agencyId) =>
        run.Lines.SelectMany(l => l.Ie!.Statutory).Where(s => s.AgencyId == agencyId).Sum(s => s.Employee + s.Employer);

    [Fact]
    public void January_OwesRevenueTheStatementTotal_ByThe23rdOfFebruary()
    {
        using var scene = new IeBooksScene();

        IeDue revenue = Owed(scene, IePayee.Revenue, January);

        Assert.Equal(("Revenue", 5_020.13m, January31, February23), (revenue.Name, revenue.Amount, revenue.PeriodEnd, revenue.DueOn));
        Assert.Equal(DayOfWeek.Tuesday, revenue.DueOn.DayOfWeek);
        Assert.False(revenue.IsQuarter);
        Assert.Equal([IeAgencies.Revenue], revenue.AgencyIds);
        Assert.Equal(6, revenue.Runs.Count);
        Assert.Equal((2_252.53m, 482.12m, 2_240.48m, 45m),
            (revenue.ByCode[IeStatutoryCodes.IncomeTax], revenue.ByCode[IeStatutoryCodes.Usc], revenue.ByCode[IeStatutoryCodes.Prsi], revenue.ByCode[IeStatutoryCodes.Lpt]));
    }

    [Fact]
    public void Naersa_IsOwedForEachPayDate_By1830ThatDay()
    {
        using var scene = new IeBooksScene();

        List<IeDue> naersa = [.. IeRemittances.Dues(scene.Data, 2027, scene.Rates).Where(d => d.Payee == IePayee.Naersa)];

        Assert.Equal(IeSampleCompany.WeeklyPayDates, naersa.Select(d => d.PeriodStart));
        Assert.Equal([36.30m, 36.30m, 36.30m, 36.30m, 46.38m], naersa.Select(d => d.Amount));
        Assert.All(naersa, d => Assert.Equal((d.PeriodStart, d.PeriodStart.AddHours(18).AddMinutes(30), "NAERSA"), (d.PeriodEnd, d.DueOn, d.Name)));
        Assert.Equal(scene.Week(5), Assert.Single(naersa[4].Runs));
        Assert.Equal((23.19m * 2), naersa[4].ByCode[IeStatutoryCodes.MyFutureFund]);
    }

    [Fact]
    public void CiansPrsaProvider_IsOwedThreeHundred_ByThe21stOfFebruary()
    {
        using var scene = new IeBooksScene();

        IeDue prsa = Owed(scene, IePayee.Pension, January);

        Assert.Equal(("Galway Bay PRSA", 300m, new DateTime(2027, 2, 21)), (prsa.Name, prsa.Amount, prsa.DueOn));
        Assert.Equal([IeAgencies.Pension(IeSampleCompany.CianPrsaId)], prsa.AgencyIds);
        Assert.Equal(scene.January, Assert.Single(prsa.Runs));
    }

    [Fact]
    public void TwoPensionsWithTheSameProvider_AreOnePayment()
    {
        using var scene = new IeBooksScene(weeks: 0, before: data =>
            IeSampleCompany.Employee(data, IeSampleCompany.NiamhId).Ie!.Pensions.Add(new IePension
            {
                Id = "PEN-NIAMH-PRSA",
                Type = IePensionType.Prsa,
                Provider = " galway bay prsa",
                EmployeeKind = IeAmountKind.Percent,
                EmployeeAmount = 4m,
                EmployerKind = IeAmountKind.Percent,
                EmployerAmount = 2m,
            }));
        decimal niamh = ToAgency(scene.January, IeAgencies.Pension("PEN-NIAMH-PRSA"));
        Assert.True(niamh > 0m);

        IeDue prsa = Owed(scene, IePayee.Pension, January);
        Assert.Equal(300m + niamh, prsa.Amount);
        Assert.Equal([IeAgencies.Pension(IeSampleCompany.CianPrsaId), IeAgencies.Pension("PEN-NIAMH-PRSA")], prsa.AgencyIds);

        IeRemittanceRecorded recorded = IeRemittances.RecordPayment(scene.Data, prsa, new DateTime(2027, 2, 19), null, 0m)!;

        Assert.Equal(300m + niamh, recorded.Expense.Total);
        Assert.Equal(recorded.Expense.Id, scene.January.IeRemittanceExpenseIds![IeAgencies.Pension(IeSampleCompany.CianPrsaId)]);
        Assert.Equal(recorded.Expense.Id, scene.January.IeRemittanceExpenseIds![IeAgencies.Pension("PEN-NIAMH-PRSA")]);
        Assert.DoesNotContain(IeRemittances.Outstanding(scene.Data, scene.Rates), d => d.Payee == IePayee.Pension);
    }

    [Fact]
    public void VariableDirectDebit_IsCollectedOnTheThirdLastWorkingDayOfFebruary()
    {
        using var scene = new IeBooksScene();
        scene.Data.Settings.Company.IePayroll!.PayRevenue = IePayRevenue.VariableDirectDebit;

        IeDue revenue = Owed(scene, IePayee.Revenue, January);

        Assert.Equal((5_020.13m, new DateTime(2027, 2, 24)), (revenue.Amount, revenue.DueOn));
        Assert.Equal(DayOfWeek.Wednesday, revenue.DueOn.DayOfWeek);
    }

    [Fact]
    public void Quarterly_IsOnePaymentForTheQuarter_DueThe23rdAfterIt()
    {
        using var scene = new IeBooksScene();
        scene.Data.Settings.Company.IePayroll!.PayRevenue = IePayRevenue.Quarterly;
        PayRun february = IeSampleCompany.Approve(scene.Service, scene.Data, scene.Service.CreateDraft(scene.Data, PayFrequency.Monthly, new DateTime(2027, 2, 26))!);

        IeDue quarter = Assert.Single(IeRemittances.Dues(scene.Data, 2027, scene.Rates), d => d.Payee == IePayee.Revenue);

        Assert.Equal((January, new DateTime(2027, 3, 31), new DateTime(2027, 4, 23)), (quarter.PeriodStart, quarter.PeriodEnd, quarter.DueOn));
        Assert.True(quarter.IsQuarter);
        Assert.Equal(5_020.13m + ToAgency(february, IeAgencies.Revenue), quarter.Amount);
        IeDue owed = IeRemittances.RevenueOwed(scene.Data, new DateTime(2027, 2, 14), scene.Rates)!;
        Assert.Equal((quarter.PeriodStart, quarter.Amount, quarter.DueOn), (owed.PeriodStart, owed.Amount, owed.DueOn));
    }

    [Fact]
    public void RevenueDue_IsX2sDate_ForEachWayOfPaying()
    {
        using var scene = new IeBooksScene(weeks: 0, monthly: false);

        Assert.Equal(February23, IeRemittances.RevenueDue(January, IePayRevenue.RosDebitOrCard, scene.Rates));
        Assert.Equal(new DateTime(2027, 2, 24), IeRemittances.RevenueDue(new DateTime(2027, 1, 29), IePayRevenue.VariableDirectDebit, scene.Rates));
        Assert.Equal(new DateTime(2027, 4, 23), IeRemittances.RevenueDue(new DateTime(2027, 2, 1), IePayRevenue.Quarterly, scene.Rates));
        Assert.Equal(new DateTime(2027, 12, 29), IeRemittances.RevenueDue(new DateTime(2027, 11, 1), IePayRevenue.VariableDirectDebit, scene.Rates));

        // No edition covers 2028 yet, so December's payment follows 2027's days.
        Assert.Equal(new DateTime(2028, 1, 23), IeRemittances.RevenueDue(new DateTime(2027, 12, 1), IePayRevenue.RosDebitOrCard, scene.Rates));
        Assert.Equal(new DateTime(2028, 1, 23), IeRemittances.RevenueDue(new DateTime(2027, 10, 1), IePayRevenue.Quarterly, scene.Rates));
    }

    [Fact]
    public void PayingRevenueLate_ChargesInterestOf0Point0274PercentADay_FromThe14th()
    {
        using var scene = new IeBooksScene();
        IeDue revenue = Owed(scene, IePayee.Revenue, January);

        Assert.Equal(0m, IeRemittances.LateInterest(revenue, February23, scene.Rates).Amount);

        // Tax and Duty Manual 42-04-35A, 18.5: 0.0274% for each day or part of a day, from the 14th once the ROS date of the 23rd is missed.
        IeLateInterest dayLate = IeRemittances.LateInterest(revenue, new DateTime(2027, 2, 24, 15, 0, 0), scene.Rates);
        Assert.Equal((new DateTime(2027, 2, 14), 10, 0.0274m, 13.76m), (dayLate.From, dayLate.Days, dayLate.DailyPercent, dayLate.Amount));
        IeLateInterest march = IeRemittances.LateInterest(revenue, new DateTime(2027, 3, 1), scene.Rates);
        Assert.Equal((15, 20.63m), (march.Days, march.Amount));

        Assert.Equal(0m, IeRemittances.LateInterest(Owed(scene, IePayee.Naersa, IeSampleCompany.January29), new DateTime(2027, 3, 1), scene.Rates).Amount);
        Assert.Equal(0m, IeRemittances.LateInterest(Owed(scene, IePayee.Pension, January), new DateTime(2027, 3, 1), scene.Rates).Amount);
    }

    [Fact]
    public void InterestRunsFromThe14thAfterTheQuarter_AndNotOnADirectDebitCollectedOnTime()
    {
        using var scene = new IeBooksScene();
        scene.Data.Settings.Company.IePayroll!.PayRevenue = IePayRevenue.VariableDirectDebit;
        IeDue debit = Owed(scene, IePayee.Revenue, January);
        Assert.Equal(0m, IeRemittances.LateInterest(debit, new DateTime(2027, 2, 24), scene.Rates).Amount);
        IeLateInterest dayAfter = IeRemittances.LateInterest(debit, new DateTime(2027, 2, 25), scene.Rates);
        Assert.Equal((11, 15.13m), (dayAfter.Days, dayAfter.Amount));

        scene.Data.Settings.Company.IePayroll.PayRevenue = IePayRevenue.Quarterly;
        IeDue quarter = Owed(scene, IePayee.Revenue, January);
        Assert.Equal(0m, IeRemittances.LateInterest(quarter, new DateTime(2027, 4, 23), scene.Rates).Amount);
        IeLateInterest late = IeRemittances.LateInterest(quarter, new DateTime(2027, 4, 30), scene.Rates);
        Assert.Equal((new DateTime(2027, 4, 14), 16, 22.01m), (late.From, late.Days, late.Amount));
    }

    [Fact]
    public void RecordingRevenue_WritesOneExpense_LinksEveryRun_AndClearsWhatIsOwed()
    {
        using var scene = new IeBooksScene();
        CompanyData data = scene.Data;
        Assert.Equal(5_020.13m + 191.58m + 300m, PayrollBooks.OwingAsOf(data, IeSampleCompany.January29).Sum(o => o.Amount));

        IReadOnlyList<Expense> expenses = IeRemittances.Record(data, Owed(scene, IePayee.Revenue, January), February23, " ROS-RDI-0223 ", 0m);

        Expense expense = Assert.Single(expenses);
        Assert.Equal((5_020.13m, February23, "Payroll remittance - Revenue", "ROS-RDI-0223"), (expense.Total, expense.Date, expense.Description, expense.ReferenceNumber));
        Assert.Contains(expense, data.Expenses);
        Assert.Contains(expense.Id, PayrollBooks.ExpenseIds(data));
        Assert.All([.. scene.Weeks, scene.January], run => Assert.Equal(expense.Id, run.IeRemittanceExpenseIds![IeAgencies.Revenue]));
        Assert.Equal(191.58m + 300m, PayrollBooks.OwingAsOf(data, February23).Sum(o => o.Amount));

        PayrollPayment payment = data.IePayrollFilings!.Payments.Single(p => p.ExpenseId == expense.Id);
        Assert.Equal((IeAgencies.Revenue, January, January31, February23, 5_020.13m, "ROS-RDI-0223", 0m, (string?)null),
            (payment.AgencyId, payment.PeriodStart, payment.PeriodEnd, payment.PaidOn, payment.Amount, payment.Reference, payment.Interest, payment.InterestExpenseId));
        IeDue paid = IeRemittances.Dues(data, 2027, scene.Rates).Single(d => d.Payee == IePayee.Revenue);
        Assert.Equal((payment, 5_020.13m, February23), (paid.Paid, paid.Amount, paid.DueOn));
        Assert.Null(IeRemittances.RevenueOwed(data, January, scene.Rates));
    }

    [Fact]
    public void RecordingNaersa_PaysOnePayDate_AndLinksOnlyItsRun()
    {
        using var scene = new IeBooksScene();

        Expense expense = Assert.Single(IeRemittances.Record(scene.Data, Owed(scene, IePayee.Naersa, IeSampleCompany.January29), IeSampleCompany.January29, null, 0m));

        Assert.Equal((46.38m, "Payroll remittance - NAERSA"), (expense.Total, expense.Description));
        Assert.Equal(expense.Id, scene.Week(5).IeRemittanceExpenseIds![IeAgencies.Naersa]);
        Assert.Null(scene.Week(4).IeRemittanceExpenseIds);
        PayrollPayment payment = scene.Data.IePayrollFilings!.Payments.Single();
        Assert.Equal((IeSampleCompany.January29, IeSampleCompany.January29), (payment.PeriodStart, payment.PeriodEnd));
        Assert.Equal(4, IeRemittances.Outstanding(scene.Data, scene.Rates).Count(d => d.Payee == IePayee.Naersa));
    }

    [Fact]
    public void PayingLate_WritesTheInterestAsAnExpenseOfItsOwn()
    {
        using var scene = new IeBooksScene();
        var march = new DateTime(2027, 3, 1);

        IReadOnlyList<Expense> expenses = IeRemittances.Record(scene.Data, Owed(scene, IePayee.Revenue, January), march, null, 20.63m);

        Assert.Equal(2, expenses.Count);
        Assert.Equal((5_020.13m, 20.63m), (expenses[0].Total, expenses[1].Total));
        Assert.Equal(("Revenue late payment interest", march), (expenses[1].Description, expenses[1].Date));
        HashSet<string> payroll = PayrollBooks.ExpenseIds(scene.Data);
        Assert.Contains(expenses[0].Id, payroll);
        Assert.DoesNotContain(expenses[1].Id, payroll);
        PayrollPayment payment = scene.Data.IePayrollFilings!.Payments.Single();
        Assert.Equal((20.63m, expenses[1].Id), (payment.Interest, payment.InterestExpenseId));
    }

    [Fact]
    public void Undo_TakesThePaymentBack_AndRedoPutsItBack()
    {
        using var scene = new IeBooksScene();
        CompanyData data = scene.Data;
        int expensesBefore = data.Expenses.Count;

        IeRemittanceRecorded recorded = IeRemittances.RecordPayment(data, Owed(scene, IePayee.Revenue, January), new DateTime(2027, 3, 1), null, 20.63m)!;
        IeRemittances.Undo(data, recorded);

        Assert.Equal(expensesBefore, data.Expenses.Count);
        Assert.Null(data.IePayrollFilings!.Payments.FirstOrDefault());
        Assert.All([.. scene.Weeks, scene.January], run => Assert.Null(run.IeRemittanceExpenseIds));
        Assert.Equal(5_020.13m, Owed(scene, IePayee.Revenue, January).Amount);

        IeRemittances.Redo(data, recorded);

        Assert.Equal(expensesBefore + 2, data.Expenses.Count);
        Assert.Contains(recorded.Payment, data.IePayrollFilings.Payments);
        Assert.All([.. scene.Weeks, scene.January], run => Assert.Equal(recorded.Expense.Id, run.IeRemittanceExpenseIds![IeAgencies.Revenue]));
        Assert.Null(IeRemittances.RevenueOwed(data, January, scene.Rates));
    }

    [Fact]
    public void UndoingTheSecondPaymentOfAPayDate_KeepsTheFirstLink()
    {
        using var scene = new IeBooksScene();
        IeRemittances.Record(scene.Data, Owed(scene, IePayee.Naersa, IeSampleCompany.January29), IeSampleCompany.January29, null, 0m);
        string first = scene.Week(5).IeRemittanceExpenseIds![IeAgencies.Naersa];
        PayRun bonus = SiobhansBonus(scene);

        IeRemittanceRecorded second = IeRemittances.RecordPayment(scene.Data, Owed(scene, IePayee.Naersa, IeSampleCompany.January29), IeSampleCompany.January29, null, 0m)!;
        Assert.Equal(15m, second.Expense.Total);
        IeRemittances.Undo(scene.Data, second);

        Assert.Equal(first, scene.Week(5).IeRemittanceExpenseIds![IeAgencies.Naersa]);
        Assert.Null(bonus.IeRemittanceExpenseIds);
    }

    [Fact]
    public void ASecondRunAfterPaying_OwesOnlyItsOwnShare()
    {
        using var scene = new IeBooksScene();
        Expense first = Assert.Single(IeRemittances.Record(scene.Data, Owed(scene, IePayee.Revenue, January), February23, null, 0m));

        // E4a's golden figures: Siobhán's 500 bonus in week 5 takes tax 100.00, USC 15.00 and PRSI 21.75 and 57.00.
        PayRun bonus = SiobhansBonus(scene);

        List<IeDue> january = [.. IeRemittances.Dues(scene.Data, 2027, scene.Rates).Where(d => d.Payee == IePayee.Revenue)];
        Assert.Equal([(5_020.13m, true), (193.75m, false)], january.Select(d => (d.Amount, d.IsPaid)));

        Expense extra = Assert.Single(IeRemittances.Record(scene.Data, january[1], February23, null, 0m));
        Assert.Equal(193.75m, extra.Total);
        Assert.Equal(extra.Id, bonus.IeRemittanceExpenseIds![IeAgencies.Revenue]);
        Assert.Equal(first.Id, scene.January.IeRemittanceExpenseIds![IeAgencies.Revenue]);
        Assert.Null(IeRemittances.RecordPayment(scene.Data, january[1], February23, null, 0m));
    }

    [Fact]
    public void ARunVoidedBeforePaying_IsOwedByNeitherItNorItsReversal()
    {
        using var scene = new IeBooksScene();

        scene.Service.Void(scene.Data, scene.Week(5));

        Assert.Equal(5_020.13m - 426.87m, Owed(scene, IePayee.Revenue, January).Amount);
        Assert.DoesNotContain(IeRemittances.Dues(scene.Data, 2027, scene.Rates), d => d.Payee == IePayee.Naersa && d.PeriodStart == IeSampleCompany.January29);
    }

    [Fact]
    public void ARunVoidedAfterPaying_LeavesItsCreditAgainstTheNextPaymentInItsMonth()
    {
        using var scene = new IeBooksScene(weeks: 4);
        IeRemittances.Record(scene.Data, Owed(scene, IePayee.Revenue, January), new DateTime(2027, 1, 28), null, 0m);
        PayRun week5 = IeSampleCompany.Approve(scene.Service, scene.Data, IeSampleCompany.Weekly(scene.Service, scene.Data, IeSampleCompany.January29));

        scene.Service.Void(scene.Data, scene.Week(4));

        Assert.Equal(ToAgency(week5, IeAgencies.Revenue) - ToAgency(scene.Week(4), IeAgencies.Revenue), Owed(scene, IePayee.Revenue, January).Amount);
    }

    [Fact]
    public void Outstanding_ListsEveryUnpaidDue_OldestFirst()
    {
        using var scene = new IeBooksScene();

        IReadOnlyList<IeDue> owed = IeRemittances.Outstanding(scene.Data, scene.Rates);

        Assert.Equal(7, owed.Count);
        Assert.Equal(owed.OrderBy(d => d.DueOn), owed);
        Assert.Equal(5_511.71m, owed.Sum(d => d.Amount));
        Assert.Equal(PayrollBooks.OwingAsOf(scene.Data, IeSampleCompany.January29).Sum(o => o.Amount), owed.Sum(d => d.Amount));
    }

    private static PayRun SiobhansBonus(IeBooksScene scene)
    {
        PayRun bonus = scene.Service.CreateSecondRun(scene.Data, PayFrequency.Weekly, IeSampleCompany.January29, [IeSampleCompany.SiobhanId])!;
        bonus.Lines.Single().Ie!.OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Amount = 500m });
        scene.Service.Recalculate(scene.Data, bonus);
        return IeSampleCompany.Approve(scene.Service, scene.Data, bonus);
    }
}
