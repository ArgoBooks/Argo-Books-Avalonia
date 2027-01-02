using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The week 5 contribution file for Corrib Bakehouse, its changes before 18:30, later adjustments, shortfalls, exit dates sent in error and deletions, each checked against NAERSA's schema.</summary>
public class IeMyFutureFundFileTests
{
    private static readonly DateTime TenAm = new(2027, 1, 29, 10, 0, 0);
    private static readonly DateTime Noon = new(2027, 1, 29, 12, 0, 0);
    private static readonly DateTime SevenPm = new(2027, 1, 29, 19, 0, 0);

    private static (CompanyData Data, PayRun Run) Week5()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        return (data, IeFileStaff.Week5(data));
    }

    private static IeMffSubmission File(CompanyData data, PayRun run, DateTime at, IEnumerable<string>? changed = null) =>
        IeMyFutureFundFile.For(data, run, at, IeFileStaff.Version, changed)!;

    private static JsonElement Written(IeMffSubmission submission)
    {
        string json = IeMyFutureFundFile.Write(submission);
        using JsonDocument schema = IeFileFixtures.Json("naersa", "updatecontributions-Request.json");
        using JsonDocument file = JsonDocument.Parse(json);
        Assert.Empty(IeSchemaCheck.Errors(schema.RootElement, file.RootElement));
        return file.RootElement.Clone();
    }

    private static JsonElement Dataset(JsonElement file) => file.GetProperty("data").GetProperty("contributionRequestBody").GetProperty("contributionDataset");

    [Fact]
    public void Week5_SendsSiobhanAndTomas_WithHisExitDate()
    {
        (CompanyData data, PayRun run) = Week5();

        IeMffSubmission submission = File(data, run, TenAm);

        Assert.Equal("MyFutureFund-1234567FA-WEEKLY-2027-W05-1.json", submission.FileName);
        Assert.Equal(("WEEKLY-2027-W05", "WEEKLY-2027-W05-1", 1, false), (submission.PayrollRunReference, submission.SubmissionId, submission.FileNumber, submission.IsChange));
        Assert.Equal([("Siobhán Walsh", 9.75m, 9.75m, (DateTime?)null), ("Tomás Byrne", 13.44m, 13.44m, new DateTime(2027, 1, 29))],
            submission.Lines.Select(l => (l.Name, l.Employee, l.Employer, l.ExitDate)));
        Assert.Equal((23.19m, 23.19m, 46.38m), (submission.TotalEmployee, submission.TotalEmployer, submission.Total));
        Assert.Empty(IeMyFutureFundFile.Problems(submission));

        string json = IeMyFutureFundFile.Write(submission);
        using JsonDocument golden = IeFileFixtures.Json("corrib", submission.FileName);
        Assert.True(IeSchemaCheck.Same(golden.RootElement, Written(submission)), json);
        Assert.Contains("\"grossPay\": 650.00", json);
        Assert.Contains("\"0000003F\"", json);
        Assert.Contains("\"1234567T\"", json);
    }

    [Fact]
    public void TheFile_KeepsNaersasFieldOrder()
    {
        (CompanyData data, PayRun run) = Week5();
        using JsonDocument sample = JsonDocument.Parse("""
            { "lineItemID": "", "previousLineItemID": "", "employeePPSN": "", "employmentID": "", "employeeFirstName": "", "employeeFamilyName": "",
              "aepnNumber": 1, "aepnDownloadDateTime": "", "payDate": "", "frequency": "", "grossPay": 0, "erContribution": 0, "eeContribution": 0,
              "payReason": "", "linktaxYear": 0, "linkpayrollRunReference": "", "linklineItemID": "", "exitDate": "" }
            """);
        List<string> order = [.. sample.RootElement.EnumerateObject().Select(p => p.Name)];

        JsonElement tomas = Dataset(Written(File(data, run, TenAm)))[1];

        List<string> names = [.. tomas.EnumerateObject().Select(p => p.Name)];
        Assert.Equal(names.OrderBy(order.IndexOf), names);
        Assert.Equal(["requestType", "taxYear", "employerReg", "payrollRunReference", "submissionID", "softwareUsed", "softwareVersion", "fileDate", "contributionRequestBody"],
            Written(File(data, run, TenAm)).GetProperty("data").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void NoFile_ForADraft_OrARunWithNobodyEnrolled()
    {
        (CompanyData data, PayRun run) = Week5();
        run.Status = PayRunStatus.Draft;
        var monthly = new PayRun
        {
            Id = "RUN-M01",
            PayDate = IeFileStaff.PayDate,
            Status = PayRunStatus.Approved,
            Lines = [IeFileStaff.Line("EMP-AOIFE", "Aoife Brennan", "1", "MONTHLY-2027-M01", 1, 5_337.50m, null)],
        };

        Assert.Null(IeMyFutureFundFile.For(data, run, TenAm, IeFileStaff.Version));
        Assert.Null(IeMyFutureFundFile.For(data, monthly, TenAm, IeFileStaff.Version));
    }

    [Fact]
    public void MarkingUploaded_StoresTheIds_AndNothingIsDueAfter()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMffSubmission submission = File(data, run, TenAm);
        IeMyFutureFundFile.Record(data, submission);
        IeMyFutureFundFile.Record(data, submission);

        IeMffUploaded uploaded = IeMyFutureFundFile.MarkUploaded(data, submission, new DateTime(2027, 1, 29, 10, 5, 0));

        IeMffFile record = Assert.Single(data.IePayrollFilings!.MffFiles);
        Assert.Equal(("RUN-W05", "WEEKLY-2027-W05-1", submission.FileName, new DateTime(2027, 1, 29, 10, 5, 0)), (record.RunId, record.SubmissionId, record.FileName, record.UploadedAt));
        Assert.Equal(["WEEKLY-2027-W05-4-1", null, "WEEKLY-2027-W05-5-1"], run.Lines.Select(l => l.Ie!.MffLineItemId));
        Assert.Null(IeMyFutureFundFile.For(data, run, Noon, IeFileStaff.Version));
        Assert.False(IeMyFutureFundFile.IsLate(data, run, SevenPm));

        uploaded.Undo();
        Assert.All(run.Lines, l => Assert.Null(l.Ie!.MffLineItemId));
        Assert.Null(Assert.Single(data.IePayrollFilings!.MffFiles).UploadedAt);
        Assert.True(IeMyFutureFundFile.IsLate(data, run, SevenPm));
        uploaded.Redo();
        Assert.Equal("WEEKLY-2027-W05-5-1", run.Lines[2].Ie!.MffLineItemId);
    }

    [Fact]
    public void MarkingUploaded_WithoutADownload_LogsTheFile_AndUndoDropsIt()
    {
        (CompanyData data, PayRun run) = Week5();

        IeMffUploaded uploaded = IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), TenAm);
        uploaded.Undo();

        Assert.Null(data.IePayrollFilings);
    }

    [Fact]
    public void NotUploadedBy1830_IsLate()
    {
        (CompanyData data, PayRun run) = Week5();

        Assert.False(IeMyFutureFundFile.IsLate(data, run, new DateTime(2027, 1, 29, 18, 29, 0)));
        Assert.True(IeMyFutureFundFile.IsLate(data, run, new DateTime(2027, 1, 29, 18, 30, 0)));
        Assert.Equal("Not uploaded by 18:30. Upload it now; NAERSA may charge interest on late contributions.", IeMyFutureFundFile.LateSentence);
    }

    [Fact]
    public void AChangedExitDate_Before1830_IsANewFile_ReplacingTheLine()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), TenAm);
        IeFileStaff.Get(data, "EMP-TOMAS").Ie!.Leaving!.LastDay = new DateTime(2027, 2, 5);

        IeMffSubmission change = File(data, run, Noon);

        Assert.Equal(("WEEKLY-2027-W05-2", 2, true), (change.SubmissionId, change.FileNumber, change.IsChange));
        Assert.Equal("MyFutureFund-1234567FA-WEEKLY-2027-W05-2.json", change.FileName);
        Assert.Empty(IeMyFutureFundFile.Problems(change));
        JsonElement tomas = Assert.Single(Dataset(Written(change)).EnumerateArray());
        Assert.Equal("WEEKLY-2027-W05-5-2", tomas.GetProperty("lineItemID").GetString());
        Assert.Equal("WEEKLY-2027-W05-5-1", tomas.GetProperty("previousLineItemID").GetString());
        Assert.Equal("2027-02-05", tomas.GetProperty("exitDate").GetString());
        Assert.False(tomas.TryGetProperty("payReason", out _));

        IeMyFutureFundFile.MarkUploaded(data, change, Noon);
        Assert.Equal("WEEKLY-2027-W05-5-2", run.Lines[2].Ie!.MffLineItemId);
        Assert.Equal(new DateTime(2027, 2, 5), run.Lines[2].Ie!.MyFutureFund!.ExitDate);
        Assert.Null(IeMyFutureFundFile.For(data, run, Noon.AddHours(1), IeFileStaff.Version));
    }

    [Fact]
    public void AnExitDateSentInError_IsRemovedWithRoeed()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), TenAm);
        IeFileStaff.Get(data, "EMP-TOMAS").Ie!.Leaving = null;

        IeMffSubmission change = File(data, run, Noon);

        IeMffContributionLine line = Assert.Single(change.Lines);
        Assert.True(line.RemovesExitDate);
        JsonElement tomas = Assert.Single(Dataset(Written(change)).EnumerateArray());
        Assert.Equal("ROEED", tomas.GetProperty("payReason").GetString());
        Assert.False(tomas.TryGetProperty("exitDate", out _));
        Assert.Equal("WEEKLY-2027-W05-5-1", tomas.GetProperty("previousLineItemID").GetString());

        IeMyFutureFundFile.MarkUploaded(data, change, Noon);
        Assert.Equal(("ROEED", (DateTime?)null), (run.Lines[2].Ie!.MyFutureFund!.ReasonCode, run.Lines[2].Ie!.MyFutureFund!.ExitDate));
        Assert.Null(IeMyFutureFundFile.For(data, run, Noon.AddHours(1), IeFileStaff.Version));
    }

    [Fact]
    public void AfterThe1830Deadline_TheChangeGoesInTheNextRun()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), TenAm);
        IeFileStaff.Get(data, "EMP-TOMAS").Ie!.Leaving = null;

        IeMffSubmission late = File(data, run, SevenPm);
        PayRun week6 = IeFileStaff.Week5(data, week: 6);
        IeMffSubmission next = File(data, week6, new DateTime(2027, 2, 5, 10, 0, 0));

        IeMffProblem problem = Assert.Single(IeMyFutureFundFile.Problems(late));
        Assert.Equal(IeMffProblemKind.TooLateChange, problem.Kind);
        Assert.Equal([new DateTime(2027, 1, 29), "18:30"], problem.Args);
        Assert.Throws<ArgumentException>(() => IeMyFutureFundFile.Write(late));
        Assert.Equal(("WEEKLY-2027-W06-1", 1), (next.SubmissionId, next.FileNumber));
        JsonElement[] lines = [.. Dataset(Written(next)).EnumerateArray()];
        Assert.False(lines[0].TryGetProperty("payReason", out _));
        Assert.Equal("ROEED", lines[1].GetProperty("payReason").GetString());
        Assert.False(lines[1].TryGetProperty("previousLineItemID", out _));

        IeMyFutureFundFile.MarkUploaded(data, next, new DateTime(2027, 2, 5, 10, 5, 0));
        PayRun week7 = IeFileStaff.Week5(data, week: 7);
        Assert.DoesNotContain(File(data, week7, new DateTime(2027, 2, 12, 10, 0, 0)).Lines, l => l.RemovesExitDate);
    }

    [Fact]
    public void AVoidBefore1830_DeletesTheLinesSent()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), TenAm);
        run.Status = PayRunStatus.Void;
        var reversal = new PayRun { Id = "RUN-W05-VOID", VoidsPayRunId = run.Id, PayDate = run.PayDate, Status = PayRunStatus.Approved, Lines = [.. run.Lines] };
        data.PayRuns.Add(reversal);

        IeMffSubmission deletion = File(data, reversal, Noon);

        Assert.Equal(("RUN-W05", "WEEKLY-2027-W05-2", true), (deletion.RunId, deletion.SubmissionId, deletion.IsDeletion));
        Assert.Empty(deletion.Lines);
        JsonElement body = Written(deletion).GetProperty("data").GetProperty("contributionRequestBody");
        Assert.False(body.TryGetProperty("contributionDataset", out _));
        Assert.Equal(["WEEKLY-2027-W05-4-1", "WEEKLY-2027-W05-5-1"], body.GetProperty("lineItemIDsToDelete").EnumerateArray().Select(e => e.GetString()));

        Assert.Equal(IeMffProblemKind.TooLateDelete, Assert.Single(IeMyFutureFundFile.Problems(File(data, run, SevenPm))).Kind);
        IeMyFutureFundFile.MarkUploaded(data, deletion, Noon);
        Assert.Null(IeMyFutureFundFile.For(data, run, Noon, IeFileStaff.Version));
    }

    [Fact]
    public void AVoidBeforeUpload_NeedsNoFile()
    {
        (CompanyData data, PayRun run) = Week5();
        run.Status = PayRunStatus.Void;

        Assert.Null(IeMyFutureFundFile.For(data, run, TenAm, IeFileStaff.Version));
    }

    [Fact]
    public void AShortfall_GoesWithInpa_AndIsTakenBackWithPaadj()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMffLine siobhan = run.Lines[0].Ie!.MyFutureFund!;
        siobhan.Employee = 0m;
        siobhan.Shortfall = 9.75m;
        siobhan.ReasonCode = IeMyFutureFund.InsufficientNetPay;
        IeMffSubmission first = File(data, run, TenAm);
        JsonElement inpa = Dataset(Written(first))[0];
        IeMyFutureFundFile.MarkUploaded(data, first, TenAm);
        PayRun week6 = IeFileStaff.Week5(data, week: 6);
        IeMffLine back = week6.Lines[0].Ie!.MyFutureFund!;
        back.Employee = 19.50m;
        back.ReasonCode = IeMyFutureFund.PayAdjustment;
        back.LinkTaxYear = 2027;
        back.LinkPayrollRunReference = "WEEKLY-2027-W05";
        back.LinkLineItemId = run.Lines[0].Ie!.MffLineItemId;

        JsonElement paadj = Dataset(Written(File(data, week6, new DateTime(2027, 2, 5, 10, 0, 0))))[0];

        Assert.Equal(("INPA", 0.00m, 9.75m), (inpa.GetProperty("payReason").GetString(), inpa.GetProperty("eeContribution").GetDecimal(), inpa.GetProperty("erContribution").GetDecimal()));
        Assert.Equal(("PAADJ", 19.50m, 9.75m), (paadj.GetProperty("payReason").GetString(), paadj.GetProperty("eeContribution").GetDecimal(), paadj.GetProperty("erContribution").GetDecimal()));
        Assert.Equal((2027, "WEEKLY-2027-W05", "WEEKLY-2027-W05-4-1"),
            (paadj.GetProperty("linktaxYear").GetInt32(), paadj.GetProperty("linkpayrollRunReference").GetString(), paadj.GetProperty("linklineItemID").GetString()));

        back.LinkLineItemId = null;
        Assert.Contains(IeMyFutureFundFile.Problems(File(data, week6, new DateTime(2027, 2, 5, 10, 0, 0))), p => p.Kind == IeMffProblemKind.NoLink && p.EmployeeId == "EMP-SIOBHAN");
    }

    [Fact]
    public void AnExitDateToRemove_OnALineWithAShortfall_AsksForNaersa()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMffLine tomas = run.Lines[2].Ie!.MyFutureFund!;
        tomas.Employee = 5m;
        tomas.Shortfall = 8.44m;
        tomas.ReasonCode = IeMyFutureFund.InsufficientNetPay;
        IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), TenAm);
        IeFileStaff.Get(data, "EMP-TOMAS").Ie!.Leaving = null;

        IeMffProblem problem = Assert.Single(IeMyFutureFundFile.Problems(File(data, run, Noon)));

        Assert.Equal(IeMffProblemKind.ExitDateAndReason, problem.Kind);
        Assert.Equal(["Tomás Byrne", "INPA"], problem.Args);
    }

    [Fact]
    public void ACorrectedEmployee_IsSentAgain()
    {
        (CompanyData data, PayRun run) = Week5();
        IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), TenAm);
        IeFileStaff.Get(data, "EMP-SIOBHAN").Ie!.FamilyName = "Walsh-Ryan";

        IeMffSubmission change = File(data, run, Noon, ["EMP-SIOBHAN"]);

        IeMffContributionLine line = Assert.Single(change.Lines);
        Assert.Equal(("WEEKLY-2027-W05-4-2", "WEEKLY-2027-W05-4-1", "Walsh-Ryan"), (line.LineItemId, line.PreviousLineItemId, line.FamilyName));
    }

    [Fact]
    public void ProblemsStopTheFile()
    {
        (CompanyData data, PayRun run) = Week5();
        data.Settings.Company.IePayroll!.EmployerRegistrationNumber = string.Empty;
        run.Lines[0].Ie!.MyFutureFund!.AepnNumber = "ABC";
        run.Lines[2].Ie!.MyFutureFund!.AepnDownloadedAt = null;
        IeFileStaff.Get(data, "EMP-TOMAS").Ie!.FirstName = new string('T', 51);

        IReadOnlyList<IeMffProblem> problems = IeMyFutureFundFile.Problems(File(data, run, TenAm));

        Assert.Equal([IeMffProblemKind.NoEmployerNumber, IeMffProblemKind.AepnNumber, IeMffProblemKind.Name, IeMffProblemKind.AepnDownload], problems.Select(p => p.Kind));
        Assert.Equal(["Siobhán Walsh", "ABC"], problems[1].Args);
        Assert.Equal("{0}'s AEPN number {1} isn't one NAERSA's file takes. Import the AEPN again.", IeMyFutureFundFile.Sentence(problems[1]));
        Assert.All(Enum.GetValues<IeMffProblemKind>(), k => Assert.NotEmpty(IeMyFutureFundFile.Sentence(new IeMffProblem(k, null, []))));
    }

    [Fact]
    public void AnAgentsTain_GoesInTheHeader()
    {
        (CompanyData data, PayRun run) = Week5();
        data.Settings.Company.IePayroll!.AgentTain = "12345a";

        JsonElement header = Written(File(data, run, TenAm)).GetProperty("data");

        Assert.Equal("12345A", header.GetProperty("agentTAIN").GetString());
    }

    [Fact]
    public void ChangesClose_At1830_OnThePayDate_OrTheDayTheFileArrived()
    {
        (CompanyData data, PayRun run) = Week5();

        Assert.Equal(new DateTime(2027, 1, 29, 18, 30, 0), IeMyFutureFundFile.AlterationsCloseAt(data, run));
        IeMyFutureFundFile.MarkUploaded(data, File(data, run, TenAm), new DateTime(2027, 1, 30, 9, 0, 0));
        Assert.Equal(new DateTime(2027, 1, 30, 18, 30, 0), IeMyFutureFundFile.AlterationsCloseAt(data, run));
    }

    [Fact]
    public void IrishTime_FollowsSummerTime()
    {
        Assert.Equal(new DateTime(2027, 1, 29, 12, 0, 0), IeMyFutureFundFile.IrishTime(new DateTime(2027, 1, 29, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2027, 7, 1, 13, 0, 0), IeMyFutureFundFile.IrishTime(new DateTime(2027, 7, 1, 12, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Frequencies_TakeNaersasNames()
    {
        Assert.Equal(["Weekly", "Fortnightly", "Four-Weekly", "Monthly"], IeFrequencies.All.Select(IeMyFutureFundFile.NaersaName));
    }
}
