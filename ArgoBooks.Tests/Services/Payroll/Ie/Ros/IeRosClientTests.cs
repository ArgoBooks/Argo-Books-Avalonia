using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Ros;

/// <summary>Each ROS service the live route calls (design 5.4 and 6.6): the path, query and body Revenue's OpenAPI document gives, the signed headers, and the answers read back.</summary>
public class IeRosClientTests
{
    private const string Live = "https://www.ros.ie/paye-employers/v1/rest";

    private const string Software = "softwareUsed=Argo%20Books&softwareVersion=2.0.28";

    private static IeRpnRequest RpnRequest(CompanyData? data = null) => IeRpnFiles.For(data ?? IeFileStaff.Company(), 2027, IeFileStaff.Morning, IeFileStaff.Version);

    private static JsonNode RequestBody(string file) => JsonNode.Parse(file)!["requestBody"]!;

    [Fact]
    public void TheLiveAndTestAddressesAreRevenues()
    {
        Assert.Equal("https://www.ros.ie/paye-employers/v1/rest", IeRosClient.LiveBaseUrl);
        Assert.Equal("https://softwaretest.ros.ie/paye-employers/v1/rest", IeRosClient.TestBaseUrl);
    }

    [Fact]
    public async Task TheHandshakeIsASignedGetThatNamesTheSoftware()
    {
        var stub = new IeRosStub().Answer("""{"connectionStatus":"SUCCESS"}""");
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeHandshakeResponse> reply = await client.HandshakeAsync();

        Assert.Equal("SUCCESS", reply.Value.ConnectionStatus);
        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Get, seen.Method);
        Assert.Equal($"{Live}/handshake?{Software}", seen.Uri.AbsoluteUri);
        Assert.Null(seen.Body);
        Assert.Equal("www.ros.ie", seen.Header("Host"));
        Assert.Equal("Fri, 29 Jan 2027 09:30:15 GMT", seen.Header("Date"));
        Assert.Contains("gzip", seen.Header("Accept-Encoding"));
        IReadOnlyDictionary<string, string> signature = seen.SignatureParts();
        Assert.Equal("rsa-sha512", signature["algorithm"]);
        Assert.Equal("(request-target) host date", signature["headers"]);
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        Assert.Equal(certificate.KeyId, signature["keyId"]);
        AssertSigned(seen, certificate);
    }

    [Fact]
    public async Task AHandshakeForAnEmployerOrAnAgentAddsThemAsTheGuideShows()
    {
        var stub = new IeRosStub().Answer("""{"connectionStatus":"SUCCESS"}""");
        using IeRosClient client = IeRosTestKit.Client(stub, IeRosTestKit.Options() with { AgentTain = "12345A" });

        await client.HandshakeAsync("1234567FA");

        Assert.Equal($"{Live}/handshake?employerRegistrationNumber=1234567FA&{Software}&agentTain=12345A", stub.Last.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task LookUpRpnAsksForTheExistingEmployeesOfTheRpnWindow()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("corrib", "RPN-lookup-response-1234567FA-2027-01-29.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);
        CompanyData data = IeFileStaff.Company();

        IeRosReply<IeLookupRpnResponse> reply = await client.LookUpRpnsAsync(RpnRequest(data));

        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Get, seen.Method);
        Assert.Equal(
            $"{Live}/rpn/1234567FA/2027?employeeIDs=0000001B-1&employeeIDs=0000002D-2&employeeIDs=0000003F-4&employeeIDs=0000004H-7&employeeIDs=1234567T-5&{Software}",
            seen.Uri.AbsoluteUri);
        Assert.Equal("1234567FA", reply.Value.EmployerRegistrationNumber);
        Assert.Equal(reply.Value.TotalRpnCount, reply.Value.Rpns.Count);

        IeRpnImportResult imported = IeRpnImporter.Read(data, IeRosFilings.SourceName, reply.Body, 2027, IeFileStaff.Morning);
        Assert.Null(imported.Stop);
        Assert.Equal(reply.Value.Rpns.Count, imported.RpnCount);
    }

    [Fact]
    public async Task LookUpRpnByEmployerCanFilterByTheDateLastUpdated()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "1.2_LookupRPNResponse.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeLookupRpnResponse> reply = await client.LookUpRpnsAsync("3980609P", 2019, dateLastUpdated: new DateTime(2019, 1, 9));

        Assert.Equal($"{Live}/rpn/3980609P/2019?dateLastUpdated=2019-01-09&{Software}", stub.Last.Uri.AbsoluteUri);
        Assert.Equal("Employer1", reply.Value.EmployerName);
        Assert.Equal(2019, reply.Value.TaxYear);
        Assert.Equal(1, reply.Value.TotalRpnCount);
        Assert.Equal("2019-01-09T11:58:02.000+0000", reply.Value.DateTimeEffective);
    }

    [Fact]
    public async Task ALongLookupIsAPostWithTheMethodOverrideAndAFormBody()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "1.2_LookupRPNResponse.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);
        string[] ids = [.. Enumerable.Range(1, 100).Select(n => $"{n:0000000}A-{n}")];

        await client.LookUpRpnsAsync("1234567FA", 2027, ids);

        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"{Live}/rpn/1234567FA/2027?{Software}", seen.Uri.AbsoluteUri);
        Assert.Equal("GET", seen.Header("X-HTTP-Method-Override"));
        Assert.Equal("application/x-www-form-urlencoded", seen.Header("Content-Type"));
        Assert.Equal(string.Join("&", ids.Select(id => "employeeIDs=" + id)), seen.Text);
        Assert.Equal(Convert.ToBase64String(SHA512.HashData(seen.Body!)), seen.Header("Digest"));
        Assert.Equal("(request-target) host date digest content-type x-http-method-override", seen.SignatureParts()["headers"]);
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        AssertSigned(seen, certificate);
    }

    [Fact]
    public async Task NewRpnPostsTheNewEmployeeFilesRequestBody()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("corrib", "RPN-new-response-1234567FA-2027-01-29.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);
        CompanyData data = IeFileStaff.Company();
        IeRpnRequest request = RpnRequest(data);

        IeRosReply<IeNewRpnResponse> reply = await client.NewRpnAsync(request, 1);

        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"{Live}/rpn/1234567FA/2027?{Software}", seen.Uri.AbsoluteUri);
        Assert.Equal("application/json; charset=UTF-8", seen.Header("Content-Type"));
        Assert.True(JsonNode.DeepEquals(RequestBody(IeRpnFiles.WriteNew(request, 1)), JsonNode.Parse(seen.Text)));
        Assert.Equal(Convert.ToBase64String(SHA512.HashData(seen.Body!)), seen.Header("Digest"));
        Assert.Equal("(request-target) host date digest", seen.SignatureParts()["headers"]);
        Assert.Empty(IeSchemaCheck.Errors(IeSubmissionScene.Definition("NewRPN"), JsonDocument.Parse(seen.Text).RootElement, IeSubmissionScene.Rest()));

        IeRosEmployeeId none = Assert.Single(reply.Value.NoRpns);
        Assert.Equal("0000009R", none.EmployeePpsn);
        Assert.Equal("8", none.EmploymentId);
        Assert.Null(IeRpnImporter.Read(data, IeRosFilings.SourceName, reply.Body, 2027, IeFileStaff.Morning).Stop);
    }

    [Fact]
    public async Task ARequestIdRevenueAlreadyHasComesBackAsItsValidationError()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "Scenario_30_Duplicate_New_RPN_Response.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeNewRpnResponse> reply = await client.NewRpnAsync(RpnRequest(), 1);

        IeRosMessage error = Assert.Single(reply.Value.ValidationErrors);
        Assert.Equal(IeRosCodes.DuplicateRequest, error.Code);
        Assert.Equal("requestID", error.Path);
    }

    [Fact]
    public async Task APayrollSubmissionPostsTheFilesRequestBodyToItsRunAndSubmission()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        IePayrollSubmission file = scene.File(scene.Week(5));
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "1.4_PayrollSubmissionResponse.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeRosAcknowledgement> reply = await client.SubmitPayrollAsync(file);

        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"{Live}/payroll/1234567FA/2027/WEEKLY-2027-W05/WEEKLY-2027-W05-1?{Software}", seen.Uri.AbsoluteUri);
        Assert.True(JsonNode.DeepEquals(RequestBody(IePayrollSubmissionFile.Write(file)), JsonNode.Parse(seen.Text)));
        Assert.Empty(IeSchemaCheck.Errors(IeSubmissionScene.Definition("PayrollSubmission"), JsonDocument.Parse(seen.Text).RootElement, IeSubmissionScene.Rest()));
        Assert.Equal(Convert.ToBase64String(SHA512.HashData(seen.Body!)), seen.Header("Digest"));
        Assert.True(reply.Value.IsAcknowledged);
        using IeRosCertificate certificate = IeRosTestKit.Certificate();
        AssertSigned(seen, certificate);
    }

    [Fact]
    public async Task CheckPayrollSubmissionIsAGetOnTheSamePath()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "Scenario_01_Check_Submission_Response.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeCheckPayrollSubmissionResponse> reply = await client.CheckPayrollSubmissionAsync("1234567FA", 2027, "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        Assert.Equal(HttpMethod.Get, stub.Last.Method);
        Assert.Equal($"{Live}/payroll/1234567FA/2027/WEEKLY-2027-W05/WEEKLY-2027-W05-1?{Software}", stub.Last.Uri.AbsoluteUri);
        Assert.False(reply.Value.IsPending);
        Assert.Equal("Submission_00001", reply.Value.SubmissionId);
        Assert.Equal(400m, reply.Value.SubmissionSummary!.TaxOnIncome);
        Assert.Equal(480m, reply.Value.SubmissionSummary.Prsi);
        Assert.Equal(240m, reply.Value.SubmissionSummary.Usc);
        Assert.Equal(0m, reply.Value.SubmissionSummary.Lpt);
        Assert.Equal(1, reply.Value.SubmissionSummary.PayslipCount);
    }

    [Fact]
    public async Task RefusedPayslipsAreReadWithTheirLineItemAndError()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "Scenario_16_CheckPayrollSubmissionResponse.json"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeCheckPayrollSubmissionResponse> reply = await client.CheckPayrollSubmissionAsync("1234567FA", 2027, "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        IeRosLineMessages refused = Assert.Single(reply.Value.InvalidPayslips);
        Assert.Equal("LineItem-XYZ-Jan", refused.LineItemId);
        IeRosMessage error = Assert.Single(refused.Errors);
        Assert.Equal("2038", error.Code);
        Assert.Equal("uscPaid", error.Path);
    }

    [Fact]
    public async Task WaitingPollsWhileRevenueSaysPendingThenReturnsTheAnswer()
    {
        var waits = new List<TimeSpan>();
        var stub = new IeRosStub()
            .Answer(IeFileFixtures.Text("ros", "1.6_CheckPayrollSubmissionResponse.json"))
            .Answer(IeFileFixtures.Text("ros", "1.6_CheckPayrollSubmissionResponse.json"))
            .Answer(IeFileFixtures.Text("ros", "Scenario_01_Check_Submission_Response.json"));
        using IeRosClient client = IeRosTestKit.Client(stub, IeRosTestKit.Options(waits));

        IeRosReply<IeCheckPayrollSubmissionResponse> reply = await client.WaitForPayrollSubmissionAsync("1234567FA", 2027, "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        Assert.Equal("COMPLETED", reply.Value.Status);
        Assert.Equal(3, stub.Seen.Count);
        Assert.All(stub.Seen, s => Assert.Equal(HttpMethod.Get, s.Method));
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)], waits);
    }

    [Fact]
    public async Task WaitingStopsAtTheLastPollAndReturnsThePendingAnswer()
    {
        var stub = new IeRosStub();
        for (int i = 0; i < 3; i++)
            stub.Answer(IeFileFixtures.Text("ros", "1.6_CheckPayrollSubmissionResponse.json"));
        using IeRosClient client = IeRosTestKit.Client(stub, IeRosTestKit.Options() with { MaxPolls = 3 });

        IeRosReply<IeCheckPayrollSubmissionResponse> reply = await client.WaitForPayrollSubmissionAsync("1234567FA", 2027, "WEEKLY-2027-W05", "WEEKLY-2027-W05-1");

        Assert.True(reply.Value.IsPending);
        Assert.Equal(3, stub.Seen.Count);
    }

    [Fact]
    public async Task EnhancedReportingPostsTheFilesRequestBodyToItsOwnService()
    {
        (IeSubmissionScene scene, IeErrSubmission file) = ErrScene();
        using IeSubmissionScene owned = scene;
        var stub = new IeRosStub().Answer("""{"acknowledgementStatus":"ACKNOWLEDGED","acknowledgementID":"ACK-1"}""");
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeRosAcknowledgement> reply = await client.SubmitEnhancedReportingAsync(file);

        IeRosSeen seen = stub.Last;
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"{Live}/enhanced_reporting/1234567FA/2027/{file.RunReference}/{file.SubmissionId}?{Software}", seen.Uri.AbsoluteUri);
        Assert.True(JsonNode.DeepEquals(RequestBody(IeEnhancedReportingFile.Write(file)), JsonNode.Parse(seen.Text)));
        Assert.Empty(IeSchemaCheck.Errors(IeSubmissionScene.Definition("EnhancedReportingSubmission"), JsonDocument.Parse(seen.Text).RootElement, IeSubmissionScene.Rest()));
        Assert.Equal("ACK-1", reply.Value.AcknowledgementId);
    }

    [Fact]
    public async Task CheckEnhancedReportingReadsTheTotalsAndRefusedItems()
    {
        var stub = new IeRosStub()
            .Answer("""{"submissionID":"ERR-2027-01-1","status":"PENDING"}""")
            .Answer("""
                {"submissionID":"ERR-2027-01-1","status":"COMPLETED",
                 "expenseBenefitSubmissionSummary":{"amount":96.00,"expensesBenefitsCount":2,"expensesBenefitsToDeleteCount":0},
                 "invalidExpensesBenefits":[{"lineItemID":"ERR-2027-01-0000002D-2-1","errors":[{"code":"5012","path":"subCategory","description":"Sub category is required."}]}]}
                """);
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeCheckErrSubmissionResponse> reply = await client.WaitForEnhancedReportingSubmissionAsync("1234567FA", 2027, "ERR-2027-01", "ERR-2027-01-1");

        Assert.Equal($"{Live}/enhanced_reporting/1234567FA/2027/ERR-2027-01/ERR-2027-01-1?{Software}", stub.Last.Uri.AbsoluteUri);
        Assert.Equal(HttpMethod.Get, stub.Last.Method);
        Assert.Equal(96.00m, reply.Value.Summary!.Amount);
        Assert.Equal(2, reply.Value.Summary.Count);
        IeRosLineMessages refused = Assert.Single(reply.Value.InvalidItems);
        Assert.Equal("5012", Assert.Single(refused.Errors).Code);
    }

    [Fact]
    public async Task TheReturnsReconciliationAsksForAPeriodAndReadsRevenuesTotals()
    {
        var stub = new IeRosStub().Answer("""
            {"employerReg":"1234567FA","returnPeriod":{"periodStartDate":"2027-01-01","periodEndDate":"2027-01-31"},
             "dateLastUpdated":"2027-02-14T00:00:00.000+0000","version":"1",
             "periodSummary":{"taxOnIncome":2104.50,"prsi":3020.12,"usc":610.33,"lpt":45.00},
             "payrollRunDetails":[{"payrollRunReference":"WEEKLY-2027-W05","runDate":"2027-01-29","multiPeriod":false,"taxOnIncome":420.10,"prsi":604.02,"usc":122.07,"lpt":0}]}
            """);
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeReturnsReconciliationResponse> reply = await client.ReturnsReconciliationAsync("1234567FA", new DateTime(2027, 1, 1), new DateTime(2027, 1, 31));

        Assert.Equal($"{Live}/returns_reconciliation/1234567FA?periodStartDate=2027-01-01&periodEndDate=2027-01-31&{Software}", stub.Last.Uri.AbsoluteUri);
        Assert.Equal(HttpMethod.Get, stub.Last.Method);
        Assert.Equal(new DateTime(2027, 1, 31), reply.Value.ReturnPeriod!.PeriodEndDate);
        Assert.Equal(2104.50m, reply.Value.PeriodSummary!.TaxOnIncome);
        Assert.Equal(3020.12m, reply.Value.PeriodSummary.Prsi);
        IeReturnsPayrollRun run = Assert.Single(reply.Value.PayrollRuns);
        Assert.Equal("WEEKLY-2027-W05", run.PayrollRunReference);
        Assert.Equal(new DateTime(2027, 1, 29), run.RunDate);
        Assert.Equal(122.07m, run.Usc);
    }

    [Fact]
    public async Task AGzippedAnswerIsUnzipped()
    {
        const string json = """{"connectionStatus":"SUCCESS"}""";
        var stub = new IeRosStub().Answer(_ =>
        {
            var zipped = new MemoryStream();
            using (var gzip = new GZipStream(zipped, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(Encoding.UTF8.GetBytes(json));
            var content = new ByteArrayContent(zipped.ToArray());
            content.Headers.ContentEncoding.Add("gzip");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using IeRosClient client = IeRosTestKit.Client(stub);

        IeRosReply<IeHandshakeResponse> reply = await client.HandshakeAsync();

        Assert.Equal(json, reply.Body);
        Assert.Equal("SUCCESS", reply.Value.ConnectionStatus);
    }

    [Fact]
    public void TheCompressionGuidesExampleIsGzipThenBase64()
    {
        const string example =
            "H4sIAAAAAAAAAHXNuQqDQBAG4D7gOyxTW3jEI3YGU9hIAulCCnFHWND12A1GJO8e44EoZqt/+b+Z6ZQDIQRqrF4oZEjBA9d2DbNqkCbvxLIdR3DOUyrio2XpxkkLo7vpgjrMEeDYXPIy" +
            "K1rEAGXMMgEeeYzl73VLHDxOOAx6tylX4FoK3hNwNN2wNePmzyd3dI5cDgtBhzX6bIaAxzn+uZyyWsho7MHPWIKgkj0X5yxrZ3guWkq2V5fvFJ/KoU9fvG8h820BAAA=";

        JsonNode body = JsonNode.Parse(Unzip(Encoding.ASCII.GetBytes(example)))!;

        Assert.Equal("86823qwedcxc5677snnnfdsa4551290INT38", body["requestId"]!.GetValue<string>());
        Assert.Equal("7012602QA", body["newEmployeeDetails"]![0]!["employeeID"]!["employeePpsn"]!.GetValue<string>());
    }

    [Fact]
    public async Task ALargeBodyIsSentZippedAndBase64EncodedWhenAsked()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("corrib", "RPN-new-response-1234567FA-2027-01-29.json"));
        using IeRosClient client = IeRosTestKit.Client(stub, IeRosTestKit.Options() with { CompressRequestsOver = 10 });
        IeRpnRequest request = RpnRequest();

        await client.NewRpnAsync(request, 1);

        IeRosSeen seen = stub.Last;
        Assert.Equal("base64", seen.Header("Content-Transfer-Encoding"));
        Assert.Equal("application/json", seen.Header("Content-Type"));
        Assert.True(JsonNode.DeepEquals(RequestBody(IeRpnFiles.WriteNew(request, 1)), JsonNode.Parse(Unzip(seen.Body!))));
        Assert.Equal(Convert.ToBase64String(SHA512.HashData(seen.Body!)), seen.Header("Digest"));
    }

    [Fact]
    public async Task TheMethodOverrideIsNeverZippedAsTheGuideRefusesIt()
    {
        var stub = new IeRosStub().Answer(IeFileFixtures.Text("ros", "1.2_LookupRPNResponse.json"));
        using IeRosClient client = IeRosTestKit.Client(stub, IeRosTestKit.Options() with { CompressRequestsOver = 10 });

        await client.LookUpRpnsAsync("1234567FA", 2027, [.. Enumerable.Range(1, 100).Select(n => $"{n:0000000}A-{n}")]);

        Assert.Equal(string.Empty, stub.Last.Header("Content-Transfer-Encoding"));
        Assert.StartsWith("employeeIDs=", stub.Last.Text);
    }

    [Theory]
    [InlineData(400, """{"validationErrors":[{"code":1015,"path":"payslips[0].lineItemID","description":"NotNull.payrollSubmission.payslips[0].lineItemID"}]}""", IeRosErrorKind.BadRequest, "1015")]
    [InlineData(400, """{"validationErrors":[{"description":"The value null for property payslips[0].employeeID.employeePpsn is not valid because must not be null.","code":"N/A","path":"N/A"}]}""", IeRosErrorKind.SchemaError, "N/A")]
    [InlineData(401, """{"validationErrors":[{"code":1012,"description":"Unable to authenticate request: Invalid request header provided."}]}""", IeRosErrorKind.Unauthenticated, "1012")]
    [InlineData(403, """{"validationErrors":[{"code":1016,"description":"You do not have sufficient privileges to access this resource"}]}""", IeRosErrorKind.Forbidden, "1016")]
    [InlineData(404, """{"validationErrors":[{"code":1017,"description":"Cannot find resource."}]}""", IeRosErrorKind.NotFound, "1017")]
    [InlineData(405, """{"validationErrors":[{"code":"N/A","description":"Request method is not supported"}]}""", IeRosErrorKind.MethodNotAllowed, "N/A")]
    [InlineData(500, """{"validationErrors":[{"description":"There was an internal error while calling the service","code":"N/A","path":"N/A"}]}""", IeRosErrorKind.ServerFault, "N/A")]
    public async Task EachErrorRevenueDocumentsIsMappedWithItsMessages(int status, string body, IeRosErrorKind kind, string code)
    {
        var stub = new IeRosStub().Answer(body, (HttpStatusCode)status);
        using IeRosClient client = IeRosTestKit.Client(stub);

        var failure = await Assert.ThrowsAsync<IeRosException>(() => client.HandshakeAsync());

        Assert.Equal(kind, failure.Error.Kind);
        Assert.Equal(status, failure.Error.StatusCode);
        Assert.Equal(code, Assert.Single(failure.Error.Messages).Code);
        Assert.Equal(body, failure.Error.Body);
    }

    [Fact]
    public async Task AMalformedEmployerNumberIsSentAsTypedAndRevenuesCode1004ComesBack()
    {
        var stub = new IeRosStub().Answer("""{"validationErrors":[{"code":"1004","path":"employerRegistrationNumber","description":"Employer Registration Number is invalid."}]}""", HttpStatusCode.BadRequest);
        using IeRosClient client = IeRosTestKit.Client(stub);

        var failure = await Assert.ThrowsAsync<IeRosException>(() => client.LookUpRpnsAsync("123456789", 2027));

        Assert.Equal($"{Live}/rpn/123456789/2027?{Software}", stub.Last.Uri.AbsoluteUri);
        Assert.True(failure.Error.Has(IeRosCodes.EmployerNumberFormat));
    }

    [Fact]
    public async Task ANetworkFailureSaysRevenueCouldntBeReached()
    {
        var stub = new IeRosStub().Fail(new HttpRequestException("No route to host"));
        using IeRosClient client = IeRosTestKit.Client(stub);

        var failure = await Assert.ThrowsAsync<IeRosException>(() => client.HandshakeAsync());

        Assert.Equal(IeRosErrorKind.Unreachable, failure.Error.Kind);
        Assert.Null(failure.Error.StatusCode);
        Assert.IsType<HttpRequestException>(failure.InnerException);
    }

    [Fact]
    public async Task AnAnswerThatIsntJsonIsUnreadable()
    {
        var stub = new IeRosStub().Answer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Service unavailable</html>") });
        using IeRosClient client = IeRosTestKit.Client(stub);

        var failure = await Assert.ThrowsAsync<IeRosException>(() => client.HandshakeAsync());

        Assert.Equal(IeRosErrorKind.Unreadable, failure.Error.Kind);
        Assert.Equal(200, failure.Error.StatusCode);
    }

    [Fact]
    public async Task CancellingStopsTheCallRatherThanReportingRevenueUnreachable()
    {
        var stub = new IeRosStub().Answer("""{"connectionStatus":"SUCCESS"}""");
        using IeRosClient client = IeRosTestKit.Client(stub);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.HandshakeAsync(cancellationToken: cancel.Token));
    }

    /// <summary>January's Enhanced Reporting file as X2's tests make it: Siobhán's remote working days and Darragh's travel in week 5.</summary>
    internal static (IeSubmissionScene Scene, IeErrSubmission File) ErrScene()
    {
        var scene = new IeSubmissionScene(weeks: 4);
        PayRun week5 = IeSampleCompany.Weekly(scene.Service, scene.Data, IeSampleCompany.January29);
        IeSubmissionScene.Line(week5, IeSampleCompany.SiobhanId).OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.RemoteWorkingDays, Description = "Working from home", Days = 3m });
        IeSubmissionScene.Line(week5, IeSampleCompany.DarraghId).OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.TravelAndSubsistence, Description = "Deliveries to Oranmore", Days = 2m, Amount = 45m, Category = IeTravelCategory.TravelUnvouched });
        scene.Service.Recalculate(scene.Data, week5);
        IeSampleCompany.Approve(scene.Service, scene.Data, week5);
        return (scene, IeEnhancedReportingFile.For(scene.Data, new DateTime(2027, 1, 1), scene.Rates, scene.Next(), IeSubmissionScene.AppVersion)!);
    }

    private static string Unzip(byte[] base64)
    {
        using var zipped = new MemoryStream(Convert.FromBase64String(Encoding.ASCII.GetString(base64)));
        using var gzip = new GZipStream(zipped, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static void AssertSigned(IeRosSeen seen, IeRosCertificate certificate)
    {
        IReadOnlyDictionary<string, string> parts = seen.SignatureParts();
        var lines = new List<string>();
        foreach (string name in parts["headers"].Split(' '))
        {
            string value = name == "(request-target)"
                ? seen.Method.Method.ToLowerInvariant() + " " + seen.Uri.PathAndQuery
                : seen.Header(name);
            lines.Add(name + ": " + value);
        }

        using RSA key = certificate.Certificate.GetRSAPublicKey()!;
        Assert.True(key.VerifyData(Encoding.UTF8.GetBytes(string.Join("\n", lines)), Convert.FromBase64String(parts["signature"]), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1));
    }
}
