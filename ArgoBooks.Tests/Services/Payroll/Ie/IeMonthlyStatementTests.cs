using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Corrib Bakehouse's January 2027 statement figures and dates from design 3.4, and what changes them.
public class IeMonthlyStatementTests
{
    private static readonly DateTime January = new(2027, 1, 1);

    private static IeMonthlyStatementResult Statement(IeSubmissionScene scene) => IeMonthlyStatement.For(scene.Data, new DateTime(2027, 1, 29), scene.Rates);

    private static void AssertColumn(IeStatementColumn column, PayFrequency frequency, int runs, decimal tax, decimal usc, decimal prsi, decimal lpt, decimal total)
    {
        Assert.Equal(frequency, column.Frequency);
        Assert.Equal(runs, column.Runs);
        Assert.Equal((tax, usc, prsi, lpt, total), (column.Tax, column.Usc, column.Prsi, column.Lpt, column.Total));
    }

    [Fact]
    public void January_TotalsDesign34_WithItsDates()
    {
        using var scene = new IeSubmissionScene();
        scene.AcceptJanuary();

        IeMonthlyStatementResult statement = Statement(scene);

        Assert.Equal(January, statement.Month);
        Assert.Equal(2, statement.Columns.Count);
        AssertColumn(statement.Columns[0], PayFrequency.Weekly, 5, 459.80m, 118.58m, 1_128.39m, 0m, 1_706.77m);
        AssertColumn(statement.Columns[1], PayFrequency.Monthly, 1, 1_792.73m, 363.54m, 1_112.09m, 45m, 3_313.36m);
        Assert.Equal((2_252.53m, 482.12m, 2_240.48m, 45m, 5_020.13m), (statement.Tax, statement.Usc, statement.Prsi, statement.Lpt, statement.Total));
        Assert.Equal(6, statement.Submissions);
        Assert.Empty(statement.Waiting);
        Assert.Equal(new DateTime(2027, 2, 5), statement.ReadyBy);
        Assert.Equal(DayOfWeek.Friday, statement.ReadyBy.DayOfWeek);
        Assert.Equal(new DateTime(2027, 2, 14), statement.ReturnOn);
        Assert.Equal(DayOfWeek.Sunday, statement.ReturnOn.DayOfWeek);
        Assert.Equal((IePayRevenue.RosDebitOrCard, new DateTime(2027, 2, 23), 5_020.13m), (statement.PayRevenue, statement.PayBy, statement.ToPay));
        Assert.Equal(DayOfWeek.Tuesday, statement.PayBy.DayOfWeek);
        Assert.Null(statement.AcceptedOn);
    }

    [Fact]
    public void AFileSentWithoutAResponse_Counts_AndAsksForTheResponse()
    {
        using var scene = new IeSubmissionScene();
        scene.AcceptWeeksOneToFour();
        IeSubmission week5 = scene.Send(scene.File(scene.Week(5)));

        IeMonthlyStatementResult statement = Statement(scene);

        AssertColumn(Assert.Single(statement.Columns), PayFrequency.Weekly, 5, 459.80m, 118.58m, 1_128.39m, 0m, 1_706.77m);
        Assert.Equal(5, statement.Submissions);
        Assert.Equal(2, statement.Waiting.Count);
        IeStatementWaiting response = statement.Waiting.Single(w => w.Kind == IeStatementWaitingKind.NoResponse);
        Assert.Equal((scene.Week(5).Id, week5.SubmissionId, PayFrequency.Weekly, 5, 1), (response.RunId, response.SubmissionId, response.Frequency, response.PeriodNumber, response.RunSequence));
        IeStatementWaiting monthly = statement.Waiting.Single(w => w.Kind == IeStatementWaitingKind.NotSent);
        Assert.Equal((scene.January.Id, string.Empty, PayFrequency.Monthly, 1, new DateTime(2027, 1, 29)), (monthly.RunId, monthly.SubmissionId, monthly.Frequency, monthly.PeriodNumber, monthly.PayDate));
    }

    [Fact]
    public void AFileReadyButNotSent_IsLeftOut_AndWaits()
    {
        using var scene = new IeSubmissionScene();
        scene.AcceptWeeksOneToFour();
        scene.Accept(scene.Week(5));
        scene.Record(scene.File(scene.January));

        IeMonthlyStatementResult statement = Statement(scene);

        Assert.Single(statement.Columns);
        IeStatementWaiting waiting = Assert.Single(statement.Waiting);
        Assert.Equal(("MONTHLY-2027-M01-1", IeStatementWaitingKind.NotSent), (waiting.SubmissionId, waiting.Kind));
    }

    [Fact]
    public void ARefusedPayslip_IsLeftOut_UntilItsResendIsAccepted()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        scene.AcceptWeeksOneToFour();
        scene.Answer(scene.File(scene.Week(5)), IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-refused.json"));

        AssertColumn(Assert.Single(Statement(scene).Columns), PayFrequency.Weekly, 5, 459.80m, 114.60m, 1_086.84m, 0m, 1_661.24m);

        IePayrollSubmission resend = IeCorrections.Correct(scene.Data, scene.Week(5), [], scene.Next(), IeSubmissionScene.AppVersion).Submission!;
        scene.Record(resend);
        IeMonthlyStatementResult waiting = Statement(scene);
        Assert.Equal(1_661.24m, waiting.Total);
        Assert.Equal(("WEEKLY-2027-W05-2", IeStatementWaitingKind.NotSent), (Assert.Single(waiting.Waiting).SubmissionId, waiting.Waiting[0].Kind));

        IeSubmissionResponseImporter.Apply(scene.Data, IeSubmissionResponseImporter.Read(scene.Data, IePayrollSubmissionFile.SubmissionsFor(scene.Data, scene.Week(5).Id)[1], IeSubmissionScene.Completed(resend), scene.Next()));
        IeMonthlyStatementResult accepted = Statement(scene);
        Assert.Equal(1_706.77m, accepted.Total);
        Assert.Equal(6, accepted.Submissions);
        Assert.Empty(accepted.Waiting);
    }

    [Fact]
    public void ACorrectionWaiting_KeepsWhatRevenueHolds_AndAsksForTheFile()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        foreach (PayRun run in scene.Weeks)
            scene.Accept(run);
        scene.Record(IeCorrections.Correct(scene.Data, scene.Week(5), [new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "6" }], scene.Next(), IeSubmissionScene.AppVersion).Submission!);

        IeMonthlyStatementResult statement = Statement(scene);

        Assert.Equal(1_706.77m, statement.Total);
        Assert.Equal("WEEKLY-2027-W05-2", Assert.Single(statement.Waiting).SubmissionId);
        Assert.Equal(5, statement.Submissions);
    }

    [Fact]
    public void AVoidedRun_IsLeftOut_AndItsDeletionFileWaits()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        foreach (PayRun run in scene.Weeks)
            scene.Accept(run);
        PayRun reversal = scene.Service.Void(scene.Data, scene.Week(4))!;
        IePayrollSubmission deletion = IeCorrections.ForVoid(scene.Data, reversal, scene.Next(), IeSubmissionScene.AppVersion)!;
        scene.Record(deletion);

        IeMonthlyStatementResult statement = Statement(scene);

        AssertColumn(Assert.Single(statement.Columns), PayFrequency.Weekly, 4, 381.28m, 96.66m, 908.86m, 0m, 1_386.80m);
        IeStatementWaiting waiting = Assert.Single(statement.Waiting);
        Assert.Equal((scene.Week(4).Id, "WEEKLY-2027-W04-2", 4), (waiting.RunId, waiting.SubmissionId, waiting.PeriodNumber));

        IeSubmissionResponseImporter.MarkSent(scene.Data, IePayrollSubmissionFile.SubmissionsFor(scene.Data, scene.Week(4).Id).Single(s => s.Kind == IeSubmissionKind.Deletion), scene.Next());
        Assert.Empty(Statement(scene).Waiting);
        Assert.Equal(1_386.80m, Statement(scene).Total);
    }

    [Fact]
    public void MarkAccepted_StoresTheDay_ReplacesAnEarlierOne_AndUndoes()
    {
        using var scene = new IeSubmissionScene();
        scene.AcceptJanuary();

        IeMonthlyStatement.MarkAccepted(scene.Data, new DateTime(2027, 1, 15), new DateTime(2027, 2, 9, 16, 30, 0));
        IeFilingChange again = IeMonthlyStatement.MarkAccepted(scene.Data, January, new DateTime(2027, 2, 10));

        Assert.Equal(new DateTime(2027, 2, 10), Statement(scene).AcceptedOn);
        Assert.Single(scene.Data.IePayrollFilings!.StatementsAccepted);
        again.Undo();
        Assert.Equal(new DateTime(2027, 2, 9), Statement(scene).AcceptedOn);
        Assert.Null(IeMonthlyStatement.For(scene.Data, new DateTime(2027, 2, 1), scene.Rates).AcceptedOn);
    }

    [Fact]
    public void VariableDirectDebit_IsCollectedOnTheThirdLastWorkingDay_PassingPublicHolidays()
    {
        using var scene = new IeSubmissionScene();
        scene.AcceptJanuary();
        scene.Data.Settings.Company.IePayroll!.PayRevenue = IePayRevenue.VariableDirectDebit;

        IeMonthlyStatementResult statement = Statement(scene);

        Assert.Equal((IePayRevenue.VariableDirectDebit, new DateTime(2027, 2, 24), 5_020.13m), (statement.PayRevenue, statement.PayBy, statement.ToPay));
        IePayrollRateTable rates = IeTestRates.Edition2027();
        rates.Holidays.Add(new IePublicHoliday { Date = new DateTime(2027, 2, 25), Name = "Test holiday" });
        Assert.Equal(new DateTime(2027, 2, 23), IeMonthlyStatement.PaymentDue(January, IePayRevenue.VariableDirectDebit, rates));
        Assert.Equal(new DateTime(2027, 12, 29), IeMonthlyStatement.PaymentDue(new DateTime(2027, 11, 1), IePayRevenue.VariableDirectDebit, rates));
    }

    [Fact]
    public void Quarterly_IsDueThe23rdAfterTheQuarter_ForTheQuartersTotal()
    {
        using var scene = new IeSubmissionScene();
        scene.AcceptJanuary();
        scene.Data.Settings.Company.IePayroll!.PayRevenue = IePayRevenue.Quarterly;
        PayRun february = IeSampleCompany.Approve(scene.Service, scene.Data, scene.Service.CreateDraft(scene.Data, PayFrequency.Monthly, new DateTime(2027, 2, 26))!);
        scene.Accept(february);

        IeMonthlyStatementResult statement = Statement(scene);
        IeMonthlyStatementResult march = IeMonthlyStatement.For(scene.Data, new DateTime(2027, 3, 1), scene.Rates);

        decimal februaryTotal = IeMonthlyStatement.For(scene.Data, new DateTime(2027, 2, 1), scene.Rates).Total;
        Assert.Equal(new DateTime(2027, 4, 23), statement.PayBy);
        Assert.Equal(new DateTime(2027, 4, 23), march.PayBy);
        Assert.Equal(5_020.13m + februaryTotal, statement.ToPay);
        Assert.Equal(statement.ToPay, march.ToPay);
        Assert.Equal(5_020.13m, statement.Total);
        Assert.Equal(new DateTime(2027, 7, 23), IeMonthlyStatement.PaymentDue(new DateTime(2027, 4, 1), IePayRevenue.Quarterly, scene.Rates));
        Assert.Equal(new DateTime(2028, 1, 23), IeMonthlyStatement.PaymentDue(new DateTime(2027, 12, 1), IePayRevenue.Quarterly, scene.Rates));
        Assert.Equal([January, new DateTime(2027, 2, 1)], IeMonthlyStatement.Months(scene.Data, 2027));
    }

    [Fact]
    public void ReturnAndReadyDays_FallInTheNextMonth()
    {
        IeDeadlines deadlines = IeTestRates.Edition2027().Deadlines;

        Assert.Equal(new DateTime(2028, 1, 5), IeMonthlyStatement.ReadyBy(new DateTime(2027, 12, 31), deadlines));
        Assert.Equal(new DateTime(2028, 1, 14), IeMonthlyStatement.ReturnOn(new DateTime(2027, 12, 1), deadlines));
        Assert.Equal(new DateTime(2027, 3, 23), IeMonthlyStatement.PaymentDue(new DateTime(2027, 2, 14), IePayRevenue.RosDebitOrCard, IeTestRates.Edition2027()));
    }
}
