using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Record what you paid on the bakery after December 2026's run, with October's and November's payments recorded as design 3.2 has them.</summary>
public class SgRemittanceModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime LastDayOf2026 = new(2026, 12, 31);
    private static readonly DateTime January20 = new(2027, 1, 20);

    private static PayrollReleaseScope Singapore() => new(ZaPayrollRelease.Ready, singapore: true);

    private static SgRemittanceModalViewModel Open(DateTime asOf)
    {
        var window = new SgRemittanceModalViewModel(SgSampleRuns.Rates, asOf);
        window.Open();
        return window;
    }

    private static decimal Owing(CompanyData data) => PayrollBooks.OwingAsOf(data, new DateTime(2027, 1, 14)).Sum(o => o.Amount);

    [Fact]
    public void DecembersCardsShowWhatIsOwedAndNovembersShowPaid()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        SgRemittanceModalViewModel window = Open(LastDayOf2026);

        Assert.True(window.IsOpen);
        Assert.Equal(4, window.Cards.Count);

        SgPaymentCard cpf = window.Cards[0];
        Assert.Equal("CPF Board · CPF, funds and SDL · December 2026", cpf.Title);
        Assert.Equal("S$14,231.50", cpf.AmountText);
        Assert.Equal("Due Thursday 14 January 2027", cpf.StatusText);
        Assert.Equal("CPF 14,103.00 · MBMF 48.00 · SINDA 9.00 · CDAC 4.50 · ECF 4.00 · SDL 63.00", cpf.Breakdown);
        Assert.True(cpf.HasFileButton);
        Assert.True(cpf.CanRecord);
        Assert.False(cpf.ShowsInterest);

        SgPaymentCard muis = window.Cards[1];
        Assert.Equal("MUIS · MBMF paid directly · December 2026", muis.Title);
        Assert.Equal("S$6.50", muis.AmountText);
        Assert.Equal("Due Thursday 14 January 2027", muis.StatusText);
        Assert.Equal("Rizal bin Hamzah has no NRIC, so his MBMF goes to MUIS, not CPF.", muis.Note);
        Assert.Equal("Cheque or reference", muis.ReferenceLabel);
        Assert.False(muis.HasFileButton);

        Assert.Equal(("CPF Board · November 2026", "S$8,449.50", "Paid 14-12-2026"), (window.Cards[2].Title, window.Cards[2].AmountText, window.Cards[2].StatusText));
        Assert.Equal(("MUIS · November 2026", "S$4.50", "Paid 14-12-2026"), (window.Cards[3].Title, window.Cards[3].AmountText, window.Cards[3].StatusText));
        Assert.True(window.Cards[2].IsRecorded);
        Assert.False(window.Cards[2].CanRecord);
    }

    [Fact]
    public void RecordingCpfOnTheDueDateClearsWhatIsOwed()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        SgRemittanceModalViewModel window = Open(new DateTime(2027, 1, 14));
        Assert.Equal(14_238.00m, Owing(data));

        SgPaymentCard cpf = window.Cards[0];
        Assert.False(cpf.ShowsInterest);
        cpf.Reference = "EZP-0114";
        cpf.RecordCommand.Execute(null);

        Expense expense = Assert.Single(data.Expenses, e => e.Description.Contains("CPF Board", StringComparison.Ordinal) && e.Date.Year == 2027);
        Assert.Equal(14_231.50m, expense.Total);
        Assert.Equal(6.50m, Owing(data));
        Assert.Equal("CPF Board · December 2026", window.Cards.First(c => c.IsRecorded).Title);
        Assert.Equal("Paid 14-01-2027 · Reference EZP-0114", window.Cards.First(c => c.IsRecorded).StatusText);
        Assert.Equal("MUIS · MBMF paid directly · December 2026", window.Cards[0].Title);

        Undo();
        Assert.Equal(14_238.00m, Owing(data));
        Assert.Equal("CPF Board · CPF, funds and SDL · December 2026", window.Cards[0].Title);

        Redo();
        Assert.Equal(6.50m, Owing(data));
    }

    [Fact]
    public void PayingOnTwentiethJanuaryAddsInterestAsItsOwnExpense()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        SgRemittanceModalViewModel window = Open(January20);

        SgPaymentCard cpf = window.Cards[0];
        Assert.Equal("Overdue since Thursday 14 January 2027", cpf.StatusText);
        Assert.True(cpf.IsOverdue);
        Assert.True(cpf.ShowsInterest);
        Assert.Equal("Late payment interest: S$129.00 (1.5% a month, at least S$5.00). Argo Books records it as its own expense.", cpf.InterestLine);
        Assert.Equal("129.00", cpf.Interest);
        Assert.False(window.Cards[1].ShowsInterest);

        int before = data.Expenses.Count;
        cpf.RecordCommand.Execute(null);

        List<Expense> added = [.. data.Expenses.Skip(before)];
        Assert.Equal(2, added.Count);
        Assert.Equal(14_231.50m, added[0].Total);
        Assert.Equal(129m, added[1].Total);
        Assert.DoesNotContain(added[1].Id, PayrollBooks.ExpenseIds(data));
        PayrollPayment payment = data.SgPayrollFilings!.Payments.Single(p => p.ExpenseId == added[0].Id);
        Assert.Equal(129m, payment.Interest);
        Assert.Equal(added[1].Id, payment.InterestExpenseId);
    }

    [Fact]
    public void TheInterestCanBeChangedToMatchCpfBoardsNotice()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        SgRemittanceModalViewModel window = Open(January20);
        SgPaymentCard cpf = window.Cards[0];

        cpf.Interest = "abc";
        cpf.RecordCommand.Execute(null);
        Assert.Equal("Enter the interest as a number of zero or more.", cpf.Error);

        cpf.Interest = "130";
        cpf.RecordCommand.Execute(null);
        Assert.Equal(130m, data.SgPayrollFilings!.Payments.Single(p => p.PeriodStart == SgSampleStaff.December && p.AgencyId == SgAgencies.Cpf).Interest);
    }

    [Fact]
    public void PickingAnEarlierPaidOnDateTakesTheInterestAway()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        SgRemittanceModalViewModel window = Open(January20);
        SgPaymentCard cpf = window.Cards[0];

        cpf.PaidOn = new DateTimeOffset(new DateTime(2027, 1, 14));

        Assert.False(cpf.ShowsInterest);
        Assert.Equal(string.Empty, cpf.Interest);
    }

    [Fact]
    public void APaidOnDateAfterTodayIsRefused()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        SgRemittanceModalViewModel window = Open(LastDayOf2026);
        SgPaymentCard cpf = window.Cards[0];
        int before = data.Expenses.Count;

        cpf.PaidOn = new DateTimeOffset(new DateTime(2027, 1, 2));
        cpf.RecordCommand.Execute(null);

        Assert.Equal("The day you paid can't be after today.", cpf.Error);
        Assert.Equal(before, data.Expenses.Count);
    }
}

/// <summary>The bakery with October to December 2026 run through the engine and approved, and October's and November's CPF and MUIS paid and submitted.</summary>
internal static class SgWindowSample
{
    public static CompanyData Load(bool withRizalLeaving = false)
    {
        CompanyData data = SgSampleStaff.Company();
        var service = new SgPayrollService(rates: SgSampleRuns.Rates);
        Approve(service, data, SgSampleStaff.October, SgSampleStaff.OctoberPayDate, null);
        Approve(service, data, SgSampleStaff.November, SgSampleStaff.NovemberPayDate, null);
        Approve(service, data, SgSampleStaff.December, SgSampleStaff.DecemberPayDate, SgSampleStaff.EnterDecember);
        SgSampleRuns.PayOctoberAndNovember(data);
        data.SgPayrollFilings!.Returns.Add(new PayrollFiledReturn { Kind = SgFilingKinds.EzPay, Key = "2026-10|01", FiledOn = new DateTime(2026, 11, 13) });
        data.SgPayrollFilings.Returns.Add(new PayrollFiledReturn { Kind = SgFilingKinds.EzPay, Key = "2026-11|01", FiledOn = new DateTime(2026, 12, 14) });
        if (withRizalLeaving)
            SgSampleStaff.SetRizalLeaving(data.Employees.Single(e => e.Id == SgSampleStaff.RizalId));

        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return data;
    }

    private static void Approve(SgPayrollService service, CompanyData data, DateTime month, DateTime payDate, Action<PayRunLine>? enter)
    {
        PayRun run = service.CreateDraft(data, month, payDate)!;
        foreach (PayRunLine line in run.Lines)
        {
            if (line.EmployeeId == SgSampleStaff.DanielId)
                line.Sg!.Hours = 96m;
            enter?.Invoke(line);
        }

        service.Recalculate(data, run);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
    }
}
