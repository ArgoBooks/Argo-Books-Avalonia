using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>NAERSA's AEPN read into Corrib Bakehouse: Siobhán and Tomás enrolled, NAERSA's own example, batches, refusals and IE12's status column.</summary>
public class IeAepnImportTests
{
    private const string CorribFile = "AEPN-1234567FA-2027-01-29.json";

    private static readonly DateTime ImportedAt = new(2027, 1, 29, 8, 45, 0);

    private static string Corrib() => IeFileFixtures.Text("corrib", CorribFile);

    [Fact]
    public void TheCorribFile_IsNaersasShape()
    {
        using JsonDocument schema = IeFileFixtures.Json("naersa", "downloadpayrollaepn.json");
        using JsonDocument file = JsonDocument.Parse(Corrib());

        Assert.Empty(IeSchemaCheck.Errors(schema.RootElement, file.RootElement));
    }

    [Fact]
    public void TheAepn_EnrolsSiobhanAndTomas_AndAsksYouToTellThem()
    {
        CompanyData data = IeFileStaff.Company();

        IeAepnImportResult result = IeAepnImporter.Read(data, CorribFile, Corrib(), ImportedAt);

        Assert.Null(result.Stop);
        Assert.Equal((2, 2, 0, true), (result.Entries, result.Matched, result.Skipped, result.Complete));
        Assert.Equal(["EMP-SIOBHAN", "EMP-TOMAS"], result.Rows.Select(r => r.EmployeeId));
        IeAepnEntry siobhan = result.Rows[0].Entry!;
        Assert.Equal(("1", "0000003F", "4", new DateTime(2026, 1, 1), "Active", "Auto Enrolment"),
            (siobhan.AepnNumber, siobhan.Ppsn, siobhan.EmploymentId, siobhan.EnrolmentDate, siobhan.Status, siobhan.ChangeEvent));
        Assert.Equal((new DateTime(2026, 1, 1), 1.5m, 1.5m, IeFileStaff.AepnDownloaded), (siobhan.IssueDate, siobhan.EmployeeRate, siobhan.EmployerRate, siobhan.DownloadedAt));
        Assert.Equal("1", result.Rows[1].Entry!.AepnNumber);

        Assert.Equal(2, result.Notes.Count);
        Assert.All(result.Notes, n => Assert.Equal(IeAepnImportNoteKind.NewEnrolment, n.Kind));
        Assert.Equal(["Siobhán Walsh", new DateTime(2026, 1, 1)], result.Notes[0].Args);
        Assert.Equal("Tell {0} in writing that they were enrolled in MyFutureFund on {1}. The welcome letter is in the portal's secure mailbox.", result.Notes[0].Sentence);
    }

    [Fact]
    public void Applying_StoresEachEntry_LogsTheImport_AndUndoes()
    {
        CompanyData data = IeFileStaff.Company();

        IeAepnImportApplied applied = IeAepnImporter.Apply(data, IeAepnImporter.Read(data, CorribFile, Corrib(), ImportedAt));

        Employee tomas = IeFileStaff.Get(data, "EMP-TOMAS");
        Assert.Equal(new DateTime(2026, 7, 1), tomas.Ie!.Aepn!.EnrolmentDate);
        var log = Assert.Single(data.IePayrollFilings!.AepnImports);
        Assert.Equal((ImportedAt, CorribFile, 2, 2, 0), (log.ImportedAt, log.FileName, log.Entries, log.Matched, log.Skipped));
        Assert.Same(log, IeAepnImporter.LastImport(data));

        applied.Undo();
        Assert.Null(tomas.Ie.Aepn);
        Assert.Null(data.IePayrollFilings);
        applied.Redo();
        Assert.NotNull(tomas.Ie.Aepn);
    }

    [Fact]
    public void ReimportingTheSameAepn_AddsNoNewEnrolmentNote()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);

        IeAepnImportResult result = IeAepnImporter.Read(data, CorribFile, Corrib(), ImportedAt);

        Assert.Empty(result.Notes);
        Assert.Equal(2, result.Matched);
    }

    [Fact]
    public void NaersasExample_ReadsNumbersEitherWay_AndSkipsStrangers()
    {
        var data = new CompanyData();
        data.Settings.Company.IePayroll = new IePayrollSetup { EmployerRegistrationNumber = "9035977EH" };
        data.Employees.Add(new Employee { Id = "EMP-IRWIN", Name = "Irwin Rogahn", Ie = new IeEmployee { FirstName = "Irwin", FamilyName = "Rogahn", Ppsn = "7229878BB", EmploymentId = "9035977EH_7229878BB" } });
        data.Employees.Add(new Employee { Id = "EMP-CAITLIN", Name = "Caitlin Walsh", Ie = new IeEmployee { FirstName = "Caitlin", FamilyName = "Walsh", Ppsn = "9997069NM", EmploymentId = "0336834G_9997069NM" } });

        IeAepnImportResult result = IeAepnImporter.Read(data, "AEPN_DOWNLOAD_JSON.json", IeFileFixtures.Text("naersa", "AEPN_DOWNLOAD_JSON.json"), ImportedAt);

        Assert.Null(result.Stop);
        Assert.Equal((9, 2, 7), (result.Entries, result.Matched, result.Skipped));
        IeAepnEntry irwin = result.Rows.Single(r => r.EmployeeId == "EMP-IRWIN").Entry!;
        Assert.Equal(("1", "Active", new DateTime(2025, 6, 12, 11, 9, 37)), (irwin.AepnNumber, irwin.Status, irwin.DownloadedAt));
        IeAepnEntry caitlin = result.Rows.Single(r => r.EmployeeId == "EMP-CAITLIN").Entry!;
        Assert.Equal(("2", "Opted Out", 0m, 0m), (caitlin.AepnNumber, caitlin.Status, caitlin.EmployeeRate, caitlin.EmployerRate));
        Assert.Contains(result.Notes, n => n.Kind == IeAepnImportNoteKind.OptedOut && n.EmployeeId == "EMP-CAITLIN");
        Assert.Equal(7, result.Notes.Count(n => n.Kind == IeAepnImportNoteKind.NotInCompany));
        Assert.DoesNotContain(result.Notes, n => n.Kind == IeAepnImportNoteKind.NaersaError);
    }

    [Fact]
    public void Xml_IsRefused()
    {
        IeAepnImportResult result = IeAepnImporter.Read(IeFileStaff.Company(), "AEPN.xml", IeFileFixtures.Text("naersa", "AEPN_DOWNLOAD_XML.xml"), ImportedAt);

        Assert.Equal(IeAepnImportStopKind.Xml, result.Stop?.Kind);
        Assert.Equal("Download the JSON version.", result.Stop!.Sentence);
        Assert.Throws<InvalidOperationException>(() => IeAepnImporter.Apply(IeFileStaff.Company(), result));
    }

    [Fact]
    public void AnotherEmployersAepn_Stops()
    {
        CompanyData data = IeFileStaff.Company();

        IeAepnImportResult result = IeAepnImporter.Read(data, "x.json", IeFileFixtures.Text("naersa", "AEPN_DOWNLOAD_JSON.json"), ImportedAt);

        Assert.Equal(IeAepnImportStopKind.OtherEmployer, result.Stop?.Kind);
        Assert.Equal(["9035977EH", "1234567FA"], result.Stop!.Args);
        Assert.Equal(IeAepnImportStopKind.Unreadable, IeAepnImporter.Read(data, "x.json", "{ \"rpns\": [] }", ImportedAt).Stop?.Kind);
        data.Settings.Company.IePayroll!.EmployerRegistrationNumber = string.Empty;
        Assert.Equal(IeAepnImportStopKind.NoEmployerNumber, IeAepnImporter.Read(data, CorribFile, Corrib(), ImportedAt).Stop?.Kind);
    }

    [Fact]
    public void Batches_AreReadTogether_AndAMissingOneIsNamed()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        (string, string) first = ("AEPN-1.json", Batch(0, 1, 2));
        (string, string) second = ("AEPN-2.json", Batch(1, 2, 2));

        IeAepnImportResult both = IeAepnImporter.Read(data, [first, second], ImportedAt);
        IeAepnImportResult one = IeAepnImporter.Read(data, [first], ImportedAt);

        Assert.True(both.Complete);
        Assert.Equal((2, 2), (both.MaxBatch, both.Matched));
        Assert.False(one.Complete);
        IeAepnImportNote missing = Assert.Single(one.Notes);
        Assert.Equal(IeAepnImportNoteKind.MissingBatches, missing.Kind);
        Assert.Equal([2, 1], missing.Args);
        Assert.Equal(["EMP-SIOBHAN"], one.Rows.Select(r => r.EmployeeId));
        Assert.Equal("AEPN-1.json, AEPN-2.json", IeAepnImporter.Apply(data, both).Record.FileName);
    }

    [Fact]
    public void SomeoneMissingFromTheWholeAepn_IsNoLongerEnrolled()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);

        IeAepnImportResult result = IeAepnImporter.Read(data, CorribFile, Batch(0, 1, 1), ImportedAt);
        IeAepnImporter.Apply(data, result);

        IeAepnImportNote note = Assert.Single(result.Notes);
        Assert.Equal((IeAepnImportNoteKind.NoLongerOnAepn, "EMP-TOMAS"), (note.Kind, note.EmployeeId));
        Assert.Null(IeFileStaff.Get(data, "EMP-TOMAS").Ie!.Aepn);
    }

    [Fact]
    public void AnOlderEntry_IsSkipped_AndNewRatesAreNamed()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        IeFileStaff.Get(data, "EMP-SIOBHAN").Ie!.Aepn!.DownloadedAt = new DateTime(2027, 1, 30, 9, 0, 0);
        string text = Edit(dataset =>
        {
            dataset[1]!["eeContributionRate"] = 3;
            dataset[1]!["erContributionRate"] = 3;
            dataset[1]!["aepnNumber"] = 2;
        });

        IeAepnImportResult result = IeAepnImporter.Read(data, CorribFile, text, ImportedAt);

        Assert.Equal(1, result.Skipped);
        Assert.Contains(result.Notes, n => n.Kind == IeAepnImportNoteKind.Older && n.EmployeeId == "EMP-SIOBHAN");
        Assert.DoesNotContain(result.Notes, n => n.Kind == IeAepnImportNoteKind.NoLongerOnAepn);
        Assert.DoesNotContain(result.Rows, r => r.EmployeeId == "EMP-SIOBHAN");
        IeAepnImportNote rates = Assert.Single(result.Notes, n => n.Kind == IeAepnImportNoteKind.NewRates);
        Assert.Equal(["Tomás Byrne", 3m, 3m], rates.Args);
    }

    [Fact]
    public void AnEntryUnderAnotherEmploymentId_MatchesThePpsn_AndSaysSo()
    {
        CompanyData data = IeFileStaff.Company(withAepn: true);
        string text = Edit(dataset => dataset[0]!["employmentID"] = "1234567FA_0000003F");

        IeAepnImportResult result = IeAepnImporter.Read(data, CorribFile, text, ImportedAt);

        IeAepnImportNote note = Assert.Single(result.Notes, n => n.Kind == IeAepnImportNoteKind.OtherEmploymentId);
        Assert.Equal(["Siobhán Walsh", "1234567FA_0000003F", "4"], note.Args);
        Assert.Equal(2, result.Matched);
    }

    [Fact]
    public void NaersasErrors_AreListed()
    {
        string text = Edit(_ => { }, root => root["errors"] = JsonNode.Parse("""{ "empty": false, "errorDetails": [ { "errorCode": "AE-104", "message": "Employer not registered" } ] }"""));

        IeAepnImportResult result = IeAepnImporter.Read(IeFileStaff.Company(withAepn: true), CorribFile, text, ImportedAt);

        IeAepnImportNote note = Assert.Single(result.Notes);
        Assert.Equal(IeAepnImportNoteKind.NaersaError, note.Kind);
        Assert.Equal(["AE-104 Employer not registered"], note.Args);
    }

    [Fact]
    public void TheStatusColumn_ReadsAsIe12Shows()
    {
        CompanyData data = IeFileStaff.Company();
        IeAepnImporter.Apply(data, IeAepnImporter.Read(data, CorribFile, Corrib(), ImportedAt));
        var rates = IeTestRates.Edition2027().MyFutureFund;
        string Status(string id)
        {
            IeEnrolment e = IeAepnImporter.Enrolment(IeFileStaff.Get(data, id), IeFileStaff.PayDate, rates);
            object[] args = [.. e.Args.Select(a => a is DateTime day ? day.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : a)];
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, e.Sentence, args);
        }

        Assert.Equal("Enrolled", Status("EMP-SIOBHAN"));
        Assert.Equal("Enrolled, leaving 29/01/2027", Status("EMP-TOMAS"));
        Assert.Equal("Not enrolled", Status("EMP-AOIFE"));
        Assert.Equal("Not enrolled: PRSA through payroll", Status("EMP-CIAN"));
        Assert.Equal("Not enrolled: under 23", Status("EMP-DARRAGH"));
        Assert.Equal("Not enrolled yet: started 11/01/2027", Status("EMP-NIAMH"));

        IeEnrolment siobhan = IeAepnImporter.Enrolment(IeFileStaff.Get(data, "EMP-SIOBHAN"), IeFileStaff.PayDate, rates);
        Assert.True(siobhan.IsEnrolled);
        Assert.Equal((new DateTime(2026, 1, 1), 1.5m, 1.5m), (siobhan.Since, siobhan.EmployeeRate, siobhan.EmployerRate));
        Assert.False(IeAepnImporter.Enrolment(IeFileStaff.Get(data, "EMP-AOIFE"), IeFileStaff.PayDate, rates).IsEnrolled);
    }

    [Fact]
    public void TheStatusColumn_CoversNaersasStatuses_AndTheOtherReasons()
    {
        var rates = IeTestRates.Edition2027().MyFutureFund;
        IeEnrolmentStatus StatusOf(string status, DateTime? enrolled = null) =>
            IeAepnImporter.Enrolment(new Employee { Ie = new IeEmployee { Aepn = new IeAepnEntry { Status = status, EnrolmentDate = enrolled } } }, IeFileStaff.PayDate, rates).Status;

        Assert.Equal(IeEnrolmentStatus.EnrolledFrom, StatusOf("Active", new DateTime(2027, 3, 1)));
        Assert.Equal(IeEnrolmentStatus.LeftEmployment, StatusOf("Left Employment - Extended"));
        Assert.Equal(IeEnrolmentStatus.OptedOut, StatusOf("Opted Out"));
        Assert.Equal(IeEnrolmentStatus.Suspended, StatusOf("Suspended"));
        Assert.Equal(IeEnrolmentStatus.Exempt, StatusOf("Exempt"));
        Assert.Equal(IeEnrolmentStatus.DeEnrolled, StatusOf("De-enrolled"));
        Assert.Equal(IeEnrolmentStatus.Retired, StatusOf("Retired"));
        Assert.Equal(IeEnrolmentStatus.Died, StatusOf("Death"));
        Assert.Equal(IeEnrolmentStatus.OtherStatus, StatusOf("Paused"));

        var older = new Employee { StartDate = new DateTime(2010, 1, 1), Ie = new IeEmployee { DateOfBirth = new DateTime(1960, 1, 1) } };
        Assert.Equal(IeEnrolmentStatus.OverAge, IeAepnImporter.Enrolment(older, IeFileStaff.PayDate, rates).Status);
        var partTime = new Employee { PayType = PayType.Hourly, PayRate = 14m, StartDate = new DateTime(2020, 1, 1), Ie = new IeEmployee { ContractedHoursPerWeek = 20m } };
        IeEnrolment low = IeAepnImporter.Enrolment(partTime, IeFileStaff.PayDate, rates);
        Assert.Equal(IeEnrolmentStatus.EarnsUnder, low.Status);
        Assert.Equal([20_000m], low.Args);
        var occupational = new Employee { Ie = new IeEmployee { Pensions = [new IePension { Type = IePensionType.Occupational }] } };
        Assert.Equal(IeEnrolmentStatus.OccupationalPension, IeAepnImporter.Enrolment(occupational, IeFileStaff.PayDate, rates).Status);
    }

    // The Corrib AEPN cut down to one entry, as batch n of a download in several.
    private static string Batch(int entry, int batch, int maxBatch) => Edit(dataset =>
    {
        JsonNode kept = dataset[entry]!.DeepClone();
        dataset.Clear();
        dataset.Add(kept);
    }, root =>
    {
        root["data"]!["batchNumber"] = batch;
        root["data"]!["maxBatchNumber"] = maxBatch;
    });

    private static string Edit(Action<JsonArray> dataset, Action<JsonObject>? root = null)
    {
        JsonObject file = JsonNode.Parse(Corrib())!.AsObject();
        dataset(file["data"]!["aepnResponseBody"]!["aepnDataset"]!.AsArray());
        root?.Invoke(file);
        return file.ToJsonString();
    }
}
