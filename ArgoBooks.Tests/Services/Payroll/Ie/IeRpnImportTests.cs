using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>ROS's RPN files read into Corrib Bakehouse: the JSON for both requests and the CSV, Revenue's own examples, every refusal, the PPSN move and the Change column.</summary>
public class IeRpnImportTests
{
    private const string LookupFile = "RPN-lookup-response-1234567FA-2027-01-29.json";
    private const string NewFile = "RPN-new-response-1234567FA-2027-01-29.json";
    private const string CsvFile = "RPN-response-1234567FA-2027-01-29.csv";

    private static readonly DateTime ImportedAt = new(2027, 1, 29, 8, 40, 0);

    private static IeRpnImportResult Read(CompanyData data, string file, int taxYear = 2027) =>
        IeRpnImporter.Read(data, file, IeFileFixtures.Text(file.EndsWith(".xml") || !file.StartsWith("RPN-") ? "ros" : "corrib", file), taxYear, ImportedAt);

    [Theory]
    [InlineData("corrib", LookupFile, "LookupRPNResponse")]
    [InlineData("corrib", NewFile, "NewRPNResponse")]
    [InlineData("ros", "1.2_LookupRPNResponse.json", "LookupRPNResponse")]
    [InlineData("ros", "Scenario_32_LookUpRPN_SPC_Response.json", "LookupRPNResponse")]
    public void TheResponseFiles_AreRevenuesShape(string folder, string file, string definition)
    {
        using JsonDocument rest = IeFileFixtures.Json("ros", "paye-employers-rest-api-pit3.json");
        using JsonDocument response = IeFileFixtures.Json(folder, file);

        Assert.Empty(IeSchemaCheck.Errors(rest.RootElement.GetProperty("definitions").GetProperty(definition), response.RootElement, rest.RootElement));
    }

    [Fact]
    public void TheLookupResponse_GivesFiveRpns_AndCiansNewLpt()
    {
        CompanyData data = IeFileStaff.Company();

        IeRpnImportResult result = Read(data, LookupFile);

        Assert.Null(result.Stop);
        Assert.Equal("Corrib Bakehouse Limited", result.EmployerName);
        Assert.Equal(5, result.RpnCount);
        Assert.Equal(5, result.Matched);
        Assert.Equal(0, result.NotFound);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(["EMP-AOIFE", "EMP-CIAN", "EMP-SIOBHAN", "EMP-DARRAGH", "EMP-TOMAS"], result.Rows.Select(r => r.EmployeeId));
        Assert.Equal(["Same", "New LPT", "Same", "Same", "Same"], result.Rows.Select(r => string.Join(", ", r.Changes.Select(IeRpnImporter.Label))));

        IeRpn cian = result.Rows[1].Rpn!;
        Assert.Equal("5", cian.RpnNumber);
        Assert.Equal(540m, cian.LptToDeduct);
        Assert.Equal(new DateTime(2027, 1, 20), cian.IssueDate);
        Assert.Equal(4_250m, cian.YearlyTaxCredits);
        Assert.Equal(46_500m, cian.YearlyStandardRateCutOff);
        Assert.Equal([20m, 40m], cian.TaxRates.Select(r => r.Rate));
        Assert.Equal([0.5m, 2m, 3m, 8m], cian.UscRates.Select(r => r.Rate));
        Assert.Equal([12_012m, 30_300m, 70_044m, (decimal?)null], cian.UscRates.Select(r => r.YearlyCutOff));
        Assert.Equal(IeTaxBasis.Week1, result.Rows[3].Rpn!.Basis);
        Assert.Equal(2027, cian.TaxYear);
        Assert.Equal(ImportedAt, cian.ImportedAt);
        Assert.Equal(LookupFile, cian.SourceFileName);

        IeRpnImportNote note = Assert.Single(result.Notes);
        Assert.Equal(IeRpnImportNoteKind.Emergency, note.Kind);
        Assert.Equal("EMP-NIAMH", note.EmployeeId);
    }

    [Fact]
    public void Applying_PutsTheRpnsOnTheEmployees_LogsTheImport_AndUndoes()
    {
        CompanyData data = IeFileStaff.Company();
        IeRpn oldCian = IeFileStaff.Get(data, "EMP-CIAN").Ie!.Rpn!;

        IeRpnImportApplied applied = IeRpnImporter.Apply(data, Read(data, LookupFile));

        Employee cian = IeFileStaff.Get(data, "EMP-CIAN");
        Assert.Equal("5", cian.Ie!.Rpn!.RpnNumber);
        Assert.Same(oldCian, cian.Ie.PreviousRpn);
        var log = Assert.Single(data.IePayrollFilings!.RpnImports);
        Assert.Equal((ImportedAt, LookupFile, 2027, 5, 5, 0, 0), (log.ImportedAt, log.FileName, log.TaxYear, log.Rpns, log.Matched, log.NotFound, log.Skipped));
        Assert.Same(log, IeRpnImporter.LastImport(data));

        applied.Undo();
        Assert.Same(oldCian, cian.Ie.Rpn);
        Assert.Null(cian.Ie.PreviousRpn);
        Assert.Null(data.IePayrollFilings);

        applied.Redo();
        Assert.Equal("5", cian.Ie.Rpn!.RpnNumber);
        Assert.Single(data.IePayrollFilings!.RpnImports);
    }

    [Fact]
    public void TheNewEmployeeResponse_FindsNoRpnForNiamh_AndSaysWhy()
    {
        CompanyData data = IeFileStaff.Company();

        IeRpnImportResult result = Read(data, NewFile);

        Assert.Null(result.Stop);
        Assert.Equal(1, result.NotFound);
        IeRpnRow niamh = Assert.Single(result.Rows);
        Assert.Equal("EMP-NIAMH", niamh.EmployeeId);
        Assert.False(niamh.Found);
        Assert.Equal([IeRpnChange.Emergency], niamh.Changes);
        Assert.Equal(IeEmergencyReason.FirstJobNotRegistered, niamh.EmergencyReason);
        IeRpnImportNote note = Assert.Single(result.Notes);
        Assert.Equal(IeRpnImporter.FirstJobSentence, note.Sentence);
        Assert.Equal(["Niamh Kelly"], note.Args);
    }

    [Fact]
    public void TheCsv_ReadsTheSameRpns_AndNiamhNotFound()
    {
        CompanyData data = IeFileStaff.Company();

        IeRpnImportResult csv = Read(data, CsvFile);
        IeRpnImportResult json = Read(IeFileStaff.Company(), LookupFile);

        Assert.Null(csv.Stop);
        Assert.Equal("Corrib Bakehouse Limited", csv.EmployerName);
        Assert.Equal(5, csv.Matched);
        Assert.Equal(1, csv.NotFound);
        Assert.Equal(6, csv.Rows.Count);
        foreach ((IeRpnRow fromCsv, IeRpnRow fromJson) in csv.Rows.Take(5).Zip(json.Rows))
        {
            IeRpn a = fromCsv.Rpn!;
            IeRpn b = fromJson.Rpn!;
            Assert.Equal((b.RpnNumber, b.Ppsn, b.EmploymentId, b.FirstName, b.FamilyName, b.Basis, b.IssueDate, b.EffectiveDate, b.EndDate),
                (a.RpnNumber, a.Ppsn, a.EmploymentId, a.FirstName, a.FamilyName, a.Basis, a.IssueDate, a.EffectiveDate, a.EndDate));
            Assert.Equal((b.YearlyTaxCredits, b.YearlyStandardRateCutOff, b.LptToDeduct, b.UscStatus), (a.YearlyTaxCredits, a.YearlyStandardRateCutOff, a.LptToDeduct, a.UscStatus));
            Assert.Equal(b.TaxRates.Select(r => (r.Rate, r.YearlyCutOff)), a.TaxRates.Select(r => (r.Rate, r.YearlyCutOff)));
            Assert.Equal(b.UscRates.Select(r => (r.Rate, r.YearlyCutOff)), a.UscRates.Select(r => (r.Rate, r.YearlyCutOff)));
            Assert.Equal(fromJson.Changes, fromCsv.Changes);
        }
        Assert.Equal("EMP-NIAMH", csv.Rows[5].EmployeeId);
        Assert.Equal([IeRpnChange.Emergency], csv.Rows[5].Changes);
    }

    [Fact]
    public void RevenuesCsvExample_ReadsSevenRpnsAndTwoNotFound()
    {
        var data = new CompanyData();
        data.Settings.Company.IePayroll = new IePayrollSetup { EmployerRegistrationNumber = "8001135CH" };
        foreach (string ppsn in new[] { "7001790JA", "7001801LA", "7001797AA" })
            data.Employees.Add(new Employee { Id = ppsn, Name = ppsn, StartDate = new DateTime(2017, 1, 1), Ie = new IeEmployee { Ppsn = ppsn } });

        IeRpnImportResult result = IeRpnImporter.Read(data, "RPN_CSV_Example.csv", IeFileFixtures.Text("ros", "RPN_CSV_Example.csv"), 2018, ImportedAt);

        Assert.Null(result.Stop);
        Assert.Equal("FakeCompany LTD", result.EmployerName);
        Assert.Equal(7, result.RpnCount);
        Assert.Equal(2, result.NotFound);
        Assert.Equal(2, result.Matched);
        Assert.Equal(5, result.Skipped);
        IeRpn carmen = result.Rows.Single(r => r.EmployeeId == "7001790JA").Rpn!;
        Assert.Equal(("5", new DateTime(2018, 2, 19), "PAYEOS-CARMEN", 6_600m, IeUscStatus.Exempt, true),
            (carmen.RpnNumber, carmen.IssueDate, carmen.FirstName, carmen.YearlyTaxCredits, carmen.UscStatus, carmen.StatePensionContributory));
        Assert.Equal((20m, (decimal?)43_550m), (carmen.TaxRates[0].Rate, carmen.TaxRates[0].YearlyCutOff));
        Assert.False(result.Rows.Single(r => r.EmployeeId == "7001797AA").Found);
        Assert.Equal(5, result.Notes.Count(n => n.Kind == IeRpnImportNoteKind.NotInCompany));

        IeRpnImportResult format = IeRpnImporter.Read(data, "CSV_RPNFormat.csv", IeFileFixtures.Text("ros", "CSV_RPNFormat.csv"), 2018, ImportedAt);
        Assert.Equal(IeRpnImportStopKind.Unreadable, format.Stop?.Kind);
    }

    [Fact]
    public void RevenuesJsonExample_ReadsEveryField()
    {
        var data = new CompanyData();
        data.Settings.Company.IePayroll = new IePayrollSetup { EmployerRegistrationNumber = "3980609P" };
        data.Employees.Add(new Employee { Id = "EMP-ANN", Name = "Ann Doe", StartDate = new DateTime(2018, 1, 1), Ie = new IeEmployee { Ppsn = "00000008P", EmploymentId = "1" } });

        IeRpnImportResult result = IeRpnImporter.Read(data, "1.2_LookupRPNResponse.json", IeFileFixtures.Text("ros", "1.2_LookupRPNResponse.json"), 2019, ImportedAt);

        IeRpn ann = Assert.Single(result.Rows).Rpn!;
        Assert.Equal(("5", "00000008P", "1", "Ann", "Doe"), (ann.RpnNumber, ann.Ppsn, ann.EmploymentId, ann.FirstName, ann.FamilyName));
        Assert.Equal((new DateTime(2019, 1, 10), new DateTime(2019, 1, 1), new DateTime(2019, 12, 31), IeTaxBasis.Cumulative), (ann.IssueDate, ann.EffectiveDate, ann.EndDate, ann.Basis));
        Assert.Equal([(20m, (decimal?)33_800m), (40m, null)], ann.TaxRates.Select(r => (r.Rate, r.YearlyCutOff)));
        Assert.Equal([(0.5m, (decimal?)12_012m), (2.5m, 18_772m), (5m, 70_044m), (8m, null)], ann.UscRates.Select(r => (r.Rate, r.YearlyCutOff)));
        Assert.Equal((3_300m, 1_230m, 0m, 1_230m, 12.28m, 191m), (ann.YearlyTaxCredits, ann.PayForIncomeTaxToDate, ann.IncomeTaxDeductedToDate, ann.PayForUscToDate, ann.UscDeductedToDate, ann.LptToDeduct));
        Assert.False(ann.StatePensionContributory);
        Assert.Equal([IeRpnChange.FirstRpn], result.Rows[0].Changes);
    }

    [Fact]
    public void RevenuesStatePensionExample_SetsTheFlag()
    {
        var data = new CompanyData();
        data.Settings.Company.IePayroll = new IePayrollSetup { EmployerRegistrationNumber = "1234567T" };
        data.Employees.Add(new Employee { Id = "EMP-ANN", Name = "Ann Doe", Ie = new IeEmployee { Ppsn = "00000008P", EmploymentId = "1" } });

        IeRpnImportResult result = IeRpnImporter.Read(data, "s32.json", IeFileFixtures.Text("ros", "Scenario_32_LookUpRPN_SPC_Response.json"), 2025, ImportedAt);

        Assert.True(Assert.Single(result.Rows).Rpn!.StatePensionContributory);
    }

    [Fact]
    public void RevenuesValidationErrors_AreListed()
    {
        var data = new CompanyData();
        data.Settings.Company.IePayroll = new IePayrollSetup { EmployerRegistrationNumber = "08003222HH" };

        IeRpnImportResult result = IeRpnImporter.Read(data, "s30.json", IeFileFixtures.Text("ros", "Scenario_30_Duplicate_New_RPN_Response.json"), 2025, ImportedAt);

        Assert.Null(result.Stop);
        IeRpnImportNote note = Assert.Single(result.Notes);
        Assert.Equal(IeRpnImportNoteKind.RevenueError, note.Kind);
        Assert.Equal(["4001 Duplicate request across RequestID and Employer Registration Number."], note.Args);
    }

    [Fact]
    public void Xml_IsRefused()
    {
        IeRpnImportResult result = IeRpnImporter.Read(IeFileStaff.Company(), "rpn.xml", IeFileFixtures.Text("ros", "1.2_Lookup_RPN_Response_Example.xml"), 2027, ImportedAt);

        Assert.Equal(IeRpnImportStopKind.Xml, result.Stop?.Kind);
        Assert.Equal("Choose JSON when you request RPNs in ROS.", result.Stop!.Sentence);
        Assert.Throws<InvalidOperationException>(() => IeRpnImporter.Apply(IeFileStaff.Company(), result));
    }

    [Fact]
    public void AnotherEmployersFile_Stops()
    {
        CompanyData data = IeFileStaff.Company();
        data.Settings.Company.IePayroll!.EmployerRegistrationNumber = "1234567T";

        IeRpnImportResult result = Read(data, LookupFile);

        Assert.Equal(IeRpnImportStopKind.OtherEmployer, result.Stop?.Kind);
        Assert.Equal(["1234567FA", "1234567T"], result.Stop!.Args);
    }

    [Fact]
    public void AnotherTaxYearsFile_Stops()
    {
        IeRpnImportResult lookup = Read(IeFileStaff.Company(), LookupFile, 2028);
        IeRpnImportResult csv = Read(IeFileStaff.Company(), CsvFile, 2026);

        Assert.Equal(IeRpnImportStopKind.OtherTaxYear, lookup.Stop?.Kind);
        Assert.Equal([2027, 2028], lookup.Stop!.Args);
        Assert.Equal(IeRpnImportStopKind.OtherTaxYear, csv.Stop?.Kind);
    }

    [Fact]
    public void NoEmployerNumber_Stops()
    {
        CompanyData data = IeFileStaff.Company();
        data.Settings.Company.IePayroll!.EmployerRegistrationNumber = " ";

        Assert.Equal(IeRpnImportStopKind.NoEmployerNumber, Read(data, LookupFile).Stop?.Kind);
        Assert.Equal(IeRpnImportStopKind.Unreadable, IeRpnImporter.Read(data, "x.json", "{ \"hello\": 1 }", 2027, ImportedAt).Stop?.Kind);
        Assert.Equal(IeRpnImportStopKind.Unreadable, IeRpnImporter.Read(data, "x.json", "{ not json", 2027, ImportedAt).Stop?.Kind);
    }

    [Fact]
    public void APreviousPpsn_MovesTheEmployee_AndSaysSo()
    {
        CompanyData data = IeFileStaff.Company();
        Employee tomas = IeFileStaff.Get(data, "EMP-TOMAS");
        tomas.Ie!.Ppsn = "1234567TW";
        string text = Edit(LookupFile, rpns =>
        {
            rpns[4]!["employeeID"]!["employeePpsn"] = "7654321PA";
            rpns[4]!["previousEmployeePPSN"] = "1234567TW";
        });

        IeRpnImportResult result = IeRpnImporter.Read(data, LookupFile, text, 2027, ImportedAt);
        IeRpnImporter.Apply(data, result);

        IeRpnImportNote note = Assert.Single(result.Notes, n => n.Kind == IeRpnImportNoteKind.PpsnMoved);
        Assert.Equal("EMP-TOMAS", note.EmployeeId);
        Assert.Equal(["Tomás Byrne", IeIds.MaskPpsn("1234567TW"), IeIds.MaskPpsn("7654321PA")], note.Args);
        Assert.DoesNotContain("1234567TW", string.Join(" ", note.Args));
        Assert.Equal("7654321PA", tomas.Ie.Ppsn);
        Assert.Equal("7654321PA", tomas.Ie.Rpn!.Ppsn);
        Assert.Equal("1234567TW", tomas.Ie.Rpn.PreviousPpsn);
    }

    [Fact]
    public void SomeoneNotInTheCompany_IsListedAndSkipped()
    {
        CompanyData data = IeFileStaff.Company();
        data.Employees.RemoveAll(e => e.Id == "EMP-DARRAGH");

        IeRpnImportResult result = Read(data, LookupFile);

        Assert.Equal(1, result.Skipped);
        IeRpnImportNote note = Assert.Single(result.Notes, n => n.Kind == IeRpnImportNoteKind.NotInCompany);
        Assert.Equal(["Darragh O'Connor"], note.Args);
        Assert.Null(note.EmployeeId);
    }

    [Fact]
    public void AnOlderRpn_IsSkipped()
    {
        CompanyData data = IeFileStaff.Company();
        IeFileStaff.Get(data, "EMP-CIAN").Ie!.Rpn = IeFileStaff.Rpn("6", "0000002D", "2", "Cian", "Murphy");
        IeFileStaff.Get(data, "EMP-CIAN").Ie!.Rpn!.IssueDate = new DateTime(2027, 1, 25);

        IeRpnImportResult result = Read(data, LookupFile);

        Assert.Equal(1, result.Skipped);
        Assert.Contains(result.Notes, n => n.Kind == IeRpnImportNoteKind.Older && n.EmployeeId == "EMP-CIAN");
        Assert.DoesNotContain(result.Rows, r => r.EmployeeId == "EMP-CIAN");
    }

    [Fact]
    public void AnRpnWithoutAnEmploymentId_MatchesOnThePpsn()
    {
        CompanyData data = IeFileStaff.Company();
        string text = Edit(NewFile, rpns => rpns.Add(JsonNode(Rpn("1", "0000009R", ""))), body => body["noRPNs"] = new System.Text.Json.Nodes.JsonArray());

        IeRpnImportResult result = IeRpnImporter.Read(data, NewFile, text, 2027, ImportedAt);

        IeRpnRow niamh = Assert.Single(result.Rows);
        Assert.Equal("EMP-NIAMH", niamh.EmployeeId);
        Assert.Null(niamh.Rpn!.EmploymentId);
        Assert.Equal([IeRpnChange.FirstRpn], niamh.Changes);
        Assert.Null(niamh.EmergencyReason);
    }

    [Fact]
    public void AnRpnForAnotherEmploymentId_IsSkipped_WithTheReason()
    {
        CompanyData data = IeFileStaff.Company();
        string text = Edit(NewFile, rpns => rpns.Add(JsonNode(Rpn("1", "0000009R", "12"))));

        IeRpnImportResult result = IeRpnImporter.Read(data, NewFile, text, 2027, ImportedAt);

        IeRpnImportNote note = Assert.Single(result.Notes, n => n.Kind == IeRpnImportNoteKind.OtherEmploymentId);
        Assert.Equal(["Niamh Kelly", "12", "8"], note.Args);
    }

    [Fact]
    public void ACessationDate_AsksWhetherTheyLeft()
    {
        CompanyData data = IeFileStaff.Company();
        string text = Edit(LookupFile, rpns =>
        {
            rpns[0]!["employmentCessationDate"] = "2027-01-15";
            rpns[4]!["employmentCessationDate"] = "2027-01-29";
        });

        IeRpnImportResult result = IeRpnImporter.Read(data, LookupFile, text, 2027, ImportedAt);

        IeRpnImportNote note = Assert.Single(result.Notes, n => n.Kind == IeRpnImportNoteKind.Ceased);
        Assert.Equal("EMP-AOIFE", note.EmployeeId);
        Assert.Equal(["Aoife Brennan", new DateTime(2027, 1, 15)], note.Args);
        Assert.Equal(new DateTime(2027, 1, 15), result.Rows[0].Rpn!.EmploymentCessationDate);
    }

    [Fact]
    public void TheChangeColumn_NamesEachDifference()
    {
        IeRpn before = IeFileStaff.Rpn("2", "0000003F", "4", "Siobhán", "Walsh");
        IeRpn After(Action<IeRpn> change)
        {
            IeRpn after = before.Copy();
            change(after);
            return after;
        }

        Assert.Equal([IeRpnChange.Same], IeRpnImporter.Changes(before, before.Copy()));
        Assert.Equal([IeRpnChange.NewCredits], IeRpnImporter.Changes(before, After(r => r.YearlyTaxCredits = 6_000m)));
        Assert.Equal([IeRpnChange.NewCutOff], IeRpnImporter.Changes(before, After(r => r.TaxRates[0].YearlyCutOff = 55_500m)));
        Assert.Equal([IeRpnChange.NewBasis], IeRpnImporter.Changes(before, After(r => r.Basis = IeTaxBasis.Week1)));
        Assert.Equal([IeRpnChange.NewLpt], IeRpnImporter.Changes(before, After(r => r.LptToDeduct = 540m)));
        Assert.Equal([IeRpnChange.NewPrsiClass], IeRpnImporter.Changes(before, After(r => r.PrsiClass = "J1")));
        Assert.Equal([IeRpnChange.NewUsc], IeRpnImporter.Changes(before, After(r => r.UscStatus = IeUscStatus.Exempt)));
        Assert.Equal([IeRpnChange.NewEarlierPay], IeRpnImporter.Changes(before, After(r => r.PayForIncomeTaxToDate = 1_230m)));
        Assert.Equal([IeRpnChange.NewCredits, IeRpnChange.NewLpt], IeRpnImporter.Changes(before, After(r => { r.YearlyTaxCredits = 1m; r.LptToDeduct = 1m; })));
        Assert.Equal([IeRpnChange.FirstRpn], IeRpnImporter.Changes(null, before));
        Assert.Equal([IeRpnChange.Emergency], IeRpnImporter.Changes(before, null));
        Assert.Equal(["Same", "First RPN", "New credits", "New cut-off", "New basis", "New LPT", "New PRSI class", "New USC", "New pay from earlier jobs", "Emergency"],
            Enum.GetValues<IeRpnChange>().Select(IeRpnImporter.Label));
    }

    [Fact]
    public void EmergencyReasons_FollowTheEmployeesDetails()
    {
        CompanyData data = IeFileStaff.Company();
        Employee siobhan = IeFileStaff.Get(data, "EMP-SIOBHAN");

        Assert.Null(IeRpnImporter.EmergencyReason(data, siobhan, 2027));
        Assert.Equal(IeEmergencyReason.NoRpnReturned, IeRpnImporter.EmergencyReason(data, siobhan, 2028));
        Assert.Equal(IeEmergencyReason.FirstJobNotRegistered, IeRpnImporter.EmergencyReason(data, IeFileStaff.Get(data, "EMP-NIAMH"), 2027));
        siobhan.Ie!.Rpn!.Basis = IeTaxBasis.Emergency;
        Assert.Equal(IeEmergencyReason.EmergencyRpn, IeRpnImporter.EmergencyReason(data, siobhan, 2027));
        siobhan.Ie.Ppsn = string.Empty;
        Assert.Equal(IeEmergencyReason.NoPpsn, IeRpnImporter.EmergencyReason(data, siobhan, 2027));
        Assert.Equal("{0} has no PPSN, so they pay emergency tax until they give one.", IeRpnImporter.Sentence(IeEmergencyReason.NoPpsn));
    }

    [Fact]
    public void TheWindowsTable_ShowsEveryCurrentEmployee()
    {
        CompanyData data = IeFileStaff.Company();
        IeRpnImporter.Apply(data, Read(data, LookupFile));
        IeRpnImporter.Apply(data, Read(data, NewFile));

        IReadOnlyList<IeRpnRow> rows = IeRpnImporter.Rows(data, 2027, ImportedAt);

        Assert.Equal(["Aoife Brennan", "Cian Murphy", "Siobhán Walsh", "Darragh O'Connor", "Tomás Byrne", "Niamh Kelly"], rows.Select(r => r.Name));
        Assert.Equal(["Same", "New LPT", "Same", "Same", "Same", "Emergency"], rows.Select(r => IeRpnImporter.Label(r.Changes[0])));
        Assert.Equal("0000009R", rows[5].Ppsn);
        Assert.Equal(2, data.IePayrollFilings!.RpnImports.Count);
        Assert.Equal(1, IeRpnImporter.LastImport(data)!.NotFound);
    }

    private static Dictionary<string, object?> Rpn(string number, string ppsn, string employmentId) => new()
    {
        ["rpnNumber"] = number,
        ["employeeID"] = new Dictionary<string, object?> { ["employeePpsn"] = ppsn, ["employmentID"] = employmentId },
        ["rpnIssueDate"] = "2027-01-28",
        ["name"] = new Dictionary<string, object?> { ["firstName"] = "Niamh", ["familyName"] = "Kelly" },
        ["effectiveDate"] = "2027-01-01",
        ["endDate"] = "2027-12-31",
        ["incomeTaxCalculationBasis"] = "CUMULATIVE",
        ["yearlyTaxCredits"] = 4250.00m,
        ["taxRates"] = new object[] { new Dictionary<string, object?> { ["index"] = 1, ["taxRatePercent"] = 20, ["yearlyRateCutOff"] = 46500.00m }, new Dictionary<string, object?> { ["index"] = 2, ["taxRatePercent"] = 40 } },
        ["payForIncomeTaxToDate"] = 0,
        ["incomeTaxDeductedToDate"] = 0,
        ["uscStatus"] = "ORDINARY",
        ["payForUSCToDate"] = 0,
        ["uscDeductedToDate"] = 0,
    };

    private static System.Text.Json.Nodes.JsonNode JsonNode(object value) => System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(value))!;

    private static string Edit(string file, Action<System.Text.Json.Nodes.JsonArray> rpns, Action<System.Text.Json.Nodes.JsonObject>? body = null)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(IeFileFixtures.Text("corrib", file))!.AsObject();
        rpns(root["rpns"]!.AsArray());
        body?.Invoke(root);
        return root.ToJsonString();
    }
}
