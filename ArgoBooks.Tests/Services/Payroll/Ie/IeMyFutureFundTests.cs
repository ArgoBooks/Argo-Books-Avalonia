using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>MyFutureFund contributions (design 7.2, 7.3, research 6): the AEPN's rates on gross pay, enrolment, the 80,000 cap (T15, T16), the exit date, and INPA and PAADJ, with week 5's figures (3.4).</summary>
public class IeMyFutureFundTests
{
    private static readonly IeMyFutureFundRates Rates = IeTestRates.Edition2027().MyFutureFund;
    private static readonly DateTime Week5 = IePayStaff.PayDate;

    private static IeAepnEntry Aepn(DateTime enrolled, string number = "1", decimal rate = 1.5m) => new()
    {
        AepnNumber = number,
        Ppsn = "0000003F",
        EmploymentId = "4",
        EnrolmentDate = enrolled,
        Status = "Active",
        EmployeeRate = rate,
        EmployerRate = rate,
        DownloadedAt = new DateTime(2027, 1, 29, 8, 45, 0),
    };

    private static IeMffContribution Siobhan() =>
        IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 1, 1)), Week5, 650m, Rates) { GrossEarlierThisYear = 4 * 650m });

    private static IeMffContribution Tomas() =>
        IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 7, 1), "3"), Week5, 896m, Rates)
        {
            GrossEarlierThisYear = 4 * 560m,
            IsFinal = true,
            LastDay = new DateTime(2027, 1, 29),
        });

    [Fact]
    public void Siobhan_Week5_Is9_75And9_75_GrossThisYear3250()
    {
        IeMffContribution mff = Siobhan();

        Assert.True(mff.Contributes);
        Assert.Equal((650m, 9.75m, 9.75m, 3_250.00m), (mff.Gross, mff.Employee, mff.Employer, mff.GrossThisYear));
        IeMffLine line = mff.ToLine(9.75m)!;
        Assert.Equal(("1", new DateTime(2027, 1, 29, 8, 45, 0), 1.5m, 1.5m, 650m, 9.75m, 9.75m), (line.AepnNumber, line.AepnDownloadedAt, line.EmployeeRate, line.EmployerRate, line.Gross, line.Employee, line.Employer));
        Assert.Equal((0m, (string?)null, (DateTime?)null), (line.Shortfall, line.ReasonCode, line.ExitDate));
    }

    [Fact]
    public void Tomas_FinalPay_Is13_44And13_44_WithHisExitDate_GrossThisYear3136()
    {
        IeMffContribution mff = Tomas();

        Assert.Equal((896m, 13.44m, 13.44m, 3_136.00m), (mff.Gross, mff.Employee, mff.Employer, mff.GrossThisYear));
        Assert.Equal(new DateTime(2027, 1, 29), mff.ToLine(13.44m)!.ExitDate);
    }

    [Fact]
    public void Week5_FileTotal_Is46_38()
    {
        IeMffLine[] lines = [Siobhan().ToLine(9.75m)!, Tomas().ToLine(13.44m)!];

        Assert.Equal(46.38m, lines.Sum(l => l.Employee + l.Employer));
    }

    [Fact]
    public void T15_Jack_29432AYear_Weekly8_49_Monthly36_79()
    {
        IeMffContribution weekly = IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 1, 1)), Week5, 566.00m, Rates));
        IeMffContribution monthly = IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 1, 1)), Week5, 2_452.67m, Rates));

        Assert.Equal((8.49m, 8.49m, 2.83m), (weekly.Employee, weekly.Employer, IeMyFutureFund.StateTopUp(566.00m, Rates)));
        Assert.Equal((36.79m, 36.79m, 12.26m), (monthly.Employee, monthly.Employer, IeMyFutureFund.StateTopUp(2_452.67m, Rates)));
    }

    [Fact]
    public void T16_TheCrossingPeriodCountsInFull_ThenNothing()
    {
        IeAepnEntry aepn = Aepn(new DateTime(2026, 1, 1));

        IeMffContribution october = IeMyFutureFund.Calculate(new IeMffInput(aepn, new DateTime(2027, 10, 29), 2_000m, Rates) { GrossEarlierThisYear = 79_500m });
        IeMffContribution november = IeMyFutureFund.Calculate(new IeMffInput(aepn, new DateTime(2027, 11, 26), 2_000m, Rates) { GrossEarlierThisYear = 81_500m });

        Assert.Equal((true, 30.00m, 30.00m, 81_500m), (october.Contributes, october.Employee, october.Employer, october.GrossThisYear));
        Assert.Equal((false, true, 0m, 0m), (november.Contributes, november.OverCap, november.Employee, november.Employer));
        Assert.Null(november.ToLine(0m));
    }

    [Fact]
    public void Contributions_StartOnTheFirstPayDateOnOrAfterEnrolment()
    {
        IeAepnEntry aepn = Aepn(new DateTime(2027, 2, 5));

        Assert.False(IeMyFutureFund.Calculate(new IeMffInput(aepn, new DateTime(2027, 2, 4), 650m, Rates)).Contributes);
        Assert.True(IeMyFutureFund.Calculate(new IeMffInput(aepn, new DateTime(2027, 2, 5), 650m, Rates)).Contributes);
    }

    [Fact]
    public void NoContribution_OffTheAepn_AtANilRate_OrWithoutGrossPay()
    {
        Assert.False(IeMyFutureFund.Calculate(new IeMffInput(null, Week5, 650m, Rates)).Contributes);
        Assert.False(IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 1, 1), rate: 0m), Week5, 650m, Rates)).Contributes);
        Assert.False(IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 1, 1)), Week5, 0m, Rates)).Contributes);
    }

    [Fact]
    public void GrossPay_IncludesNotionalPay_AndTheEarlierFigureCountsForTheCap()
    {
        IePayLine[] earlier = [new() { GrossPay = 5_337.50m }, new() { GrossPay = 5_337.50m }];

        Assert.Equal(11_675.00m, IeMyFutureFund.GrossEarlierThisYear(earlier, new IeEarlierThisYear { TaxYear = 2027, MyFutureFundGross = 1_000m }));
    }

    [Fact]
    public void ShortNetPay_SendsWhatWasTakenWithInpa_AndTheEmployerShareInFull()
    {
        IeMffLine line = Siobhan().ToLine(5.00m)!;

        Assert.Equal((5.00m, 9.75m, 4.75m, IeMyFutureFund.InsufficientNetPay), (line.Employee, line.Employer, line.Shortfall, line.ReasonCode));
    }

    [Fact]
    public void TheNextPay_TakesTheShortfallBackWithPaadj_LinkedToTheInpaLine()
    {
        IePayLine week4 = new()
        {
            TaxYear = 2027,
            PayrollRunReference = "WEEKLY-2027-W04-1",
            MffLineItemId = "MFF-4",
            MyFutureFund = Siobhan().ToLine(5.00m),
        };

        IeMffContribution week5 = IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 1, 1)), Week5, 650m, Rates) { EarlierLines = [week4] });

        Assert.Equal((4.75m, 14.50m), (week5.Recovery, week5.EmployeeDue));
        IeMffLine line = week5.ToLine(14.50m)!;
        Assert.Equal((14.50m, 0m, IeMyFutureFund.PayAdjustment), (line.Employee, line.Shortfall, line.ReasonCode));
        Assert.Equal((2027, "WEEKLY-2027-W04-1", "MFF-4"), (line.LinkTaxYear!.Value, line.LinkPayrollRunReference!, line.LinkLineItemId!));

        IePayLine paid = new() { TaxYear = 2027, PayrollRunReference = "WEEKLY-2027-W05-1", MyFutureFund = line };
        Assert.Empty(IeMyFutureFund.Outstanding([week4, paid]));
    }

    [Fact]
    public void APartRecovery_LeavesTheRestOutstanding()
    {
        IePayLine week4 = new() { TaxYear = 2027, PayrollRunReference = "W04", MffLineItemId = "L4", MyFutureFund = Siobhan().ToLine(5.00m) };
        IeMffContribution week5 = IeMyFutureFund.Calculate(new IeMffInput(Aepn(new DateTime(2026, 1, 1)), Week5, 650m, Rates) { EarlierLines = [week4] });

        IePayLine paid = new() { TaxYear = 2027, PayrollRunReference = "W05", MyFutureFund = week5.ToLine(11.75m) };

        IeMffLink left = Assert.Single(IeMyFutureFund.Outstanding([week4, paid]));
        Assert.Equal(("W04", "L4", 2.75m), (left.PayrollRunReference, left.LineItemId!, left.Outstanding));
    }

    [Fact]
    public void AVoidedInpaLine_LeavesNothingToTakeBack()
    {
        IePayLine week4 = new() { TaxYear = 2027, PayrollRunReference = "W04", MffLineItemId = "L4", MyFutureFund = Siobhan().ToLine(5.00m) };

        Assert.Empty(IeMyFutureFund.Outstanding([week4, week4.Negated()]));
    }
}
