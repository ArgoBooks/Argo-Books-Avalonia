using System.Globalization;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeSubmissionScene;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Corrib Bakehouse's week 5 and January payroll submissions, checked field by field against design 3, Revenue's REST schema and ROS's upload example.
public class IePayrollSubmissionFileTests
{
    private const string NoPensions = """
        "employerRBS": 0.00, "employeeRBS": 0.00, "employerPRSA": 0.00, "employeePRSA": 0.00,
        "employeeRAC": 0.00, "employeeAVC": 0.00, "employerPEPP": 0.00, "employeePEPP": 0.00
        """;

    private static JsonDocument Parse(IePayrollSubmission file) => JsonDocument.Parse(IePayrollSubmissionFile.Write(file));

    private static void AssertRevenueShape(JsonElement root)
    {
        Assert.Empty(IeSchemaCheck.Errors(Envelope(), root));
        Assert.Empty(IeSchemaCheck.Errors(Definition("PayrollSubmission"), root.GetProperty("requestBody"), Rest()));
        foreach (JsonElement payslip in root.GetProperty("requestBody").GetProperty("payslips").EnumerateArray())
            AssertInRevenueOrder(Definition("Payslip"), payslip);

        using JsonDocument example = IeFileFixtures.Json("ros", "payrollSubmission.json");
        List<string> exampleKeys = [.. example.RootElement.EnumerateObject().Select(p => p.Name)];
        Assert.Equal(exampleKeys, root.EnumerateObject().Select(p => p.Name));
        HashSet<string> examplePayslip = [.. example.RootElement.GetProperty("requestBody").GetProperty("payslips")[0].EnumerateObject().Select(p => p.Name), "address", "leaveDate", "pensionTracingNumbers", "prsiExemptionReason"];
        foreach (JsonElement payslip in root.GetProperty("requestBody").GetProperty("payslips").EnumerateArray())
            Assert.All(payslip.EnumerateObject(), p => Assert.Contains(p.Name, examplePayslip));
    }

    [Fact]
    public void Week5_IsTheFileTheDesignNames_InRosEnvelope()
    {
        using var scene = new IeSubmissionScene();

        IePayrollSubmission file = scene.File(scene.Week(5));

        Assert.Equal("WEEKLY-2027-W05", file.PayrollRunReference);
        Assert.Equal("WEEKLY-2027-W05-1", file.SubmissionId);
        Assert.Equal("Payroll-1234567FA-WEEKLY-2027-W05-1.json", file.FileName);
        Assert.Equal(IeSubmissionKind.Original, file.Kind);
        Assert.Empty(IePayrollSubmissionFile.Problems(file));
        using JsonDocument json = Parse(file);
        AssertRevenueShape(json.RootElement);
        JsonElement root = json.RootElement;
        Assert.Equal(("payrollSubmission", "1234567FA", 2027), (root.GetProperty("requestType").GetString(), root.GetProperty("employerRegistrationNumber").GetString(), root.GetProperty("taxYear").GetInt32()));
        Assert.Equal(("Argo Books", "2.0.28"), (root.GetProperty("softwareUsed").GetString(), root.GetProperty("softwareVersion").GetString()));
        Assert.Equal(("WEEKLY-2027-W05", "WEEKLY-2027-W05-1"), (root.GetProperty("payrollRunReference").GetString(), root.GetProperty("submissionID").GetString()));
        Assert.Equal(3, root.GetProperty("requestBody").GetProperty("payslips").GetArrayLength());
        Assert.False(root.GetProperty("requestBody").TryGetProperty("lineItemIDsToDelete", out _));
    }

    [Fact]
    public void Week5_PayslipsCarryDesign3sFigures()
    {
        using var scene = new IeSubmissionScene();

        using JsonDocument json = Parse(scene.File(scene.Week(5)));

        AssertFields($$"""
            {
              "lineItemID": "WEEKLY-2027-W05-4-1",
              "employeeID": { "employeePpsn": "0000003F", "employmentID": "4" },
              "name": { "firstName": "Siobhán", "familyName": "Walsh" },
              "payFrequency": "WEEKLY", "payPeriod": 5, "numberOfPayPeriods": 53, "rpnNumber": "2",
              "incomeTaxCalculationBasis": "CUMULATIVE", "exclusionOrder": false, "payDate": "2027-01-29",
              "grossPay": 650.00, "payForIncomeTax": 650.00, "incomeTaxPaid": 48.26,
              "payForEmployeePRSI": 650.00, "payForEmployerPRSI": 650.00, "prsiExempt": false,
              "prsiClassDetails": [ { "prsiClass": "A1", "insurableWeeks": 1 } ],
              "employeePRSIPaid": 28.28, "employerPRSIPaid": 74.10,
              "payForUSC": 650.00, "uscStatus": "ORDINARY", "uscPaid": 10.21, "lptDeducted": 0.00,
              "grossMedicalInsurance": 0.00, "taxableBenefits": 0.00,
              {{NoPensions}}
            }
            """, Payslip(json.RootElement, "WEEKLY-2027-W05-4-1"));
        AssertFields($$"""
            {
              "lineItemID": "WEEKLY-2027-W05-7-1",
              "employeeID": { "employeePpsn": "0000004H", "employmentID": "7" },
              "name": { "firstName": "Darragh", "familyName": "O'Connor" },
              "payFrequency": "WEEKLY", "payPeriod": 5, "numberOfPayPeriods": 53, "rpnNumber": "1",
              "incomeTaxCalculationBasis": "WEEK_1", "exclusionOrder": false, "payDate": "2027-01-29",
              "grossPay": 372.00, "payForIncomeTax": 372.00, "incomeTaxPaid": 0.00,
              "payForEmployeePRSI": 372.00, "payForEmployerPRSI": 372.00, "prsiExempt": false,
              "prsiClassDetails": [ { "prsiClass": "AX", "insurableWeeks": 1 } ],
              "employeePRSIPaid": 7.51, "employerPRSIPaid": 34.04,
              "payForUSC": 372.00, "uscStatus": "ORDINARY", "uscPaid": 3.98, "lptDeducted": 0.00,
              "grossMedicalInsurance": 0.00, "taxableBenefits": 0.00,
              {{NoPensions}}
            }
            """, Payslip(json.RootElement, "WEEKLY-2027-W05-7-1"));
        AssertFields($$"""
            {
              "lineItemID": "WEEKLY-2027-W05-5-1",
              "employeeID": { "employeePpsn": "1234567T", "employmentID": "5" },
              "name": { "firstName": "Tomás", "familyName": "Byrne" },
              "leaveDate": "2027-01-29",
              "payFrequency": "WEEKLY", "payPeriod": 5, "numberOfPayPeriods": 53, "rpnNumber": "4",
              "incomeTaxCalculationBasis": "CUMULATIVE", "exclusionOrder": false, "payDate": "2027-01-29",
              "grossPay": 896.00, "payForIncomeTax": 896.00, "incomeTaxPaid": 97.46,
              "payForEmployeePRSI": 896.00, "payForEmployerPRSI": 896.00, "prsiExempt": false,
              "prsiClassDetails": [ { "prsiClass": "AL", "insurableWeeks": 1 }, { "prsiClass": "A0", "insurableWeeks": 1 } ],
              "employeePRSIPaid": 24.36, "employerPRSIPaid": 81.98,
              "payForUSC": 896.00, "uscStatus": "ORDINARY", "uscPaid": 16.69, "lptDeducted": 0.00,
              "grossMedicalInsurance": 0.00, "taxableBenefits": 0.00,
              {{NoPensions}}
            }
            """, Payslip(json.RootElement, "WEEKLY-2027-W05-5-1"));
    }

    [Fact]
    public void January_PayslipsCarryDesign3sFigures()
    {
        using var scene = new IeSubmissionScene();

        IePayrollSubmission file = scene.File(scene.January);
        using JsonDocument json = Parse(file);

        Assert.Equal("MONTHLY-2027-M01-1", file.SubmissionId);
        Assert.Equal("Payroll-1234567FA-MONTHLY-2027-M01-1.json", file.FileName);
        AssertRevenueShape(json.RootElement);
        AssertFields($$"""
            {
              "lineItemID": "MONTHLY-2027-M01-1-1",
              "employeeID": { "employeePpsn": "0000001B", "employmentID": "1" },
              "name": { "firstName": "Aoife", "familyName": "Brennan" },
              "director": "PROPRIETARY",
              "payFrequency": "MONTHLY", "payPeriod": 1, "rpnNumber": "3",
              "incomeTaxCalculationBasis": "CUMULATIVE", "exclusionOrder": false, "payDate": "2027-01-29",
              "grossPay": 5337.50, "payForIncomeTax": 5337.50, "incomeTaxPaid": 1005.83,
              "payForEmployeePRSI": 5337.50, "payForEmployerPRSI": 5337.50, "prsiExempt": false,
              "prsiClassDetails": [ { "prsiClass": "S1", "insurableWeeks": 5 } ],
              "employeePRSIPaid": 232.18, "employerPRSIPaid": 0.00,
              "payForUSC": 5337.50, "uscStatus": "ORDINARY", "uscPaid": 119.87, "lptDeducted": 0.00,
              "grossMedicalInsurance": 0.00, "taxableBenefits": 337.50,
              {{NoPensions}}
            }
            """, Payslip(json.RootElement, "MONTHLY-2027-M01-1-1"));
        AssertFields("""
            {
              "lineItemID": "MONTHLY-2027-M01-2-1",
              "employeeID": { "employeePpsn": "0000002D", "employmentID": "2" },
              "name": { "firstName": "Cian", "familyName": "Murphy" },
              "payFrequency": "MONTHLY", "payPeriod": 1, "rpnNumber": "5",
              "incomeTaxCalculationBasis": "CUMULATIVE", "exclusionOrder": false, "payDate": "2027-01-29",
              "grossPay": 3750.00, "payForIncomeTax": 3562.50, "incomeTaxPaid": 358.33,
              "payForEmployeePRSI": 3750.00, "payForEmployerPRSI": 3750.00, "prsiExempt": false,
              "prsiClassDetails": [ { "prsiClass": "A1", "insurableWeeks": 5 } ],
              "employeePRSIPaid": 163.13, "employerPRSIPaid": 427.50,
              "payForUSC": 3750.00, "uscStatus": "ORDINARY", "uscPaid": 72.24, "lptDeducted": 45.00,
              "grossMedicalInsurance": 0.00, "taxableBenefits": 0.00,
              "pensionTracingNumbers": [ { "pensionTracingNumber": "PB123456" } ],
              "employerRBS": 0.00, "employeeRBS": 0.00, "employerPRSA": 112.50, "employeePRSA": 187.50,
              "employeeRAC": 0.00, "employeeAVC": 0.00, "employerPEPP": 0.00, "employeePEPP": 0.00
            }
            """, Payslip(json.RootElement, "MONTHLY-2027-M01-2-1"));
        AssertFields($$"""
            {
              "lineItemID": "MONTHLY-2027-M01-8-1",
              "employeeID": { "employeePpsn": "0000009R", "employmentID": "8" },
              "name": { "firstName": "Niamh", "familyName": "Kelly" },
              "startDate": "2027-01-11",
              "payFrequency": "MONTHLY", "payPeriod": 1,
              "taxCredits": 0.00, "taxRates": [ { "index": 1, "rateCutOff": 3875.00 } ],
              "incomeTaxCalculationBasis": "EMERGENCY", "exclusionOrder": false, "payDate": "2027-01-29",
              "grossPay": 2142.86, "payForIncomeTax": 2142.86, "incomeTaxPaid": 428.57,
              "payForEmployeePRSI": 2142.86, "payForEmployerPRSI": 2142.86, "prsiExempt": false,
              "prsiClassDetails": [ { "prsiClass": "AL", "insurableWeeks": 4 } ],
              "employeePRSIPaid": 93.21, "employerPRSIPaid": 196.07,
              "payForUSC": 2142.86, "uscStatus": "ORDINARY", "uscPaid": 171.43, "lptDeducted": 0.00,
              "grossMedicalInsurance": 0.00, "taxableBenefits": 0.00,
              {{NoPensions}}
            }
            """, Payslip(json.RootElement, "MONTHLY-2027-M01-8-1"));
    }

    [Fact]
    public void FileTotals_AreDesign3sColumnsForTheRun()
    {
        using var scene = new IeSubmissionScene();

        IePayrollSubmission week5 = scene.File(scene.Week(5));
        IePayrollSubmission january = scene.File(scene.January);

        Assert.Equal((145.72m, 30.88m, 250.27m, 0m), (week5.TotalTax, week5.TotalUsc, week5.TotalPrsi, week5.TotalLpt));
        Assert.Equal((1_792.73m, 363.54m, 1_112.09m, 45m), (january.TotalTax, january.TotalUsc, january.TotalPrsi, january.TotalLpt));
    }

    [Fact]
    public void TheFile_IsUtf8WithoutAByteOrderMark_WithFadasAsWritten()
    {
        using var scene = new IeSubmissionScene();

        byte[] bytes = IePayrollSubmissionFile.Bytes(scene.File(scene.Week(5)));

        Assert.Equal((byte)'{', bytes[0]);
        string text = new UTF8Encoding(false, true).GetString(bytes);
        Assert.Contains("\"Siobhán\"", text);
        Assert.Contains("\"Tomás\"", text);
        Assert.Contains("\"O'Connor\"", text);
    }

    [Fact]
    public void February_DropsTheFirstPayMarkers_AndSendsADirectorChange()
    {
        using var scene = new IeSubmissionScene();
        scene.Accept(scene.January);
        IeSampleCompany.Employee(scene.Data, IeSampleCompany.AoifeId).Ie!.Director = IeDirector.NonProprietary;

        PayRun february = IeSampleCompany.Approve(scene.Service, scene.Data, scene.Service.CreateDraft(scene.Data, PayFrequency.Monthly, new DateTime(2027, 2, 26))!);
        using JsonDocument json = Parse(scene.File(february));

        JsonElement aoife = Payslip(json.RootElement, "MONTHLY-2027-M02-1-1");
        JsonElement cian = Payslip(json.RootElement, "MONTHLY-2027-M02-2-1");
        JsonElement niamh = Payslip(json.RootElement, "MONTHLY-2027-M02-8-1");
        Assert.Equal("NON_PROPRIETARY", aoife.GetProperty("director").GetString());
        Assert.Equal(2, aoife.GetProperty("payPeriod").GetInt32());
        Assert.False(cian.TryGetProperty("pensionTracingNumbers", out _));
        Assert.Equal(187.50m, cian.GetProperty("employeePRSA").GetDecimal());
        Assert.False(niamh.TryGetProperty("startDate", out _));
        Assert.False(cian.TryGetProperty("director", out _));
    }

    [Fact]
    public void ADirectorWhoStaysTheSame_IsMarkedOnTheFirstPayOnly()
    {
        using var scene = new IeSubmissionScene();
        scene.Accept(scene.January);

        PayRun february = IeSampleCompany.Approve(scene.Service, scene.Data, scene.Service.CreateDraft(scene.Data, PayFrequency.Monthly, new DateTime(2027, 2, 26))!);
        using JsonDocument json = Parse(scene.File(february));

        Assert.False(Payslip(json.RootElement, "MONTHLY-2027-M02-1-1").TryGetProperty("director", out _));
    }

    [Fact]
    public void SomeoneWithoutAPpsn_GoesWithTheirEmployerReferenceAddressAndDateOfBirth()
    {
        using var scene = new IeSubmissionScene();
        IeEmployee niamh = IeSampleCompany.Employee(scene.Data, IeSampleCompany.NiamhId).Ie!;
        niamh.Ppsn = string.Empty;
        niamh.EmployerReference = "ARGO-8";
        niamh.AddressLines = ["12 Quay Street", "", "Galway"];
        niamh.County = "Galway";
        niamh.Eircode = "h91 x2y3";
        niamh.DateOfBirth = new DateTime(1998, 4, 20);

        IePayrollSubmission file = scene.File(scene.January);
        using JsonDocument json = Parse(file);

        Assert.Empty(IePayrollSubmissionFile.Problems(file));
        AssertRevenueShape(json.RootElement);
        JsonElement payslip = Payslip(json.RootElement, "MONTHLY-2027-M01-ARGO-8-1");
        Assert.False(payslip.TryGetProperty("employeeID", out _));
        Assert.Equal("ARGO-8", payslip.GetProperty("employerReference").GetString());
        AssertFields("""
            { "addressLines": [ { "addressLine": "12 Quay Street" }, { "addressLine": "Galway" } ], "county": "Galway", "eircode": "H91 X2Y3", "countryCode": "IRL" }
            """, payslip.GetProperty("address"));
        Assert.Equal("1998-04-20", payslip.GetProperty("dateOfBirth").GetString());
        Assert.Equal("2027-01-11", payslip.GetProperty("startDate").GetString());
    }

    [Fact]
    public void SomeoneWithAPpsn_NeverSendsTheirAddressOrDateOfBirth()
    {
        using var scene = new IeSubmissionScene();

        using JsonDocument json = Parse(scene.File(scene.Week(5)));

        JsonElement siobhan = Payslip(json.RootElement, "WEEKLY-2027-W05-4-1");
        Assert.False(siobhan.TryGetProperty("dateOfBirth", out _));
        Assert.False(siobhan.TryGetProperty("address", out _));
        Assert.False(siobhan.TryGetProperty("employerReference", out _));
    }

    [Fact]
    public void AnAgentsTain_FollowsTheSoftwareVersion()
    {
        using var scene = new IeSubmissionScene();
        scene.Data.Settings.Company.IePayroll!.AgentTain = "12345a";

        using JsonDocument json = Parse(scene.File(scene.Week(5)));

        Assert.Empty(IeSchemaCheck.Errors(Envelope(), json.RootElement));
        Assert.Equal("12345A", json.RootElement.GetProperty("agentTain").GetString());
        List<string> names = [.. json.RootElement.EnumerateObject().Select(p => p.Name)];
        Assert.Equal(names.IndexOf("softwareVersion") + 1, names.IndexOf("agentTain"));
    }

    [Fact]
    public void APrsiExemptPayslip_GivesTheReason_AndOnlyTheA1ExemptionsLeaveOutTheClass()
    {
        using var scene = new IeSubmissionScene();
        IePayrollSubmission file = scene.File(scene.Week(5));
        IePayslip siobhan = file.Payslips.Single(p => p.EmployeeId == IeSampleCompany.SiobhanId);

        IePayrollSubmission posted = file with { Payslips = [siobhan with { PrsiExempt = true, PrsiExemptReason = IePrsiExemptReason.A1PortableDocument, PrsiClasses = [], EmployeePrsi = 0m, EmployerPrsi = 0m }] };
        using JsonDocument json = Parse(posted);

        JsonElement payslip = Payslip(json.RootElement, "WEEKLY-2027-W05-4-1");
        Assert.Empty(IeSchemaCheck.Errors(Definition("Payslip"), payslip, Rest()));
        Assert.Equal("A_1_PORTABLE_DOCUMENT", payslip.GetProperty("prsiExemptionReason").GetString());
        Assert.False(payslip.TryGetProperty("prsiClassDetails", out _));
        Assert.Empty(IePayrollSubmissionFile.ClassWeeks(new IePrsiWorking { Exempt = true, ExemptReason = IePrsiExemptReason.A1PortableDocument }));
        Assert.Equal([new IePrsiClassWeeks("A0", 0)], IePayrollSubmissionFile.ClassWeeks(new IePrsiWorking { Exempt = true, ExemptReason = IePrsiExemptReason.Under16, Class = IePrsiClass.A }));
    }

    [Fact]
    public void Record_LogsTheFileAsReady_StampsTheLines_AndUndoes()
    {
        using var scene = new IeSubmissionScene();
        PayRun week5 = scene.Week(5);
        IePayrollSubmission file = scene.File(week5);

        IeFilingChange change = IePayrollSubmissionFile.Record(scene.Data, file);

        IeSubmission logged = Assert.Single(IePayrollSubmissionFile.SubmissionsFor(scene.Data, week5.Id));
        Assert.Same(logged, change.Submission);
        Assert.Equal((IeSubmissionStatus.FileReady, "WEEKLY-2027-W05-1", "Payroll-1234567FA-WEEKLY-2027-W05-1.json"), (logged.Status, logged.SubmissionId, logged.FileName));
        Assert.Equal(["WEEKLY-2027-W05-4-1", "WEEKLY-2027-W05-5-1", "WEEKLY-2027-W05-7-1"], logged.LineItemIds.Order(StringComparer.Ordinal));
        IePayLine tomas = Line(week5, IeSampleCompany.TomasId);
        Assert.Equal(("WEEKLY-2027-W05-5-1", 1), (tomas.LineItemId, tomas.SubmissionCount));
        Assert.Equal(new DateTime(2027, 1, 29), tomas.Reported!.LeaveDate);
        Assert.Equal("1234567T", tomas.Reported.Ppsn);

        change.Undo();
        Assert.Empty(IePayrollSubmissionFile.SubmissionsFor(scene.Data, week5.Id));
        Assert.Null(tomas.Reported);

        change.Redo();
        Assert.Single(IePayrollSubmissionFile.SubmissionsFor(scene.Data, week5.Id));
        Assert.Equal("1234567T", tomas.Reported!.Ppsn);
    }

    [Fact]
    public void Record_OnACompanyWithNoFilingRecords_UndoesBackToNone()
    {
        using var scene = new IeSubmissionScene();
        scene.Data.IePayrollFilings = null;

        IeFilingChange change = IePayrollSubmissionFile.Record(scene.Data, scene.File(scene.Week(5)));
        Assert.NotNull(scene.Data.IePayrollFilings);

        change.Undo();
        Assert.Null(scene.Data.IePayrollFilings);
    }

    [Fact]
    public void AFileNotYetSent_IsMadeAfreshFromTheEmployeesDetails_AndReplacesTheOneWaiting()
    {
        using var scene = new IeSubmissionScene();
        PayRun week5 = scene.Week(5);
        scene.Record(scene.File(week5));
        IeSampleCompany.Employee(scene.Data, IeSampleCompany.SiobhanId).Ie!.EmploymentId = "6";

        IePayrollSubmission again = scene.File(week5);
        scene.Record(again);

        Assert.Equal("WEEKLY-2027-W05-1", again.SubmissionId);
        Assert.Contains(again.Payslips, p => p.LineItemId == "WEEKLY-2027-W05-6-1");
        IeSubmission logged = Assert.Single(IePayrollSubmissionFile.SubmissionsFor(scene.Data, week5.Id));
        Assert.Contains("WEEKLY-2027-W05-6-1", logged.LineItemIds);
    }

    [Fact]
    public void For_IsNull_ForADraft_AVoidedRun_AReversal_AndOnceSent()
    {
        using var scene = new IeSubmissionScene(weeks: 4, monthly: false);
        PayRun draft = IeSampleCompany.Weekly(scene.Service, scene.Data, IeSampleCompany.January29);
        PayRun week4 = scene.Week(4);
        PayRun week3 = scene.Week(3);

        scene.Send(scene.File(week4));
        PayRun reversal = scene.Service.Void(scene.Data, week3)!;

        Assert.Null(IePayrollSubmissionFile.For(scene.Data, draft, Morning, AppVersion));
        Assert.Null(IePayrollSubmissionFile.For(scene.Data, week4, Morning, AppVersion));
        Assert.Null(IePayrollSubmissionFile.For(scene.Data, week3, Morning, AppVersion));
        Assert.Null(IePayrollSubmissionFile.For(scene.Data, reversal, Morning, AppVersion));
        Assert.NotNull(IePayrollSubmissionFile.For(scene.Data, scene.Week(2), Morning, AppVersion));
    }

    [Fact]
    public void ASecondRunInThePeriod_HasItsOwnReference()
    {
        using var scene = new IeSubmissionScene();
        PayRun second = scene.Service.CreateSecondRun(scene.Data, PayFrequency.Weekly, IeSampleCompany.January29, [IeSampleCompany.SiobhanId])!;
        second.Lines[0].Ie!.OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Description = "Bonus", Amount = 100m });
        scene.Service.Recalculate(scene.Data, second);
        IeSampleCompany.Approve(scene.Service, scene.Data, second);

        IePayrollSubmission file = scene.File(second);

        Assert.Equal("WEEKLY-2027-W05-R2-1", file.SubmissionId);
        Assert.Equal("WEEKLY-2027-W05-R2-4-1", Assert.Single(file.Payslips).LineItemId);
        Assert.Equal("Payroll-1234567FA-WEEKLY-2027-W05-R2-1.json", file.FileName);
    }

    public static TheoryData<IeSubmissionProblemKind> Checks => new()
    {
        IeSubmissionProblemKind.NoEmployerNumber, IeSubmissionProblemKind.EmployerNumber, IeSubmissionProblemKind.AgentTain, IeSubmissionProblemKind.RunReference,
        IeSubmissionProblemKind.Empty, IeSubmissionProblemKind.PayDate, IeSubmissionProblemKind.Ppsn, IeSubmissionProblemKind.EmploymentId,
        IeSubmissionProblemKind.EmployerReference, IeSubmissionProblemKind.DateOfBirth, IeSubmissionProblemKind.Address, IeSubmissionProblemKind.Eircode,
        IeSubmissionProblemKind.CountryCode, IeSubmissionProblemKind.Name, IeSubmissionProblemKind.NameCharacters, IeSubmissionProblemKind.LineItemId,
        IeSubmissionProblemKind.LeaveBeforeStart, IeSubmissionProblemKind.PrsiWeeks, IeSubmissionProblemKind.TracingNumber,
        IeSubmissionProblemKind.GrossBelowPayForIncomeTax, IeSubmissionProblemKind.GrossBelowPayForUsc, IeSubmissionProblemKind.UscPayBelowTaxPay,
        IeSubmissionProblemKind.EmergencyWithNoTax, IeSubmissionProblemKind.UscOnExemptEmployee, IeSubmissionProblemKind.RepeatedLine,
        IeSubmissionProblemKind.Duplicate, IeSubmissionProblemKind.LineItemIdTwice,
    };

    [Theory]
    [MemberData(nameof(Checks))]
    public void EachDataQualityCheck_StopsTheFile_WithItsOwnSentence(IeSubmissionProblemKind kind)
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);
        IePayrollSubmission file = scene.File(scene.Week(5));

        IePayrollSubmission spoiled = Spoil(kind, file);

        IReadOnlyList<IeSubmissionProblem> problems = IePayrollSubmissionFile.Problems(spoiled);
        IeSubmissionProblem problem = Assert.Single(problems, p => p.Kind == kind);
        // Pay for income tax above the gross always puts pay for USC above the gross too, or below pay for income tax.
        Assert.Equal(kind == IeSubmissionProblemKind.GrossBelowPayForIncomeTax ? 2 : 1, problems.Count);
        string sentence = IePayrollSubmissionFile.Sentence(problem);
        string shown = string.Format(CultureInfo.InvariantCulture, sentence, [.. problem.Args]);
        Assert.DoesNotContain("{", shown);
        Assert.True(sentence.Count(c => c == '{') <= problem.Args.Count * 2, sentence);
        Assert.Throws<ArgumentException>(() => IePayrollSubmissionFile.Write(spoiled));
    }

    [Fact]
    public void AProblemOnAPayslip_NamesTheEmployee()
    {
        using var scene = new IeSubmissionScene(weeks: 5, monthly: false);

        IeSubmissionProblem problem = Assert.Single(IePayrollSubmissionFile.Problems(Spoil(IeSubmissionProblemKind.UscOnExemptEmployee, scene.File(scene.Week(5)))));

        Assert.Equal(IeSampleCompany.SiobhanId, problem.EmployeeId);
        Assert.Equal(["Siobhán Walsh", 10.21m], problem.Args);
        Assert.Equal("Siobhán Walsh is exempt from USC on their RPN, but this pay charges €10.21 of USC, which Revenue refuses.", Shown(problem));
    }

    private static string Shown(IeSubmissionProblem problem) =>
        string.Format(CultureInfo.InvariantCulture, IePayrollSubmissionFile.Sentence(problem), [.. problem.Args]);

    private static IePayrollSubmission Spoil(IeSubmissionProblemKind kind, IePayrollSubmission file)
    {
        IePayslip siobhan = file.Payslips.Single(p => p.EmployeeId == IeSampleCompany.SiobhanId);
        IePayslip darragh = file.Payslips.Single(p => p.EmployeeId == IeSampleCompany.DarraghId);
        IePayslip tomas = file.Payslips.Single(p => p.EmployeeId == IeSampleCompany.TomasId);
        IePayslip unlinked = siobhan with
        {
            Details = siobhan.Details with { Ppsn = string.Empty, EmploymentId = string.Empty, EmployerReference = "ARGO-4" },
            AddressLines = ["12 Quay Street"],
            DateOfBirth = new DateTime(1995, 6, 14),
            CountryCode = "IRL",
        };

        IePayrollSubmission With(IePayslip changed) => file with { Payslips = [.. file.Payslips.Select(p => p.EmployeeId == changed.EmployeeId ? changed : p)] };

        return kind switch
        {
            IeSubmissionProblemKind.NoEmployerNumber => file with { EmployerRegistrationNumber = string.Empty },
            IeSubmissionProblemKind.EmployerNumber => file with { EmployerRegistrationNumber = "1234567QA" },
            IeSubmissionProblemKind.AgentTain => file with { AgentTain = "1234" },
            IeSubmissionProblemKind.RunReference => file with { PayrollRunReference = "WEEKLY 2027 W05" },
            IeSubmissionProblemKind.Empty => file with { Payslips = [] },
            IeSubmissionProblemKind.PayDate => file with { PayDate = new DateTime(2026, 12, 31) },
            IeSubmissionProblemKind.Ppsn => With(siobhan with { Details = siobhan.Details with { Ppsn = "0000003X" } }),
            IeSubmissionProblemKind.EmploymentId => With(siobhan with { Details = siobhan.Details with { EmploymentId = string.Empty } }),
            IeSubmissionProblemKind.EmployerReference => With(unlinked with { Details = unlinked.Details with { EmployerReference = null } }),
            IeSubmissionProblemKind.DateOfBirth => With(unlinked with { DateOfBirth = null }),
            IeSubmissionProblemKind.Address => With(unlinked with { AddressLines = [] }),
            IeSubmissionProblemKind.Eircode => With(unlinked with { Eircode = "H91" }),
            IeSubmissionProblemKind.CountryCode => With(unlinked with { CountryCode = "IE" }),
            IeSubmissionProblemKind.Name => With(siobhan with { Details = siobhan.Details with { FamilyName = string.Empty } }),
            IeSubmissionProblemKind.NameCharacters => With(siobhan with { Details = siobhan.Details with { FirstName = "Zoë" } }),
            IeSubmissionProblemKind.LineItemId => With(siobhan with { LineItemId = "WEEKLY-2027-W05-4/1" }),
            IeSubmissionProblemKind.LeaveBeforeStart => With(tomas with { Details = tomas.Details with { StartDate = new DateTime(2027, 2, 1) } }),
            IeSubmissionProblemKind.PrsiWeeks => With(siobhan with { PrsiClasses = [new IePrsiClassWeeks("A1", 57)] }),
            IeSubmissionProblemKind.TracingNumber => With(siobhan with { TracingNumbers = ["PB1234567"] }),
            IeSubmissionProblemKind.GrossBelowPayForIncomeTax => With(siobhan with { PayForIncomeTax = 660m, PayForUsc = 660m }),
            IeSubmissionProblemKind.GrossBelowPayForUsc => With(siobhan with { PayForUsc = 660m }),
            IeSubmissionProblemKind.UscPayBelowTaxPay => With(siobhan with { PayForUsc = 640m }),
            IeSubmissionProblemKind.EmergencyWithNoTax => With(siobhan with { Basis = IeTaxBasis.Emergency, IncomeTax = 0m }),
            IeSubmissionProblemKind.UscOnExemptEmployee => With(siobhan with { UscStatus = IeUscStatus.Exempt }),
            IeSubmissionProblemKind.RepeatedLine => file with { Payslips = [.. file.Payslips, siobhan with { LineItemId = "WEEKLY-2027-W05-4-9" }] },
            IeSubmissionProblemKind.Duplicate => With(darragh with { Details = darragh.Details with { Ppsn = "0000003F", EmploymentId = "4" } }),
            IeSubmissionProblemKind.LineItemIdTwice => With(darragh with { LineItemId = siobhan.LineItemId }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}
