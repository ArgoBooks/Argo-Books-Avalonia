using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>What Fynbos Bakery's December 2026 pay runs owe SARS and the funds, and recording that it paid them.</summary>
public class ZaRemittancesTests
{
    private const string Prn = "7230767891L26120043";

    private static readonly DateTime Today = new(2027, 1, 4);

    private static readonly DateTime PaidOn = new(2027, 1, 5);

    private readonly CompanyData _bakery = ZaOwedTestRuns.DecemberCompany();

    private IReadOnlyList<ZaAgencyOwed> Owed() => ZaRemittances.Owed(_bakery, Today, ZaOwedTestRuns.EditionFor);

    private ZaAgencyOwed Unpaid(string agencyId) => Owed().Single(o => o.AgencyId == agencyId && !o.IsPaid);

    private static decimal Owing(CompanyData data, DateTime date) => PayrollBooks.OwingAsOf(data, date).Sum(o => o.Amount);

    [Fact]
    public void DecemberOwesSarsTheEmp201AndEachFundItsContributions()
    {
        IReadOnlyList<ZaAgencyOwed> owed = Owed();

        Assert.Equal(
            [ZaStatutoryCodes.SarsAgency, ZaOwedTestRuns.Pension, ZaOwedTestRuns.Provident, ZaOwedTestRuns.Medical],
            owed.Select(o => o.AgencyId));
        Assert.All(owed, o => Assert.Equal(ZaOwedTestRuns.December, o.Month));
        Assert.All(owed, o => Assert.Equal(new DateTime(2027, 1, 7), o.Due));
        Assert.All(owed, o => Assert.Null(o.Payment));

        ZaAgencyOwed sars = owed[0];
        Assert.Equal(ZaStatutoryCodes.SarsName, sars.AgencyName);
        Assert.Equal(28_392.98m, sars.Amount);
        Assert.Equal(27_429.71m, sars.ByCode[ZaStatutoryCodes.Paye]);
        Assert.Equal(1_455.76m, sars.ByCode[ZaStatutoryCodes.Uif]);
        Assert.Equal(1_592.51m, sars.ByCode[ZaStatutoryCodes.Sdl]);
        Assert.Equal(-2_085.00m, sars.ByCode[ZaStatutoryCodes.Eti]);
        Assert.Equal(6, sars.Runs.Count);

        Assert.Equal(("Protea Umbrella Pension Fund", 9_750.00m), (owed[1].AgencyName, owed[1].Amount));
        Assert.Equal(("Protea Umbrella Provident Fund", 2_800.00m), (owed[2].AgencyName, owed[2].Amount));
        Assert.Equal(("Protea Medical Scheme", 10_000.00m), (owed[3].AgencyName, owed[3].Amount));
        Assert.Single(owed[1].Runs);
    }

    [Fact]
    public void JanuarysEmp201IsDueOnTheFridayBeforeTheSeventh()
    {
        ZaPayrollSetup setup = _bakery.Settings.Company.ZaPayroll!;

        Assert.Equal(new DateTime(2027, 2, 5),
            ZaRemittances.DueDate(ZaStatutoryCodes.SarsAgency, new DateTime(2027, 1, 1), setup, ZaOwedTestRuns.EditionFor(new DateTime(2027, 1, 31))!));
    }

    [Fact]
    public void AFundsOwnDueDayOnASundayMovesToTheFridayBefore()
    {
        _bakery.Settings.Company.ZaPayroll!.Fund("pension")!.DueDay = 10;

        Assert.Equal(new DateTime(2027, 1, 8), Unpaid(ZaOwedTestRuns.Pension).Due);
    }

    [Fact]
    public void RunsPaidAfterTheDayAreLeftOut()
    {
        ZaAgencyOwed sars = ZaRemittances.Owed(_bakery, new DateTime(2026, 12, 30), ZaOwedTestRuns.EditionFor).Single(o => o.AgencyId == ZaStatutoryCodes.SarsAgency);

        Assert.Equal(28_392.98m - 953.40m, sars.Amount);
        Assert.Equal(5, sars.Runs.Count);
    }

    [Fact]
    public void RecordingSarsWritesOneExpenseLinksEveryRunAndKeepsThePayment()
    {
        decimal owingBefore = Owing(_bakery, PaidOn);

        ZaRemittanceRecorded recorded = ZaRemittances.Record(_bakery, Unpaid(ZaStatutoryCodes.SarsAgency), new ZaPaymentDetails(PaidOn, Prn, 0m));

        Expense expense = recorded.Expense;
        Assert.Equal(28_392.98m, expense.Total);
        Assert.Equal(PaidOn, expense.Date);
        Assert.Equal("Payroll remittance - SARS", expense.Description);
        Assert.Equal(Prn, expense.ReferenceNumber);
        Assert.Equal("ZAR", expense.OriginalCurrency);
        Assert.Single(_bakery.Expenses);
        Assert.Null(recorded.Interest);

        Assert.All(ZaOwedTestRuns.DecemberRuns(_bakery), r => Assert.Equal(expense.Id, r.ZaRemittanceExpenseIds![ZaStatutoryCodes.SarsAgency]));
        Assert.Equal(6, recorded.Runs.Count);
        Assert.All(recorded.Runs, r => Assert.Null(r.PreviousExpenseId));

        PayrollPayment payment = Assert.Single(_bakery.ZaPayrollFilings!.Payments);
        Assert.Same(payment, recorded.Payment);
        Assert.Equal((ZaStatutoryCodes.SarsAgency, ZaOwedTestRuns.December, new DateTime(2026, 12, 31)), (payment.AgencyId, payment.PeriodStart, payment.PeriodEnd));
        Assert.Equal((PaidOn, 28_392.98m, Prn, expense.Id), (payment.PaidOn, payment.Amount, payment.Reference, payment.ExpenseId));
        Assert.Equal(0m, payment.Interest);
        Assert.Null(payment.InterestExpenseId);

        Assert.Equal(owingBefore - 28_392.98m, Owing(_bakery, PaidOn));
        Assert.Contains(expense.Id, PayrollBooks.ExpenseIds(_bakery));

        ZaAgencyOwed paid = Owed().Single(o => o.AgencyId == ZaStatutoryCodes.SarsAgency);
        Assert.True(paid.IsPaid);
        Assert.Same(payment, paid.Payment);
        Assert.Equal(28_392.98m, paid.Amount);
        Assert.Equal(3, Owed().Count(o => !o.IsPaid));
    }

    [Fact]
    public void AFundPaymentIsNamedForTheFund()
    {
        ZaRemittanceRecorded recorded = ZaRemittances.Record(_bakery, Unpaid(ZaOwedTestRuns.Medical), new ZaPaymentDetails(PaidOn, "PMS-55031", 0m));

        Assert.Equal("Payroll remittance - Protea Medical Scheme", recorded.Expense.Description);
        Assert.Equal(10_000.00m, recorded.Expense.Total);
        Assert.Equal(recorded.Expense.Id, ZaOwedTestRuns.DecemberRuns(_bakery).Single(ZaOwedTestRuns.IsMonthly).ZaRemittanceExpenseIds![ZaOwedTestRuns.Medical]);
    }

    [Fact]
    public void PenaltyAndInterestIsItsOwnOrdinaryExpense()
    {
        ZaRemittanceRecorded recorded = ZaRemittances.Record(_bakery, Unpaid(ZaStatutoryCodes.SarsAgency), new ZaPaymentDetails(PaidOn, Prn, 150.00m));

        Expense interest = recorded.Interest!;
        Assert.Equal(150.00m, interest.Total);
        Assert.Equal("SARS penalty and interest", interest.Description);
        Assert.Equal(PaidOn, interest.Date);
        Assert.Equal(2, _bakery.Expenses.Count);
        Assert.Equal(28_392.98m, recorded.Expense.Total);
        Assert.NotEqual(recorded.Expense.Id, interest.Id);
        Assert.DoesNotContain(interest.Id, PayrollBooks.ExpenseIds(_bakery));
        Assert.Equal((150.00m, interest.Id), (recorded.Payment.Interest, recorded.Payment.InterestExpenseId));
    }

    [Fact]
    public void UndoTakesEverythingBackAndRedoPutsItBack()
    {
        decimal owingBefore = Owing(_bakery, PaidOn);
        ZaRemittanceRecorded recorded = ZaRemittances.Record(_bakery, Unpaid(ZaStatutoryCodes.SarsAgency), new ZaPaymentDetails(PaidOn, Prn, 150.00m));

        ZaRemittances.Undo(_bakery, recorded);

        Assert.Empty(_bakery.Expenses);
        Assert.Null(_bakery.ZaPayrollFilings);
        Assert.All(_bakery.PayRuns, r => Assert.Null(r.ZaRemittanceExpenseIds));
        Assert.Equal(owingBefore, Owing(_bakery, PaidOn));
        Assert.Equal(28_392.98m, Unpaid(ZaStatutoryCodes.SarsAgency).Amount);

        ZaRemittances.Redo(_bakery, recorded);

        Assert.Equal([recorded.Expense.Id, recorded.Interest!.Id], _bakery.Expenses.Select(e => e.Id));
        Assert.Same(recorded.Payment, Assert.Single(_bakery.ZaPayrollFilings!.Payments));
        Assert.All(ZaOwedTestRuns.DecemberRuns(_bakery), r => Assert.Equal(recorded.Expense.Id, r.ZaRemittanceExpenseIds![ZaStatutoryCodes.SarsAgency]));
        Assert.Equal(owingBefore - 28_392.98m, Owing(_bakery, PaidOn));
        Assert.DoesNotContain(Owed(), o => o.AgencyId == ZaStatutoryCodes.SarsAgency && !o.IsPaid);
    }

    [Fact]
    public void UndoKeepsTheFundPaymentOfTheSameRun()
    {
        ZaRemittanceRecorded pension = ZaRemittances.Record(_bakery, Unpaid(ZaOwedTestRuns.Pension), new ZaPaymentDetails(PaidOn, null, 0m));
        ZaRemittanceRecorded sars = ZaRemittances.Record(_bakery, Unpaid(ZaStatutoryCodes.SarsAgency), new ZaPaymentDetails(PaidOn, Prn, 0m));

        ZaRemittances.Undo(_bakery, sars);

        PayRun monthly = ZaOwedTestRuns.DecemberRuns(_bakery).Single(ZaOwedTestRuns.IsMonthly);
        Assert.Equal(pension.Expense.Id, Assert.Single(monthly.ZaRemittanceExpenseIds!).Value);
        Assert.Same(pension.Payment, Assert.Single(_bakery.ZaPayrollFilings!.Payments));
    }

    [Fact]
    public void AnUnpaidVoidedRunAndItsReversalOweNothing()
    {
        ZaOwedTestRuns.Void(_bakery, _bakery.PayRuns.Single(r => r.PayDate == ZaOwedTestRuns.NewYearWeek));

        ZaAgencyOwed sars = Unpaid(ZaStatutoryCodes.SarsAgency);

        Assert.Equal(28_392.98m - 953.40m, sars.Amount);
        Assert.Equal(5, sars.Runs.Count);
    }

    [Fact]
    public void AVoidAfterPayingLeavesTheCreditInItsMonth()
    {
        ZaRemittances.Record(_bakery, Unpaid(ZaStatutoryCodes.SarsAgency), new ZaPaymentDetails(PaidOn, Prn, 0m));

        ZaOwedTestRuns.Void(_bakery, _bakery.PayRuns.Single(r => r.PayDate == ZaOwedTestRuns.NewYearWeek));

        Assert.DoesNotContain(ZaRemittances.Owed(_bakery, PaidOn, ZaOwedTestRuns.EditionFor), o => o.AgencyId == ZaStatutoryCodes.SarsAgency && !o.IsPaid);
        Assert.Equal(28_392.98m, ZaRemittances.Owed(_bakery, PaidOn, ZaOwedTestRuns.EditionFor).Single(o => o.AgencyId == ZaStatutoryCodes.SarsAgency).Amount);
    }

    [Fact]
    public void APaidGroupCannotBeRecordedAgain()
    {
        ZaRemittances.Record(_bakery, Unpaid(ZaStatutoryCodes.SarsAgency), new ZaPaymentDetails(PaidOn, Prn, 0m));
        ZaAgencyOwed paid = Owed().Single(o => o.AgencyId == ZaStatutoryCodes.SarsAgency);

        Assert.Throws<InvalidOperationException>(() => ZaRemittances.Record(_bakery, paid, new ZaPaymentDetails(PaidOn, Prn, 0m)));
    }
}
