using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Record payments for Fynbos Bakery on 5 January 2027: December's runs owed, November's paid on 4 December 2026.</summary>
[Collection("ModalViewModels")]
public class ZaRemittanceModalViewModelTests : ModalViewModelTestBase
{
    private const string DecemberPrn = "7230767891L26120043";
    private const string NovemberPrn = "7230767891L26110043";

    private static readonly DateTime Today = new(2027, 1, 5);

    private readonly CompanyData _bakery = ZaOwedTestRuns.DecemberCompany();

    public ZaRemittanceModalViewModelTests()
    {
        PayNovember(_bakery);
    }

    private ZaRemittanceModalViewModel Open(string? agencyId = null, DateTime? month = null)
    {
        var window = new ZaRemittanceModalViewModel(() => _bakery, () => Today, ZaOwedTestRuns.EditionFor);
        window.Open(agencyId, month);
        return window;
    }

    [Fact]
    public void Open_ShowsDecembersFourPaymentsAndWhatNovemberPaid()
    {
        var window = Open();

        Assert.True(window.IsOpen);
        Assert.Equal(
            [("SARS: EMP201 December 2026", "Due Thu 7 Jan 2027", "R28,392.98"),
             ("Protea Umbrella Pension Fund, December 2026", "Due Thu 7 Jan 2027", "R9,750.00"),
             ("Protea Umbrella Provident Fund, December 2026", "Due Thu 7 Jan 2027", "R2,800.00"),
             ("Protea Medical Scheme, December 2026", "Due Thu 7 Jan 2027", "R10,000.00")],
            window.OwedRows.Select(r => (r.Title, r.StatusText, r.AmountText)));
        Assert.Equal("PAYE 27,429.71 · UIF 1,455.76 · SDL 1,592.51 · less ETI 2,085.00", window.OwedRows[0].Breakdown);
        Assert.False(window.OwedRows[1].HasBreakdown);

        Assert.Equal(
            [("SARS: EMP201 November 2026", "Paid 2026-12-04", NovemberPrn, "R21,369.37"),
             ("Protea Umbrella Pension Fund, November 2026", "Paid 2026-12-04", "", "R9,750.00")],
            window.PaidRows.Select(r => (r.Title, r.StatusText, r.ReferenceText, r.AmountText)));
    }

    [Fact]
    public void Open_SelectsSarsAndAsksForThePrn()
    {
        var window = Open();

        Assert.Same(window.OwedRows[0], window.Selected);
        Assert.True(window.OwedRows[0].IsSelected);
        Assert.Equal("SARS: EMP201 December 2026", window.SelectedTitle);
        Assert.Equal("Payment reference number (PRN)", window.ReferenceLabel);
        Assert.True(window.ShowsPrnHelp);
        Assert.Equal(Today, window.PaidOn!.Value.Date);
        Assert.Equal(string.Empty, window.Reference);
        Assert.Null(window.PenaltyAndInterest);
    }

    [Fact]
    public void AFundAsksForAReferenceWithNoHelp()
    {
        var window = Open(ZaOwedTestRuns.Provident, ZaOwedTestRuns.December);

        Assert.Equal("Protea Umbrella Provident Fund, December 2026", window.SelectedTitle);
        Assert.Equal("Reference", window.ReferenceLabel);
        Assert.False(window.ShowsPrnHelp);

        window.OwedRows[3].IsSelected = true;

        Assert.Same(window.OwedRows[3], window.Selected);
        Assert.False(window.OwedRows[2].IsSelected);
    }

    [Fact]
    public void RecordingSars_WritesOneExpense_MovesTheRowToPaid_AndUndoMovesItBack()
    {
        var window = Open();
        var recorded = 0;
        window.Recorded += (_, _) => recorded++;
        int expensesBefore = _bakery.Expenses.Count;

        window.PaidOn = new DateTimeOffset(new DateTime(2027, 1, 5));
        window.Reference = DecemberPrn;
        window.RecordCommand.Execute(null);

        Assert.Null(window.Error);
        Assert.Equal(1, recorded);
        Assert.Equal(expensesBefore + 1, _bakery.Expenses.Count);
        Expense expense = _bakery.Expenses.Last();
        Assert.Equal(("Payroll remittance - SARS", 28_392.98m, new DateTime(2027, 1, 5)), (expense.Description, expense.Total, expense.Date));
        Assert.Equal(3, window.OwedRows.Count);
        Assert.DoesNotContain(window.OwedRows, r => r.Owed.AgencyId == ZaStatutoryCodes.SarsAgency);
        Assert.Equal(("SARS: EMP201 December 2026", "Paid 2027-01-05", DecemberPrn, "R28,392.98"),
            (window.PaidRows[0].Title, window.PaidRows[0].StatusText, window.PaidRows[0].ReferenceText, window.PaidRows[0].AmountText));
        Assert.Equal("Protea Umbrella Pension Fund, December 2026", window.SelectedTitle);
        Assert.Equal(string.Empty, window.Reference);

        Undo();

        Assert.Equal(2, recorded);
        Assert.Equal(expensesBefore, _bakery.Expenses.Count);
        Assert.Equal(4, window.OwedRows.Count);
        Assert.Equal("SARS: EMP201 December 2026", window.OwedRows[0].Title);
        Assert.DoesNotContain(window.PaidRows, r => r.Title == "SARS: EMP201 December 2026");
        Assert.DoesNotContain(_bakery.ZaPayrollFilings!.Payments, p => p.Reference == DecemberPrn);

        Redo();

        Assert.Equal(3, recorded);
        Assert.Equal(expensesBefore + 1, _bakery.Expenses.Count);
        Assert.Equal("SARS: EMP201 December 2026", window.PaidRows[0].Title);
    }

    [Fact]
    public void APrnIsCheckedForLength_AndTheDayCantBeAfterToday()
    {
        var window = Open();
        int expensesBefore = _bakery.Expenses.Count;

        window.Reference = "7230767891L2612004";
        window.RecordCommand.Execute(null);
        Assert.Equal("A PRN is 19 characters.", window.Error);

        window.Reference = DecemberPrn;
        window.PaidOn = new DateTimeOffset(Today.AddDays(1));
        window.RecordCommand.Execute(null);
        Assert.Equal("The day you paid can't be after today.", window.Error);

        window.PaidOn = null;
        window.RecordCommand.Execute(null);
        Assert.Equal("Choose the day you paid.", window.Error);

        Assert.Equal(expensesBefore, _bakery.Expenses.Count);
        Assert.Equal(4, window.OwedRows.Count);
    }

    [Fact]
    public void AFundPaidLate_WritesItsPenaltyAndInterestAsAnExpenseOfItsOwn()
    {
        var window = Open(ZaOwedTestRuns.Pension, ZaOwedTestRuns.December);
        int expensesBefore = _bakery.Expenses.Count;

        window.PenaltyAndInterest = 150.00m;
        window.RecordCommand.Execute(null);

        Assert.Equal(expensesBefore + 2, _bakery.Expenses.Count);
        Assert.Equal(
            [("Payroll remittance - Protea Umbrella Pension Fund", 9_750.00m), ("Protea Umbrella Pension Fund penalty and interest", 150.00m)],
            _bakery.Expenses.Skip(expensesBefore).Select(e => (e.Description, e.Total)));

        Undo();

        Assert.Equal(expensesBefore, _bakery.Expenses.Count);
    }

    [Fact]
    public void ASubmittedEmp201sPrnIsFilledIn()
    {
        ZaEmp201.MarkSubmitted(_bakery, ZaEmp201.For(_bakery, ZaOwedTestRuns.December, ZaOwedTestRuns.EditionFor), DecemberPrn, Today);

        var window = Open();

        Assert.Equal(DecemberPrn, window.Reference);
    }

    [Fact]
    public void ClosingForACompanyChange_DropsTheRowsAndWhatWasTyped()
    {
        var window = Open();
        window.Reference = DecemberPrn;

        window.CloseForCompanyChange();

        Assert.False(window.IsOpen);
        Assert.Empty(window.OwedRows);
        Assert.Empty(window.PaidRows);
        Assert.Null(window.Selected);
        Assert.Equal(string.Empty, window.Reference);
    }

    /// <summary>A November run paid on 4 December 2026: SARS 21,369.37 with its PRN and the pension fund 9,750.00.</summary>
    private static void PayNovember(CompanyData data)
    {
        Employee naledi = ZaOwedTestRuns.Find(data, "Naledi");
        ZaOwedTestRuns.Approve(data, new PayRun
        {
            Id = "PR-20261125-M",
            PayDate = new DateTime(2026, 11, 25),
            PeriodStart = new DateTime(2026, 11, 1),
            PeriodEnd = new DateTime(2026, 11, 30),
            RateEditionId = "ZA-2027",
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = naledi.Id,
                    EmployeeName = naledi.Name,
                    PayPeriodsPerYear = 12,
                    Za = new ZaPayLine
                    {
                        Frequency = PayFrequency.Monthly,
                        PeriodsInYear = 12,
                        TaxYear = 2027,
                        Statutory =
                        [
                            ZaOwedTestRuns.Sars(ZaStatutoryCodes.Paye, 21_369.37m, 0m, 0m),
                            new PayrollStatutoryLine
                            {
                                Code = ZaStatutoryCodes.Pension,
                                Name = ZaStatutoryCodes.PensionName,
                                AgencyId = ZaOwedTestRuns.Pension,
                                AgencyName = "Protea Umbrella Pension Fund",
                                Employee = 4_875.00m,
                                Employer = 4_875.00m,
                            },
                        ],
                    },
                },
            ],
        });

        DateTime paidOn = new(2026, 12, 4);
        foreach (ZaAgencyOwed owed in ZaRemittances.Owed(data, new DateTime(2026, 11, 30), ZaOwedTestRuns.EditionFor).Where(o => !o.IsPaid))
        {
            ZaRemittances.Record(data, owed, new ZaPaymentDetails(paidOn, owed.AgencyId == ZaStatutoryCodes.SarsAgency ? NovemberPrn : null, 0m));
        }
    }
}
