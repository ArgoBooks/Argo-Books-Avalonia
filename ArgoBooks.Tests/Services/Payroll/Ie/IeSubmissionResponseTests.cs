using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Revenue's answers to Corrib Bakehouse's week 5 file, and the response shapes in Revenue's own examples, read as the Revenue submissions window stores them.
public class IeSubmissionResponseTests
{
    private static readonly DateTime Imported = new(2027, 1, 29, 11, 15, 0);

    private static IeSubmission RecordedWeek5(IeSubmissionScene scene) => scene.Record(scene.File(scene.Week(5)));

    private static IeResponseRead Read(IeSubmissionScene scene, IeSubmission submission, string text) =>
        IeSubmissionResponseImporter.Read(scene.Data, submission, text, Imported);

    /// <summary>A submission logged by hand with the id and line item ids of Revenue's example.</summary>
    private static IeSubmission Logged(CompanyData data, string submissionId, params string[] lineItemIds)
    {
        var submission = new IeSubmission
        {
            RunId = "PR-EXAMPLE",
            RunReference = "EXAMPLE",
            SubmissionId = submissionId,
            Kind = IeSubmissionKind.Original,
            MadeAt = Imported.AddHours(-1),
            FileName = "example.json",
            Status = IeSubmissionStatus.FileReady,
            LineItemIds = [.. lineItemIds],
        };
        (data.IePayrollFilings ??= new IePayrollFilingRecords()).Submissions.Add(submission);
        return submission;
    }

    [Fact]
    public void ARefusedPayslip_IsListedWithRevenuesMessage_AndRevenueHoldsOnlyTheOthers()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);

        IeResponseRead read = Read(scene, submission, IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-refused.json"));

        Assert.Null(read.Stop);
        Assert.Equal(IeSubmissionStatus.CompletedWithErrors, read.Status);
        Assert.Equal((145.72m, 208.72m, 26.90m, 0m, 2), (read.Response!.Tax, read.Response.Prsi, read.Response.Usc, read.Response.Lpt, read.Response.Payslips));
        IeResponseEntry error = Assert.Single(read.Errors);
        Assert.Equal((IeSampleCompany.DarraghId, "Darragh O'Connor"), (error.EmployeeId, error.Name));
        Assert.Equal(("WEEKLY-2027-W05-7-1", "2033", "prsiClassDetails"), (error.Message.LineItemId, error.Message.Code, error.Message.Path));
        Assert.Equal("PRSIClassDetail (PRSIClass and InsurableWeeks) required if PRSIExempt is false.", error.Message.Description);
        Assert.Empty(read.Warnings);

        IeFilingChange change = IeSubmissionResponseImporter.Apply(scene.Data, read);

        Assert.Equal(IeSubmissionStatus.CompletedWithErrors, change.Submission!.Status);
        Assert.Equal(Imported, change.Submission.Response!.ImportedAt);
        Assert.Equal(Imported, change.Submission.SentAt);
        Assert.Equal(IeSampleCompany.DarraghId, Assert.Single(IeSubmissionResponseImporter.Refused(scene.Data, scene.Week(5))).EmployeeId);
        HashSet<string> held = IeRpnFiles.AcceptedLineItemIds(scene.Data);
        Assert.Contains("WEEKLY-2027-W05-4-1", held);
        Assert.Contains("WEEKLY-2027-W05-5-1", held);
        Assert.DoesNotContain("WEEKLY-2027-W05-7-1", held);
        Assert.Equal("Some payslips refused", IeSubmissionResponseImporter.Sentence(change.Submission.Status));

        change.Undo();
        Assert.Equal(IeSubmissionStatus.FileReady, IePayrollSubmissionFile.Original(scene.Data, scene.Week(5).Id)!.Status);
        Assert.Empty(IeSubmissionResponseImporter.Refused(scene.Data, scene.Week(5)));
        change.Redo();
        Assert.Single(IeSubmissionResponseImporter.Refused(scene.Data, scene.Week(5)));
    }

    [Fact]
    public void Warnings_AcceptEveryPayslip_AndKeepEachWarningWithItsEmployee()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);

        IeResponseRead read = Read(scene, submission, IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-warnings.json"));
        IeSubmission stored = IeSubmissionResponseImporter.Apply(scene.Data, read).Submission!;

        Assert.Equal(IeSubmissionStatus.CompletedWithWarnings, stored.Status);
        Assert.Equal((145.72m, 250.27m, 30.88m, 3), (stored.Response!.Tax, stored.Response.Prsi, stored.Response.Usc, stored.Response.Payslips));
        Assert.Empty(stored.Response.Errors);
        IeResponseEntry warning = Assert.Single(IeSubmissionResponseImporter.Entries(scene.Data, stored, warnings: true));
        Assert.Equal((IeSampleCompany.TomasId, "Tomás Byrne", "2044", "rpnNumber"), (warning.EmployeeId, warning.Name, warning.Message.Code, warning.Message.Path));
        Assert.Equal("Warning: Out-of-date RPN used.", warning.Message.Description);
        Assert.Empty(IeSubmissionResponseImporter.Entries(scene.Data, stored));
        Assert.Empty(IeSubmissionResponseImporter.Refused(scene.Data, scene.Week(5)));
        Assert.Superset(new HashSet<string>(["WEEKLY-2027-W05-4-1", "WEEKLY-2027-W05-5-1", "WEEKLY-2027-W05-7-1"]), IeRpnFiles.AcceptedLineItemIds(scene.Data));
        Assert.Equal("Accepted with warnings", IeSubmissionResponseImporter.Sentence(stored.Status));
    }

    [Fact]
    public void AnAcceptedFile_ReadsAsAccepted_WithRevenuesTotals()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IePayrollSubmission file = scene.File(scene.Week(5));

        IeSubmission stored = scene.Accept(file);

        Assert.Equal(IeSubmissionStatus.Completed, stored.Status);
        Assert.Equal((145.72m, 250.27m, 30.88m, 0m, 3), (stored.Response!.Tax, stored.Response.Prsi, stored.Response.Usc, stored.Response.Lpt, stored.Response.Payslips));
        Assert.Equal("Accepted", IeSubmissionResponseImporter.Sentence(stored.Status));
    }

    [Fact]
    public void RevenuesScenario1Response_ReadsAsAccepted()
    {
        var data = new CompanyData();
        IeSubmission submission = Logged(data, "Submission_00001", "LineItem-XYZ-Jan");

        IeResponseRead read = IeSubmissionResponseImporter.Read(data, submission, IeFileFixtures.Text("ros", "Scenario_01_Check_Submission_Response.json"), Imported);

        Assert.Equal(IeSubmissionStatus.Completed, read.Status);
        Assert.Equal((400m, 480m, 240m, 0m, 1), (read.Response!.Tax, read.Response.Prsi, read.Response.Usc, read.Response.Lpt, read.Response.Payslips));
    }

    [Fact]
    public void RevenuesScenario16Response_RefusesItsPayslip_WithTheMessageAndPath()
    {
        var data = new CompanyData();
        IeSubmission submission = Logged(data, "Submission_00001", "LineItem-XYZ-Jan");

        IeResponseRead read = IeSubmissionResponseImporter.Read(data, submission, IeFileFixtures.Text("ros", "Scenario_16_CheckPayrollSubmissionResponse.json"), Imported);
        IeSubmissionResponseImporter.Apply(data, read);

        Assert.Equal(IeSubmissionStatus.CompletedWithErrors, read.Status);
        Assert.Equal(0, read.Response!.Payslips);
        IeResponseEntry error = Assert.Single(read.Errors);
        Assert.Equal(("LineItem-XYZ-Jan", "2038", "uscPaid"), (error.Message.LineItemId, error.Message.Code, error.Message.Path));
        Assert.Null(error.EmployeeId);
        Assert.Equal(["LineItem-XYZ-Jan"], IeSubmissionResponseImporter.RefusedIds(data, "PR-EXAMPLE"));
        Assert.Empty(IeRpnFiles.AcceptedLineItemIds(data));
    }

    [Fact]
    public void AWholeFileRefused_RefusesEveryPayslipInIt()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);
        const string rejected = """
            { "acknowledgementStatus": "REJECTED", "validationErrors": [ { "code": "2002", "path": "employerRegistrationNumber", "description": "Employer registration number is not valid." } ] }
            """;

        IeResponseRead read = Read(scene, submission, rejected);
        IeSubmissionResponseImporter.Apply(scene.Data, read);

        Assert.Equal(IeSubmissionStatus.CompletedWithErrors, read.Status);
        IeResponseEntry error = Assert.Single(read.Errors);
        Assert.Null(error.Message.LineItemId);
        Assert.Equal(0, read.Response!.Payslips);
        Assert.Equal(3, IeSubmissionResponseImporter.Refused(scene.Data, scene.Week(5)).Count);
        Assert.Empty(IeRpnFiles.AcceptedLineItemIds(scene.Data));
    }

    [Fact]
    public void RevenuesDuplicateResponse_StopsTheImport_AndNamesTheSubmission()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);

        IeResponseRead read = Read(scene, submission, IeFileFixtures.Text("ros", "Scenario_30_Duplicate_Payroll_Submission_Response.json"));

        Assert.Equal(IeResponseStopKind.Duplicate, read.Stop!.Kind);
        Assert.Equal("Revenue already has submission WEEKLY-2027-W05-1. Import the response from the first time it was sent.", Shown(read.Stop));
        Assert.Throws<ArgumentException>(() => IeSubmissionResponseImporter.Apply(scene.Data, read));
    }

    [Fact]
    public void RevenuesPendingAndAcknowledgedResponses_AskForTheResponseAgain()
    {
        var data = new CompanyData();
        IeSubmission submission = Logged(data, "01", "LineItem-1");

        IeResponseRead pending = IeSubmissionResponseImporter.Read(data, submission, IeFileFixtures.Text("ros", "1.6_CheckPayrollSubmissionResponse.json"), Imported);
        IeResponseRead acknowledged = IeSubmissionResponseImporter.Read(data, submission, IeFileFixtures.Text("ros", "1.4_PayrollSubmissionResponse.json"), Imported);

        Assert.Equal(IeResponseStopKind.Pending, pending.Stop!.Kind);
        Assert.Equal(IeResponseStopKind.Pending, acknowledged.Stop!.Kind);
        Assert.Equal(IeSubmissionResponseImporter.PendingSentence, Shown(pending.Stop));
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\"?><CheckPayrollSubmissionResponse/>", IeResponseStopKind.Xml)]
    [InlineData("Revenue response", IeResponseStopKind.Unreadable)]
    [InlineData("[]", IeResponseStopKind.Unreadable)]
    [InlineData("{ \"submissionID\": \"WEEKLY-2027-W05-1\" }", IeResponseStopKind.Unreadable)]
    [InlineData("{ \"submissionID\": \"WEEKLY-2027-W05-1\", \"status\": \"QUEUED\" }", IeResponseStopKind.Unreadable)]
    [InlineData("{ \"submissionID\": \"WEEKLY-2027-W05-1\", \"status\": \"NOT_ACKNOWLEDGED\" }", IeResponseStopKind.NotReceived)]
    [InlineData("{ \"submissionID\": \"WEEKLY-2027-W04-1\", \"status\": \"COMPLETED\" }", IeResponseStopKind.OtherSubmission)]
    public void AFileThatIsntThisSubmissionsResponse_StopsWithASentence(string text, IeResponseStopKind kind)
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);

        IeResponseRead read = Read(scene, submission, text);

        Assert.Equal(kind, read.Stop!.Kind);
        Assert.Null(read.Response);
        Assert.DoesNotContain("{", Shown(read.Stop));
    }

    [Fact]
    public void AnotherSubmissionsResponse_SaysWhichOneItIs()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);

        IeResponseRead read = Read(scene, submission, "{ \"submissionID\": \"WEEKLY-2027-W04-1\", \"status\": \"COMPLETED\" }");

        Assert.Equal("This response is for submission WEEKLY-2027-W04-1, not WEEKLY-2027-W05-1. Choose the response for this submission.", Shown(read.Stop!));
    }

    [Fact]
    public void AResponseWithAByteOrderMark_StillReads()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);

        IeResponseRead read = Read(scene, submission, "\uFEFF" + IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-warnings.json"));

        Assert.Null(read.Stop);
        Assert.Equal(IeSubmissionStatus.CompletedWithWarnings, read.Status);
    }

    [Fact]
    public void MarkSent_CountsTheFileWithoutAResponse_AndKeepsTheSentTimeWhenOneArrives()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);
        DateTime sent = new(2027, 1, 29, 9, 30, 0);

        IeFilingChange change = IeSubmissionResponseImporter.MarkSent(scene.Data, submission, sent);

        Assert.Equal((IeSubmissionStatus.SentNoResponse, sent), (change.Submission!.Status, change.Submission.SentAt));
        Assert.Equal("Sent, response not imported", IeSubmissionResponseImporter.Sentence(change.Submission.Status));
        Assert.Contains("WEEKLY-2027-W05-7-1", IeRpnFiles.AcceptedLineItemIds(scene.Data));

        change.Undo();
        Assert.Equal(IeSubmissionStatus.FileReady, IePayrollSubmissionFile.Original(scene.Data, scene.Week(5).Id)!.Status);
        Assert.Empty(IeRpnFiles.AcceptedLineItemIds(scene.Data));
        change.Redo();

        IeSubmission sentNow = IePayrollSubmissionFile.Original(scene.Data, scene.Week(5).Id)!;
        IeSubmission answered = IeSubmissionResponseImporter.Apply(scene.Data, Read(scene, sentNow, IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-warnings.json"))).Submission!;
        Assert.Equal((IeSubmissionStatus.CompletedWithWarnings, sent), (answered.Status, answered.SentAt));
        IeSubmissionResponseImporter.MarkSent(scene.Data, answered, sent.AddHours(1));
        Assert.Equal(IeSubmissionStatus.CompletedWithWarnings, IePayrollSubmissionFile.Original(scene.Data, scene.Week(5).Id)!.Status);
    }

    [Fact]
    public void ASubmissionNoLongerLogged_CantBeMarkedOrAnswered()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        IeSubmission submission = RecordedWeek5(scene);
        IeResponseRead read = Read(scene, submission, IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-warnings.json"));
        scene.Data.IePayrollFilings!.Submissions.Clear();

        Assert.Throws<ArgumentException>(() => IeSubmissionResponseImporter.Apply(scene.Data, read));
        Assert.Throws<ArgumentException>(() => IeSubmissionResponseImporter.MarkSent(scene.Data, submission, Imported));
    }

    [Fact]
    public void EveryStatus_HasItsWindowSentence()
    {
        foreach (IeSubmissionStatus status in Enum.GetValues<IeSubmissionStatus>())
            Assert.False(string.IsNullOrWhiteSpace(IeSubmissionResponseImporter.Sentence(status)));
        foreach (IeResponseStopKind kind in Enum.GetValues<IeResponseStopKind>())
            Assert.False(string.IsNullOrWhiteSpace(IeSubmissionResponseImporter.Sentence(new IeResponseStop(kind, ["A", "B"]))));
        Assert.Equal("Deleted", IeSubmissionResponseImporter.Sentence(IeSubmissionStatus.Deleted));
        Assert.Equal("File ready", IeSubmissionResponseImporter.Sentence(IeSubmissionStatus.FileReady));
    }

    private static string Shown(IeResponseStop stop) =>
        string.Format(CultureInfo.InvariantCulture, IeSubmissionResponseImporter.Sentence(stop), [.. stop.Args]);
}
