using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The RPN request files for Corrib Bakehouse: five existing employees looked up, Niamh registered as new, each checked against Revenue's envelope, REST definitions and examples.</summary>
public class IeRpnFilesTests
{
    private static IeRpnRequest Request(CompanyData data) => IeRpnFiles.For(data, 2027, IeFileStaff.Morning, IeFileStaff.Version);

    private static JsonElement Envelope() => IeFileFixtures.Json("ros", "ROS_Payroll_Reporting_JSON_Envelope_schema_pit3.json").RootElement;

    private static JsonElement Rest() => IeFileFixtures.Json("ros", "paye-employers-rest-api-pit3.json").RootElement;

    [Fact]
    public void TheFiveWithRpns_AreLookedUp_AndNiamhIsNew()
    {
        IeRpnRequest request = Request(IeFileStaff.Company());

        Assert.Equal(["0000001B-1", "0000002D-2", "0000003F-4", "0000004H-7", "1234567T-5"], request.Existing.Select(e => e.LookupId));
        IeRpnRequestEmployee niamh = Assert.Single(request.New);
        Assert.Equal("Niamh Kelly", niamh.Name);
        Assert.Equal(new DateTime(2027, 1, 11), niamh.StartDate);
        Assert.Empty(request.Neither);
        Assert.Empty(IeRpnFiles.Problems(request));
    }

    [Fact]
    public void TheLookupFile_IsRevenuesEnvelope()
    {
        string json = IeRpnFiles.WriteLookup(Request(IeFileStaff.Company()));
        using JsonDocument file = JsonDocument.Parse(json);
        JsonElement root = file.RootElement;

        Assert.Empty(IeSchemaCheck.Errors(Envelope(), root));
        Assert.Equal("lookupRPN", root.GetProperty("requestType").GetString());
        Assert.Equal("1234567FA", root.GetProperty("employerRegistrationNumber").GetString());
        Assert.Equal(JsonValueKind.Number, root.GetProperty("taxYear").ValueKind);
        Assert.Equal(2027, root.GetProperty("taxYear").GetInt32());
        Assert.Equal("Argo Books", root.GetProperty("softwareUsed").GetString());
        Assert.Equal("2.0.28", root.GetProperty("softwareVersion").GetString());
        Assert.False(root.TryGetProperty("agentTain", out _));
        Assert.Equal(["0000001B-1", "0000002D-2", "0000003F-4", "0000004H-7", "1234567T-5"], root.GetProperty("employeeIDs").EnumerateArray().Select(e => e.GetString()));

        using JsonDocument example = IeFileFixtures.Json("ros", "lookupRPN.json");
        Assert.Equal(example.RootElement.EnumerateObject().Select(p => p.Name), root.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void TheNewEmployeeFile_IsRevenuesNewRpnRequest()
    {
        IeRpnRequest request = Request(IeFileStaff.Company());
        string json = IeRpnFiles.WriteNew(request);
        using JsonDocument file = JsonDocument.Parse(json);
        JsonElement root = file.RootElement;
        JsonElement rest = Rest();

        Assert.Empty(IeSchemaCheck.Errors(Envelope(), root));
        Assert.Empty(IeSchemaCheck.Errors(rest.GetProperty("definitions").GetProperty("NewRPN"), root.GetProperty("requestBody"), rest));
        Assert.Equal("createRPN", root.GetProperty("requestType").GetString());
        JsonElement body = root.GetProperty("requestBody");
        Assert.Equal("ARGO-20270129-083000-1", body.GetProperty("requestId").GetString());
        JsonElement niamh = Assert.Single(body.GetProperty("newEmployeeDetails").EnumerateArray());
        Assert.Equal("0000009R", niamh.GetProperty("employeeID").GetProperty("employeePpsn").GetString());
        Assert.Equal("8", niamh.GetProperty("employeeID").GetProperty("employmentID").GetString());
        Assert.Equal("Niamh", niamh.GetProperty("name").GetProperty("firstName").GetString());
        Assert.Equal("Kelly", niamh.GetProperty("name").GetProperty("familyName").GetString());
        Assert.Equal("2027-01-11", niamh.GetProperty("employmentStartDate").GetString());

        using JsonDocument example = IeFileFixtures.Json("ros", "createRPN.json");
        Assert.Equal(example.RootElement.EnumerateObject().Select(p => p.Name), root.EnumerateObject().Select(p => p.Name));
        JsonElement theirs = example.RootElement.GetProperty("requestBody").GetProperty("newEmployeeDetails")[0];
        Assert.Equal(theirs.EnumerateObject().Select(p => p.Name).Append("employmentStartDate"), niamh.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void RevenuesOwnExamples_PassTheCheck_AndAWrongFieldFails()
    {
        JsonElement rest = Rest();
        using JsonDocument lookup = IeFileFixtures.Json("ros", "lookupRPN.json");
        using JsonDocument create = IeFileFixtures.Json("ros", "createRPN.json");
        using JsonDocument wrong = JsonDocument.Parse("""{ "requestType": "lookupRpn", "employerRegistrationNumber": "1234567FA", "taxYear": "2027", "softwareUsed": "Argo Books", "softwareVersion": "1", "agentTAIN": "12345A" }""");

        Assert.Empty(IeSchemaCheck.Errors(Envelope(), lookup.RootElement));
        Assert.Empty(IeSchemaCheck.Errors(Envelope(), create.RootElement));
        Assert.Empty(IeSchemaCheck.Errors(rest.GetProperty("definitions").GetProperty("NewRPN"), create.RootElement.GetProperty("requestBody"), rest));
        Assert.Equal(3, IeSchemaCheck.Errors(Envelope(), wrong.RootElement).Count);
    }

    [Fact]
    public void FileNames_FollowTheDesign()
    {
        IeRpnRequest request = Request(IeFileStaff.Company());

        Assert.Equal("RPN-request-1234567FA-2027-01-29.json", IeRpnFiles.LookupFileName(request));
        Assert.Equal("RPN-new-1234567FA-2027-01-29.json", IeRpnFiles.NewFileName(request));
        Assert.Equal("RPN-new-1234567FA-2027-01-29-2.json", IeRpnFiles.NewFileName(request, 2));
    }

    [Fact]
    public void AnAgentsTain_GoesInBothFiles()
    {
        CompanyData data = IeFileStaff.Company();
        data.Settings.Company.IePayroll!.AgentTain = "12345a";

        IeRpnRequest request = Request(data);

        using JsonDocument lookup = JsonDocument.Parse(IeRpnFiles.WriteLookup(request));
        using JsonDocument added = JsonDocument.Parse(IeRpnFiles.WriteNew(request));
        Assert.Equal("12345A", lookup.RootElement.GetProperty("agentTain").GetString());
        Assert.Equal("12345A", added.RootElement.GetProperty("agentTain").GetString());
    }

    [Fact]
    public void SomeoneWithoutAPpsn_IsInNeitherFile_WithTheReason()
    {
        CompanyData data = IeFileStaff.Company();
        IeFileStaff.Get(data, "EMP-NIAMH").Ie!.Ppsn = string.Empty;

        IeRpnRequest request = Request(data);

        Assert.Empty(request.New);
        IeRpnLeftOut niamh = Assert.Single(request.Neither);
        Assert.Equal("EMP-NIAMH", niamh.EmployeeId);
        Assert.Equal("No PPSN: emergency tax until they give one.", IeRpnFiles.Sentence(niamh));
        Assert.Throws<ArgumentException>(() => IeRpnFiles.WriteNew(request));
        Assert.DoesNotContain("0000009R", IeRpnFiles.WriteLookup(request));
    }

    [Fact]
    public void ProblemsStopTheFile_BeforeItIsWritten()
    {
        CompanyData data = IeFileStaff.Company();
        data.Settings.Company.IePayroll!.EmployerRegistrationNumber = string.Empty;
        IeFileStaff.Get(data, "EMP-NIAMH").Ie!.Ppsn = "0000009S";
        IeFileStaff.Get(data, "EMP-CIAN").Ie!.FamilyName = "Murph`y";
        IeFileStaff.Get(data, "EMP-TOMAS").Ie!.EmploymentId = "2";
        IeFileStaff.Get(data, "EMP-TOMAS").Ie!.Ppsn = "0000002D";

        IeRpnRequest request = Request(data);
        IReadOnlyList<IeRpnFileProblem> problems = IeRpnFiles.Problems(request);

        Assert.Contains(problems, p => p.Kind == IeRpnFileProblemKind.NoEmployerNumber);
        Assert.Contains(problems, p => p.Kind == IeRpnFileProblemKind.Ppsn && p.Detail == "Niamh Kelly" && p.File == IeRpnFileKind.New);
        Assert.Contains(problems, p => p.Kind == IeRpnFileProblemKind.NameCharacters && p.Detail == "Cian Murph`y");
        Assert.Contains(problems, p => p.Kind == IeRpnFileProblemKind.Duplicate && p.Detail == "Cian Murph`y, Tomás Byrne");
        Assert.Equal("{0}'s PPSN doesn't check out. Check it in the employee's details.", IeRpnFiles.Sentence(problems.First(p => p.Kind == IeRpnFileProblemKind.Ppsn)));
        Assert.Throws<ArgumentException>(() => IeRpnFiles.WriteLookup(request));
        Assert.Throws<ArgumentException>(() => IeRpnFiles.WriteNew(request));
    }

    [Fact]
    public void NextYearsFiles_WaitFor7December()
    {
        CompanyData data = IeFileStaff.Company();

        IeRpnRequest early = IeRpnFiles.For(data, 2028, new DateTime(2027, 12, 6), IeFileStaff.Version);
        IeRpnRequest inTime = IeRpnFiles.For(data, 2028, new DateTime(2027, 12, 7), IeFileStaff.Version);
        IeRpnRequest past = IeRpnFiles.For(data, 2026, new DateTime(2027, 1, 29), IeFileStaff.Version);

        Assert.Contains(IeRpnFiles.Problems(early), p => p.Kind == IeRpnFileProblemKind.TooEarly && p.Detail == "2028");
        Assert.DoesNotContain(IeRpnFiles.Problems(inTime), p => p.Kind is IeRpnFileProblemKind.TooEarly or IeRpnFileProblemKind.TaxYear);
        Assert.Contains(IeRpnFiles.Problems(past), p => p.Kind == IeRpnFileProblemKind.TaxYear);
        Assert.Equal(2028, IeRpnFiles.TaxYearFor(new DateTime(2027, 12, 10), new DateTime(2028, 1, 7)));
        Assert.Equal(2027, IeRpnFiles.TaxYearFor(new DateTime(2027, 12, 6), new DateTime(2028, 1, 7)));
        Assert.Equal(2027, IeRpnFiles.TaxYearFor(new DateTime(2027, 12, 10), new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void AThousandAndOneNewEmployees_NeedTwoFiles()
    {
        CompanyData data = IeFileStaff.Company();
        for (int i = 0; i < 1000; i++)
        {
            data.Employees.Add(new Employee
            {
                Id = $"EMP-NEW-{i}",
                Name = $"New {i}",
                StartDate = new DateTime(2027, 1, 25),
                Ie = new IeEmployee { FirstName = "Seán", FamilyName = $"Ó Briain {i}", Ppsn = "0000009R", EmploymentId = $"N{i}" },
            });
        }

        IeRpnRequest request = Request(data);

        Assert.Equal(2, IeRpnFiles.NewFileCount(request));
        Assert.Equal(1000, IeRpnFiles.NewInFile(request, 1).Count);
        Assert.Single(IeRpnFiles.NewInFile(request, 2));
        using JsonDocument second = JsonDocument.Parse(IeRpnFiles.WriteNew(request, 2));
        Assert.Equal("ARGO-20270129-083000-2", second.RootElement.GetProperty("requestBody").GetProperty("requestId").GetString());
        Assert.Throws<ArgumentException>(() => IeRpnFiles.WriteNew(request, 3));
    }

    [Fact]
    public void AnRpnWithoutAnEmploymentId_IsLookedUpByPpsnAlone()
    {
        CompanyData data = IeFileStaff.Company();
        IeFileStaff.Get(data, "EMP-SIOBHAN").Ie!.Rpn!.EmploymentId = null;

        IeRpnRequest request = Request(data);

        Assert.Contains("0000003F-", request.Existing.Select(e => e.LookupId));
    }

    [Fact]
    public void SomeoneWhoStartedBeforeTheYear_IsLookedUp_EvenWithNoRpnHeld()
    {
        CompanyData data = IeFileStaff.Company();
        IeFileStaff.Get(data, "EMP-AOIFE").Ie!.Rpn = null;

        IeRpnRequest request = Request(data);

        Assert.Contains(request.Existing, e => e.EmployeeId == "EMP-AOIFE");
        Assert.DoesNotContain(request.New, e => e.EmployeeId == "EMP-AOIFE");
    }

    [Fact]
    public void LeaversAndArchivedStaff_AreLeftOut_UnlessPaidAgain()
    {
        CompanyData data = IeFileStaff.Company();
        Employee tomas = IeFileStaff.Get(data, "EMP-TOMAS");
        IeFileStaff.Get(data, "EMP-AOIFE").IsArchived = true;

        IeRpnRequest after = IeRpnFiles.For(data, 2027, new DateTime(2027, 2, 1), IeFileStaff.Version);
        IeRpnRequest paidAgain = IeRpnFiles.For(data, 2027, new DateTime(2027, 2, 1), IeFileStaff.Version, [tomas.Id]);
        tomas.Ie!.Leaving!.LastDay = new DateTime(2026, 11, 27);
        IeRpnRequest nextYear = IeRpnFiles.For(data, 2027, new DateTime(2027, 2, 1), IeFileStaff.Version, [tomas.Id]);

        Assert.DoesNotContain(after.Existing, e => e.EmployeeId is "EMP-TOMAS" or "EMP-AOIFE");
        Assert.Contains(paidAgain.Existing, e => e.EmployeeId == "EMP-TOMAS");
        IeRpnRequestEmployee rejoined = Assert.Single(nextYear.New, e => e.EmployeeId == "EMP-TOMAS");
        Assert.Null(rejoined.StartDate);
    }

    [Fact]
    public void AnAcceptedPayslip_MakesSomeoneExisting()
    {
        CompanyData data = IeFileStaff.Company();
        data.PayRuns.Add(new PayRun
        {
            Id = "RUN-M01",
            PayDate = IeFileStaff.PayDate,
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-NIAMH", Ie = new IePayLine { LineItemId = "MONTHLY-2027-M01-8-1" } }],
        });
        data.IePayrollFilings = new IePayrollFilingRecords
        {
            Submissions = [new IeSubmission { RunId = "RUN-M01", Status = IeSubmissionStatus.Completed, LineItemIds = ["MONTHLY-2027-M01-8-1"] }],
        };

        IeRpnRequest request = Request(data);

        Assert.Contains(request.Existing, e => e.EmployeeId == "EMP-NIAMH");
        Assert.Empty(request.New);
    }
}
