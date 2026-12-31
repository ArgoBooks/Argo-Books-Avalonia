using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Ros;

/// <summary>Send to Revenue (design 6.6): the live calls drive the same filing records as the upload route, through X1's and X2's importers.</summary>
public class IeRosFilingsTests
{
    private const string Pending = """{"submissionID":"WEEKLY-2027-W05-1","status":"PENDING"}""";

    private static IeSubmission Stored(IeSubmissionScene scene, PayRun run) => IePayrollSubmissionFile.Original(scene.Data, run.Id)!;

    [Fact]
    public async Task SendingPostsThePayrollThenPollsUntilRevenueHasCheckedItAndStoresTheAnswer()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        var stub = new IeRosStub()
            .Answer(IeFileFixtures.Text("ros", "1.4_PayrollSubmissionResponse.json"))
            .Answer(Pending)
            .Answer(IeSubmissionScene.Completed(file));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosPayrollSent sent = await IeRosFilings.SendPayrollAsync(client, scene.Data, file, scene.Next);

        Assert.Equal([HttpMethod.Post, HttpMethod.Get, HttpMethod.Get], stub.Seen.Select(s => s.Method));
        Assert.Null(sent.PollError);
        Assert.Null(sent.Read!.Stop);
        IeSubmission stored = Stored(scene, run);
        Assert.Equal(IeSubmissionStatus.Completed, stored.Status);
        Assert.NotNull(stored.SentAt);
        Assert.Equal(file.TotalTax, stored.Response!.Tax);
        Assert.Equal(file.Payslips.Count, stored.Response.Payslips);
        Assert.Equal(3, sent.Changes.Count);
    }

    [Fact]
    public async Task UndoingTheChangesInTurnLeavesTheRunUnsent()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        var stub = new IeRosStub()
            .Answer(IeFileFixtures.Text("ros", "1.4_PayrollSubmissionResponse.json"))
            .Answer(IeSubmissionScene.Completed(file));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosPayrollSent sent = await IeRosFilings.SendPayrollAsync(client, scene.Data, file, scene.Next);
        foreach (IeFilingChange change in sent.Changes.Reverse())
            change.Undo();

        Assert.Null(IePayrollSubmissionFile.Original(scene.Data, run.Id));
    }

    [Fact]
    public async Task StillPendingAtTheLastPollLeavesItSentWithTheResponseToFetchLater()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "1.4_PayrollSubmissionResponse.json")).Answer(Pending).Answer(Pending);
        using IeRosClient client = IeRosTestKit.Client(stub, IeRosTestKit.Options() with { MaxPolls = 2 });

        IeRosPayrollSent sent = await IeRosFilings.SendPayrollAsync(client, scene.Data, file, scene.Next);

        Assert.Equal(IeResponseStopKind.Pending, sent.Read!.Stop!.Kind);
        Assert.Equal(IeSubmissionStatus.SentNoResponse, Stored(scene, run).Status);
    }

    [Fact]
    public async Task LosingTheConnectionWhilePollingKeepsWhatWasSentAndSaysWhy()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "1.4_PayrollSubmissionResponse.json")).Fail(new HttpRequestException("offline"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosPayrollSent sent = await IeRosFilings.SendPayrollAsync(client, scene.Data, file, scene.Next);

        Assert.Equal(IeRosErrorKind.Unreachable, sent.PollError!.Kind);
        Assert.Null(sent.Read);
        Assert.Equal(2, sent.Changes.Count);
        Assert.Equal(IeSubmissionStatus.SentNoResponse, Stored(scene, run).Status);
    }

    [Fact]
    public async Task ARunSentEarlierIsCheckedAgainAndItsAnswerStored()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        IeSubmission sent = scene.Send(file);
        var stub = new IeRosStub().Answer(IeSubmissionScene.Completed(file));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosPayrollChecked check = await IeRosFilings.CheckPayrollAsync(client, scene.Data, sent, scene.Next);

        Assert.Equal("https://www.ros.ie/paye-employers/v1/rest/payroll/1234567FA/2027/WEEKLY-2027-W05/WEEKLY-2027-W05-1?softwareUsed=Argo%20Books&softwareVersion=2.0.28", stub.Last.Uri.AbsoluteUri);
        Assert.NotNull(check.Change);
        Assert.Equal(IeSubmissionStatus.Completed, Stored(scene, run).Status);
    }

    [Fact]
    public async Task ARejectedFileIsStoredWithRevenuesReasons()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        var stub = new IeRosStub().Answer("""{"acknowledgementStatus":"REJECTED","validationErrors":[{"code":"1009","path":"taxYear","description":"Invalid Tax Year selected based on the version of schema used."}]}""");
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosPayrollSent sent = await IeRosFilings.SendPayrollAsync(client, scene.Data, file, scene.Next);

        Assert.Single(stub.Seen);
        IeSubmission stored = Stored(scene, run);
        Assert.Equal(IeSubmissionStatus.CompletedWithErrors, stored.Status);
        Assert.Equal("1009", Assert.Single(stored.Response!.Errors).Code);
        Assert.Equal(0, stored.Response.Payslips);
        Assert.Null(sent.Read!.Stop);
    }

    [Fact]
    public async Task ASubmissionRevenueAlreadyHasIsCheckedRatherThanRefused()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        var stub = new IeRosStub()
            .Answer(IeFileFixtures.Text("ros", "Scenario_30_Duplicate_Payroll_Submission_Response.json"), HttpStatusCode.BadRequest)
            .Answer(IeSubmissionScene.Completed(file));
        using IeRosClient client = IeRosTestKit.Client(stub);

        await IeRosFilings.SendPayrollAsync(client, scene.Data, file, scene.Next);

        Assert.Equal([HttpMethod.Post, HttpMethod.Get], stub.Seen.Select(s => s.Method));
        Assert.Equal(IeSubmissionStatus.Completed, Stored(scene, run).Status);
    }

    [Fact]
    public async Task WhenTheSendItselfFailsNothingIsRecorded()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        PayRun run = scene.Week(5);
        IePayrollSubmission file = scene.File(run);
        var stub = new IeRosStub().Answer("""{"validationErrors":[{"code":1012,"description":"Unable to authenticate request: Invalid request header provided."}]}""", HttpStatusCode.Unauthorized);
        using IeRosClient client = IeRosTestKit.Client(stub);

        var failure = await Assert.ThrowsAsync<IeRosException>(() => IeRosFilings.SendPayrollAsync(client, scene.Data, file, scene.Next));

        Assert.Equal(IeRosErrorKind.Unauthenticated, failure.Error.Kind);
        Assert.Null(IePayrollSubmissionFile.Original(scene.Data, run.Id));
    }

    [Fact]
    public async Task EnhancedReportingIsSentThenCheckedAndTheFileMarkedSent()
    {
        (IeSubmissionScene scene, IeErrSubmission file) = IeRosClientTests.ErrScene();
        using IeSubmissionScene owned = scene;
        var stub = new IeRosStub()
            .Answer("""{"acknowledgementStatus":"ACKNOWLEDGED"}""")
            .Answer(new JsonObject
            {
                ["submissionID"] = file.SubmissionId,
                ["status"] = "COMPLETED",
                ["expenseBenefitSubmissionSummary"] = new JsonObject
                {
                    ["amount"] = file.Total,
                    ["expensesBenefitsCount"] = file.Items.Count,
                    ["expensesBenefitsToDeleteCount"] = 0,
                },
            }.ToJsonString());
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosErrSent sent = await IeRosFilings.SendEnhancedReportingAsync(client, scene.Data, file, scene.Next);

        Assert.Equal("COMPLETED", sent.Check!.Status);
        Assert.Equal(file.Total, sent.Check.Summary!.Amount);
        IeErrFile stored = Assert.Single(scene.Data.IePayrollFilings!.ErrFiles);
        Assert.Equal(file.SubmissionId, stored.SubmissionId);
        Assert.NotNull(stored.SentAt);
        Assert.Equal(2, sent.Changes.Count);
    }

    [Fact]
    public async Task ARejectedEnhancedReportingFileIsNotRecordedAsSent()
    {
        (IeSubmissionScene scene, IeErrSubmission file) = IeRosClientTests.ErrScene();
        using IeSubmissionScene owned = scene;
        var stub = new IeRosStub().Answer("""{"acknowledgementStatus":"REJECTED","validationErrors":[{"code":"5001","description":"Invalid run reference."}]}""");
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosErrSent sent = await IeRosFilings.SendEnhancedReportingAsync(client, scene.Data, file, scene.Next);

        Assert.False(sent.Acknowledgement.IsAcknowledged);
        Assert.Equal("5001", Assert.Single(sent.Acknowledgement.ValidationErrors).Code);
        Assert.Empty(sent.Changes);
        Assert.Empty(scene.Data.IePayrollFilings?.ErrFiles ?? []);
    }

    [Fact]
    public async Task GettingRpnsLooksUpTheExistingStaffAndRegistersTheNewOnes()
    {
        CompanyData data = IeFileStaff.Company();
        IeRpnRequest request = IeRpnFiles.For(data, 2027, IeFileStaff.Morning, IeFileStaff.Version);
        var stub = new IeRosStub()
            .Answer(IeFileFixtures.Text("corrib", "RPN-lookup-response-1234567FA-2027-01-29.json"))
            .Answer(IeFileFixtures.Text("corrib", "RPN-new-response-1234567FA-2027-01-29.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IReadOnlyList<IeRpnImportResult> results = await IeRosFilings.GetRpnsAsync(client, data, request, IeFileStaff.Morning);

        Assert.Equal([HttpMethod.Get, HttpMethod.Post], stub.Seen.Select(s => s.Method));
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Null(r.Stop));
        Assert.All(results, r => Assert.Equal("ROS", r.FileName));
    }
}
