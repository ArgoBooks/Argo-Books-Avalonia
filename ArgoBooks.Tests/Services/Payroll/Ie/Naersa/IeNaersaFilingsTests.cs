using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Naersa;
using ArgoBooks.Tests.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Naersa;

/// <summary>The live MyFutureFund route (design 7.5) keeps the same records as the file route: NAERSA's AEPN read by X1's importer, X1's contribution file sent and marked as uploaded.</summary>
public class IeNaersaFilingsTests
{
    private static readonly DateTime TenAm = new(2027, 1, 29, 10, 0, 0);

    private static DateTime Clock() => TenAm;

    private static string Status(string status) =>
        $$$"""{"inputFields":{},"data":{"contributionUploadStatus":"{{{status}}}"},"errors":{"empty":true,"errorDetails":[]}}""";

    private static string Aepn(int batch, int of, params (string Ppsn, string EmploymentId, string First, string Family)[] people) => $$$"""
        {"inputFields":{"employerReg":"1234567FA","softwareUsed":"Argo Books","softwareVersion":"2.0.28"},
         "data":{"requestType":"aepnResponse","totalCount":{{{people.Length}}},"batchNumber":{{{batch}}},"maxBatchNumber":{{{of}}},"aepnResponseBody":{"aepnDataset":[
         {{{string.Join(",", people.Select(p => $$$"""
            {"employeePPSN":"{{{p.Ppsn}}}","employmentID":"{{{p.EmploymentId}}}","employeeFirstName":"{{{p.First}}}","employeeFamilyName":"{{{p.Family}}}","enrolmentStatus":"Active",
             "aepnEnrolmentDate":"2027-01-08","aepnDownloadDateTime":"2027-01-29 09:12:03","aepnIssueDate":"2027-01-08","aepnNumber":2,"aepnChangeEvent":"Auto Enrolment",
             "erContributionRate":1.5,"eeContributionRate":1.5}
            """))}}}]}},
         "errors":{"empty":true,"errorDetails":[{"errorCode":"","message":""}]}}
        """;

    private static (CompanyData Data, PayRun Run, IeMffSubmission File) Week5()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        PayRun run = IeFileStaff.Week5(data);
        return (data, run, IeMyFutureFundFile.For(data, run, TenAm, IeFileStaff.Version)!);
    }

    private static PayRunLine LineOf(PayRun run, string employeeId) => run.Lines.Single(l => l.EmployeeId == employeeId);

    [Fact]
    public async Task GetAepn_ReadsEveryBatchWithXOnesImporter_WithoutApplyingIt()
    {
        CompanyData data = IeFileStaff.Company();
        var stub = new IeRosStub()
            .Naersa(Aepn(1, 2, ("0000003F", "4", "Siobhán", "Walsh")))
            .Naersa(Aepn(2, 2, ("1234567T", "5", "Tomás", "Byrne")));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeAepnImportResult result = await IeNaersaFilings.GetAepnAsync(client, data, TenAm);

        Assert.Null(result.Stop);
        Assert.True(result.Complete);
        Assert.Equal((2, 2, 2), (result.MaxBatch, result.Entries, result.Matched));
        Assert.Equal(["NAERSA-1", "NAERSA-2"], result.FileNames);
        Assert.Equal(["EMP-SIOBHAN", "EMP-TOMAS"], result.Rows.Select(r => r.EmployeeId).Order());
        Assert.Equal(new DateTime(2027, 1, 29, 9, 12, 3), result.Rows[0].Entry!.DownloadedAt);
        Assert.Contains(result.Notes, n => n.Kind == IeAepnImportNoteKind.NewEnrolment);
        Assert.Null(IeFileStaff.Get(data, "EMP-SIOBHAN").Ie!.Aepn);

        IeAepnImporter.Apply(data, result);
        Assert.Equal("2", IeFileStaff.Get(data, "EMP-SIOBHAN").Ie!.Aepn!.AepnNumber);
        Assert.Equal("NAERSA-1, NAERSA-2", IeAepnImporter.LastImport(data)!.FileName);
    }

    [Fact]
    public async Task GetAepn_OneBatch_IsNamedAfterNaersa()
    {
        var stub = new IeRosStub().Naersa(Aepn(1, 1, ("0000003F", "4", "Siobhán", "Walsh")));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeAepnImportResult result = await IeNaersaFilings.GetAepnAsync(client, IeFileStaff.Company(), TenAm);

        Assert.Equal([IeNaersaFilings.SourceName], result.FileNames);
        Assert.Equal("NAERSA", IeNaersaFilings.SourceName);
    }

    [Fact]
    public async Task GetAepn_NoDataFound_IsAnEmptyAepn_SoNobodyContributes()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        var stub = new IeRosStub().Naersa("""
            {"inputFields":{"employerReg":"1234567FA"},
             "errors":{"empty":false,"errorDetails":[{"errorCode":"MFFERR091","message":"No Data Found with input parameters"}]}}
            """);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeAepnImportResult result = await IeNaersaFilings.GetAepnAsync(client, data, TenAm);

        Assert.Null(result.Stop);
        Assert.True(result.Complete);
        Assert.All(result.Rows, r => Assert.Null(r.Entry));
        Assert.Equal(2, result.Notes.Count(n => n.Kind == IeAepnImportNoteKind.NoLongerOnAepn));
        Assert.Contains(result.Notes, n => n.Kind == IeAepnImportNoteKind.NaersaError && n.Args[0].ToString()!.Contains("MFFERR091"));
    }

    [Fact]
    public async Task GetAepn_WithoutAnEmployerNumber_StopsAsTheImportDoes_WithoutCallingNaersa()
    {
        CompanyData data = IeFileStaff.Company();
        data.Settings.Company.IePayroll!.EmployerRegistrationNumber = string.Empty;
        var stub = new IeRosStub();
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeAepnImportResult result = await IeNaersaFilings.GetAepnAsync(client, data, TenAm);

        Assert.Equal(IeAepnImportStopKind.NoEmployerNumber, result.Stop!.Kind);
        Assert.Empty(stub.Seen);
    }

    [Fact]
    public async Task SendContributions_PostsTheFile_MarksItUploaded_AndPollsUntilNaersaHasProcessedIt()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        var stub = new IeRosStub()
            .Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"))
            .Naersa(Status("In-Progress"))
            .Naersa(Status("Success"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaContributionsSent sent = await IeNaersaFilings.SendContributionsAsync(client, data, file, Clock);

        Assert.Equal([HttpMethod.Post, HttpMethod.Get, HttpMethod.Get], stub.Seen.Select(s => s.Method));
        Assert.Equal("GUID91821", sent.AcknowledgementNumber);
        Assert.Equal(IeNaersaUploadStatus.Success, sent.Status!.Value.Status);
        Assert.Null(sent.Details);
        Assert.Null(sent.PollError);
        Assert.Empty(sent.RefusedLineItemIds);
        IeMffFile record = Assert.Single(IeMyFutureFundFile.UploadedFiles(data, run.Id));
        Assert.Equal(("WEEKLY-2027-W05-1", TenAm), (record.SubmissionId, record.UploadedAt));
        Assert.Equal("WEEKLY-2027-W05-5-1", LineOf(run, "EMP-TOMAS").Ie!.MffLineItemId);
        Assert.Null(IeMyFutureFundFile.For(data, run, TenAm, IeFileStaff.Version));
    }

    [Fact]
    public async Task SendContributions_RefusedLines_GoBackToUnsent_SoTheNextFileSendsThemAgain()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        var stub = new IeRosStub()
            .Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"))
            .Naersa(Status("Partial success with errors and warnings"))
            .Naersa("""
                {"inputFields":{},"data":{"contributionErrors":[],"contributionWarnings":[],
                 "recordErrors":[{"code":"MFFERR005","message":"Participant PPSN could not be found for the given Employer Registration Number.","lineItemID":"WEEKLY-2027-W05-5-1"}],
                 "recordWarnings":[{"code":"MFFWAR002","message":"AEPN not matched for the records available in the system.","lineItemID":"WEEKLY-2027-W05-4-1"}]},
                 "errors":{"empty":true,"errorDetails":[]}}
                """);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaContributionsSent sent = await IeNaersaFilings.SendContributionsAsync(client, data, file, Clock);

        Assert.Equal($"{"https://b2b.myfuturefund.ie/payrollapi/v1"}/contributions/errordetails/2027/1234567FA/WEEKLY-2027-W05/WEEKLY-2027-W05-1?softwareUsed=Argo%20Books&softwareVersion=2.0.28",
            stub.Last.Uri.AbsoluteUri);
        Assert.Equal(["WEEKLY-2027-W05-5-1"], sent.RefusedLineItemIds);
        Assert.Equal("MFFWAR002", sent.Details!.Value.RecordWarnings[0].Code);
        Assert.Equal("WEEKLY-2027-W05-4-1", LineOf(run, "EMP-SIOBHAN").Ie!.MffLineItemId);
        Assert.Null(LineOf(run, "EMP-TOMAS").Ie!.MffLineItemId);

        IeMffSubmission again = IeMyFutureFundFile.For(data, run, TenAm.AddMinutes(30), IeFileStaff.Version)!;
        IeMffContributionLine tomas = Assert.Single(again.Lines);
        Assert.Equal(("Tomás Byrne", "WEEKLY-2027-W05-5-2", (string?)null), (tomas.Name, tomas.LineItemId, tomas.PreviousLineItemId));
        Assert.Equal("WEEKLY-2027-W05-2", again.SubmissionId);
    }

    [Fact]
    public async Task SendContributions_AnErrorStatus_RefusesEveryLineOfTheFile()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        var stub = new IeRosStub()
            .Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"))
            .Naersa(Status("Error"))
            .Naersa(IeNaersaTestKit.Fixture("errordetails-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaContributionsSent sent = await IeNaersaFilings.SendContributionsAsync(client, data, file, Clock);

        Assert.Equal(["WEEKLY-2027-W05-4-1", "WEEKLY-2027-W05-5-1"], sent.RefusedLineItemIds);
        Assert.All(run.Lines, l => Assert.Null(l.Ie!.MffLineItemId));
        Assert.NotNull(Assert.Single(IeMyFutureFundFile.UploadedFiles(data, run.Id)).UploadedAt);
        Assert.Equal(2, IeMyFutureFundFile.For(data, run, TenAm.AddMinutes(30), IeFileStaff.Version)!.FileNumber);
    }

    [Fact]
    public async Task SendContributions_UndoAndRedo_TakeTheRecordsBackAndPutThemBack()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        var stub = new IeRosStub()
            .Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"))
            .Naersa(Status("Partial success with errors"))
            .Naersa("""
                {"inputFields":{},"data":{"recordErrors":[{"code":"MFFERR005","message":"Participant PPSN could not be found.","lineItemID":"WEEKLY-2027-W05-5-1"}]},
                 "errors":{"empty":true,"errorDetails":[]}}
                """);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);
        IeNaersaContributionsSent sent = await IeNaersaFilings.SendContributionsAsync(client, data, file, Clock);

        sent.Undo();
        Assert.Empty(IeMyFutureFundFile.UploadedFiles(data, run.Id));
        Assert.All(run.Lines, l => Assert.Null(l.Ie!.MffLineItemId));
        Assert.Null(data.IePayrollFilings);

        sent.Redo();
        Assert.Single(IeMyFutureFundFile.UploadedFiles(data, run.Id));
        Assert.Equal("WEEKLY-2027-W05-4-1", LineOf(run, "EMP-SIOBHAN").Ie!.MffLineItemId);
        Assert.Null(LineOf(run, "EMP-TOMAS").Ie!.MffLineItemId);
    }

    [Fact]
    public async Task SendContributions_AFileNaersaRefusesOutright_RecordsNothing()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        var stub = new IeRosStub().Naersa(IeNaersaTestKit.Fixture("updatecontributions-invalid-employer.json"), (HttpStatusCode)422);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaException e = await Assert.ThrowsAsync<IeNaersaException>(() => IeNaersaFilings.SendContributionsAsync(client, data, file, Clock));

        Assert.True(e.Error.Has(IeNaersaCodes.InvalidEmployerReg));
        Assert.Single(stub.Seen);
        Assert.Null(data.IePayrollFilings);
        Assert.All(run.Lines, l => Assert.Null(l.Ie!.MffLineItemId));
    }

    [Fact]
    public async Task SendContributions_ADuplicate_MeansNaersaAlreadyHasIt_SoItIsCheckedLikeAFreshOne()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        var stub = new IeRosStub()
            .Naersa("""
                {"inputFields":{},"data":{"fileAcknowledged":false,"acknowledgementNumber":"NA"},
                 "errors":{"empty":false,"errorDetails":[{"errorCode":"MFFERR020","message":"For the same employer and tax year, each submission must have a unique combination of payroll run reference and submissionID."}]}}
                """, (HttpStatusCode)422)
            .Naersa(Status("Success"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaContributionsSent sent = await IeNaersaFilings.SendContributionsAsync(client, data, file, Clock);

        Assert.True(sent.WasDuplicate);
        Assert.Equal(IeNaersaUploadStatus.Success, sent.Status!.Value.Status);
        Assert.Single(IeMyFutureFundFile.UploadedFiles(data, run.Id));
    }

    [Fact]
    public async Task SendContributions_WhenTheCheckCantBeReached_TheFileStaysUploaded_WithTheReason()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        var stub = new IeRosStub()
            .Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"))
            .Fail(new HttpRequestException("No route to host"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaContributionsSent sent = await IeNaersaFilings.SendContributionsAsync(client, data, file, Clock);

        Assert.Equal(IeNaersaErrorKind.Unreachable, sent.PollError!.Kind);
        Assert.Null(sent.Status);
        Assert.Single(IeMyFutureFundFile.UploadedFiles(data, run.Id));
    }

    [Fact]
    public async Task SendContributions_ADeletionNaersaRefuses_KeepsTheLinesAsSent()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        IeMyFutureFundFile.MarkUploaded(data, file, TenAm);
        run.Status = PayRunStatus.Void;
        IeMffSubmission deletion = IeMyFutureFundFile.For(data, run, TenAm.AddHours(1), IeFileStaff.Version)!;
        var stub = new IeRosStub()
            .Naersa(IeNaersaTestKit.Fixture("updatecontributions-response.json"))
            .Naersa(Status("Partial success with errors"))
            .Naersa("""
                {"inputFields":{},"data":{"recordErrors":[{"code":"MFFERR099","message":"The window for accepting alterations for this payroll is closed.","lineItemID":"WEEKLY-2027-W05-5-1"}]},
                 "errors":{"empty":true,"errorDetails":[]}}
                """);
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaContributionsSent sent = await IeNaersaFilings.SendContributionsAsync(client, data, deletion, () => TenAm.AddHours(1));

        Assert.Contains("lineItemIDsToDelete", stub.Seen[0].Text);
        Assert.Equal(["WEEKLY-2027-W05-5-1"], sent.RefusedLineItemIds);
        Assert.Null(LineOf(run, "EMP-SIOBHAN").Ie!.MffLineItemId);
        Assert.Equal("WEEKLY-2027-W05-5-1", LineOf(run, "EMP-TOMAS").Ie!.MffLineItemId);
    }

    [Fact]
    public async Task CheckContributions_FetchesTheStatusAndErrorsOfAFileSentEarlier()
    {
        (CompanyData data, PayRun run, IeMffSubmission file) = Week5();
        IeMffFile record = IeMyFutureFundFile.MarkUploaded(data, file, TenAm).Record;
        var stub = new IeRosStub()
            .Naersa(Status("Success with warnings"))
            .Naersa(IeNaersaTestKit.Fixture("errordetails-response.json"));
        using IeNaersaClient client = IeNaersaTestKit.Client(stub);

        IeNaersaContributionsChecked check = await IeNaersaFilings.CheckContributionsAsync(client, data, record);

        Assert.Equal("https://b2b.myfuturefund.ie/payrollapi/v1/contributions/checkstatus/2027/1234567FA/WEEKLY-2027-W05/WEEKLY-2027-W05-1?softwareUsed=Argo%20Books&softwareVersion=2.0.28",
            stub.Seen[0].Uri.AbsoluteUri);
        Assert.Equal(IeNaersaUploadStatus.SuccessWithWarnings, check.Status.Value.Status);
        Assert.Equal("MFFWAR002", check.Details!.Value.RecordWarnings[0].Code);
    }
}
