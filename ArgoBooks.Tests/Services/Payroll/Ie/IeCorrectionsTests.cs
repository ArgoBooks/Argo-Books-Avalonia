using System.Text.Json;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeSubmissionScene;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Every correction and deletion Corrib Bakehouse can send Revenue for January 2027, in the shapes of Revenue's correction and deletion examples.
public class IeCorrectionsTests
{
    private static IeCorrectionResult Correct(IeSubmissionScene scene, PayRun run, params IePayslipCorrection[] corrections) =>
        IeCorrections.Correct(scene.Data, run, corrections, scene.Next(), AppVersion);

    private static JsonDocument Parse(IePayrollSubmission file)
    {
        Assert.Empty(IePayrollSubmissionFile.Problems(file));
        var json = JsonDocument.Parse(IePayrollSubmissionFile.Write(file));
        Assert.Empty(IeSchemaCheck.Errors(Envelope(), json.RootElement));
        Assert.Empty(IeSchemaCheck.Errors(Definition("PayrollSubmission"), json.RootElement.GetProperty("requestBody"), Rest()));
        return json;
    }

    private static string RightPpsn(string digits) => digits + IeIds.CheckLetter(digits);

    [Fact]
    public void Correct_SendsEachChangedPayslipUnderANewId_WithThePreviousOne()
    {
        using var scene = new IeSubmissionScene();
        PayRun week5 = scene.Week(5);
        scene.Accept(week5);

        IeCorrectionResult result = Correct(scene, week5,
            new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "6", PrsiWeeks = [new IePrsiClassWeeks("A1", 2)] },
            new IePayslipCorrection(IeSampleCompany.TomasId) { LeaveDate = new DateTime(2027, 1, 28) },
            new IePayslipCorrection(IeSampleCompany.DarraghId) { PrsiWeeks = [new IePrsiClassWeeks("AX", 1)] });

        Assert.Null(result.Stop);
        IePayrollSubmission file = result.Submission!;
        Assert.Equal((IeSubmissionKind.Correction, "WEEKLY-2027-W05", "WEEKLY-2027-W05-2"), (file.Kind, file.PayrollRunReference, file.SubmissionId));
        Assert.Equal("Payroll-1234567FA-WEEKLY-2027-W05-2.json", file.FileName);
        Assert.Equal([IeSampleCompany.SiobhanId], file.IdentityChanged);
        Assert.Empty(file.LineItemIdsToDelete);
        using JsonDocument json = Parse(file);
        Assert.Equal(2, json.RootElement.GetProperty("requestBody").GetProperty("payslips").GetArrayLength());
        Assert.False(json.RootElement.GetProperty("requestBody").TryGetProperty("lineItemIDsToDelete", out _));

        JsonElement siobhan = Payslip(json.RootElement, "WEEKLY-2027-W05-6-2");
        Assert.Equal("WEEKLY-2027-W05-4-1", siobhan.GetProperty("previousLineItemID").GetString());
        AssertFields("""{ "employeePpsn": "0000003F", "employmentID": "6" }""", siobhan.GetProperty("employeeID"));
        AssertJson("""[{"prsiClass":"A1","insurableWeeks":2}]""", siobhan.GetProperty("prsiClassDetails"));
        Assert.Equal(48.26m, siobhan.GetProperty("incomeTaxPaid").GetDecimal());
        JsonElement tomas = Payslip(json.RootElement, "WEEKLY-2027-W05-5-2");
        Assert.Equal("WEEKLY-2027-W05-5-1", tomas.GetProperty("previousLineItemID").GetString());
        Assert.Equal("2027-01-28", tomas.GetProperty("leaveDate").GetString());

        using JsonDocument example = IeFileFixtures.Json("ros", "Scenario_11_Correction_Request.json");
        JsonElement revenues = example.RootElement.GetProperty("payslips")[0];
        Assert.Equal(revenues.EnumerateObject().Take(4).Select(p => p.Name), siobhan.EnumerateObject().Take(4).Select(p => p.Name));
    }

    [Fact]
    public void Recording_ACorrection_StampsTheLines_AndUndoes()
    {
        using var scene = new IeSubmissionScene();
        PayRun week5 = scene.Week(5);
        scene.Accept(week5);
        IePayrollSubmission file = Correct(scene, week5, new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "6", PrsiWeeks = [new IePrsiClassWeeks("A1", 2)] }).Submission!;

        IeFilingChange change = IePayrollSubmissionFile.Record(scene.Data, file);

        IePayLine line = Line(week5, IeSampleCompany.SiobhanId);
        Assert.Equal(("WEEKLY-2027-W05-6-2", "WEEKLY-2027-W05-4-1", 2), (line.LineItemId, line.PreviousLineItemId, line.SubmissionCount));
        Assert.Equal("6", line.Reported!.EmploymentId);
        IePrsiWeekLine weeks = Assert.Single(line.Prsi.Weeks);
        Assert.Equal(("A1", 2, 28.28m, 74.10m), (weeks.Subclass, weeks.Weeks, weeks.Employee, weeks.Employer));
        Assert.Equal(IeSubmissionKind.Correction, IeCorrections.Waiting(scene.Data, week5.Id)!.Kind);
        Assert.Equal(IeCorrectionStopKind.CorrectionWaiting, Correct(scene, week5, new IePayslipCorrection(IeSampleCompany.DarraghId) { EmploymentId = "9" }).Stop);
        Assert.Equal(IePayrollSubmissionFile.Original(scene.Data, week5.Id)!.LineItemIds.Single(id => id.EndsWith("-4-1", StringComparison.Ordinal)),
            IeCorrections.Standing(line, IeRpnFiles.AcceptedLineItemIds(scene.Data), []));

        change.Undo();
        Assert.Equal(("WEEKLY-2027-W05-4-1", (string?)null, 1, "4"), (line.LineItemId, line.PreviousLineItemId, line.SubmissionCount, line.Reported!.EmploymentId));
        Assert.Equal(("A1", 1), (line.Prsi.Weeks.Single().Subclass, line.Prsi.Weeks.Single().Weeks));
        Assert.Null(IeCorrections.Waiting(scene.Data, week5.Id));

        change.Redo();
        Assert.Equal("WEEKLY-2027-W05-6-2", line.LineItemId);
    }

    [Fact]
    public void AnAcceptedCorrection_IsWhatTheNextCorrectionReplaces()
    {
        using var scene = new IeSubmissionScene();
        PayRun week5 = scene.Week(5);
        scene.Accept(week5);
        scene.Accept(Correct(scene, week5, new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "6" }).Submission!);

        IePayrollSubmission third = Correct(scene, week5, new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "4" }).Submission!;

        Assert.Equal("WEEKLY-2027-W05-3", third.SubmissionId);
        IePayslip payslip = Assert.Single(third.Payslips);
        Assert.Equal(("WEEKLY-2027-W05-4-3", "WEEKLY-2027-W05-6-2"), (payslip.LineItemId, payslip.PreviousLineItemId));
    }

    [Fact]
    public void Correct_TheStartDateAndDirector_OnTheMonthlyRun()
    {
        using var scene = new IeSubmissionScene();
        scene.Accept(scene.January);

        IePayrollSubmission file = Correct(scene, scene.January,
            new IePayslipCorrection(IeSampleCompany.NiamhId) { StartDate = new DateTime(2027, 1, 12) },
            new IePayslipCorrection(IeSampleCompany.AoifeId) { Director = IeDirector.NonProprietary },
            new IePayslipCorrection(IeSampleCompany.CianId) { Director = IeDirector.NotDirector }).Submission!;
        using JsonDocument json = Parse(file);

        Assert.Equal("MONTHLY-2027-M01-2", file.SubmissionId);
        Assert.Equal(2, file.Payslips.Count);
        JsonElement niamh = Payslip(json.RootElement, "MONTHLY-2027-M01-8-2");
        Assert.Equal(("MONTHLY-2027-M01-8-1", "2027-01-12"), (niamh.GetProperty("previousLineItemID").GetString(), niamh.GetProperty("startDate").GetString()));
        JsonElement aoife = Payslip(json.RootElement, "MONTHLY-2027-M01-1-2");
        Assert.Equal("NON_PROPRIETARY", aoife.GetProperty("director").GetString());
        Assert.Empty(file.IdentityChanged);
    }

    [Fact]
    public void TakingAwayADirectorMarker_SendsThePayslipWithoutOne()
    {
        using var scene = new IeSubmissionScene();
        scene.Accept(scene.January);

        IePayrollSubmission file = Correct(scene, scene.January, new IePayslipCorrection(IeSampleCompany.AoifeId) { Director = IeDirector.NotDirector }).Submission!;
        using JsonDocument json = Parse(file);

        Assert.False(Payslip(json.RootElement, "MONTHLY-2027-M01-1-2").TryGetProperty("director", out _));
    }

    [Fact]
    public void Correct_IsStopped_UntilTheRunIsApprovedAndSent_AndWhenNothingChanged()
    {
        using var scene = new IeSubmissionScene();
        PayRun week5 = scene.Week(5);
        PayRun draft = scene.Service.CreateSecondRun(scene.Data, PayFrequency.Weekly, IeSampleCompany.January29, [IeSampleCompany.SiobhanId])!;
        var change = new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "6" };

        Assert.Equal(IeCorrectionStopKind.NotApproved, Correct(scene, draft, change).Stop);
        Assert.Equal(IeCorrectionStopKind.NotSent, Correct(scene, week5, change).Stop);
        scene.Record(scene.File(week5));
        Assert.Equal(IeCorrectionStopKind.NotSent, Correct(scene, week5, change).Stop);

        IeSubmissionResponseImporter.MarkSent(scene.Data, IePayrollSubmissionFile.Original(scene.Data, week5.Id)!, scene.Next());
        Assert.Equal(IeCorrectionStopKind.NothingToCorrect, Correct(scene, week5, new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "4", PrsiWeeks = [new IePrsiClassWeeks("A1", 1)] }).Stop);
        Assert.Equal(IeCorrectionStopKind.NothingToCorrect, Correct(scene, week5).Stop);
        Assert.NotNull(Correct(scene, week5, change).Submission);
    }

    [Fact]
    public void ARefusedPayslip_GoesAgainUnderANewId_WithNoPreviousOne()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        PayRun week5 = scene.Week(5);
        IePayrollSubmission original = scene.File(week5);
        scene.Answer(original, IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-refused.json"));

        IePayrollSubmission file = Correct(scene, week5).Submission!;
        using JsonDocument json = Parse(file);

        IePayslip darragh = Assert.Single(file.Payslips);
        Assert.Equal(("WEEKLY-2027-W05-7-2", (string?)null), (darragh.LineItemId, darragh.PreviousLineItemId));
        Assert.False(Payslip(json.RootElement, "WEEKLY-2027-W05-7-2").TryGetProperty("previousLineItemID", out _));
        Assert.Empty(file.LineItemIdsToDelete);

        IePayrollSubmission withChange = Correct(scene, week5, new IePayslipCorrection(IeSampleCompany.TomasId) { LeaveDate = new DateTime(2027, 1, 28) }).Submission!;
        Assert.Equal(["WEEKLY-2027-W05-5-2", "WEEKLY-2027-W05-7-2"], withChange.Payslips.Select(p => p.LineItemId).Order(StringComparer.Ordinal));
        Assert.Equal("WEEKLY-2027-W05-5-1", withChange.Payslips.Single(p => p.EmployeeId == IeSampleCompany.TomasId).PreviousLineItemId);
    }

    [Fact]
    public void AnAcceptedResend_LeavesNothingRefused()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        PayRun week5 = scene.Week(5);
        scene.Answer(scene.File(week5), IeFileFixtures.Text("corrib", "Payroll-response-WEEKLY-2027-W05-1-refused.json"));

        scene.Accept(Correct(scene, week5).Submission!);

        Assert.Equal(IeCorrectionStopKind.NothingToCorrect, Correct(scene, week5).Stop);
        Assert.Contains("WEEKLY-2027-W05-7-2", IeRpnFiles.AcceptedLineItemIds(scene.Data));
    }

    [Fact]
    public void VoidingASentRun_DeletesItsPayslips_InTheShapeOfRevenuesDeletionExample()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        PayRun week4 = scene.Week(4);
        scene.Accept(week4);
        PayRun reversal = scene.Service.Void(scene.Data, week4)!;

        IePayrollSubmission file = IeCorrections.ForVoid(scene.Data, reversal, scene.Next(), AppVersion)!;
        using JsonDocument json = Parse(file);

        Assert.Equal((IeSubmissionKind.Deletion, "WEEKLY-2027-W04-2", week4.Id), (file.Kind, file.SubmissionId, file.RunId));
        Assert.Empty(file.Payslips);
        Assert.Equal(["WEEKLY-2027-W04-4-1", "WEEKLY-2027-W04-5-1", "WEEKLY-2027-W04-7-1"], file.LineItemIdsToDelete.Order(StringComparer.Ordinal));
        using JsonDocument example = IeFileFixtures.Json("ros", "9.2_DeletionOFIncorrectPayslipFromSubmission.json");
        JsonElement body = json.RootElement.GetProperty("requestBody");
        Assert.Equal(example.RootElement.EnumerateObject().Select(p => p.Name), body.EnumerateObject().Select(p => p.Name));
        Assert.Equal(example.RootElement.GetProperty("lineItemIDsToDelete")[0].EnumerateObject().Select(p => p.Name), body.GetProperty("lineItemIDsToDelete")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal("Revenue asks you to amend rather than delete. Void only if the money never went out.", IeCorrections.DeleteSentence);

        scene.Accept(file);
        Assert.Null(IeCorrections.ForVoid(scene.Data, week4, scene.Next(), AppVersion));
        Assert.Equal(file.LineItemIdsToDelete.Order(StringComparer.Ordinal), IeCorrections.SentDeletions(scene.Data, week4.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void VoidingARunNeverSent_WithdrawsItsFile_AndHasNothingToDelete()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        PayRun week5 = scene.Week(5);
        scene.Record(scene.File(week5));
        scene.Service.Void(scene.Data, week5);

        Assert.Null(IeCorrections.ForVoid(scene.Data, week5, scene.Next(), AppVersion));
        IeFilingChange change = IeCorrections.WithdrawUnsent(scene.Data, week5)!;

        Assert.Equal(IeSubmissionStatus.Deleted, IePayrollSubmissionFile.Original(scene.Data, week5.Id)!.Status);
        Assert.Null(IeCorrections.WithdrawUnsent(scene.Data, week5));
        change.Undo();
        Assert.Equal(IeSubmissionStatus.FileReady, IePayrollSubmissionFile.Original(scene.Data, week5.Id)!.Status);
        Assert.Null(IeCorrections.WithdrawUnsent(scene.Data, scene.Week(4)));
    }

    [Fact]
    public void VoidingWithACorrectionWaiting_DeletesWhatRevenueHolds_AndWithdrawsTheCorrection()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        PayRun week5 = scene.Week(5);
        scene.Accept(week5);
        scene.Record(Correct(scene, week5, new IePayslipCorrection(IeSampleCompany.SiobhanId) { EmploymentId = "6" }).Submission!);
        PayRun reversal = scene.Service.Void(scene.Data, week5)!;

        IePayrollSubmission file = IeCorrections.ForVoid(scene.Data, reversal, scene.Next(), AppVersion)!;
        scene.Record(file);
        IeCorrections.WithdrawUnsent(scene.Data, reversal);

        Assert.Equal("WEEKLY-2027-W05-3", file.SubmissionId);
        Assert.Equal(IeSubmissionStatus.FileReady, IePayrollSubmissionFile.SubmissionsFor(scene.Data, week5.Id).Single(s => s.SubmissionId == "WEEKLY-2027-W05-3").Status);
        Assert.Contains("WEEKLY-2027-W05-4-1", file.LineItemIdsToDelete);
        Assert.DoesNotContain("WEEKLY-2027-W05-6-2", file.LineItemIdsToDelete);
        Assert.Equal(IeSubmissionStatus.Deleted, IePayrollSubmissionFile.SubmissionsFor(scene.Data, week5.Id).Single(s => s.SubmissionId == "WEEKLY-2027-W05-2").Status);
    }

    [Fact]
    public void AWrongPpsn_DeletesTheYearsPayslipsAndSendsThemAgain_WithTheMessageForRevenue()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        foreach (PayRun run in scene.Weeks)
            scene.Accept(run);
        string right = RightPpsn("0000005");
        IeSampleCompany.Employee(scene.Data, IeSampleCompany.SiobhanId).Ie!.Ppsn = right;

        IeEmployeeCorrection correction = IeCorrections.ForEmployee(scene.Data, IeSampleCompany.SiobhanId, 2027, scene.Next(), AppVersion);

        Assert.True(correction.IsWrongPpsn);
        Assert.Equal(("0000003F", right), (correction.OldPpsn, correction.NewPpsn));
        Assert.Equal((new DateTime(2027, 1, 1), new DateTime(2027, 1, 29)), (correction.From, correction.To));
        Assert.Equal(5, correction.Files.Count);
        for (var week = 1; week <= 5; week++)
        {
            IePayrollSubmission file = correction.Files[week - 1];
            string reference = $"WEEKLY-2027-W0{week}";
            Assert.Equal(reference + "-2", file.SubmissionId);
            Assert.Equal([reference + "-4-1"], file.LineItemIdsToDelete);
            IePayslip payslip = Assert.Single(file.Payslips);
            Assert.Equal((reference + "-4-2", (string?)null, right), (payslip.LineItemId, payslip.PreviousLineItemId, payslip.Details.Ppsn));
            Assert.Equal([IeSampleCompany.SiobhanId], file.IdentityChanged);
            using JsonDocument json = Parse(file);
            Assert.Equal(2, json.RootElement.GetProperty("requestBody").EnumerateObject().Count());
        }
        Assert.Equal(
            $"Employer registration number 1234567FA. We reported payslips for Siobhán Walsh, Employment ID 4, under PPSN 0000003F in error. Their correct PPSN is {right}. We have deleted the payslips with pay dates from 01/01/2027 to 29/01/2027 under PPSN 0000003F and sent them again under PPSN {right}. Please update their record.",
            correction.MyEnquiries);
    }

    [Fact]
    public void APpsnGivenLater_AmendsTheEarlierPayslips_KeepingTheEmployerReferenceAndName()
    {
        using var scene = new IeSubmissionScene();
        IeEmployee niamh = IeSampleCompany.Employee(scene.Data, IeSampleCompany.NiamhId).Ie!;
        niamh.Ppsn = string.Empty;
        niamh.EmployerReference = "ARGO-8";
        niamh.AddressLines = ["12 Quay Street"];
        niamh.DateOfBirth = new DateTime(1998, 4, 20);
        scene.Accept(scene.January);
        niamh.Ppsn = "0000009R";
        niamh.FirstName = "Niamh Áine";

        IeEmployeeCorrection correction = IeCorrections.ForEmployee(scene.Data, IeSampleCompany.NiamhId, 2027, scene.Next(), AppVersion);

        Assert.False(correction.IsWrongPpsn);
        Assert.Null(correction.MyEnquiries);
        IePayrollSubmission file = Assert.Single(correction.Files);
        using JsonDocument json = Parse(file);
        Assert.Empty(file.LineItemIdsToDelete);
        JsonElement payslip = Payslip(json.RootElement, "MONTHLY-2027-M01-8-2");
        Assert.Equal("MONTHLY-2027-M01-ARGO-8-1", payslip.GetProperty("previousLineItemID").GetString());
        AssertFields("""{ "employeePpsn": "0000009R", "employmentID": "8" }""", payslip.GetProperty("employeeID"));
        Assert.Equal("ARGO-8", payslip.GetProperty("employerReference").GetString());
        AssertFields("""{ "firstName": "Niamh", "familyName": "Kelly" }""", payslip.GetProperty("name"));
        Assert.Equal([IeSampleCompany.NiamhId], file.IdentityChanged);
    }

    [Fact]
    public void AnEmployeeCorrection_SkipsARunWithACorrectionWaiting_AndSendsNothingWhenTheDetailsMatch()
    {
        using var scene = new IeSubmissionScene(monthly: false);
        foreach (PayRun run in scene.Weeks)
            scene.Accept(run);
        scene.Record(Correct(scene, scene.Week(5), new IePayslipCorrection(IeSampleCompany.SiobhanId) { Director = IeDirector.NonProprietary }).Submission!);

        IeEmployeeCorrection same = IeCorrections.ForEmployee(scene.Data, IeSampleCompany.SiobhanId, 2027, scene.Next(), AppVersion);
        IeSampleCompany.Employee(scene.Data, IeSampleCompany.SiobhanId).Ie!.Ppsn = RightPpsn("0000005");
        IeEmployeeCorrection moved = IeCorrections.ForEmployee(scene.Data, IeSampleCompany.SiobhanId, 2027, scene.Next(), AppVersion);

        Assert.Empty(same.Files);
        Assert.Equal([scene.Week(5).Id], same.WaitingRunIds);
        Assert.Equal(4, moved.Files.Count);
        Assert.Equal([scene.Week(5).Id], moved.WaitingRunIds);
        Assert.Equal(new DateTime(2027, 1, 22), moved.To);
    }
}
