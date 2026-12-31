using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>Corrib Bakehouse's payroll rows in the Due dates list on Friday 29 January 2027 (design 6.3 to 6.5, 7.4 and 8.2), weeks 1 to 4 sent and their MyFutureFund paid.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class IePayrollDueDatesTests : IDisposable
{
    private static readonly DateTime Today = IeSampleCompany.January29;
    private static readonly DateTime EndOfYear = new(2027, 12, 31);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-e4b-dates-" + Guid.NewGuid().ToString("N"));

    private readonly IePayrollRateService _rates;

    public IePayrollDueDatesTests()
    {
        _rates = new IePayrollRateService(new UsCachePlatformService(_cache));
    }

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
        GC.SuppressFinalize(this);
    }

    private IReadOnlyList<DueDateRow> Rows(CompanyData data, DateTime? today = null) =>
        new DueDatesService(new IePayrollDueDates(_rates)).Between(data, today ?? Today, EndOfYear);

    /// <summary>The morning of 29 January: weeks 1 to 4 accepted by Revenue and their MyFutureFund paid on each pay date.</summary>
    private IeSubmissionScene Morning()
    {
        var scene = new IeSubmissionScene();
        scene.AcceptWeeksOneToFour();
        foreach (IeDue due in IeRemittances.Dues(scene.Data, 2027, _rates).Where(d => d.Payee == IePayee.Naersa && d.PeriodStart < Today).ToList())
            IeRemittances.Record(scene.Data, due, due.PeriodStart, null, 0m);
        return scene;
    }

    private IeDue Owed(CompanyData data, IePayee payee) => IeRemittances.Outstanding(data, _rates).First(d => d.Payee == payee);

    private static object? Only(DueText text) => Assert.Single(text.Args);

    private static string Arg(DueText text) => ((DueText)Only(text)!).English;

    [Fact]
    public void On29January_TheListHasTodaysTwoSubmissionsAndMyFutureFund_ThenTheStatementThePensionAndRevenue()
    {
        using var _ = new PayrollReleaseScope(ireland: true);
        using IeSubmissionScene scene = Morning();

        IReadOnlyList<DueDateRow> rows = Rows(scene.Data);

        (DateTime, string, decimal?, DueDateTask, string?, DueDateStatus)[] expected =
        [
            (Today, "Upload and pay MyFutureFund contributions by {0}", 46.38m, DueDateTask.Pay, IePayrollDueDates.MyFutureFundOpens, DueDateStatus.DueToday),
            (Today, "Send the {0} payroll to Revenue", null, DueDateTask.File, IePayrollDueDates.SubmissionsOpens, DueDateStatus.DueToday),
            (Today, "Send the {0} payroll to Revenue", null, DueDateTask.File, IePayrollDueDates.SubmissionsOpens, DueDateStatus.DueToday),
            (new DateTime(2027, 2, 14), "Check and accept {0}'s Revenue statement", null, DueDateTask.File, IePayrollDueDates.StatementOpens, DueDateStatus.Open),
            (new DateTime(2027, 2, 21), "Pay {0} for {1} {2}", 300m, DueDateTask.Pay, IePayrollDueDates.StatementOpens, DueDateStatus.Open),
            (new DateTime(2027, 2, 23), "Pay Revenue for {0}", 5_020.13m, DueDateTask.Pay, IePayrollDueDates.StatementOpens, DueDateStatus.Open),
        ];
        Assert.Equal(expected, rows.Select(r => (r.Date, r.What.English, r.Amount, r.Task, r.Opens, r.Status)).ToArray());

        Assert.Equal(("payroll-ie:naersa:2027-01-29", "18:30"), (rows[0].Id, Only(rows[0].What)));
        Assert.Equal(("payroll-ie:submission:" + scene.Week(5).Id, "week {0}", "5"), (rows[1].Id, Arg(rows[1].What), Only((DueText)Only(rows[1].What)!)));
        Assert.Equal(("payroll-ie:submission:" + scene.January.Id, "January"), (rows[2].Id, Arg(rows[2].What)));
        Assert.Equal(("payroll-ie:statement:2027-01", "January"), (rows[3].Id, Arg(rows[3].What)));
        Assert.Equal("payroll-ie:pension:PEN-CIAN-PRSA:2027-01", rows[4].Id);
        Assert.Equal("Galway Bay PRSA", rows[4].What.Args[0]);
        Assert.Equal(("January", "2027"), (((DueText)rows[4].What.Args[1]).English, rows[4].What.Args[2]));
        Assert.Equal(("payroll-ie:revenue:2027-01", "January"), (rows[5].Id, Arg(rows[5].What)));
        Assert.All(rows, r => Assert.Equal(("{0} pay", "January"), (r.For.English, Arg(r.For))));
        Assert.All(rows, r => Assert.Equal(DueDateKind.Payroll, r.Kind));
    }

    [Fact]
    public void OnceSentAcceptedAndPaid_EveryRowIsDone()
    {
        using var _ = new PayrollReleaseScope(ireland: true);
        using IeSubmissionScene scene = Morning();
        scene.Accept(scene.Week(5));
        scene.Accept(scene.January);
        IeMonthlyStatement.MarkAccepted(scene.Data, Today, new DateTime(2027, 2, 9));
        IeRemittances.Record(scene.Data, Owed(scene.Data, IePayee.Naersa), Today, null, 0m);
        IeRemittances.Record(scene.Data, Owed(scene.Data, IePayee.Pension), new DateTime(2027, 2, 19), null, 0m);
        IeRemittances.Record(scene.Data, Owed(scene.Data, IePayee.Revenue), new DateTime(2027, 2, 23), "ROS-0223", 0m);

        IReadOnlyList<DueDateRow> rows = Rows(scene.Data);

        Assert.Equal(6, rows.Count);
        Assert.All(rows, r => Assert.Equal(DueDateStatus.Done, r.Status));
        Assert.Equal(new DateTime(2027, 2, 9), rows.Single(r => r.Id == "payroll-ie:statement:2027-01").DoneOn);
        DueDateRow revenue = rows.Single(r => r.What.English == "Pay Revenue for {0}");
        Assert.Equal(new DateTime(2027, 2, 23), revenue.DoneOn);
        Assert.StartsWith("payroll-ie:revenue:2027-01:", revenue.Id);
    }

    [Fact]
    public void ByVariableDirectDebit_RevenueCollectsOnThe24th_AndQuarterlyPaysTheQuarterByThe23rdOfApril()
    {
        using var _ = new PayrollReleaseScope(ireland: true);
        using IeSubmissionScene scene = Morning();

        scene.Data.Settings.Company.IePayroll!.PayRevenue = IePayRevenue.VariableDirectDebit;
        DueDateRow debit = Rows(scene.Data).Single(r => r.Id.StartsWith("payroll-ie:revenue:", StringComparison.Ordinal));
        Assert.Equal((new DateTime(2027, 2, 24), "Revenue collects the payment for {0} by Direct Debit", 5_020.13m), (debit.Date, debit.What.English, debit.Amount));

        scene.Data.Settings.Company.IePayroll.PayRevenue = IePayRevenue.Quarterly;
        DueDateRow quarter = Rows(scene.Data).Single(r => r.Id.StartsWith("payroll-ie:revenue:", StringComparison.Ordinal));
        Assert.Equal((new DateTime(2027, 4, 23), "Pay Revenue for {0}", "Jan–Mar", "payroll-ie:revenue:2027-Q1"), (quarter.Date, quarter.What.English, Arg(quarter.What), quarter.Id));
        Assert.Equal(("{0} pay", "Jan–Mar"), (quarter.For.English, Arg(quarter.For)));
    }

    [Fact]
    public void ACorrectionWaits_UntilTheMonthsReturnDay_AndADeletionTheDayItIsMade()
    {
        using var _ = new PayrollReleaseScope(ireland: true);
        using IeSubmissionScene scene = Morning();
        scene.Accept(scene.Week(5));
        scene.Accept(scene.January);
        IeSubmission correction = scene.Record(IeCorrections.Correct(scene.Data, scene.Week(5), [new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "6" }], scene.Next(), IeSubmissionScene.AppVersion).Submission!);
        PayRun reversal = scene.Service.Void(scene.Data, scene.Week(4))!;
        IeSubmission deletion = scene.Record(IeCorrections.ForVoid(scene.Data, reversal, scene.Next(), IeSubmissionScene.AppVersion)!);

        IReadOnlyList<DueDateRow> rows = Rows(scene.Data);

        DueDateRow correct = rows.Single(r => r.Id == "payroll-ie:correction:" + correction.SubmissionId);
        Assert.Equal((new DateTime(2027, 2, 14), "Send the correction for the {0} payroll to Revenue", "week {0}", DueDateTask.File, IePayrollDueDates.SubmissionsOpens, DueDateStatus.Ready),
            (correct.Date, correct.What.English, Arg(correct.What), correct.Task, correct.Opens, correct.Status));
        DueDateRow delete = rows.Single(r => r.Id == "payroll-ie:correction:" + deletion.SubmissionId);
        Assert.Equal((Today, "Send the deletion for the {0} payroll to Revenue", "4", DueDateStatus.DueToday),
            (delete.Date, delete.What.English, Only((DueText)Only(delete.What)!), delete.Status));

        IeSubmissionResponseImporter.MarkSent(scene.Data, correction, scene.Next());
        Assert.Equal(DueDateStatus.Done, Rows(scene.Data).Single(r => r.Id == "payroll-ie:correction:" + correction.SubmissionId).Status);
    }

    [Fact]
    public void TheStatement_IsReadyFromThe5th_DoneWhenAccepted_AndGoneOnceItBecameTheReturn()
    {
        using var _ = new PayrollReleaseScope(ireland: true);
        using IeSubmissionScene scene = Morning();
        const string id = "payroll-ie:statement:2027-01";

        Assert.Equal(DueDateStatus.Ready, Rows(scene.Data, new DateTime(2027, 2, 5)).Single(r => r.Id == id).Status);
        Assert.Equal(DueDateStatus.DueToday, Rows(scene.Data, new DateTime(2027, 2, 14)).Single(r => r.Id == id).Status);
        Assert.DoesNotContain(Rows(scene.Data, new DateTime(2027, 2, 15)), r => r.Id == id);

        IeMonthlyStatement.MarkAccepted(scene.Data, Today, new DateTime(2027, 2, 10));
        DueDateRow accepted = Rows(scene.Data, new DateTime(2027, 2, 10)).Single(r => r.Id == id);
        Assert.Equal((DueDateStatus.Done, new DateTime(2027, 2, 10)), (accepted.Status, accepted.DoneOn));
    }

    [Fact]
    public void EnhancedReporting_IsDueByThe14th_OrOnThePaymentDate()
    {
        using var _ = new PayrollReleaseScope(ireland: true);
        using IeSubmissionScene scene = Morning();
        IeSampleCompany.Employee(scene.Data, IeSampleCompany.AoifeId).Ie!.SmallBenefits.Add(new IeSmallBenefit { Date = new DateTime(2027, 1, 15), Description = "One4All voucher", Amount = 500m });

        DueDateRow monthly = Rows(scene.Data).Single(r => r.Id == "payroll-ie:err:ERR-2027-01");
        Assert.Equal((new DateTime(2027, 2, 14), "Enhanced Reporting to Revenue: small benefits, remote working and travel", DueDateTask.File, IePayrollDueDates.SubmissionsOpens, DueDateStatus.Open),
            (monthly.Date, monthly.What.English, monthly.Task, monthly.Opens, monthly.Status));
        Assert.Equal("January", Arg(monthly.For));

        IeErrSubmission file = IeEnhancedReportingFile.For(scene.Data, Today, scene.Rates, scene.Next(), IeSubmissionScene.AppVersion)!;
        IeEnhancedReportingFile.Record(scene.Data, file);
        IeEnhancedReportingFile.MarkSent(scene.Data, file.SubmissionId, scene.Next());
        Assert.Equal(DueDateStatus.Done, Rows(scene.Data).Single(r => r.Id == "payroll-ie:err:ERR-2027-01").Status);

        scene.Data.Settings.Company.IePayroll!.ErrTiming = IeErrTiming.EachPaymentDate;
        DueDateRow onTheDay = Rows(scene.Data).Single(r => r.Id == "payroll-ie:err:ERR-2027-01-15");
        Assert.Equal((new DateTime(2027, 1, 15), DueDateStatus.Overdue), (onTheDay.Date, onTheDay.Status));
    }

    [Fact]
    public void CasualStaffNotPaidForThreeMonths_GetARowSuggestingALeaveDate()
    {
        using var _ = new PayrollReleaseScope(ireland: true);
        using IeSubmissionScene scene = Morning();

        // Darragh works no hours in the week 6 run, so his last pay is week 5's.
        PayRun week6 = scene.Service.CreateDraft(scene.Data, PayFrequency.Weekly, new DateTime(2027, 2, 5))!;
        Assert.Equal(0m, week6.Lines.Single(l => l.EmployeeId == IeSampleCompany.DarraghId).GrossPay);
        IeSampleCompany.Approve(scene.Service, scene.Data, week6);

        DueDateRow casual = Assert.Single(Rows(scene.Data), r => r.Opens == IePayrollDueDates.LeavingOpens);
        Assert.Equal((new DateTime(2027, 4, 29), "Report a leave date: not paid for three months", "Darragh O'Connor", DueDateTask.File, DueDateStatus.Open),
            (casual.Date, casual.What.English, Only(casual.For), casual.Task, casual.Status));
        Assert.Equal(("payroll-ie:casual:" + IeSampleCompany.DarraghId, IeSampleCompany.DarraghId), (casual.Id, IePayrollHubViewModel.EmployeeIdOf(casual.Id)));
        Assert.Equal(DueDateStatus.Overdue, Rows(scene.Data, new DateTime(2027, 5, 3)).Single(r => r.Opens == IePayrollDueDates.LeavingOpens).Status);

        IeSampleCompany.Employee(scene.Data, IeSampleCompany.DarraghId).Ie!.Leaving = new IeLeaving { LastDay = new DateTime(2027, 1, 29), Reason = IeLeavingReason.ContractEnded };
        Assert.DoesNotContain(Rows(scene.Data), r => r.Opens == IePayrollDueDates.LeavingOpens);
    }

    [Fact]
    public void TheWindowsItOpens_AreTheOnesTheHubRegisters()
    {
        Assert.Equal(IePayrollHubViewModel.SubmissionsOpens, IePayrollDueDates.SubmissionsOpens);
        Assert.Equal(IePayrollHubViewModel.StatementOpens, IePayrollDueDates.StatementOpens);
        Assert.Equal(IePayrollHubViewModel.MyFutureFundOpens, IePayrollDueDates.MyFutureFundOpens);
        Assert.Equal(IePayrollHubViewModel.LeavingOpens, IePayrollDueDates.LeavingOpens);
    }

    [Fact]
    public void OnlyAnIrishCompany_WithTheSwitchOn_HasTheRows()
    {
        using IeSubmissionScene scene = Morning();
        var provider = new IePayrollDueDates(_rates);

        using (new PayrollReleaseScope(ireland: false))
        {
            Assert.Empty(provider.KindsFor(scene.Data));
            Assert.Empty(Rows(scene.Data));
        }

        using (new PayrollReleaseScope(ireland: true))
        {
            Assert.Equal([DueDateKind.Payroll], provider.KindsFor(scene.Data));
            Assert.Empty(new DueDatesService(provider).Between(scene.Data, Today, EndOfYear, DueDateKind.Gst));
            Assert.Contains(DueDatesService.Shared.Providers, p => p.Id == "payroll-ie");
        }
    }
}
