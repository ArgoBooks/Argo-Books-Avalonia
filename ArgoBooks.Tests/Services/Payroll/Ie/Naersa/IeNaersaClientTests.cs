using System.Net;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Naersa;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using ArgoBooks.Tests.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Naersa;

/// <summary>Each REST service NAERSA's Payroll API Specification Guide 1.6.4.3 and connectivity guide 1.3.2 give: the address, headers and body sent, and the spec's sample answers read back.</summary>
public class IeNaersaClientTests
{
    private const string Live = "https://b2b.myfuturefund.ie/payrollapi/v1";

    private const string Software = "softwareUsed=Argo%20Books&softwareVersion=2.0.28";

    private const string Trace = "550e8400-e29b-41d4-a716-446655440000";

    private static IeMffSubmission Week5File(CompanyData? data = null)
    {
        data ??= IeFileStaff.Company(withAepn: true);
        PayRun run = IeFileStaff.Week5(data);
        return IeMyFutureFundFile.For(data, run, new DateTime(2027, 1, 29, 10, 0, 0), IeFileStaff.Version)!;
    }

    private static string Errors(string code, string message) =>
        $$$"""{"inputFields":{},"errors":{"empty":false,"errorDetails":[{"errorCode":"{{{code}}}","message":"{{{message}}}"}]}}""";

    [Fact]
    public void TheLiveAndTestAddressesAreNaersas()
    {
        Assert.Equal("https://b2b.myfuturefund.ie/payrollapi/v1", IeNaersaClient.LiveBaseUrl);
        Assert.Equal("https://b2b.myfuturefund-nonprod.ie/payrollapi/v1", IeNaersaClient.TestBaseUrl);
    }

    [Fact]
    public async Task AGet_CarriesEveryHeaderTheSpecMarksMandatory_AndNoDigest()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("checkstatus-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaStatus> reply = await client.CheckStatusAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Get, seen.Method);
        Assert.Equal($"{Live}/contributions/checkstatus/2027/1234567FA/WEEKLY-2027-W05/WEEKLY-2027-W05-1?{Software}", seen.Uri.AbsoluteUri);
        Assert.Equal("application/json", seen.Header("Accept"));
        Assert.Equal("application/json; charset=UTF-8", seen.Header("Content-Type"));
        Assert.Equal("no-cache", seen.Header("Cache-Control"));
        Assert.Equal(Trace, seen.Header("X-trace-id"));
        Assert.Equal("2027-01-29T09:30:15.000Z", seen.Header("Date"));
        Assert.Equal("b2b.myfuturefund.ie", seen.Header("Host"));
        Assert.Equal("(request-target) date host", seen.SignatureParts()["headers"]);
        Assert.Equal(string.Empty, seen.Header("Digest"));
        Assert.Equal(string.Empty, seen.Header("Accept-Encoding"));
        Assert.Empty(seen.Body ?? []);
        IeNaersaTestKit.AssertSigned(seen);
        Assert.Equal(Trace, reply.TraceId);
    }

    [Fact]
    public async Task EveryTraceIdIsANewUuidOfTheShapeNaersaChecks()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("checkstatus-response.json")).Naersa(IeNaersaTestKit.Fixture("checkstatus-response.json"));
        using var client = new IeNaersaClient(stub, IeRosTestKit.Certificate(), IeRosTestKit.Options());

        await client.CheckStatusAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");
        await client.CheckStatusAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        string[] ids = [.. stub.Seen.Select(s => s.Header("X-trace-id"))];
        Assert.All(ids, id => Assert.Matches("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[1-5][0-9a-fA-F]{3}-[89abAB][0-9a-fA-F]{3}-[0-9a-fA-F]{12}$", id));
        Assert.NotEqual(ids[0], ids[1]);
    }

    [Fact]
    public async Task TestConnection_IsAPlainGetNamingTheSoftware_WithNoSignature()
    {
        var stub = new IeRosStub().Answer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Connected successfully to NAERSA, Thanks.") });
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        string answer = await client.TestConnectionAsync();

        Assert.Equal("Connected successfully to NAERSA, Thanks.", answer);
        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Get, seen.Method);
        Assert.Equal($"{Live}/testconnection/Argo%20Books", seen.Uri.AbsoluteUri);
        Assert.Equal("application/json", seen.Header("Accept"));
        Assert.Equal("application/json; charset=UTF-8", seen.Header("Content-Type"));
        Assert.Equal(string.Empty, seen.Header("Signature"));
    }

    [Fact]
    public async Task Handshake_WithTheEmployersCertificate_NamesTheEmployer()
    {
        var stub = new IeRosStub().Answer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\n\"Handshake successful.\"\n}") });
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaHandshake> reply = await client.HandshakeAsync("1234567FA");

        Assert.Equal("Handshake successful.", reply.Value.Message);
        Assert.Equal($"{Live}/handshake?{Software}&employerReg=1234567FA", stub.Last.Uri.AbsoluteUri);
        IeNaersaTestKit.AssertSigned(stub.Last);
    }

    [Fact]
    public async Task Handshake_WithAnAgentsCertificate_NamesOnlyTheAgent_AsNaersaRefusesTheOtherField()
    {
        var stub = new IeRosStub().Answer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"Handshake successful.\"}") });
        using IeNaersaClient client = IeNaersaTestKit.Client(stub, IeRosTestKit.Options() with { AgentTain = "12345A" });

        await client.HandshakeAsync("1234567FA");

        Assert.Equal($"{Live}/handshake?{Software}&agentTAIN=12345A", stub.Last.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task Handshake_RefusedSignature_IsUnauthenticated_WithNaersasWords()
    {
        var stub = new IeRosStub().Answer(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\n\"Invalid Signature\"\n}") });
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException e = await Assert.ThrowsAsync<IeNaersaException>(() => client.HandshakeAsync("1234567FA"));

        Assert.Equal(IeNaersaErrorKind.Unauthenticated, e.Error.Kind);
        Assert.Equal(401, e.Error.StatusCode);
        Assert.Equal("Invalid Signature", Assert.Single(e.Error.Messages).Message);
    }

    [Fact]
    public async Task Handshake_NeedsAnEmployerOrAnAgent()
    {
        using IeNaersaClient client = IeNaersaTestKit.Client(new IeRosStub());

        await Assert.ThrowsAsync<ArgumentException>(() => client.HandshakeAsync(null));
    }

    [Fact]
    public async Task AepnDownload_FirstBatch_SendsNoBatchNumber_AndReadsTheSpecsSample()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("downloadpayrollaepn-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaAepnBatch> reply = await client.DownloadAepnBatchAsync("1234567FA");

        Assert.Equal($"{Live}/aepn/downloadpayrollaepn/1234567FA?{Software}", stub.Last.Uri.AbsoluteUri);
        IeNaersaAepnBatch batch = reply.Value;
        Assert.Equal(("aepnResponse", 24000, 1, 2), (batch.RequestType, batch.TotalCount, batch.BatchNumber, batch.MaxBatchNumber));
        IeNaersaAepnRecord record = Assert.Single(batch.Records);
        Assert.Equal(("7001790JA", "923456E", "Róisín", "O'Donnell", "Active"), (record.EmployeePpsn, record.EmploymentId, record.EmployeeFirstName, record.EmployeeFamilyName, record.EnrolmentStatus));
        Assert.Equal(new DateTime(2025, 12, 12), record.AepnEnrolmentDate);
        Assert.Equal(new DateTime(2025, 11, 12, 8, 8, 8), record.AepnDownloadDateTime);
        Assert.Equal(new DateTime(2025, 12, 12), record.AepnIssueDate);
        Assert.Equal((4, "Enrolment", 1.5m, 1.5m), (record.AepnNumber, record.AepnChangeEvent, record.ErContributionRate, record.EeContributionRate));
        Assert.False(reply.NoData);
    }

    [Fact]
    public async Task AepnDownload_ReadsNaersasSampleFile_WhichSendsSomeAepnNumbersAsText()
    {
        var stub = new IeRosStub().Naersa(IeFileFixtures.Text("naersa", "AEPN_DOWNLOAD_JSON.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaAepnBatch> reply = await client.DownloadAepnBatchAsync("9035977EH");

        Assert.Equal(9, reply.Value.Records.Count);
        IeNaersaAepnRecord caitlin = reply.Value.Records.Single(r => r.EmployeeFirstName == "Caitlin");
        Assert.Equal((2, "Opted Out", 0m), (caitlin.AepnNumber, caitlin.EnrolmentStatus, caitlin.EeContributionRate));
    }

    [Fact]
    public async Task AepnDownload_AsksForEveryBatchTheFirstAnswerCounts()
    {
        string Batch(int n, int of, string ppsn) => $$$"""
            {"inputFields":{"employerReg":"1234567FA"},"data":{"requestType":"aepnResponse","totalCount":2,"batchNumber":{{{n}}},"maxBatchNumber":{{{of}}},
             "aepnResponseBody":{"aepnDataset":[{"employeePPSN":"{{{ppsn}}}","employmentID":"{{{n}}}","employeeFirstName":"A","employeeFamilyName":"B","enrolmentStatus":"Active",
             "aepnEnrolmentDate":"2026-01-01","aepnDownloadDateTime":"2027-01-29 08:44:51","aepnIssueDate":"2026-01-01","aepnNumber":1,"aepnChangeEvent":"Auto Enrolment",
             "erContributionRate":1.5,"eeContributionRate":1.5}]}},"errors":{"empty":true,"errorDetails":[]}}
            """;
        var stub = new IeRosStub().Naersa(Batch(1, 3, "0000003F")).Naersa(Batch(2, 3, "1234567T")).Naersa(Batch(3, 3, "0000004H"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IReadOnlyList<IeNaersaReply<IeNaersaAepnBatch>> batches = await client.DownloadAepnAsync("1234567FA");

        Assert.Equal([1, 2, 3], batches.Select(b => b.Value.BatchNumber));
        Assert.Equal(
            [$"{Live}/aepn/downloadpayrollaepn/1234567FA?{Software}", $"{Live}/aepn/downloadpayrollaepn/1234567FA?{Software}&batchNumber=2",
             $"{Live}/aepn/downloadpayrollaepn/1234567FA?{Software}&batchNumber=3"],
            stub.Seen.Select(s => s.Uri.AbsoluteUri));
        Assert.Equal(["0000003F", "1234567T", "0000004H"], batches.SelectMany(b => b.Value.Records).Select(r => r.EmployeePpsn));
    }

    [Fact]
    public async Task AepnDownload_AnAgentAddsTheirTainBeforeTheBatch_AsTheSpecsOrderHasIt()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("downloadpayrollaepn-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub, IeRosTestKit.Options() with { AgentTain = "12345A" });

        await client.DownloadAepnBatchAsync("1234567FA", 2);

        Assert.Equal($"{Live}/aepn/downloadpayrollaepn/1234567FA?{Software}&agentTAIN=12345A&batchNumber=2", stub.Last.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task AepnDownload_NoDataFound_IsAnEmptyAnswer_NotAFailure()
    {
        var stub = new IeRosStub().Naersa("""
            {"inputFields":{"employerReg":"1234567FA"},"data":{"requestType":"aepnResponse","totalCount":1,"batchNumber":1,"maxBatchNumber":1,"aepnResponseBody":{"aepnDataset":[]}},
             "errors":{"empty":false,"errorDetails":[{"errorCode":"MFFERR091","message":"No Data Found with input parameters"}]}}
            """);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaAepnBatch> reply = await client.DownloadAepnBatchAsync("1234567FA");

        Assert.True(reply.NoData);
        Assert.Empty(reply.Value.Records);
        Assert.Equal(IeNaersaCodes.NoDataFound, Assert.Single(reply.Messages).Code);
    }

    [Fact]
    public async Task Contributions_PostXOnesFileAsTheBody_ToItsRunAndSubmission()
    {
        IeMffSubmission file = Week5File();
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaAcknowledgement> reply = await client.SubmitContributionsAsync(file);

        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"{Live}/contributions/updatecontributions/2027/1234567FA/WEEKLY-2027-W05/WEEKLY-2027-W05-1?{Software}&fileDate=2027-01-29", seen.Uri.AbsoluteUri);
        Assert.Equal(new UTF8Encoding(false).GetBytes(IeMyFutureFundFile.Write(file)), seen.Body);
        Assert.Equal(Convert.ToBase64String(SHA512.HashData(seen.Body!)), seen.Header("Digest"));
        Assert.Equal("application/json; charset=UTF-8", seen.Header("Content-Type"));
        Assert.Equal("(request-target) date host digest", seen.SignatureParts()["headers"]);
        IeNaersaTestKit.AssertSigned(seen);
        Assert.True(reply.Value.FileAcknowledged);
        Assert.Equal("GUID91821", reply.Value.AcknowledgementNumber);
    }

    [Fact]
    public async Task Contributions_ForAnAgent_CarryTheTainInTheAddressToo()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        data.Settings.Company.IePayroll!.AgentTain = "12345A";
        IeMffSubmission file = Week5File(data);
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub, IeRosTestKit.Options() with { AgentTain = "12345A" });

        await client.SubmitContributionsAsync(file);

        Assert.Equal($"{Live}/contributions/updatecontributions/2027/1234567FA/WEEKLY-2027-W05/WEEKLY-2027-W05-1?{Software}&agentTAIN=12345A&fileDate=2027-01-29", stub.Last.Uri.AbsoluteUri);
        Assert.Contains("\"agentTAIN\": \"12345A\"", stub.Last.Text);
    }

    [Fact]
    public async Task Contributions_WithProblems_AreNeverSent()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        IeMffSubmission file = Week5File(data) with { EmployerRegistrationNumber = "" };
        var stub = new IeRosStub();
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        await Assert.ThrowsAsync<ArgumentException>(() => client.SubmitContributionsAsync(file));
        Assert.Empty(stub.Seen);
    }

    [Fact]
    public async Task Contributions_RefusedWholeFile_IsRejected_WithNaersasCodeTrimmed()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("updatecontributions-invalid-employer.json"), (HttpStatusCode)422);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException e = await Assert.ThrowsAsync<IeNaersaException>(() => client.SubmitContributionsAsync(Week5File()));

        Assert.Equal(IeNaersaErrorKind.Rejected, e.Error.Kind);
        Assert.Equal(422, e.Error.StatusCode);
        Assert.True(e.Error.Has(IeNaersaCodes.InvalidEmployerReg));
        Assert.Equal("Invalid employerReg.", e.Error.Messages[0].Message);
        Assert.Equal(Trace, e.Error.TraceId);
        Assert.False(e.Error.CanRetry);
    }

    [Fact]
    public async Task Contributions_NotAcknowledged_WithASuccessStatus_AreRejectedToo()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("updatecontributions-invalid-employer.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException e = await Assert.ThrowsAsync<IeNaersaException>(() => client.SubmitContributionsAsync(Week5File()));

        Assert.Equal(IeNaersaErrorKind.Rejected, e.Error.Kind);
        Assert.Equal(200, e.Error.StatusCode);
    }

    [Theory]
    [InlineData("No Data Found", IeNaersaUploadStatus.NoDataFound, false, false)]
    [InlineData("Success", IeNaersaUploadStatus.Success, false, false)]
    [InlineData("In-Progress", IeNaersaUploadStatus.InProgress, false, false)]
    [InlineData("Error", IeNaersaUploadStatus.Error, true, false)]
    [InlineData("Success with warnings", IeNaersaUploadStatus.SuccessWithWarnings, false, true)]
    [InlineData("Partial success with errors", IeNaersaUploadStatus.PartialSuccessWithErrors, true, false)]
    [InlineData("Partial success with errors and warnings", IeNaersaUploadStatus.PartialSuccessWithErrorsAndWarnings, true, true)]
    [InlineData("Something new", IeNaersaUploadStatus.Unknown, false, false)]
    public void CheckStatus_ReadsEachStatusTheSchemaLists(string text, IeNaersaUploadStatus status, bool errors, bool warnings)
    {
        var answer = new IeNaersaStatus { ContributionUploadStatus = text };

        Assert.Equal(status, answer.Status);
        Assert.Equal((errors, warnings), (answer.HasErrors, answer.HasWarnings));
        Assert.Equal(status == IeNaersaUploadStatus.InProgress, answer.IsPending);
    }

    [Fact]
    public async Task CheckStatus_ReadsTheSpecsSample()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("checkstatus-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaStatus> reply = await client.CheckStatusAsync(2025, "1234567T", "Week_01", "Week_01_02");

        Assert.Equal(IeNaersaUploadStatus.Success, reply.Value.Status);
    }

    [Fact]
    public async Task CheckStatus_NoDataFound_ComesBackAsThatStatus()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("checkstatus-nodata.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaStatus> reply = await client.CheckStatusAsync(2025, "1234567T", "Week_01", "Week_01_02");

        Assert.True(reply.NoData);
        Assert.Equal(IeNaersaUploadStatus.NoDataFound, reply.Value.Status);
    }

    [Fact]
    public async Task WaitForStatus_PollsWhileNaersaIsStillProcessing()
    {
        string Status(string s) => $$$"""{"inputFields":{},"data":{"contributionUploadStatus":"{{{s}}}"},"errors":{"empty":true,"errorDetails":[]}}""";
        var stub = new IeRosStub().Naersa(Status("In-Progress")).Naersa(IeNaersaTestKit.Fixture("checkstatus-nodata.json")).Naersa(Status("Partial success with errors"));
        var waits = new List<TimeSpan>();
        using IeNaersaClient client = IeNaersaTestKit.Client(stub, IeRosTestKit.Options(waits));

        IeNaersaReply<IeNaersaStatus> reply = await client.WaitForStatusAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        Assert.Equal(IeNaersaUploadStatus.PartialSuccessWithErrors, reply.Value.Status);
        Assert.Equal(3, stub.Seen.Count);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)], waits);
    }

    [Fact]
    public async Task WaitForStatus_StopsAtTheLastPoll()
    {
        const string busy = """{"inputFields":{},"data":{"contributionUploadStatus":"In-Progress"},"errors":{"empty":true,"errorDetails":[]}}""";
        var stub = new IeRosStub().Naersa(busy).Naersa(busy).Naersa(busy);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub, IeRosTestKit.Options() with { MaxPolls = 2 });

        IeNaersaReply<IeNaersaStatus> reply = await client.WaitForStatusAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        Assert.True(reply.Value.IsPending);
        Assert.Equal(2, stub.Seen.Count);
    }

    [Fact]
    public async Task ErrorDetails_ReadsEachListOfTheSpecsSample()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("errordetails-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaErrorDetails> reply = await client.ErrorDetailsAsync(2025, "1234567T", "Week_01", "Week_01_02");

        Assert.Equal($"{Live}/contributions/errordetails/2025/1234567T/Week_01/Week_01_02?{Software}", stub.Last.Uri.AbsoluteUri);
        IeNaersaErrorDetails details = reply.Value;
        Assert.Equal(("MFFERR001", "Incorrect Employer Reg ID.", (string?)null), (details.ContributionErrors[0].Code, details.ContributionErrors[0].Message, details.ContributionErrors[0].LineItemId));
        Assert.Empty(details.ContributionWarnings);
        Assert.Equal(("MFFERR025", "Gross Pay is missing.", "Week_01_02_100"), (details.RecordErrors[0].Code, details.RecordErrors[0].Message, details.RecordErrors[0].LineItemId));
        Assert.Equal(("MFFWAR002", "Week_01_02_101"), (details.RecordWarnings[0].Code, details.RecordWarnings[0].LineItemId));
    }

    [Fact]
    public async Task ReconSummary_ReadsTheSpecsSample_EvenWithTheSpacesAfterItsNames()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("reconsummary-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaReconSummary> reply = await client.ReconSummaryAsync("1234567FA", new DateTime(2027, 1, 1), new DateTime(2027, 3, 31));

        Assert.Equal($"{Live}/contributions/reconsummary/1234567FA/2027-01-01/2027-03-31?{Software}", stub.Last.Uri.AbsoluteUri);
        IeNaersaReconSummary summary = reply.Value;
        Assert.Equal((1, 848.46m, 848.46m), (summary.PeriodSummary.CountPayrollRuns, summary.PeriodSummary.TotalEEContributions, summary.PeriodSummary.TotalERContributions));
        Assert.Equal(["Week_01", "Week_02"], summary.PayrollRunDetails.Select(r => r.PayrollRunReference));
        IeNaersaRunSummary week2 = summary.PayrollRunDetails[1];
        Assert.Equal((2025, new DateTime(2025, 12, 19), 10, 10), (week2.TaxYear, week2.ContributionSubmissionDate, week2.CountLineItemsWithSuccess, week2.CountLineItemsWithError));
        Assert.Equal((424.23m, 424.23m, 424.23m, 424.23m),
            (week2.TotalEEContributionsWithSuccess, week2.TotalERContributionsWithSuccess, week2.TotalEEContributionsWithError, week2.TotalERContributionsWithError));
    }

    [Theory]
    [InlineData(2027, 1, 1, 2027, 4, 2)]
    [InlineData(2027, 3, 1, 2027, 2, 28)]
    public async Task ReconSummary_TakesAtMostThreeMonths_InOrder(int y1, int m1, int d1, int y2, int m2, int d2)
    {
        var stub = new IeRosStub();
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        await Assert.ThrowsAsync<ArgumentException>(() => client.ReconSummaryAsync("1234567FA", new DateTime(y1, m1, d1), new DateTime(y2, m2, d2)));
        Assert.Empty(stub.Seen);
    }

    [Fact]
    public async Task ReconSummary_NoDataFound_WithTheRegistersStatus_IsAnEmptyPeriod()
    {
        var stub = new IeRosStub().Naersa("""
            {"inputFields":{},"data":{"periodSummary":{"countPayrollRuns":0,"totalEEContributions":0.00,"totalERContributions":0.00},"payrollRunDetails":[]},
             "errors":{"empty":false,"errorDetails":[{"errorCode":"MFFERR091","message":"No Data Found with input parameters"}]}}
            """, (HttpStatusCode)422);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaReconSummary> reply = await client.ReconSummaryAsync("1234567FA", new DateTime(2027, 1, 1), new DateTime(2027, 1, 31));

        Assert.True(reply.NoData);
        Assert.Equal(0, reply.Value.PeriodSummary.CountPayrollRuns);
        Assert.Empty(reply.Value.PayrollRunDetails);
    }

    [Fact]
    public async Task ReconDetails_ReadsTheSpecsSample()
    {
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("recondetails-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaReply<IeNaersaReconDetails> reply = await client.ReconDetailsBatchAsync(2025, "1234567T", "Week_01");

        Assert.Equal($"{Live}/contributions/recondetails/2025/1234567T/Week_01?{Software}", stub.Last.Uri.AbsoluteUri);
        Assert.Equal((24000, 1, 2), (reply.Value.TotalCount, reply.Value.BatchNumber, reply.Value.MaxBatchNumber));
        IeNaersaReconLine line = Assert.Single(reply.Value.ScheduleMemberSummary);
        Assert.Equal(("Week_01_02", "Week_01_02_100", "7001790JA", "Róisín", "O'Donnell", "923456E"),
            (line.SubmissionId, line.LineItemId, line.EmployeePpsn, line.EmployeeFirstName, line.EmployeeFamilyName, line.EmploymentId));
        Assert.Equal((1, new DateTime(2025, 12, 12), "CONDUE", new DateTime(2025, 12, 12)), (line.AepnNumber, line.PayDate, line.LineItemSubmissionStatus, line.LineItemSubmissionDate));
        Assert.Equal((1500.00m, 22.50m, 22.50m, (string?)null, new DateTime(2025, 12, 12)), (line.GrossPay, line.ErContribution, line.EeContribution, line.PayReason, line.ExitDate));
    }

    [Fact]
    public async Task ReconDetails_AsksForEveryBatch()
    {
        string Batch(int n) => $$$"""
            {"inputFields":{},"data":{"totalCount":2,"batchNumber":{{{n}}},"maxBatchNumber":2,"scheduleMemberSummary":[{"lineitemID":"WEEKLY-2027-W05-{{{n}}}-1","lineitemSubmissionStatus":"SETTLED"}]},
             "errors":{"empty":true,"errorDetails":[]}}
            """;
        var stub = new IeRosStub().Naersa(Batch(1)).Naersa(Batch(2));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IReadOnlyList<IeNaersaReply<IeNaersaReconDetails>> batches = await client.ReconDetailsAsync(2027, "1234567FA", "WEEKLY-2027-W05");

        Assert.Equal([$"{Live}/contributions/recondetails/2027/1234567FA/WEEKLY-2027-W05?{Software}", $"{Live}/contributions/recondetails/2027/1234567FA/WEEKLY-2027-W05?{Software}&batchNumber=2"],
            stub.Seen.Select(s => s.Uri.AbsoluteUri));
        Assert.Equal(["WEEKLY-2027-W05-1-1", "WEEKLY-2027-W05-2-1"], batches.SelectMany(b => b.Value.ScheduleMemberSummary).Select(l => l.LineItemId));
    }

    [Theory]
    [InlineData(401, "MFFINTERR0043", IeNaersaErrorKind.Unauthenticated, false)]
    [InlineData(401, "MFFINTERR0064", IeNaersaErrorKind.Unauthenticated, false)]
    [InlineData(403, "MFFINTERR0065", IeNaersaErrorKind.Forbidden, false)]
    [InlineData(404, "", IeNaersaErrorKind.NotFound, false)]
    [InlineData(405, "", IeNaersaErrorKind.MethodNotAllowed, false)]
    [InlineData(400, "MFFINTERR0004", IeNaersaErrorKind.Rejected, false)]
    [InlineData(422, "MFFINTERR0057", IeNaersaErrorKind.Rejected, false)]
    [InlineData(500, "MFFINTERR0066", IeNaersaErrorKind.ServerFault, true)]
    [InlineData(502, "MFFINTERR0099", IeNaersaErrorKind.RevenueUnavailable, true)]
    [InlineData(503, "MFFINTERR0038", IeNaersaErrorKind.RevenueUnavailable, true)]
    [InlineData(418, "", IeNaersaErrorKind.Unexpected, false)]
    public async Task Failures_AreSortedByTheStatusTheErrorRegisterGives(int status, string code, IeNaersaErrorKind kind, bool retry)
    {
        var stub = new IeRosStub().Naersa(Errors(code, "Authentication Failed with NAERSA."), (HttpStatusCode)status);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException e = await Assert.ThrowsAsync<IeNaersaException>(() => client.CheckStatusAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1"));

        Assert.Equal(kind, e.Error.Kind);
        Assert.Equal(status, e.Error.StatusCode);
        Assert.Equal(retry, e.Error.CanRetry);
        if (code.Length > 0)
            Assert.True(e.Error.Has(code));
    }

    [Fact]
    public async Task AnErrorInASuccessfulAnswer_IsStillAFailure_AsTheSpecSaysToIgnoreItsData()
    {
        var stub = new IeRosStub().Naersa("""
            {"inputFields":{},"data":{"contributionUploadStatus":"Success"},"errors":{"empty":false,"errorDetails":[{"errorCode":"MFFINTERR0007","message":"Invalid agentTAIN."}]}}
            """);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException e = await Assert.ThrowsAsync<IeNaersaException>(() => client.CheckStatusAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1"));

        Assert.Equal(IeNaersaErrorKind.Rejected, e.Error.Kind);
        Assert.True(e.Error.Has("MFFINTERR0007"));
    }

    [Fact]
    public async Task NoConnection_OrATimeout_IsUnreachable()
    {
        var stub = new IeRosStub().Fail(new HttpRequestException("No route to host")).Fail(new TaskCanceledException("Timed out"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException down = await Assert.ThrowsAsync<IeNaersaException>(() => client.DownloadAepnBatchAsync("1234567FA"));
        IeNaersaException slow = await Assert.ThrowsAsync<IeNaersaException>(() => client.DownloadAepnBatchAsync("1234567FA"));

        Assert.Equal(IeNaersaErrorKind.Unreachable, down.Error.Kind);
        Assert.Equal(IeNaersaErrorKind.Unreachable, slow.Error.Kind);
        Assert.True(down.Error.CanRetry);
    }

    [Fact]
    public async Task ASuccessThatIsntNaersasJson_IsUnreadable()
    {
        var stub = new IeRosStub().Answer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Service unavailable</html>") });
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException e = await Assert.ThrowsAsync<IeNaersaException>(() => client.ErrorDetailsAsync(2027, "1234567FA", "WEEKLY-2027-W05", "WEEKLY-2027-W05-1"));

        Assert.Equal(IeNaersaErrorKind.Unreadable, e.Error.Kind);
        Assert.Equal("<html>Service unavailable</html>", e.Error.Body);
    }
}
