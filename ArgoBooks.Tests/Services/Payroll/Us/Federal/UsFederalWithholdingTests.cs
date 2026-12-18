using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Federal;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Federal;

// Each expected value is worked by hand from Pub. 15-T (2026) Worksheet 1A (p. 10) and its p. 12 tables, rounded once at line 4b.
public class UsFederalWithholdingTests
{
    private static UsFederalRates Rates2026 => UsTestEditions.Load("2026-07").Federal;

    private static UsFederalRates Rates2027 => UsTestEditions.Load("2027-01").Federal;

    private static UsW4 Form2020(UsFilingStatus status, bool step2 = false) => new()
    {
        Version = UsW4Version.Form2020OrLater,
        FilingStatus = status,
        MultipleJobs = step2,
    };

    private static UsW4 Pre2020(UsFilingStatus status, int allowances) => new()
    {
        Version = UsW4Version.Before2020,
        FilingStatus = status,
        Allowances = allowances,
    };

    [Fact]
    public void Form2020_SingleBiweekly()
    {
        // 2,000 x 26 = 52,000; less 8,600 (line 1g) = 43,400. Single row at 19,900: 1,240.00 + 12% x 23,500 = 4,060.00. 4,060 / 26 = 156.153846.
        Assert.Equal(156.15m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 2000m, 26, false));
    }

    [Fact]
    public void Form2020_MarriedJointlyMonthly()
    {
        // 6,000 x 12 = 72,000; less 12,900 = 59,100. MFJ row at 44,100: 2,480.00 + 12% x 15,000 = 4,280.00. 4,280 / 12 = 356.666667.
        Assert.Equal(356.67m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.MarriedJointly), 6000m, 12, false));
    }

    [Fact]
    public void Form2020_HeadOfHouseholdWithEveryStep4AndStep3Entry()
    {
        // 78,000 + 2,000 - (1,000 + 8,600) = 70,400; HoH row 33,250: 1,770 + 12% x 37,150 = 6,228; /52 = 119.769231; less 4,000/52 (76.923077) = 42.846154; plus 10 = 52.846154.
        var w4 = Form2020(UsFilingStatus.HeadOfHousehold);
        w4.DependentsAmount = 4000m;
        w4.OtherIncome = 2000m;
        w4.Deductions = 1000m;
        w4.ExtraWithholding = 10m;

        Assert.Equal(52.85m, UsFederalWithholding.IncomeTax(Rates2026, w4, 1500m, 52, false));
    }

    [Fact]
    public void Form2020_Step2Checkbox_Single()
    {
        // Box checked: line 1g is 0. 3,000 x 24 = 72,000. Step 2 single row at 60,900: 8,983.00 + 24% x 11,100 = 11,647.00. 11,647 / 24 = 485.291667.
        Assert.Equal(485.29m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately, step2: true), 3000m, 24, false));
    }

    [Fact]
    public void Form2020_Step2Checkbox_MarriedJointly()
    {
        // 4,000 x 26 = 104,000. Step 2 MFJ row at 66,500: 5,800.00 + 22% x 37,500 = 14,050.00. 14,050 / 26 = 540.384615.
        Assert.Equal(540.38m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.MarriedJointly, step2: true), 4000m, 26, false));
    }

    [Fact]
    public void Form2020_Step2Checkbox_HeadOfHousehold()
    {
        // 2,500 x 12 = 30,000. Step 2 HoH row at 20,925: 885.00 + 12% x 9,075 = 1,974.00. 1,974 / 12 = 164.50.
        Assert.Equal(164.50m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.HeadOfHousehold, step2: true), 2500m, 12, false));
    }

    [Fact]
    public void Form2020_WagesUnderTheStandardAmountOwnNothingButExtraWithholdingIsStillTaken()
    {
        // 150 x 52 = 7,800 is under 8,600, so line 1i is 0 and the tentative amount is 0; the 5.00 on line 4a is added.
        var w4 = Form2020(UsFilingStatus.SingleOrMarriedSeparately);
        Assert.Equal(0m, UsFederalWithholding.IncomeTax(Rates2026, w4, 150m, 52, false));

        w4.ExtraWithholding = 5m;
        Assert.Equal(5m, UsFederalWithholding.IncomeTax(Rates2026, w4, 150m, 52, false));
    }

    [Fact]
    public void Form2020_CreditLargerThanTheTentativeAmountLeavesZero()
    {
        // 600 x 52 = 31,200 less 8,600 = 22,600. Single row at 19,900: 1,240 + 12% x 2,700 = 1,564; / 52 = 30.076923. Credit 4,000 / 52 = 76.92 exceeds it, so line 3c is 0.
        var w4 = Form2020(UsFilingStatus.SingleOrMarriedSeparately);
        w4.DependentsAmount = 4000m;

        Assert.Equal(0m, UsFederalWithholding.IncomeTax(Rates2026, w4, 600m, 52, false));
    }

    [Fact]
    public void Form2020_TopBracketAnnual()
    {
        // 700,000 less 8,600 = 691,400. Single top row at 648,100: 192,979.25 + 37% x 43,300 (16,021.00) = 209,000.25, divided by 1 period.
        Assert.Equal(209000.25m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 700000m, 1, false));
    }

    [Fact]
    public void Form2020_AmountOnABracketEdgeUsesTheHigherRow()
    {
        // 19,900 + 8,600 = 28,500 a year, so 28,500 / 12 = 2,375 a month. Row "at least 19,900" owes 1,240.00 + 0 = 1,240.00; 1,240 / 12 = 103.333333.
        Assert.Equal(103.33m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 2375m, 12, false));
    }

    [Fact]
    public void Pre2020_SingleWithAllowances()
    {
        // 900 x 52 = 46,800; less 2 allowances x 4,300 = 8,600 (line 1k) = 38,200. Single row at 19,900: 1,240.00 + 12% x 18,300 = 3,436.00. 3,436 / 52 = 66.076923.
        Assert.Equal(66.08m, UsFederalWithholding.IncomeTax(Rates2026, Pre2020(UsFilingStatus.SingleOrMarriedSeparately, 2), 900m, 52, false));
    }

    [Fact]
    public void Pre2020_MarriedWithAllowancesAndExtraWithholding()
    {
        // 2,500 x 26 = 65,000; less 3 x 4,300 = 12,900 = 52,100. MFJ row at 44,100: 2,480.00 + 12% x 8,000 = 3,440.00. 3,440 / 26 = 132.307692; plus 5.00 (line 6) = 137.307692.
        var w4 = Pre2020(UsFilingStatus.MarriedJointly, 3);
        w4.ExtraWithholding = 5m;

        Assert.Equal(137.31m, UsFederalWithholding.IncomeTax(Rates2026, w4, 2500m, 26, false));
    }

    [Fact]
    public void Pre2020_IgnoresStep3AndStep4Fields()
    {
        // Same 66.08 as the single case: a form from 2019 or earlier has no Step 3, 4a, 4b or the Step 2 box.
        var w4 = Pre2020(UsFilingStatus.SingleOrMarriedSeparately, 2);
        w4.DependentsAmount = 9000m;
        w4.OtherIncome = 9000m;
        w4.Deductions = 9000m;
        w4.MultipleJobs = true;

        Assert.Equal(66.08m, UsFederalWithholding.IncomeTax(Rates2026, w4, 900m, 52, false));
    }

    [Fact]
    public void Pre2020_HeadOfHouseholdUsesTheSingleSchedule()
    {
        // The head of household schedule is not used with a form from 2019 or earlier (Worksheet 1A, Step 2 note), so this is the single result 66.08.
        Assert.Equal(66.08m, UsFederalWithholding.IncomeTax(Rates2026, Pre2020(UsFilingStatus.HeadOfHousehold, 2), 900m, 52, false));
    }

    [Fact]
    public void Pre2020_AllowancesLargerThanWagesLeaveZero()
    {
        // 200 x 52 = 10,400 less 5 x 4,300 = 21,500 is below zero, so line 1l is 0.
        Assert.Equal(0m, UsFederalWithholding.IncomeTax(Rates2026, Pre2020(UsFilingStatus.SingleOrMarriedSeparately, 5), 200m, 52, false));
    }

    [Fact]
    public void NonresidentAlien_Pre2020_PublicationExample()
    {
        // Pub. 15-T (2026) p. 7 example (wage bracket gives $31): 526.90 x 52 = 27,398.80; less 4,300 = 23,098.80; row 19,900: 1,240 + 12% x 3,198.80 = 1,623.856; /52 = 31.228.
        Assert.Equal(31.23m, UsFederalWithholding.IncomeTax(Rates2026, Pre2020(UsFilingStatus.SingleOrMarriedSeparately, 1), 300m, 52, true));
    }

    [Fact]
    public void NonresidentAlien_Form2020_AddsTable2Amount()
    {
        // 300 weekly + 309.60 (Table 2, p. 7) = 609.60; x 52 = 31,699.20; less 8,600 = 23,099.20. Single row at 19,900: 1,240.00 + 12% x 3,199.20 (383.904) = 1,623.904. / 52 = 31.2289.
        Assert.Equal(31.23m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 300m, 52, true));
    }

    [Fact]
    public void NonresidentAlien_AddsTheListedAmountForEachPayFrequency()
    {
        // Table 2: monthly 1,341.70. 4,000 + 1,341.70 = 5,341.70 x 12 = 64,100.40; less 8,600 = 55,500.40. Single row at 19,900: 1,240.00 + 12% x 35,600.40 (4,272.048) = 5,512.048. / 12 = 459.337.
        Assert.Equal(459.34m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 4000m, 12, true));
    }

    [Fact]
    public void NonresidentAlienFlagOff_AddsNothing()
    {
        // Without the 309.60 the same 300 weekly is 15,600 a year; less 8,600 is 7,000, inside the single 0% row (under 7,500), so nothing is withheld.
        Assert.Equal(0m, UsFederalWithholding.IncomeTax(Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 300m, 52, false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public void NonresidentAlien_WithNoWagesWithholdsNothing(double wages)
    {
        // The Table 1 and 2 amounts are added only for an employee who has wages (P15-T 2026 p. 6); 0 allowances would otherwise withhold 8.27 a week.
        Assert.Equal(0m, UsFederalWithholding.IncomeTax(Rates2026, Pre2020(UsFilingStatus.SingleOrMarriedSeparately, 0), (decimal)wages, 52, true));
    }

    [Fact]
    public void Exempt_WithholdsNothing()
    {
        var w4 = Form2020(UsFilingStatus.SingleOrMarriedSeparately);
        w4.Exempt = true;
        w4.ExtraWithholding = 20m;

        Assert.Equal(0m, UsFederalWithholding.IncomeTax(Rates2026, w4, 5000m, 26, false));
    }

    [Fact]
    public void Edition2027_UsesThe2027Tables()
    {
        // Pub. 15-T (2027) p. 12. 2,000 x 26 = 52,000; less 8,600 = 43,400. Single row at 20,800: 1,280.00 + 12% x 22,600 = 3,992.00. 3,992 / 26 = 153.538462.
        var rates = UsTestEditions.Load("2027-01").Federal;

        Assert.Equal(153.54m, UsFederalWithholding.IncomeTax(rates, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 2000m, 26, false));
    }

    [Fact]
    public void Edition2027_NonresidentAlienPublicationExample()
    {
        // Pub. 15-T (2027) p. 6-7 example (wage bracket gives $31): 536.50 x 52 = 27,898; less 4,300 = 23,598; row 20,800: 1,280 + 12% x 2,798 = 1,615.76; /52 = 31.0723.
        var rates = UsTestEditions.Load("2027-01").Federal;

        Assert.Equal(31.07m, UsFederalWithholding.IncomeTax(rates, Pre2020(UsFilingStatus.SingleOrMarriedSeparately, 1), 300m, 52, true));
    }

    [Fact]
    public void Supplemental_FlatRateBelowAMillion()
    {
        // Pub. 15 (2026) p. 24 example: withhold 22% of 1,000, or 220.
        Assert.Equal(220m, UsFederalWithholding.Supplemental(Rates2026, 1000m, 0m));
    }

    [Fact]
    public void Supplemental_CrossingAMillion()
    {
        // Already 999,000 this year, paying 5,000 more. The first 1,000 is at 22% (220.00) and the other 4,000 at 37% (1,480.00), Pub. 15 (2026) p. 24.
        Assert.Equal(1700m, UsFederalWithholding.Supplemental(Rates2026, 5000m, 999000m));
    }

    [Fact]
    public void Supplemental_EntirelyPastAMillion()
    {
        // 10,000 x 37% = 3,700.00.
        Assert.Equal(3700m, UsFederalWithholding.Supplemental(Rates2026, 10000m, 1000000m));
    }

    [Fact]
    public void Supplemental_ExemptEmployeeOwesNothingBelowAMillion()
    {
        // The optional 22% needs income tax withheld from regular wages, so an exempt employee owes 0 (P15 2026 p. 24).
        Assert.Equal(0m, UsFederalWithholding.Supplemental(Rates2026, 5000m, 0m, exemptFromWithholding: true));
    }

    [Fact]
    public void Supplemental_ExemptEmployeeOwesTheHighRateAboveAMillion()
    {
        // 999,000 + 5,000: only the 4,000 over 1,000,000 is withheld, at 37% = 1,480.00, without regard to the W-4 (P15 2026 p. 24).
        Assert.Equal(1480m, UsFederalWithholding.Supplemental(Rates2026, 5000m, 999000m, exemptFromWithholding: true));
    }

    [Fact]
    public void Supplemental_ExactlyUpToAMillionStaysFlat()
    {
        // 1,000,000 x 22% = 220,000.00.
        Assert.Equal(220000m, UsFederalWithholding.Supplemental(Rates2026, 1000000m, 0m));
    }

    [Fact]
    public void SupplementalAggregate_ABonusOnlyPayIsTaxedAsThePeriodsWages()
    {
        // Pub. 15 (2026) p. 24 method 1b with no regular wages: 2,000 x 26 = 52,000; less 8,600 = 43,400. Row at 19,900: 1,240.00 + 12% x 23,500 = 4,060.00. 4,060 / 26 = 156.15.
        Assert.Equal(156.15m, UsFederalWithholding.SupplementalAggregate(
            Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 0m, 0m, 2000m, 0m, 26, false));
    }

    [Fact]
    public void SupplementalAggregate_SubtractsTheTaxOnTheRegularWages()
    {
        // Pub. 15 (2026) p. 24 example 2's steps: 3,000 x 26 = 78,000; less 8,600 = 69,400. Row at 57,900: 5,800.00 + 22% x 11,500 = 8,330.00; / 26 = 320.38. Less 156.15 on the 2,000 regular = 164.23.
        Assert.Equal(164.23m, UsFederalWithholding.SupplementalAggregate(
            Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 2000m, 156.15m, 1000m, 0m, 26, false));
    }

    [Fact]
    public void SupplementalAggregate_PubFifteenExampleTwoOnThe2027Tables()
    {
        // Pub. 15 (2027) p. 24 example 2 by Pub. 15-T (2027) p. 12: salary 2,000 monthly is 24,000 - 8,600 = 15,400, 10% x 7,400 = 740.00 / 12 = 61.67; with the 1,000 bonus 36,000 - 8,600 = 27,400, 1,280.00 + 12% x 6,600 = 2,072.00 / 12 = 172.67; 172.67 - 61.67 = 111.00.
        Assert.Equal(111.00m, UsFederalWithholding.SupplementalAggregate(
            Rates2027, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 2000m, 61.67m, 1000m, 0m, 12, false));
    }

    [Fact]
    public void SupplementalAggregate_CrossingAMillion()
    {
        // 999,000 already: the first 1,000 aggregated, 26,000 less 8,600 = 17,400; row at 7,500: 10% x 9,900 = 990.00 / 26 = 38.08. The other 4,000 at 37% = 1,480.00. Total 1,518.08.
        Assert.Equal(1518.08m, UsFederalWithholding.SupplementalAggregate(
            Rates2026, Form2020(UsFilingStatus.SingleOrMarriedSeparately), 0m, 0m, 5000m, 999000m, 26, false));
    }

    [Fact]
    public void SupplementalAggregate_ExemptEmployeeOwesOnlyTheHighRateAboveAMillion()
    {
        // 999,000 + 5,000: only the 4,000 over 1,000,000 is withheld, at 37% = 1,480.00, without regard to the W-4 (P15 2026 p. 24).
        Assert.Equal(1480m, UsFederalWithholding.SupplementalAggregate(
            Rates2026, new UsW4 { Version = UsW4Version.Form2020OrLater, Exempt = true }, 0m, 0m, 5000m, 999000m, 26, false));
    }

    [Theory]
    [InlineData("2026-07", 2026, 184500, 150000, 24500, 8000, 17000, 4000, 4400, 8750)]
    [InlineData("2027-01", 2027, 192300, 155000, 25500, 8500, 17500, 4000, 4500, 9000)]
    public void Editions_CarryTheSourcedFederalFigures(string file, int year, int wageBase, int rothThreshold, int k401, int k401CatchUp, int simple, int simpleCatchUp, int hsaSelf, int hsaFamily)
    {
        var table = UsTestEditions.Load(file);
        var f = table.Federal;

        Assert.Equal(year, f.Year);
        Assert.Equal(wageBase, f.SocialSecurity.WageBase);
        Assert.Equal(0.062m, f.SocialSecurity.Rate);
        Assert.Equal(0.0145m, f.Medicare.Rate);
        Assert.Equal(0.009m, f.Medicare.AdditionalRate);
        Assert.Equal(200000m, f.Medicare.AdditionalThreshold);
        Assert.Equal(7000m, f.Futa.WageBase);
        Assert.Equal(0.22m, f.Supplemental.Rate);
        Assert.Equal(0.37m, f.Supplemental.HighRate);
        Assert.Equal(1000000m, f.Supplemental.HighThreshold);
        Assert.Equal(100000m, f.Deposits.NextDayThreshold);
        Assert.Equal(2500m, f.Deposits.QuarterlyDeMinimis);
        Assert.Equal(rothThreshold, f.RothCatchUpWageThreshold);
        Assert.NotEmpty(f.Sources);

        var limits = table.Deductions.Limits;
        Assert.Equal(k401, limits[UsDeductionKind.Traditional401k].Annual);
        Assert.Equal(k401CatchUp, limits[UsDeductionKind.Traditional401k].CatchUp);
        Assert.Equal(simple, limits[UsDeductionKind.SimpleIra].Annual);
        Assert.Equal(simpleCatchUp, limits[UsDeductionKind.SimpleIra].CatchUp);
        Assert.Equal(hsaSelf, limits[UsDeductionKind.Hsa].SelfOnly);
        Assert.Equal(hsaFamily, limits[UsDeductionKind.Hsa].Family);
        Assert.Equal(1000m, limits[UsDeductionKind.Hsa].CatchUp);
    }

    [Fact]
    public void Editions_ListFederalHolidaysWithTheirObservedDates()
    {
        foreach (string file in new[] { "2026-07", "2027-01" })
        {
            var holidays = UsTestEditions.Load(file).Federal.Holidays.Select(h => h.Date).ToList();

            // 2026: July 4 is a Saturday, so Friday July 3 is observed (Pub. 15 (2026) p. 34).
            Assert.Contains(new DateTime(2026, 7, 3), holidays);
            Assert.DoesNotContain(new DateTime(2026, 7, 4), holidays);
            // 2027: July 4 is a Sunday, Juneteenth and Christmas fall on Saturdays, New Year's Day 2028 on a Saturday (Pub. 15 (2027) p. 34).
            Assert.Contains(new DateTime(2027, 7, 5), holidays);
            Assert.Contains(new DateTime(2027, 6, 18), holidays);
            Assert.Contains(new DateTime(2027, 12, 24), holidays);
            Assert.Contains(new DateTime(2027, 12, 31), holidays);
            Assert.Equal(holidays.Count, holidays.Distinct().Count());
        }
    }
}
