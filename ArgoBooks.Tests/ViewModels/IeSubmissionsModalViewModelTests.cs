using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Ie;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Revenue submissions (IE10, IE11) on Corrib Bakehouse: each run's file, the response, corrections, deletions, the monthly statement and the payments.</summary>
public class IeSubmissionsModalViewModelTests : IeFilingWindowTestBase
{
    private const string Refused = "Payroll-response-WEEKLY-2027-W05-1-refused.json";

    private readonly List<string> _copied = [];

    private IeSubmissionsModalViewModel Window(DateTime? asOf = null) =>
        new(asOf ?? Sample.January29, Rates, () => HasPayroll, Files, Now, text =>
        {
            _copied.Add(text);
            return Task.FromResult(true);
        });

    private IeSubmissionsModalViewModel Opened(int tab = IeSubmissionsModalViewModel.SubmissionsTab, DateTime? asOf = null)
    {
        IeSubmissionsModalViewModel window = Window(asOf);
        window.Open(tab);
        Assert.True(window.IsOpen);
        return window;
    }

    private static IeSubmissionRow RowFor(IeSubmissionsModalViewModel window, PayRun run) => window.Rows.Single(r => r.Key == run.Id);

    private string ResponseFor(PayRun run) => IeSubmissionScene.Completed(IePayrollSubmissionFile.For(Company, run, Clock, AppInfo.VersionNumber)!);

    [Fact]
    public void OnTheMorningOf29January_WeekFiveAndJanuaryAreReady_AndWeeksOneToFourAccepted()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened();

        Assert.Equal(2027, window.SelectedYear);
        Assert.Equal([January.Id, Week(5).Id, Week(4).Id, Week(3).Id, Week(2).Id, Week(1).Id], window.Rows.Select(r => r.Key));

        IeSubmissionRow week5 = RowFor(window, Week(5));
        Assert.Equal("File ready · send by 29 Jan", week5.Status);
        Assert.True(week5.IsReady && week5.CanDownload && week5.CanImport);
        Assert.False(week5.CanMarkSent);
        Assert.Equal("29/01/2027", week5.PayDate);
        Assert.Equal("3", week5.Payslips);

        IeSubmissionRow week4 = RowFor(window, Week(4));
        Assert.True(week4.IsAccepted);
        Assert.StartsWith("Accepted 28/01/2027 · tax ", week4.Status);
        Assert.Contains(" · USC ", week4.Status);
        Assert.Equal("Accepted 28/01/2027", RowFor(window, Week(3)).Status);

        Assert.Equal("Preview the January file", window.PreviewTitle);
        Assert.True(window.HasPreview);
        Assert.False(window.IsPreviewOpen);
        window.TogglePreviewCommand.Execute(null);
        Assert.True(window.IsPreviewOpen);
        Assert.False(window.HasEmployeeCorrections);
    }

    [Fact]
    public async Task DownloadingWeekFive_SavesTheFileAndLogsIt_AndUndoes()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened();

        await window.DownloadCommand.ExecuteAsync(RowFor(window, Week(5)));

        Assert.Equal("Save the payroll submission file", Files.Saved.Single().Title);
        Assert.Contains("0000003F", Files.LastText);
        IeSubmission logged = IePayrollSubmissionFile.Original(Company, Week(5).Id)!;
        Assert.Equal(IeSubmissionStatus.FileReady, logged.Status);
        Assert.True(RowFor(window, Week(5)).CanMarkSent);
        Assert.Equal("Download payroll submission", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Null(IePayrollSubmissionFile.Original(Company, Week(5).Id));
        Assert.False(RowFor(window, Week(5)).CanMarkSent);

        Redo();
        Assert.NotNull(IePayrollSubmissionFile.Original(Company, Week(5).Id));
    }

    [Fact]
    public async Task ACancelledSave_LogsNothing()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened();
        Files.Writes = false;

        await window.DownloadCommand.ExecuteAsync(RowFor(window, Week(5)));

        Assert.Null(IePayrollSubmissionFile.Original(Company, Week(5).Id));
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public async Task MarkingSent_WaitsForTheResponse_AndUndoes()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened();
        await window.DownloadCommand.ExecuteAsync(RowFor(window, Week(5)));

        window.MarkSentCommand.Execute(RowFor(window, Week(5)));

        Assert.Equal(IeSubmissionStatus.SentNoResponse, IePayrollSubmissionFile.Original(Company, Week(5).Id)!.Status);
        IeSubmissionRow row = RowFor(window, Week(5));
        Assert.Equal("Sent 29/01/2027, response not imported", row.Status);
        Assert.True(row.CanImport);
        Assert.False(row.CanDownload);

        Undo();
        Assert.Equal(IeSubmissionStatus.FileReady, IePayrollSubmissionFile.Original(Company, Week(5).Id)!.Status);
    }

    [Fact]
    public async Task ImportingTheResponse_WithoutDownloadingFirst_LogsTheFileAndRevenuesAnswer_AsOneStep()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened();
        Files.Choose(("response.json", ResponseFor(Week(5))));

        await window.ImportResponseCommand.ExecuteAsync(RowFor(window, Week(5)));

        Assert.Equal(string.Empty, window.Error);
        Assert.Equal("Response imported: Accepted.", window.StatusMessage);
        Assert.Equal(IeSubmissionStatus.Completed, IePayrollSubmissionFile.Original(Company, Week(5).Id)!.Status);
        Assert.True(RowFor(window, Week(5)).IsAccepted);
        Assert.StartsWith("Accepted 29/01/2027 · tax ", RowFor(window, Week(5)).Status);
        Assert.Equal("Accepted 28/01/2027", RowFor(window, Week(4)).Status);

        Undo();
        Assert.Null(IePayrollSubmissionFile.Original(Company, Week(5).Id));
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public async Task AResponseForAnotherFile_StopsAndTakesBackTheFileItLogged()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened();
        Files.Choose(("response.json", ResponseFor(January)));

        await window.ImportResponseCommand.ExecuteAsync(RowFor(window, Week(5)));

        Assert.True(window.HasError);
        Assert.Null(IePayrollSubmissionFile.Original(Company, Week(5).Id));
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void AProblemInTheCompany_BlocksTheDownload_WithItsSentence()
    {
        MorningOf29January();
        Sample.Employee(Company, Sample.SiobhanId).Ie!.EmploymentId = string.Empty;
        IeSubmissionsModalViewModel window = Opened();

        IeSubmissionRow week5 = RowFor(window, Week(5));
        Assert.Equal("Put these right before sending the file:", week5.Status);
        Assert.True(week5.HasMessages);
        Assert.False(week5.CanDownload);

        window.DownloadCommand.Execute(week5);
        Assert.Empty(Files.Saved);
        Assert.Null(IePayrollSubmissionFile.Original(Company, Week(5).Id));
    }

    [Fact]
    public async Task ARefusedPayslip_IsCorrected_AndTheCorrectionWaitsToBeSent()
    {
        MorningOf29January();
        IePayrollSubmission original = File(Week(5));
        IeSubmission recorded = IePayrollSubmissionFile.Record(Company, original).Submission!;
        IeSubmissionResponseImporter.Apply(Company, IeSubmissionResponseImporter.Read(Company, recorded, IeFileFixtures.Text("corrib", Refused), Clock));
        IeSubmissionsModalViewModel window = Opened();

        IeSubmissionRow refused = RowFor(window, Week(5));
        Assert.Equal("Some payslips refused on 29/01/2027", refused.Status);
        Assert.True(refused.CanCorrect);
        Assert.Contains(refused.Messages, m => m.StartsWith("Darragh", StringComparison.Ordinal) && m.EndsWith("(2033)", StringComparison.Ordinal));

        window.CorrectCommand.Execute(refused);
        Assert.True(window.IsCorrecting);
        Assert.Equal("Correct the week 5 payslips", window.CorrectionTitle);
        IeCorrectionLine darragh = window.CorrectionLines.Single(l => l.EmployeeId == Sample.DarraghId);
        Assert.True(darragh.IsRefused);

        await window.MakeCorrectionCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, window.CorrectionError);
        Assert.False(window.IsCorrecting);
        Assert.Equal("Save the correction file", Files.Saved.Single().Title);
        IeSubmissionRow waiting = RowFor(window, Week(5));
        Assert.Equal("Correction ready · send today", waiting.Status);
        Assert.True(waiting.CanDownload);
        Assert.NotNull(IeCorrections.Waiting(Company, Week(5).Id));

        await window.DownloadCommand.ExecuteAsync(waiting);
        Assert.Equal(2, Files.Saved.Count);
        Assert.Equal(Files.Saved[0].Bytes, Files.Saved[1].Bytes);

        Undo();
        Assert.Null(IeCorrections.Waiting(Company, Week(5).Id));
        Redo();
        Assert.NotNull(IeCorrections.Waiting(Company, Week(5).Id));
    }

    [Fact]
    public async Task CorrectingAnAcceptedRun_SendsTheChangedPayslip()
    {
        MorningOf29January();
        Accept(Week(5));
        IeSubmissionsModalViewModel window = Opened();

        window.OpenCorrection(Week(5));
        Assert.Equal(Week(5).Id, window.Correcting?.Id);
        Assert.True(RowFor(window, Week(5)).IsHighlighted);

        IeCorrectionLine tomas = window.CorrectionLines.Single(l => l.EmployeeId == Sample.TomasId);
        tomas.LeaveDate = new DateTime(2027, 1, 28);
        await window.MakeCorrectionCommand.ExecuteAsync(null);

        IeSubmission waiting = IeCorrections.Waiting(Company, Week(5).Id)!;
        Assert.Equal(IeSubmissionKind.Correction, waiting.Kind);
        Assert.Equal("Correct the week 5 payslips", App.UndoRedoManager.UndoDescription);
    }

    [Fact]
    public async Task APrsiEntryThatCantBeRead_StopsTheCorrection()
    {
        MorningOf29January();
        Accept(Week(5));
        IeSubmissionsModalViewModel window = Opened();
        window.OpenCorrection(Week(5));

        window.CorrectionLines.Single(l => l.EmployeeId == Sample.SiobhanId).Prsi = "lots";
        await window.MakeCorrectionCommand.ExecuteAsync(null);

        Assert.Equal("Write Siobhán Walsh's PRSI as each subclass and its weeks, such as A1 5 or AL 1, A0 1.", window.CorrectionError);
        Assert.Empty(Files.Saved);
        Assert.Null(IeCorrections.Waiting(Company, Week(5).Id));
    }

    [Fact]
    public void CorrectingARunNotYetSent_SaysToSendItFirst()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened();

        window.OpenCorrection(Week(5));

        Assert.True(window.HasCorrectionError);
        Assert.Empty(window.CorrectionLines);
    }

    [Fact]
    public async Task AWrongPpsn_MovesThePayslipsAndGivesTheMyEnquiriesMessage()
    {
        MorningOf29January();
        string right = "0000013" + IeIds.CheckLetter("0000013");
        Sample.Employee(Company, Sample.SiobhanId).Ie!.Ppsn = right;
        IeSubmissionsModalViewModel window = Opened();

        IeEmployeeCorrectionCard card = Assert.Single(window.EmployeeCorrections);
        Assert.Equal("Siobhán Walsh's details changed", card.Title);
        Assert.Contains("*****03F", card.Text);
        Assert.DoesNotContain("0000003F", card.Text);

        await window.MakeEmployeeCorrectionCommand.ExecuteAsync(card);

        Assert.Equal(card.Correction.Files.Count, Files.Saved.Count);
        Assert.True(window.HasMyEnquiries);
        await window.CopyMyEnquiriesCommand.ExecuteAsync(null);
        Assert.Equal(window.MyEnquiries, Assert.Single(_copied));
        Assert.Equal("Copied.", window.StatusMessage);
        Assert.Equal("Correct Siobhán Walsh's payslips", App.UndoRedoManager.UndoDescription);

        int logged = Company.IePayrollFilings!.Submissions.Count;
        Undo();
        Assert.Equal(logged - card.Correction.Files.Count, Company.IePayrollFilings!.Submissions.Count);
    }

    [Fact]
    public async Task VoidingAnAcceptedRun_GivesADeletionFile_AndUndoes()
    {
        MorningOf29January();
        new IePayrollService(rates: Rates).Void(Company, Week(4));
        IeSubmissionsModalViewModel window = Opened();

        IeSubmissionRow row = RowFor(window, Week(4));
        Assert.Equal(IeSubmissionRowKind.Deletion, row.Kind);
        Assert.EndsWith(", voided", row.Run);
        Assert.Equal("Deletion ready · send today", row.Status);
        Assert.True(row.CanDownload);

        await window.DownloadCommand.ExecuteAsync(row);

        Assert.Equal("Save the deletion file", Files.Saved.Single().Title);
        Assert.Contains(IePayrollSubmissionFile.SubmissionsFor(Company, Week(4).Id), s => s.Kind == IeSubmissionKind.Deletion);
        Assert.Equal("Download deletion file", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.DoesNotContain(IePayrollSubmissionFile.SubmissionsFor(Company, Week(4).Id), s => s.Kind == IeSubmissionKind.Deletion);
    }

    [Fact]
    public void TheJanuaryStatement_TotalsWhatRevenueAccepted()
    {
        AllJanuaryAccepted();
        IeSubmissionsModalViewModel window = Opened(IeSubmissionsModalViewModel.StatementTab);

        Assert.True(window.ShowsStatement);
        Assert.Equal("January 2027", window.SelectedMonth?.Text);
        Assert.Equal(["Income tax", "USC", "PRSI", "LPT", "Total"], window.Statement.Select(r => r.Name));
        Assert.Equal("5,020.13", window.Statement[^1].Total);
        Assert.True(window.Statement[^1].IsTotal);
        Assert.True(window.ShowsWeekly && window.ShowsMonthly);
        Assert.False(window.ShowsFortnightly || window.ShowsFourWeekly);
        Assert.Equal(("Weekly runs", "Monthly run"), (window.WeeklyHeader, window.MonthlyHeader));
        Assert.False(window.HasStatementWaiting);
        Assert.Equal(["1", "2", "3"], window.StatementSteps.Select(s => s.Number));
        Assert.True(window.CanMarkAccepted);
    }

    [Fact]
    public void ThisMorningsStatement_SaysWhichFilesAreStillToSend()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel window = Opened(IeSubmissionsModalViewModel.StatementTab);

        Assert.Equal(2, window.StatementWaiting.Count);
        Assert.True(window.HasStatementWaiting);
    }

    [Fact]
    public void MarkingTheStatementAccepted_IsKept_AndUndoes()
    {
        AllJanuaryAccepted();
        IeSubmissionsModalViewModel window = Opened(IeSubmissionsModalViewModel.StatementTab);

        window.MarkAcceptedCommand.Execute(null);

        Assert.True(window.HasAcceptedLine);
        Assert.Contains("29/01/2027", window.AcceptedLine);
        Assert.False(window.CanMarkAccepted);
        Assert.Equal("Mark statement accepted", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.False(window.HasAcceptedLine);
        Assert.True(window.CanMarkAccepted);
    }

    [Fact]
    public void RecordingThePaymentToRevenue_AddsTheExpense_AndUndoes()
    {
        AllJanuaryAccepted();
        var payDay = new DateTime(2027, 2, 20);
        Clock = payDay.AddHours(9);
        IeSubmissionsModalViewModel window = Window(payDay);
        window.OpenPayments();

        Assert.True(window.IsPaymentsOpen);
        Assert.Equal("January 2027", window.SelectedMonth?.Text);
        Assert.Equal("Payments for January 2027", window.PaymentsTitle);
        IePaymentCard revenue = window.Payments.Single(c => c.Due.Payee == IePayee.Revenue);
        Assert.Equal("Revenue, January 2027", revenue.Title);
        Assert.Equal("Due 23/02/2027", revenue.StatusText);
        Assert.Contains("Income tax ", revenue.Breakdown);
        Assert.Contains(window.Payments, c => c.Title == "Galway Bay PRSA, January 2027");

        int expenses = Company.Expenses.Count;
        revenue.PaidOn = payDay;
        revenue.Reference = "ROS-123";
        revenue.RecordCommand.Execute(null);

        Assert.Equal(expenses + 1, Company.Expenses.Count);
        IePaymentCard paid = window.Payments.Single(c => c.Due.Payee == IePayee.Revenue);
        Assert.Equal("Paid 20/02/2027 · Reference ROS-123", paid.StatusText);
        Assert.True(paid.IsRecorded);
        Assert.Equal("Record payment to Revenue", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Equal(expenses, Company.Expenses.Count);
        Assert.False(window.Payments.Single(c => c.Due.Payee == IePayee.Revenue).IsRecorded);
        Redo();
        Assert.Equal(expenses + 1, Company.Expenses.Count);
    }

    [Fact]
    public void PayingRevenueLate_ShowsTheInterest()
    {
        AllJanuaryAccepted();
        var late = new DateTime(2027, 3, 15);
        Clock = late.AddHours(9);
        IeSubmissionsModalViewModel window = Window(late);
        window.OpenPayments();
        IePaymentCard revenue = window.Payments.Single(c => c.Due.Payee == IePayee.Revenue);
        Assert.True(revenue.IsOverdue);
        Assert.Equal("Overdue since 23/02/2027", revenue.StatusText);

        revenue.PaidOn = late;

        Assert.True(revenue.ShowsInterest);
        Assert.NotEqual(string.Empty, revenue.Interest);
    }

    [Fact]
    public void APaymentDayAfterToday_IsRefused()
    {
        AllJanuaryAccepted();
        IeSubmissionsModalViewModel window = Window();
        window.OpenPayments();
        IePaymentCard revenue = window.Payments.Single(c => c.Due.Payee == IePayee.Revenue);
        int expenses = Company.Expenses.Count;

        revenue.PaidOn = new DateTime(2027, 2, 1);
        revenue.RecordCommand.Execute(null);

        Assert.Equal("The day you paid can't be after today.", revenue.Error);
        Assert.Equal(expenses, Company.Expenses.Count);
    }

    [Fact]
    public void EachDueDatesRow_OpensOnWhatItIsAbout()
    {
        using var release = new PayrollReleaseScope(ireland: true);
        MorningOf29January();
        IReadOnlyList<DueDateRow> rows = DueRows();
        IeSubmissionsModalViewModel window = Window();

        DueDateRow submission = rows.Single(r => r.Id == "payroll-ie:submission:" + Week(5).Id);
        Assert.Equal(IePayrollDueDates.SubmissionsOpens, submission.Opens);
        window.OpenFor(submission, IeSubmissionsModalViewModel.SubmissionsTab);
        Assert.Equal(submission, window.OpenedFrom);
        Assert.Equal(Week(5).Id, window.Rows.Single(r => r.IsHighlighted).Key);

        DueDateRow statement = rows.Single(r => r.Id == "payroll-ie:statement:2027-01");
        window.OpenFor(statement, IeSubmissionsModalViewModel.StatementTab);
        Assert.True(window.ShowsStatement);
        Assert.Equal(new DateTime(2027, 1, 1), window.SelectedMonth?.Month);
        Assert.False(window.IsPaymentsOpen);

        DueDateRow pension = rows.Single(r => r.Id == "payroll-ie:pension:" + Sample.CianPrsaId + ":2027-01");
        window.OpenFor(pension, IeSubmissionsModalViewModel.StatementTab);
        Assert.True(window.IsPaymentsOpen);
        Assert.Equal(new DateTime(2027, 1, 1), window.SelectedMonth?.Month);

        DueDateRow revenue = rows.Single(r => r.Id == "payroll-ie:revenue:2027-01");
        window.OpenFor(revenue, IeSubmissionsModalViewModel.StatementTab);
        Assert.True(window.IsPaymentsOpen);
        Assert.Contains(window.Payments, c => c.Due.Payee == IePayee.Revenue);
    }

    [Fact]
    public void AQuarterlyPayer_OpensOnTheQuartersLastMonthWithARun()
    {
        using var release = new PayrollReleaseScope(ireland: true);
        Company.Settings.Company.IePayroll!.PayRevenue = IePayRevenue.Quarterly;
        AllJanuaryAccepted();
        DueDateRow quarter = DueRows().Single(r => r.Id == "payroll-ie:revenue:2027-Q1");
        IeSubmissionsModalViewModel window = Window();

        window.OpenFor(quarter, IeSubmissionsModalViewModel.StatementTab);

        Assert.True(window.IsPaymentsOpen);
        Assert.Equal(new DateTime(2027, 1, 1), window.SelectedMonth?.Month);
        Assert.Equal("Revenue, January 2027 to March 2027", window.Payments.Single(c => c.Due.Payee == IePayee.Revenue).Title);
    }

    [Fact]
    public void ChoosingAnotherMonthOrYear_KeepsTheChoice()
    {
        AllJanuaryAccepted();
        IeSubmissionsModalViewModel window = Opened(IeSubmissionsModalViewModel.StatementTab);
        var months = window.Months.ToList();

        window.Refresh();

        Assert.Equal(months, window.Months);
        Assert.Equal("January 2027", window.SelectedMonth?.Text);
        Assert.Contains(2027, window.Years);
    }

    [Fact]
    public async Task WithoutThePayrollPlan_NothingOpensOrRuns()
    {
        MorningOf29January();
        IeSubmissionsModalViewModel open = Opened();
        HasPayroll = false;

        await open.DownloadCommand.ExecuteAsync(RowFor(open, Week(5)));
        open.MarkSentCommand.Execute(RowFor(open, Week(4)));
        Assert.Empty(Files.Saved);
        Assert.False(App.UndoRedoManager.CanUndo);

        IeSubmissionsModalViewModel window = Window();
        window.Open();
        Assert.False(window.IsOpen);
        window.OpenPayments();
        Assert.False(window.IsOpen);
        window.OpenCorrection(Week(4));
        Assert.Null(window.Correcting);
    }
}
