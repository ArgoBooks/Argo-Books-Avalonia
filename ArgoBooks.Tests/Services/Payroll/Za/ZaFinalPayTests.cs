using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Ayesha's final pay: she resigns with her last day on 29 January 2027 and 6.5 days of leave unused.</summary>
public class ZaFinalPayTests
{
    private static readonly DateTime LastDay = ZaSampleYear.AyeshasLastDay;

    // The day before she leaves, with the whole sample year through December recorded.
    private readonly CompanyData _data = ZaSampleYear.Build(LastDay.AddDays(-1));

    private Employee Ayesha => ZaSampleYear.Find(_data, "Ayesha");

    private static ZaPayrollRateTable Edition => ZaSampleYear.EditionFor(LastDay)!;

    private ZaFinalPayDraft Draft() =>
        ZaFinalPay.Draft(_data, Ayesha, LastDay, ZaSampleYear.ResignedStatus, LastDay, null, false, ZaSampleYear.AyeshasUnusedLeave);

    private static decimal Statutory(PayRunLine line, string code) => line.Za!.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);

    [Fact]
    public void TheFinalPayCoversJanuaryOnOneLine()
    {
        ZaFinalPayDraft draft = Draft();

        Assert.Equal((new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), LastDay), (draft.Run.PeriodStart, draft.Run.PeriodEnd, draft.Run.PayDate));
        Assert.Equal(PayRunStatus.Draft, draft.Run.Status);
        Assert.Equal(Ayesha.Id, Assert.Single(draft.Run.Lines).EmployeeId);
        Assert.Equal((ZaSampleYear.ResignedStatus, LastDay, 6.5m), (draft.Status, draft.LastDay, draft.LeaveDays));
    }

    [Fact]
    public void TheFinalPayIsDesignThreePointFive()
    {
        PayRunLine line = Draft().Line;

        Assert.Equal(22_000.00m, line.Za!.Items.Single(i => i.Code == "3601").Amount);
        Assert.Equal(500.00m, line.Za.Items.Single(i => i.Code == "3713").Amount);
        Assert.Equal((ZaPayItemKind.LeavePayout, 6_600.00m), line.Za.Items.Where(i => i.Code == "3605").Select(i => (i.Kind, i.Amount)).Single());
        Assert.Equal(29_100.00m, line.GrossPay);
        Assert.Equal(4_447.00m, Statutory(line, ZaStatutoryCodes.Paye));
        Assert.True(line.Za.Tax.FinalPeriod);
        Assert.Equal(0.00m, line.Za.Tax.Adjustment);
        Assert.Equal(177.12m, Statutory(line, ZaStatutoryCodes.Uif));
        Assert.Equal(291.00m, line.Za.Statutory.Single(s => s.Code == ZaStatutoryCodes.Sdl).Employer);
        Assert.Equal(24_475.88m, line.NetPay);
    }

    [Fact]
    public void TheWindowShowsTheDayRateAndWhenHerPapersAreDue()
    {
        ZaFinalPayDraft draft = Draft();

        Assert.Equal(1_015.38m, draft.LeaveDayRate);
        Assert.Equal(0m, draft.LoanOwing);
        Assert.Equal(new DateTime(2027, 2, 12), draft.PapersDue);
    }

    [Fact]
    public void DraftingLeavesTheEmployeeAsSheWas()
    {
        Draft();

        Assert.Null(Ayesha.EndDate);
        Assert.Null(Ayesha.Za!.Leaving);
        Assert.False(Ayesha.IsArchived);
    }

    [Fact]
    public void HerUnusedLeaveIsTheBalanceAndJanuarysDays()
    {
        Assert.Equal(5.25m, ZaLeave.Balance(_data, Ayesha, LastDay));
        Assert.Equal(1.25m, ZaLeave.BuiltPerPay(Ayesha.Za!.DaysPerWeek, 12, Edition.Bcea));
        Assert.Equal(ZaSampleYear.AyeshasUnusedLeave, ZaLeave.Balance(_data, Ayesha, LastDay) + ZaLeave.BuiltPerPay(Ayesha.Za.DaysPerWeek, 12, Edition.Bcea));
    }

    [Fact]
    public void ApprovingRecordsHerLeaving()
    {
        ZaFinalPayDraft draft = Draft();

        ZaFinalPayApproval approval = ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        Assert.Equal(PayRunStatus.Approved, draft.Run.Status);
        Assert.Contains(draft.Run, _data.PayRuns);
        Assert.Equal(24_475.88m, Assert.Single(approval.Expenses).Total);
        Assert.Equal(LastDay, Ayesha.EndDate);
        Assert.Equal((LastDay, ZaSampleYear.ResignedStatus), (Ayesha.Za!.Leaving!.LastDay, Ayesha.Za.Leaving.Status));
        Assert.Equal(0m, ZaLeave.Balance(_data, Ayesha, LastDay));
    }

    [Fact]
    public void HerCertificateIsDesignThreePointFive()
    {
        ZaFinalPayDraft draft = Draft();
        ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        ZaCertificate irp5 = ZaCertificates.ForLeaver(_data, Ayesha, Edition);

        Assert.Equal("723076789120270200000000000007", irp5.Number);
        Assert.Equal((ZaCertificateKind.Irp5, "02", 2027), (irp5.Kind, irp5.Period, irp5.TaxYear));
        Assert.Equal((new DateTime(2026, 3, 1), LastDay), (irp5.From, irp5.To));
        Assert.Equal((12.0000m, 11.0000m), (irp5.PeriodsInYear, irp5.PeriodsWorked));
        Assert.Equal(
            [new ZaCertificateAmount("3601", 242_000m), new ZaCertificateAmount("3605", 28_600m), new ZaCertificateAmount("3713", 5_500m)],
            irp5.Income);
        Assert.Equal(276_100m, irp5.GrossTaxable);
        Assert.Equal(37_477.00m, irp5.Paye);
        Assert.Equal(3_896.64m, irp5.Uif);
        Assert.Equal(2_761.00m, irp5.Sdl);
        Assert.Equal(44_134.64m, irp5.TotalTax);
        Assert.False(irp5.EtiIndicator);
    }

    [Fact]
    public void UndoingTheApprovalTakesHerLeavingBack()
    {
        ZaFinalPayDraft draft = Draft();
        ZaFinalPayApproval approval = ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        approval.Undo();

        Assert.Null(Ayesha.EndDate);
        Assert.Null(Ayesha.Za!.Leaving);
        Assert.DoesNotContain(draft.Run, _data.PayRuns);
        Assert.DoesNotContain(approval.Expenses[0], _data.Expenses);

        approval.Redo();

        Assert.Equal(LastDay, Ayesha.EndDate);
        Assert.Contains(draft.Run, _data.PayRuns);
        Assert.Contains(approval.Expenses[0], _data.Expenses);
    }

    [Fact]
    public void TheSampleYearThroughHerLastDayHasHerFinalPay()
    {
        CompanyData data = ZaSampleYear.Build(LastDay);

        Assert.Equal(38, data.PayRuns.Count(r => r.Status == PayRunStatus.Approved));
        Assert.Equal(LastDay, ZaSampleYear.Find(data, "Ayesha").EndDate);
        Assert.Equal([PayFrequency.Monthly, PayFrequency.Weekly], ZaPayrollService.Shared.FrequenciesWithStaff(data));
    }

    [Fact]
    public void ARegularRunAfterHerFinalPayLeavesHerOut()
    {
        ZaFinalPay.Approve(_data, Draft().Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        PayRun january = ZaPayrollService.Shared.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 1, 25));

        Assert.NotEmpty(january.Lines);
        Assert.DoesNotContain(january.Lines, l => l.EmployeeId == Ayesha.Id);
    }

    [Fact]
    public void AFinalPayAfterJanuarysRunCountsNoExtraPeriod()
    {
        ZaPayrollService service = ZaPayrollService.Shared;
        PayRun january = service.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 1, 25));
        service.ApproveAndRecord(_data, january);
        decimal januaryPaye = Statutory(january.Lines.Single(l => l.EmployeeId == Ayesha.Id), ZaStatutoryCodes.Paye);

        ZaFinalPayDraft draft = Draft();
        PayRunLine line = draft.Line;

        Assert.Equal(new DateTime(2027, 2, 1), draft.Run.PeriodStart);
        Assert.Equal(11, line.Za!.Period);
        Assert.True(line.Za.Tax.FinalPeriod);
        Assert.Equal(30_041.00m + 7_436.00m - 33_030.00m - januaryPaye, Statutory(line, ZaStatutoryCodes.Paye));

        ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        Assert.Equal(11.0000m, ZaCertificates.ForLeaver(_data, Ayesha, Edition).PeriodsWorked);
    }

    [Fact]
    public void VoidingHerFinalPayTakesHerLeavingBack()
    {
        ZaFinalPayDraft draft = Draft();
        ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        Assert.NotNull(ZaPayrollService.Shared.Void(_data, draft.Run));

        Assert.Null(Ayesha.EndDate);
        Assert.Null(Ayesha.Za!.Leaving);
        Assert.False(Ayesha.IsArchived);
        Assert.Equal(new DateTime(2027, 1, 1), Draft().Run.PeriodStart);
        PayRun february = ZaPayrollService.Shared.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28), new DateTime(2027, 2, 25));
        Assert.Contains(february.Lines, l => l.EmployeeId == Ayesha.Id);
    }

    [Fact]
    public void VoidingHerFinalPayAfterJanuarysRunTakesHerLeavingBack()
    {
        ZaPayrollService service = ZaPayrollService.Shared;
        service.ApproveAndRecord(_data, service.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 1, 25)));
        ZaFinalPayDraft draft = Draft();
        ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        service.Void(_data, draft.Run);

        Assert.Null(Ayesha.EndDate);
        Assert.Null(Ayesha.Za!.Leaving);
    }

    [Fact]
    public void VoidingHerOwnJanuaryRunBeforeHerFinalPayKeepsHerLeaving()
    {
        // A run that pays her alone looks like a final pay, so only the final pay paid after it keeps her leaving.
        ZaPayrollService service = ZaPayrollService.Shared;
        PayRun january = service.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 1, 25));
        january.Lines.RemoveAll(l => l.EmployeeId != Ayesha.Id);
        service.ApproveAndRecord(_data, january);
        ZaFinalPayDraft draft = Draft();
        ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        service.Void(_data, january);

        Assert.Equal((new DateTime(2027, 2, 1), new DateTime(2027, 2, 1)), (draft.Run.PeriodStart, draft.Run.PeriodEnd));
        Assert.Equal(LastDay, Ayesha.EndDate);
        Assert.Equal(LastDay, Ayesha.Za!.Leaving!.LastDay);
    }

    [Fact]
    public void VoidingHerOwnRunThatEndsBeforeHerLastDayKeepsHerLeaving()
    {
        // Her leaving is recorded with nothing paid after December, so only the last day falling after the run keeps it.
        ZaPayrollService service = ZaPayrollService.Shared;
        Ayesha.EndDate = LastDay;
        Ayesha.Za!.Leaving = new ZaLeaving { LastDay = LastDay, Status = ZaSampleYear.ResignedStatus };
        PayRun extra = service.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), new DateTime(2026, 12, 31));
        extra.Lines.RemoveAll(l => l.EmployeeId != Ayesha.Id);
        service.ApproveAndRecord(_data, extra);

        service.Void(_data, extra);

        Assert.Equal(new DateTime(2026, 12, 31), ZaFinalPay.PaidThrough(_data, Ayesha.Id));
        Assert.Equal(LastDay, Ayesha.EndDate);
        Assert.Equal(LastDay, Ayesha.Za.Leaving!.LastDay);
    }

    [Theory]
    [InlineData(ZaTaxMethod.DirectivePercent)]
    [InlineData(ZaTaxMethod.Casual)]
    [InlineData(ZaTaxMethod.NonResidentDirector)]
    public void VoidingHerFinalPayTakesHerLeavingBackWhateverHerTaxMethod(ZaTaxMethod method)
    {
        Ayesha.Za!.Tax = Ayesha.Za.Tax with { Method = method, DirectivePercent = 20m, DirectiveNumber = "7012345", DirectiveTaxYear = 2027 };
        ZaPayrollService service = ZaPayrollService.Shared;
        service.ApproveAndRecord(_data, service.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 1, 25)));
        ZaFinalPayDraft draft = Draft();
        ZaFinalPay.Approve(_data, draft.Run, Ayesha, ZaSampleYear.ResignedStatus, LastDay);

        service.Void(_data, draft.Run);

        Assert.False(draft.Line.Za!.Tax.FinalPeriod);
        Assert.Null(Ayesha.EndDate);
        Assert.Null(Ayesha.Za.Leaving);
        Assert.Equal(new DateTime(2027, 2, 1), Draft().Run.PeriodStart);
    }

    [Fact]
    public void AFinalPayNeedsAReason()
    {
        Assert.Throws<ArgumentException>(() => ZaFinalPay.Draft(_data, Ayesha, LastDay, " ", LastDay, null, false, 6.5m));
    }
}
