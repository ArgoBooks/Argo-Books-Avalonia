using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeSubmissionScene;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// Corrib Bakehouse's January 2027 Enhanced Reporting: Siobhán's remote working days and Darragh's unvouched travel in week 5, and Aoife's voucher.
public class IeEnhancedReportingFileTests
{
    private static readonly DateTime Voucher = new(2027, 1, 15);

    /// <summary>Weeks 1 to 4 and January as design 3 has them, and week 5 with the Enhanced Reporting items added.</summary>
    private static (IeSubmissionScene Scene, PayRun Week5) Company(decimal remotePaid = 0m, IeTravelCategory? travel = IeTravelCategory.TravelUnvouched)
    {
        var scene = new IeSubmissionScene(weeks: 4);
        PayRun week5 = IeSampleCompany.Weekly(scene.Service, scene.Data, IeSampleCompany.January29);
        Line(week5, IeSampleCompany.SiobhanId).OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.RemoteWorkingDays, Description = "Working from home", Days = 3m, Amount = remotePaid });
        Line(week5, IeSampleCompany.DarraghId).OtherPay.Add(new IeOtherPayItem { Kind = IeOtherPayKind.TravelAndSubsistence, Description = "Deliveries to Oranmore", Days = 2m, Amount = 45m, Category = travel });
        scene.Service.Recalculate(scene.Data, week5);
        IeSampleCompany.Approve(scene.Service, scene.Data, week5);
        IeSampleCompany.Employee(scene.Data, IeSampleCompany.AoifeId).Ie!.SmallBenefits.Add(new IeSmallBenefit { Date = Voucher, Description = "One4All voucher", Amount = 500m });
        return (scene, week5);
    }

    private static IeErrSubmission For(IeSubmissionScene scene, DateTime day) => IeEnhancedReportingFile.For(scene.Data, day, scene.Rates, scene.Next(), AppVersion)!;

    private static JsonDocument Parse(IeErrSubmission file)
    {
        Assert.Empty(IeEnhancedReportingFile.Problems(file));
        var json = JsonDocument.Parse(IeEnhancedReportingFile.Write(file));
        Assert.Empty(IeSchemaCheck.Errors(Definition("EnhancedReportingSubmission"), json.RootElement.GetProperty("requestBody"), Rest()));
        foreach (JsonElement item in Items(json.RootElement))
            AssertInRevenueOrder(Definition("ExpenseBenefit"), item);
        return json;
    }

    private static IEnumerable<JsonElement> Items(JsonElement root) =>
        root.GetProperty("requestBody").TryGetProperty("expensesBenefits", out JsonElement items) ? items.EnumerateArray() : [];

    private static JsonElement Item(JsonElement root, string lineItemId) => Items(root).Single(i => i.GetProperty("lineItemID").GetString() == lineItemId);

    private static void Send(IeSubmissionScene scene, IeErrSubmission file)
    {
        IeEnhancedReportingFile.Record(scene.Data, file);
        IeEnhancedReportingFile.MarkSent(scene.Data, file.SubmissionId, scene.Next());
    }

    [Fact]
    public void January_IsOneFileOfTheMonthsItems_InTheEnvelopeOfRevenuesUploadExample()
    {
        (IeSubmissionScene scene, _) = Company();
        using (scene)
        {
            IeErrSubmission file = For(scene, new DateTime(2027, 1, 1));
            using JsonDocument json = Parse(file);

            Assert.Equal(("ERR-2027-01", 1, "ERR-2027-01-1"), (file.RunReference, file.FileNumber, file.SubmissionId));
            Assert.Equal("EnhancedReporting-1234567FA-ERR-2027-01-1.json", file.FileName);
            Assert.Equal((new DateTime(2027, 1, 1), (DateTime?)null), (file.Month, file.PaymentDate));
            Assert.False(file.IsCorrection);
            Assert.Equal(554.60m, file.Total);
            using JsonDocument example = IeFileFixtures.Json("ros", "ErrSubmission.json");
            Assert.Equal(example.RootElement.EnumerateObject().Select(p => p.Name), json.RootElement.EnumerateObject().Select(p => p.Name));
            JsonElement root = json.RootElement;
            Assert.Equal(("EnhancedReportingSubmission", "1234567FA", 2027), (root.GetProperty("requestType").GetString(), root.GetProperty("employerRegistrationNumber").GetString(), root.GetProperty("taxYear").GetInt32()));
            Assert.Equal(("Argo Books", "2.0.28", "ERR-2027-01", "ERR-2027-01-1"),
                (root.GetProperty("softwareUsed").GetString(), root.GetProperty("softwareVersion").GetString(), root.GetProperty("enhancedReportingRunReference").GetString(), root.GetProperty("submissionID").GetString()));
            Assert.Equal(["expensesBenefits"], root.GetProperty("requestBody").EnumerateObject().Select(p => p.Name));

            Assert.Equal(["ERR-2027-01-1-1-1", "ERR-2027-01-4-1-1", "ERR-2027-01-7-1-1"], Items(root).Select(i => i.GetProperty("lineItemID").GetString()));
            AssertFields("""
                {
                  "lineItemID": "ERR-2027-01-1-1-1",
                  "employeeID": { "employeePpsn": "0000001B", "employmentID": "1" },
                  "name": { "firstName": "Aoife", "familyName": "Brennan" },
                  "category": "SMALL_BENEFITS_EXEMPTION", "paymentDate": "2027-01-15", "amount": 500.00
                }
                """, Item(root, "ERR-2027-01-1-1-1"));
            AssertFields("""
                {
                  "lineItemID": "ERR-2027-01-4-1-1",
                  "employeeID": { "employeePpsn": "0000003F", "employmentID": "4" },
                  "name": { "firstName": "Siobhán", "familyName": "Walsh" },
                  "category": "REMOTE_WORKING_DAILY_ALLOWANCE", "paymentDate": "2027-01-29", "numberOfDays": 3, "amount": 9.60
                }
                """, Item(root, "ERR-2027-01-4-1-1"));
            AssertFields("""
                {
                  "lineItemID": "ERR-2027-01-7-1-1",
                  "employeeID": { "employeePpsn": "0000004H", "employmentID": "7" },
                  "name": { "firstName": "Darragh", "familyName": "O'Connor" },
                  "category": "TRAVEL_AND_SUBSISTENCE", "subCategory": "TRAVEL_UNVOUCHED", "paymentDate": "2027-01-29", "numberOfDays": 2, "amount": 45.00
                }
                """, Item(root, "ERR-2027-01-7-1-1"));
            using JsonDocument many = IeFileFixtures.Json("ros", "ErrSubmissionMultipleEmployeesMultipleExpenses.json");
            HashSet<string> revenues = [.. Items(many.RootElement).SelectMany(i => i.EnumerateObject().Select(p => p.Name))];
            Assert.All(Items(root).SelectMany(i => i.EnumerateObject()), p => Assert.Contains(p.Name, revenues));
        }
    }

    [Fact]
    public void RemoteWorkingPaidOverTheDailyAmount_ReportsOnlyTheTaxFreePart()
    {
        (IeSubmissionScene scene, PayRun week5) = Company(remotePaid: 15m);
        using (scene)
        {
            IeErrLine siobhan = For(scene, new DateTime(2027, 1, 29)).Items.Single(i => i.EmployeeId == IeSampleCompany.SiobhanId);

            Assert.Equal((IeEnhancedReportingFile.RemoteWorking, 3, 9.60m), (siobhan.Category, siobhan.Days, siobhan.Amount));
            Assert.Equal(5.40m, Line(week5, IeSampleCompany.SiobhanId).Items.Where(i => i.Kind == IePayItemKind.OtherPay).Sum(i => i.Amount));
        }
    }

    [Fact]
    public void CashAndBenefitsPastTheFifth_AreNotReported()
    {
        (IeSubmissionScene scene, _) = Company();
        using (scene)
        {
            List<IeSmallBenefit> benefits = IeSampleCompany.Employee(scene.Data, IeSampleCompany.AoifeId).Ie!.SmallBenefits;
            benefits.Add(new IeSmallBenefit { Date = Voucher, Description = "Cash bonus", Amount = 100m, IsCash = true });
            benefits.Add(new IeSmallBenefit { Date = new DateTime(2027, 1, 20), Description = "Hamper", Amount = 1_100m });

            IeErrSubmission file = For(scene, Voucher);

            Assert.Equal([500m], file.Items.Where(i => i.Category == IeEnhancedReportingFile.SmallBenefits).Select(i => i.Amount));
        }
    }

    [Fact]
    public void Record_LogsTheFileWithItsItems_MarkSent_AndBothUndo()
    {
        (IeSubmissionScene scene, _) = Company();
        using (scene)
        {
            IeErrSubmission file = For(scene, Voucher);

            IeFilingChange recorded = IeEnhancedReportingFile.Record(scene.Data, file);
            IeErrFile logged = recorded.ErrFile!;

            Assert.Equal(("ERR-2027-01-1", "EnhancedReporting-1234567FA-ERR-2027-01-1.json", new DateTime(2027, 1, 1)), (logged.SubmissionId, logged.FileName, logged.Month!.Value));
            Assert.Null(logged.SentAt);
            Assert.Equal(3, logged.Items.Count);
            IeErrItem darragh = logged.Items.Single(i => i.EmployeeId == IeSampleCompany.DarraghId);
            Assert.Equal(("ERR-2027-01-7-1-1", "0000004H", "7", "TRAVEL_AND_SUBSISTENCE", "TRAVEL_UNVOUCHED", 2, 45m),
                (darragh.LineItemId, darragh.Ppsn, darragh.EmploymentId, darragh.Category, darragh.SubCategory, darragh.Days, darragh.Amount));
            Assert.NotNull(For(scene, Voucher));

            IeFilingChange sent = IeEnhancedReportingFile.MarkSent(scene.Data, file.SubmissionId, new DateTime(2027, 2, 3, 10, 0, 0));
            Assert.Equal(new DateTime(2027, 2, 3, 10, 0, 0), sent.ErrFile!.SentAt);
            Assert.Null(IeEnhancedReportingFile.For(scene.Data, Voucher, scene.Rates, scene.Next(), AppVersion));

            sent.Undo();
            Assert.Null(Assert.Single(IeEnhancedReportingFile.FilesFor(scene.Data, "ERR-2027-01")).SentAt);
            recorded.Undo();
            Assert.Empty(IeEnhancedReportingFile.FilesFor(scene.Data, "ERR-2027-01"));
            Assert.Throws<ArgumentException>(() => IeEnhancedReportingFile.MarkSent(scene.Data, file.SubmissionId, Morning));
        }
    }

    [Fact]
    public void AFileNotYetSent_IsReplacedByTheNextOne()
    {
        (IeSubmissionScene scene, _) = Company();
        using (scene)
        {
            IeEnhancedReportingFile.Record(scene.Data, For(scene, Voucher));
            IeSampleCompany.Employee(scene.Data, IeSampleCompany.AoifeId).Ie!.SmallBenefits[0].Amount = 450m;

            IeErrSubmission again = For(scene, Voucher);
            IeEnhancedReportingFile.Record(scene.Data, again);

            Assert.Equal("ERR-2027-01-1", again.SubmissionId);
            Assert.Equal(450m, Assert.Single(IeEnhancedReportingFile.FilesFor(scene.Data, "ERR-2027-01")).Items.Single(i => i.Category == IeEnhancedReportingFile.SmallBenefits).Amount);
        }
    }

    [Fact]
    public void AChangeAfterSending_AmendsWithThePreviousId_AndARemovedItemIsDeleted()
    {
        (IeSubmissionScene scene, PayRun week5) = Company();
        using (scene)
        {
            Send(scene, For(scene, Voucher));
            List<IeSmallBenefit> benefits = IeSampleCompany.Employee(scene.Data, IeSampleCompany.AoifeId).Ie!.SmallBenefits;
            benefits[0].Amount = 450m;
            IeSampleCompany.Employee(scene.Data, IeSampleCompany.CianId).Ie!.SmallBenefits.Add(new IeSmallBenefit { Date = new DateTime(2027, 1, 20), Description = "Hamper", Amount = 120m });
            scene.Service.Void(scene.Data, week5);

            IeErrSubmission file = For(scene, Voucher);
            using JsonDocument json = Parse(file);

            Assert.Equal(("ERR-2027-01-2", 2), (file.SubmissionId, file.FileNumber));
            Assert.True(file.IsCorrection);
            Assert.Equal(["ERR-2027-01-4-1-1", "ERR-2027-01-7-1-1"], file.LineItemIdsToDelete.Order(StringComparer.Ordinal));
            Assert.Equal(["ERR-2027-01-1-1-2", "ERR-2027-01-2-1-2"], file.Items.Select(i => i.LineItemId));
            AssertFields("""
                {
                  "lineItemID": "ERR-2027-01-1-1-2", "previousLineItemID": "ERR-2027-01-1-1-1",
                  "employeeID": { "employeePpsn": "0000001B", "employmentID": "1" },
                  "name": { "firstName": "Aoife", "familyName": "Brennan" },
                  "category": "SMALL_BENEFITS_EXEMPTION", "paymentDate": "2027-01-15", "amount": 450.00
                }
                """, Item(json.RootElement, "ERR-2027-01-1-1-2"));
            Assert.False(Item(json.RootElement, "ERR-2027-01-2-1-2").TryGetProperty("previousLineItemID", out _));
            Assert.Equal(["expensesBenefits", "lineItemIDsToDelete"], json.RootElement.GetProperty("requestBody").EnumerateObject().Select(p => p.Name));
            AssertJson("""[{"lineItem":"ERR-2027-01-4-1-1"},{"lineItem":"ERR-2027-01-7-1-1"}]""", json.RootElement.GetProperty("requestBody").GetProperty("lineItemIDsToDelete"));

            Send(scene, file);
            Assert.Null(IeEnhancedReportingFile.For(scene.Data, Voucher, scene.Rates, scene.Next(), AppVersion));
            benefits.Clear();
            IeErrSubmission third = For(scene, Voucher);
            Assert.Empty(third.Items);
            Assert.Equal(["ERR-2027-01-1-1-2"], third.LineItemIdsToDelete);
            using JsonDocument deletes = Parse(third);
            Assert.Equal(["lineItemIDsToDelete"], deletes.RootElement.GetProperty("requestBody").EnumerateObject().Select(p => p.Name));
        }
    }

    [Fact]
    public void OnEachPaymentDate_TheFileHoldsThatDaysItems_AndIsDueThatDay()
    {
        (IeSubmissionScene scene, _) = Company();
        using (scene)
        {
            scene.Data.Settings.Company.IePayroll!.ErrTiming = IeErrTiming.EachPaymentDate;

            IeErrSubmission week5 = For(scene, IeSampleCompany.January29);
            IeErrSubmission voucher = For(scene, Voucher);

            Assert.Equal(("ERR-2027-01-29", "ERR-2027-01-29-1", (DateTime?)null, IeSampleCompany.January29), (week5.RunReference, week5.SubmissionId, week5.Month, week5.PaymentDate!.Value));
            Assert.Equal(["ERR-2027-01-29-4-1-1", "ERR-2027-01-29-7-1-1"], week5.Items.Select(i => i.LineItemId));
            Assert.Equal("ERR-2027-01-15-1-1-1", Assert.Single(voucher.Items).LineItemId);
            Assert.Null(IeEnhancedReportingFile.For(scene.Data, new DateTime(2027, 1, 22), scene.Rates, scene.Next(), AppVersion));
            Assert.Equal(IeSampleCompany.January29, IeEnhancedReportingFile.DueBy(null, IeSampleCompany.January29, scene.Rates.Deadlines));

            IReadOnlyList<IeErrPeriod> periods = IeEnhancedReportingFile.Periods(scene.Data, 2027, scene.Rates, scene.Next());
            Assert.Equal(["ERR-2027-01-15", "ERR-2027-01-29"], periods.Select(p => p.RunReference));
            Assert.Equal([Voucher, IeSampleCompany.January29], periods.Select(p => p.DueBy));
        }
    }

    [Fact]
    public void Periods_ListTheMonth_DueThe14th_WithWhetherAnythingIsLeftToSend()
    {
        (IeSubmissionScene scene, _) = Company();
        using (scene)
        {
            IeErrPeriod before = Assert.Single(IeEnhancedReportingFile.Periods(scene.Data, 2027, scene.Rates, scene.Next()));
            Assert.Equal(("ERR-2027-01", new DateTime(2027, 2, 14), true, (IeErrFile?)null), (before.RunReference, before.DueBy, before.HasChanges, before.LastFile));
            Assert.Equal("Enhanced reporting, January 2027", string.Format(CultureInfo.InvariantCulture, IeEnhancedReportingFile.LabelSentence, before.Month!.Value.ToString("MMMM yyyy", CultureInfo.InvariantCulture)));

            Send(scene, For(scene, Voucher));

            IeErrPeriod after = Assert.Single(IeEnhancedReportingFile.Periods(scene.Data, 2027, scene.Rates, scene.Next()));
            Assert.False(after.HasChanges);
            Assert.Equal("ERR-2027-01-1", after.LastFile!.SubmissionId);
            Assert.Empty(IeEnhancedReportingFile.Periods(scene.Data, 2026, scene.Rates, scene.Next()));
        }
    }

    [Fact]
    public void SomeoneWithoutAPpsn_GoesWithTheirEmployerReferenceAddressAndDateOfBirth()
    {
        (IeSubmissionScene scene, _) = Company();
        using (scene)
        {
            IeEmployee darragh = IeSampleCompany.Employee(scene.Data, IeSampleCompany.DarraghId).Ie!;
            darragh.Ppsn = string.Empty;
            darragh.EmployerReference = "ARGO-7";
            darragh.AddressLines = ["4 Shop Street"];
            darragh.County = "Galway";

            IeErrSubmission file = For(scene, Voucher);
            using JsonDocument json = Parse(file);

            JsonElement item = Item(json.RootElement, "ERR-2027-01-ARGO-7-1-1");
            Assert.False(item.TryGetProperty("employeeID", out _));
            Assert.Equal("ARGO-7", item.GetProperty("employerReference").GetString());
            AssertFields("""{ "addressLines": [ { "addressLine": "4 Shop Street" } ], "county": "Galway", "countryCode": "IRL" }""", item.GetProperty("address"));
            Assert.Equal("2006-03-02", item.GetProperty("dateOfBirth").GetString());
        }
    }

    [Theory]
    [InlineData(IeErrProblemKind.NoSubCategory)]
    [InlineData(IeErrProblemKind.Empty)]
    [InlineData(IeErrProblemKind.NoEmployerNumber)]
    [InlineData(IeErrProblemKind.EmployerNumber)]
    [InlineData(IeErrProblemKind.AgentTain)]
    [InlineData(IeErrProblemKind.RunReference)]
    [InlineData(IeErrProblemKind.Ppsn)]
    [InlineData(IeErrProblemKind.EmploymentId)]
    [InlineData(IeErrProblemKind.EmployerReference)]
    [InlineData(IeErrProblemKind.DateOfBirth)]
    [InlineData(IeErrProblemKind.Address)]
    [InlineData(IeErrProblemKind.Name)]
    [InlineData(IeErrProblemKind.NameCharacters)]
    [InlineData(IeErrProblemKind.LineItemId)]
    public void EachCheck_StopsTheFile_WithItsOwnSentence(IeErrProblemKind kind)
    {
        (IeSubmissionScene scene, _) = Company(travel: kind == IeErrProblemKind.NoSubCategory ? null : IeTravelCategory.TravelUnvouched);
        using (scene)
        {
            IeErrSubmission file = For(scene, Voucher);
            IeErrLine darragh = file.Items.Single(i => i.EmployeeId == IeSampleCompany.DarraghId);
            IeErrLine unlinked = darragh with { Ppsn = string.Empty, EmploymentId = string.Empty, EmployerReference = "ARGO-7", AddressLines = ["4 Shop Street"], DateOfBirth = new DateTime(2006, 3, 2) };
            IeErrSubmission With(IeErrLine changed) => file with { Items = [.. file.Items.Select(i => i.EmployeeId == changed.EmployeeId ? changed : i)] };

            IeErrSubmission spoiled = kind switch
            {
                IeErrProblemKind.NoSubCategory => file,
                IeErrProblemKind.Empty => file with { Items = [] },
                IeErrProblemKind.NoEmployerNumber => file with { EmployerRegistrationNumber = string.Empty },
                IeErrProblemKind.EmployerNumber => file with { EmployerRegistrationNumber = "1234567QA" },
                IeErrProblemKind.AgentTain => file with { AgentTain = "ABCDE" },
                IeErrProblemKind.RunReference => file with { RunReference = "ERR 2027 01" },
                IeErrProblemKind.Ppsn => With(darragh with { Ppsn = "0000004X" }),
                IeErrProblemKind.EmploymentId => With(darragh with { EmploymentId = string.Empty }),
                IeErrProblemKind.EmployerReference => With(unlinked with { EmployerReference = null }),
                IeErrProblemKind.DateOfBirth => With(unlinked with { DateOfBirth = null }),
                IeErrProblemKind.Address => With(unlinked with { AddressLines = [] }),
                IeErrProblemKind.Name => With(darragh with { FirstName = string.Empty }),
                IeErrProblemKind.NameCharacters => With(darragh with { FamilyName = "Ó Conchúir`" }),
                IeErrProblemKind.LineItemId => With(darragh with { LineItemId = "ERR-2027-01-7-1-1." }),
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };

            IeErrProblem problem = Assert.Single(IeEnhancedReportingFile.Problems(spoiled));
            Assert.Equal(kind, problem.Kind);
            string shown = string.Format(CultureInfo.InvariantCulture, IeEnhancedReportingFile.Sentence(problem), [.. problem.Args]);
            Assert.DoesNotContain("{", shown);
            Assert.Throws<ArgumentException>(() => IeEnhancedReportingFile.Write(spoiled));
            if (kind == IeErrProblemKind.NoSubCategory)
                Assert.Equal(["Darragh O'Connor", IeSampleCompany.January29], problem.Args);
        }
    }

    [Fact]
    public void EverySubCategory_HasRevenuesName()
    {
        Assert.Equal(
            ["TRAVEL_VOUCHED", "TRAVEL_UNVOUCHED", "SUBSISTENCE_VOUCHED", "SUBSISTENCE_UNVOUCHED", "SITE_BASED_EMPLOYEES", "EMERGENCY_TRAVEL", "EATING_ON_SITE", "ADVANCE_PAYMENT"],
            Enum.GetValues<IeTravelCategory>().Select(IeEnhancedReportingFile.SubCategoryName));
        List<string> revenues = [.. Definition("ExpenseBenefit").GetProperty("properties").GetProperty("subCategory").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!)];
        Assert.All(Enum.GetValues<IeTravelCategory>(), c => Assert.Contains(IeEnhancedReportingFile.SubCategoryName(c), revenues));
        List<string> categories = [.. Definition("ExpenseBenefit").GetProperty("properties").GetProperty("category").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!)];
        Assert.Equal([IeEnhancedReportingFile.TravelAndSubsistence, IeEnhancedReportingFile.RemoteWorking, IeEnhancedReportingFile.SmallBenefits], categories);
    }
}
