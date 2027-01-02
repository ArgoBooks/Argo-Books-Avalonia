using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;
using Leaving = ArgoBooks.Core.Models.Payroll.Sg.SgLeaving;
using SgLeaving = ArgoBooks.Core.Services.Payroll.Sg.SgLeaving;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

public class SgLeavingTests
{
    private static readonly DateTime NoticeDay = new(2027, 1, 4);
    private static readonly DateTime LastDay = new(2027, 2, 26);

    private static IReadOnlyList<SgPublicHoliday> Holidays2027 => SgSampleStaff.Rates(2027).Holidays;

    private static Employee RizalLeaving()
    {
        Employee rizal = SgSampleStaff.Rizal();
        SgSampleStaff.SetRizalLeaving(rizal);
        return rizal;
    }

    [Fact]
    public void RizalNeedsAnIr21AsAForeignerLeaving()
    {
        Assert.True(SgLeaving.NeedsIr21(RizalLeaving().Sg!));
    }

    [Fact]
    public void ACitizenNeverNeedsAnIr21()
    {
        Employee farah = SgSampleStaff.Farah();
        farah.Sg!.Leaving = new Leaving { NoticeGivenOn = NoticeDay, LastDay = LastDay, Reason = SgLeavingReason.Resigned };

        Assert.False(SgLeaving.NeedsIr21(farah.Sg));
        Assert.Null(SgLeaving.HoldFrom(farah.Sg));
        Assert.False(SgLeaving.IsHeld(farah.Sg, new DateTime(2027, 1, 29)));
    }

    [Fact]
    public void SomeoneWhoIsntLeavingNeedsNoIr21()
    {
        Assert.False(SgLeaving.NeedsIr21(SgSampleStaff.Rizal().Sg!));
    }

    [Fact]
    public void TheSixtyDaysExemptionMeansNoIr21AndNoHold()
    {
        SgEmployee sg = RizalLeaving().Sg!;
        sg.Leaving!.Ir21 = new SgIr21 { Exemptions = [SgLeaving.SixtyDays] };

        Assert.False(SgLeaving.NeedsIr21(sg));
        Assert.Null(SgLeaving.HoldFrom(sg));
        Assert.False(SgLeaving.IsHeld(sg, new DateTime(2027, 1, 29)));
    }

    [Fact]
    public void TheLetterOfUndertakingOnlyExemptsAPermanentResident()
    {
        SgEmployee rizal = RizalLeaving().Sg!;
        rizal.Leaving!.Ir21 = new SgIr21 { Exemptions = [SgLeaving.PrUndertaking] };
        Employee chen = SgSampleStaff.Chen();
        chen.Sg!.Leaving = new Leaving { NoticeGivenOn = NoticeDay, LastDay = LastDay, Ir21 = new SgIr21 { Exemptions = [SgLeaving.PrUndertaking] } };

        Assert.True(SgLeaving.NeedsIr21(rizal));
        Assert.False(SgLeaving.NeedsIr21(chen.Sg));
        Assert.False(SgLeaving.Applies(rizal, SgLeaving.PrUndertaking));
        Assert.True(SgLeaving.Applies(rizal, SgLeaving.GroupTransfer));
    }

    [Fact]
    public void APermanentResidentWithoutAnExemptionNeedsAnIr21()
    {
        Employee chen = SgSampleStaff.Chen();
        chen.Sg!.Leaving = new Leaving { NoticeGivenOn = NoticeDay, LastDay = LastDay };

        Assert.True(SgLeaving.NeedsIr21(chen.Sg));
    }

    [Fact]
    public void AnUnknownExemptionIsIgnored()
    {
        SgEmployee sg = RizalLeaving().Sg!;
        sg.Leaving!.Ir21 = new SgIr21 { Exemptions = ["something-else"] };

        Assert.True(SgLeaving.NeedsIr21(sg));
    }

    [Fact]
    public void TheWindowAsksSixQuestions()
    {
        Assert.Equal(
            [SgLeaving.SixtyDays, SgLeaving.LowIncomeYear, SgLeaving.LowIncomeThreeYears, SgLeaving.PrUndertaking, SgLeaving.GroupTransfer, SgLeaving.ShortAbsence],
            SgLeaving.Exemptions);
    }

    [Fact]
    public void RizalsPayIsHeldFromHisNoticeDay()
    {
        Assert.Equal(NoticeDay, SgLeaving.HoldFrom(RizalLeaving().Sg!));
    }

    [Fact]
    public void WithoutANoticeDayTheHoldStartsWhenTheIr21IsDue()
    {
        SgEmployee sg = RizalLeaving().Sg!;
        sg.Leaving!.NoticeGivenOn = null;

        Assert.Equal(new DateTime(2027, 1, 26), SgLeaving.HoldFrom(sg));
    }

    [Theory]
    [InlineData("2026-12-31", false)]
    [InlineData("2027-01-03", false)]
    [InlineData("2027-01-04", true)]
    [InlineData("2027-01-29", true)]
    [InlineData("2027-02-26", true)]
    public void RizalsPayIsHeldOnAndAfterHisNoticeDay(string payDate, bool held)
    {
        Assert.Equal(held, SgLeaving.IsHeld(RizalLeaving().Sg!, Date(payDate)));
    }

    [Theory]
    [InlineData("2027-02-26", true)]
    [InlineData("2027-03-09", true)]
    [InlineData("2027-03-10", false)]
    [InlineData("2027-03-31", false)]
    public void ThePayIsHeldUntilIrasReleasesIt(string payDate, bool held)
    {
        SgEmployee sg = RizalLeaving().Sg!;
        sg.Leaving!.Ir21 = new SgIr21 { FiledOn = new DateTime(2027, 1, 20), ReleasedOn = new DateTime(2027, 3, 10) };

        Assert.Equal(held, SgLeaving.IsHeld(sg, Date(payDate)));
    }

    [Theory]
    [InlineData(SgLeavingReason.Resigned, "2027-02-26")]
    [InlineData(SgLeavingReason.ResignedWithoutNotice, "2027-03-05")]
    [InlineData(SgLeavingReason.Dismissed, "2027-03-03")]
    [InlineData(SgLeavingReason.Retrenched, "2027-03-03")]
    [InlineData(SgLeavingReason.ContractEnded, "2027-02-26")]
    [InlineData(SgLeavingReason.Retired, "2027-02-26")]
    [InlineData(SgLeavingReason.Died, "2027-02-26")]
    public void FinalPayIsDueByTheReasonForLeaving(SgLeavingReason reason, string due)
    {
        var leaving = new Leaving { NoticeGivenOn = NoticeDay, LastDay = LastDay, Reason = reason };

        Assert.Equal(Date(due), SgLeaving.FinalPayDue(leaving, Holidays2027));
    }

    [Fact]
    public void ThreeWorkingDaysAfterADismissalSkipTheWeekendAndTheChineseNewYearMonday()
    {
        var leaving = new Leaving { LastDay = new DateTime(2027, 2, 4), Reason = SgLeavingReason.Dismissed };

        Assert.Equal(new DateTime(2027, 2, 10), SgLeaving.FinalPayDue(leaving, Holidays2027));
    }

    [Fact]
    public void TheLowIncomeTestIsStrictlyBelowTheLimit()
    {
        SgIr21Rules rules = SgSampleStaff.Rates(2027).Ir21;

        Assert.Equal(21_000m, rules.LowIncome);
        Assert.True(SgLeaving.UnderLowIncome(rules, 20_999.99m));
        Assert.False(SgLeaving.UnderLowIncome(rules, 21_000m));
        Assert.False(SgLeaving.UnderLowIncome(rules, 22_021.66m));
    }

    [Fact]
    public void TheHeldAmountsAreTheRecordedPayFromTheNoticeDay()
    {
        Employee rizal = RizalLeaving();
        var data = new CompanyData();
        data.Employees.Add(rizal);
        data.PayRuns.Add(Run("PR-DEC", new DateTime(2026, 12, 31), held: false, 2_221.66m, 2_215.16m));
        data.PayRuns.Add(Run("PR-JAN", new DateTime(2027, 1, 29), held: true, 1_800m, 1_795.50m));
        data.PayRuns.Add(Run("PR-FEB", LastDay, held: true, 1_932.69m, 1_928.19m, PayRunStatus.Draft));
        data.PayRuns.Add(Run("PR-JAN-VOID", new DateTime(2027, 1, 29), held: true, 50m, 50m, PayRunStatus.Void));

        Assert.Equal((1_800m, 1_795.50m), SgLeaving.HeldAmounts(data, rizal));
    }

    [Fact]
    public void NothingIsHeldOnceIrasReleasesThePay()
    {
        Employee rizal = RizalLeaving();
        rizal.Sg!.Leaving!.Ir21 = new SgIr21 { ReleasedOn = new DateTime(2027, 3, 10) };
        var data = new CompanyData();
        data.Employees.Add(rizal);
        data.PayRuns.Add(Run("PR-JAN", new DateTime(2027, 1, 29), held: true, 1_800m, 1_795.50m));

        Assert.Equal((0m, 0m), SgLeaving.HeldAmounts(data, rizal));
    }

    private static DateTime Date(string text) => DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static PayRun Run(string id, DateTime payDate, bool held, decimal gross, decimal net, PayRunStatus status = PayRunStatus.Approved) => new()
    {
        Id = id,
        PayDate = payDate,
        PeriodStart = new DateTime(payDate.Year, payDate.Month, 1),
        PeriodEnd = new DateTime(payDate.Year, payDate.Month, 1).AddMonths(1).AddDays(-1),
        Status = status,
        Lines = [new PayRunLine { EmployeeId = SgSampleStaff.RizalId, GrossPay = gross, NetPay = net, Sg = new SgPayLine { HeldForTaxClearance = held } }],
    };
}
