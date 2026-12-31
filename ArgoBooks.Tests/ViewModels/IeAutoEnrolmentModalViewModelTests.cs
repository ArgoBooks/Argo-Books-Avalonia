using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Ie;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>MyFutureFund (IE12) on Corrib Bakehouse on 29 January 2027: who is enrolled, week 5's contribution file and its deadline, the AEPN import and the payment to NAERSA.</summary>
public class IeAutoEnrolmentModalViewModelTests : IeFilingWindowTestBase
{
    private const string AepnFile = "AEPN-1234567FA-2027-01-29.json";

    private IeAutoEnrolmentModalViewModel Window() => new(Sample.January29, Rates, () => HasPayroll, Files, Now);

    private IeAutoEnrolmentModalViewModel Opened()
    {
        IeAutoEnrolmentModalViewModel window = Window();
        window.Open();
        Assert.True(window.IsOpen);
        return window;
    }

    [Fact]
    public void OnTheMorningOf29January_SiobhanAndTomasAreEnrolled_AndWeekFivesFileIsToSend()
    {
        MorningOf29January();
        IeAutoEnrolmentModalViewModel window = Opened();

        Assert.Equal("AEPN imported 29/01/2027 at 08:45", window.ImportedLine);
        Assert.Equal([Sample.SiobhanId, Sample.TomasId], window.Rows.Take(2).Select(r => r.EmployeeId));
        Assert.Equal("01/01/2026", window.Rows[0].Since);
        Assert.NotNull(window.Rows[0].Rates);
        Assert.All(window.Rows.Skip(2), r => Assert.Null(r.Rates));

        IeMffCard card = Assert.Single(window.Files);
        Assert.Equal(Week(5).Id, card.RunId);
        Assert.StartsWith("Week 5 · pay date ", card.FileTitle);
        Assert.Contains("Tomás Byrne", card.FileLine);
        Assert.Contains("with their exit date", card.FileLine);
        Assert.Empty(card.Problems);
        Assert.Equal("€46.38", card.FileTotal);
        Assert.True(card.CanDownload && card.CanMarkUploaded);
        Assert.False(card.IsLate);
        Assert.Contains("18:30", window.HowToSend);

        Assert.Equal(new DateTime(2027, 1, 29), window.Payments[0].Due.PeriodStart);
        Assert.False(window.Payments[0].IsRecorded);
        Assert.True(window.Payments[^1].IsRecorded);
        Assert.Equal(5, window.History.Count);
        Assert.StartsWith("AEPN imported 29/01/2027 at 08:45", window.History[0]);
    }

    [Fact]
    public void AfterHalfSixOnThePayDate_TheFileIsLate()
    {
        MorningOf29January();
        Clock = new DateTime(2027, 1, 29, 18, 31, 0);
        IeAutoEnrolmentModalViewModel window = Opened();

        IeMffCard card = Assert.Single(window.Files);
        Assert.True(card.IsLate);
        Assert.Equal(IeMyFutureFundFile.LateSentence, card.LateLine);
    }

    [Fact]
    public async Task DownloadingTheFile_LogsIt_AndUndoes()
    {
        MorningOf29January();
        IeAutoEnrolmentModalViewModel window = Opened();
        int files = Company.IePayrollFilings!.MffFiles.Count;

        await window.DownloadCommand.ExecuteAsync(window.Files[0]);

        Assert.Equal("Save the MyFutureFund contribution file", Files.Saved.Single().Title);
        Assert.Contains("0000003F", Files.LastText);
        Assert.Equal(files + 1, Company.IePayrollFilings!.MffFiles.Count);
        Assert.Equal("Download MyFutureFund file", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Equal(files, Company.IePayrollFilings!.MffFiles.Count);
        Redo();
        Assert.Equal(files + 1, Company.IePayrollFilings!.MffFiles.Count);
    }

    [Fact]
    public void MarkingUploaded_TakesTheCardAway_AndUndoes()
    {
        MorningOf29January();
        IeAutoEnrolmentModalViewModel window = Opened();

        window.MarkUploadedCommand.Execute(window.Files[0]);

        Assert.True(window.HasNoFiles);
        Assert.Contains(window.History, h => h.Contains("uploaded 29/01/2027 at 09:00", StringComparison.Ordinal));
        Assert.Equal("Mark as uploaded", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Single(window.Files);
    }

    [Fact]
    public void TypingIntoThePortal_ListsEachContribution_WithThePpsnMasked()
    {
        MorningOf29January();
        Company.Settings.Company.IePayroll!.MffSending = IeMffSending.TypeIntoPortal;
        IeAutoEnrolmentModalViewModel window = Opened();

        IeMffCard card = Assert.Single(window.Files);
        Assert.False(card.CanDownload);
        Assert.True(card.CanMarkUploaded);
        Assert.Equal(2, card.PortalLines.Count);
        Assert.StartsWith("Siobhán Walsh (*****03F): gross ", card.PortalLines[0]);
        Assert.Contains("type in these contributions", window.HowToSend);
    }

    [Fact]
    public async Task AProblemInTheCompany_BlocksTheFile()
    {
        MorningOf29January();
        Sample.Employee(Company, Sample.SiobhanId).Ie!.Ppsn = string.Empty;
        IeAutoEnrolmentModalViewModel window = Opened();

        IeMffCard card = Assert.Single(window.Files);
        Assert.True(card.HasProblems);
        Assert.False(card.CanDownload || card.CanMarkUploaded);

        await window.DownloadCommand.ExecuteAsync(card);
        window.MarkUploadedCommand.Execute(card);
        Assert.Empty(Files.Saved);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public async Task ImportingTheAepn_PutsEachEnrolmentOnItsEmployee_AndUndoes()
    {
        MorningOf29January();
        foreach (string id in new[] { Sample.SiobhanId, Sample.TomasId })
            Sample.Employee(Company, id).Ie!.Aepn = null;
        IeAutoEnrolmentModalViewModel window = Opened();
        int imports = Company.IePayrollFilings!.AepnImports.Count;
        Files.Choose((AepnFile, IeFileFixtures.Text("corrib", AepnFile)));

        await window.ImportAepnCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, window.Error);
        Assert.Equal("AEPN imported for 2 employees.", window.StatusMessage);
        Assert.Equal(2, window.ImportNotes.Count);
        Assert.StartsWith("Tell Siobhán Walsh in writing that they were enrolled in MyFutureFund on 01/01/2026.", window.ImportNotes[0]);
        Assert.Equal(imports + 1, Company.IePayrollFilings!.AepnImports.Count);
        Assert.Equal("AEPN imported 29/01/2027 at 09:00", window.ImportedLine);
        Assert.Equal("Import AEPN", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Equal(imports, Company.IePayrollFilings!.AepnImports.Count);
        Assert.Null(Sample.Employee(Company, Sample.SiobhanId).Ie!.Aepn);
        Assert.Equal("AEPN imported 29/01/2027 at 08:45", window.ImportedLine);
    }

    [Fact]
    public async Task AFileThatIsntAnAepn_StopsWithoutChangingAnything()
    {
        MorningOf29January();
        IeAutoEnrolmentModalViewModel window = Opened();
        Files.Choose(("rpn.json", "{ \"rpns\": [] }"));

        await window.ImportAepnCommand.ExecuteAsync(null);

        Assert.True(window.HasError);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void RecordingThePaymentToNaersa_AddsTheExpense_AndUndoes()
    {
        MorningOf29January();
        IeAutoEnrolmentModalViewModel window = Opened();
        IePaymentCard card = window.Payments[0];
        Assert.Equal("NAERSA, pay date 29/01/2027", card.Title);
        int expenses = Company.Expenses.Count;

        card.PaidOn = Sample.January29;
        card.RecordCommand.Execute(null);

        Assert.Equal(expenses + 1, Company.Expenses.Count);
        Assert.True(window.Payments.Single(p => p.Due.PeriodStart == Sample.January29).IsRecorded);

        Undo();
        Assert.Equal(expenses, Company.Expenses.Count);
    }

    [Fact]
    public void TheDueDatesRow_OpensOnItsPayDate()
    {
        using var release = new PayrollReleaseScope(ireland: true);
        MorningOf29January();
        DueDateRow row = DueRows().Single(r => r.Id == "payroll-ie:naersa:2027-01-29");
        Assert.Equal(IePayrollDueDates.MyFutureFundOpens, row.Opens);
        IeAutoEnrolmentModalViewModel window = Window();

        window.OpenFor(row);

        Assert.Equal(row, window.OpenedFrom);
        Assert.True(window.Files[0].IsHighlighted);
        Assert.Equal(Sample.January29, window.Payments[0].Due.PeriodStart);
    }

    [Fact]
    public async Task WithoutThePayrollPlan_NothingOpensOrRuns()
    {
        MorningOf29January();
        IeAutoEnrolmentModalViewModel open = Opened();
        HasPayroll = false;

        await open.DownloadCommand.ExecuteAsync(open.Files[0]);
        open.MarkUploadedCommand.Execute(open.Files[0]);
        await open.ImportAepnCommand.ExecuteAsync(null);
        Assert.Empty(Files.Saved);
        Assert.Empty(Files.Opened);
        Assert.False(App.UndoRedoManager.CanUndo);

        IeAutoEnrolmentModalViewModel window = Window();
        window.Open();
        Assert.False(window.IsOpen);
    }
}
