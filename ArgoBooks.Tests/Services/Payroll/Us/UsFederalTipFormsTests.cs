using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Efw2TestCompany;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>Forms 941, 944, Schedule B, 945-A and 940 from tip figures on hand-made 2026 pay lines in the Ohio test company.</summary>
public class UsFederalTipFormsTests
{
    private const string Casey = "EMP-001";
    private const string Dana = "EMP-002";

    private static decimal Amount(IReadOnlyList<UsFormLine> lines, string line) => lines.Single(l => l.Line == line).Amount;

    private static CompanyData NoRuns()
    {
        var data = Create();
        data.PayRuns.Clear();
        return data;
    }

    private static PayRunLine TipLine(string employeeId, decimal gross, List<UsTaxLine> taxes,
        decimal cardTips = 0m, decimal cashTips = 0m, decimal taxedCard = 0m, decimal taxedCash = 0m)
    {
        var line = Line(employeeId, employeeId == Dana ? "Dana Smith Jr." : "Casey R Jones", gross, taxes, []);
        line.Us!.CardTips = cardTips;
        line.Us.CashTips = cashTips;
        line.Us.TaxedCardTips = taxedCard;
        line.Us.TaxedCashTips = taxedCash;
        return line;
    }

    private static UsTaxLine Ss(decimal wages, decimal employee, decimal tipWages = 0m, decimal shortfall = 0m,
        decimal collectedForEarlier = 0m, decimal writtenOff = 0m)
    {
        var tax = Tax("social-security", wages, employee, Math.Round(wages * 0.062m, 2));
        tax.TipWages = tipWages;
        tax.TipShortfall = shortfall;
        tax.CollectedForEarlier = collectedForEarlier;
        tax.WrittenOff = writtenOff;
        return tax;
    }

    private static UsTaxLine Mc(decimal wages, decimal employee, decimal tipWages = 0m, decimal shortfall = 0m,
        decimal collectedForEarlier = 0m, decimal writtenOff = 0m, decimal uncollected = 0m)
    {
        var tax = Tax("medicare", wages, employee, Math.Round(wages * 0.0145m, 2));
        tax.TipWages = tipWages;
        tax.TipShortfall = shortfall;
        tax.CollectedForEarlier = collectedForEarlier;
        tax.WrittenOff = writtenOff;
        tax.Uncollected = uncollected;
        return tax;
    }

    /// <summary>Dana's $100 of pay and $1,000 of cash tips on 15 July: 68.20 of Social Security and 15.95 of Medicare, of which 43.53 and 14.50 are short.</summary>
    private static PayRun ShortJuly() =>
        Run("PR-001", new DateTime(Year, 7, 15),
            TipLine(Dana, 1_100m,
                [Tax("federal", 1_100m, 0m), Ss(1_100m, 24.67m, tipWages: 1_000m, shortfall: 43.53m),
                    Mc(1_100m, 1.45m, tipWages: 1_000m, shortfall: 14.50m)],
                cashTips: 1_000m, taxedCash: 1_000m));

    /// <summary>Dana's $1,000 of pay on 11 August, after the 10 August deadline, which writes off July's shortfall.</summary>
    private static PayRun WriteOffAugust() =>
        Run("PR-002", new DateTime(Year, 8, 11),
            TipLine(Dana, 1_000m, [Tax("federal", 1_000m, 80m), Ss(1_000m, 62m, writtenOff: 43.53m), Mc(1_000m, 14.50m, writtenOff: 14.50m)]));

    [Fact]
    public void Line5bCarriesSocialSecurityTips()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 600m, [Tax("federal", 600m, 50m), Ss(600m, 37.20m, tipWages: 100m), Mc(600m, 8.70m, tipWages: 100m)],
                cashTips: 100m, taxedCash: 100m)));

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        Assert.Equal((500m, 62m), (Amount(lines, "5a wages"), Amount(lines, "5a")));
        Assert.Equal((100m, 12.40m), (Amount(lines, "5b wages"), Amount(lines, "5b")));
        Assert.Equal((600m, 17.40m), (Amount(lines, "5c wages"), Amount(lines, "5c")));
        Assert.Equal("Taxable social security tips", lines.Single(l => l.Line == "5b wages").Label);

        // Line 6 = 50.00 + 62.00 + 12.40 + 17.40; 37.20 and 8.70 withheld are exactly 600 x 6.2% and 600 x 1.45%.
        Assert.Equal(141.80m, Amount(lines, "6"));
        Assert.Equal(0m, Amount(lines, "7"));
        Assert.DoesNotContain(lines, l => l.Line == "9");
        Assert.Equal(141.80m, Amount(lines, "12"));
    }

    [Fact]
    public void AQuarterWithoutTipsHasNoTipLines()
    {
        var lines = UsFormFigures.Form941(Create(), Year, 3, Efw2TestCompany.Rates);

        Assert.DoesNotContain(lines, l => l.Line is "5b wages" or "5b" or "9");
        Assert.Equal(["1", "2", "3", "5a wages", "5a", "5c wages", "5c", "5d wages", "5d", "6", "7", "10", "12", "13"], lines.Select(l => l.Line));
    }

    [Fact]
    public void Line9IsTheUncollectedTax()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        data.PayRuns.Add(ShortJuly());
        data.PayRuns.Add(WriteOffAugust());

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        // 5a: 1,100 x 12.4% = 136.40; 5b: 1,000 x 12.4% = 124.00; 5c: 2,100 x 2.9% = 60.90; line 6 = 80.00 + 136.40 + 124.00 + 60.90.
        Assert.Equal(401.30m, Amount(lines, "6"));

        // The charged 68.20 + 62.00 and 15.95 + 14.50 are 2,100 x 6.2% and 2,100 x 1.45% exactly, so line 7 is 0.
        Assert.Equal(0m, Amount(lines, "7"));
        Assert.Equal(-58.03m, Amount(lines, "9"));
        Assert.Equal("Current quarter's adjustments for tips and group-term life insurance", lines.Single(l => l.Line == "9").Label);

        // Line 12 is what was withheld (80.00 + 24.67 + 62.00 + 1.45 + 14.50) and the employer's 68.20 + 62.00 + 15.95 + 14.50.
        Assert.Equal(343.27m, Amount(lines, "10"));
        Assert.Equal(343.27m, Amount(lines, "12"));

        // 15 July: 68.20 + 15.95 charged and the employer's 68.20 + 15.95; 11 August: 233.00 less the 58.03 written off.
        Assert.Equal(168.30m, Amount(lines, "B 2026-07-15"));
        Assert.Equal(174.97m, Amount(lines, "B 2026-08-11"));
        Assert.Equal(Amount(lines, "12"), Amount(lines, "B total"));
        Assert.Equal(Amount(lines, "12"), Amount(lines, "B month 1") + Amount(lines, "B month 2") + Amount(lines, "B month 3"));
    }

    [Fact]
    public void AdditionalMedicareNotCollectedIsOnLine9()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 6, 30),
            TipLine(Dana, 200_000m, [Tax("federal", 200_000m, 40_000m), Ss(184_500m, 11_439m), Mc(200_000m, 2_900m)])));

        // Over $200,000, the $1,000 of tips owe 9.00 of Additional Medicare that the pay could not cover.
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 8, 14),
            TipLine(Dana, 1_000m, [Tax("federal", 1_000m, 0m), Ss(0m, 0m), Mc(1_000m, 14.50m, tipWages: 1_000m, uncollected: 9m)],
                cashTips: 1_000m, taxedCash: 1_000m)));

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        Assert.Equal((1_000m, 9m), (Amount(lines, "5d wages"), Amount(lines, "5d")));

        // Line 7 measures the 14.50 withheld and the 9.00 dropped against 14.50 and line 5d's 9.00, and line 9 takes the 9.00 off.
        Assert.Equal(0m, Amount(lines, "7"));
        Assert.Equal(-9m, Amount(lines, "9"));
        Assert.Equal(29m, Amount(lines, "12"));
    }

    [Fact]
    public void ShortfallCollectedLaterIsNotOnLine9()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        data.PayRuns.Add(ShortJuly());
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 8, 10),
            TipLine(Dana, 1_000m,
                [Tax("federal", 1_000m, 80m), Ss(1_000m, 105.53m, collectedForEarlier: 43.53m), Mc(1_000m, 29m, collectedForEarlier: 14.50m)])));

        var third = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);
        var fourth = UsFormFigures.Form941(data, Year, 4, Efw2TestCompany.Rates);

        Assert.DoesNotContain(third, l => l.Line == "9");
        Assert.DoesNotContain(fourth, l => l.Line == "9");
        Assert.Equal(0m, Amount(third, "7"));

        // 80.00 withheld for income tax, 24.67 + 105.53 and 1.45 + 29.00 withheld, and the employer's 160.65: the 43.53 counts once, in July.
        Assert.Equal(401.30m, Amount(third, "12"));
        Assert.Equal(168.30m, Amount(third, "B 2026-07-15"));
        Assert.Equal(233m, Amount(third, "B 2026-08-10"));
        Assert.Equal(Amount(third, "12"), Amount(third, "B total"));
    }

    /// <summary>Dana's $100 of pay and $1,000 of cash tips with 43.53 of Social Security short and Medicare withheld in full.</summary>
    private static PayRunLine ShortSocialSecurity() =>
        TipLine(Dana, 1_100m,
            [Tax("federal", 1_100m, 0m), Ss(1_100m, 24.67m, tipWages: 1_000m, shortfall: 43.53m), Mc(1_100m, 15.95m, tipWages: 1_000m)],
            cashTips: 1_000m, taxedCash: 1_000m);

    private static PayRunLine CaseyPay(decimal wages, decimal federal) =>
        TipLine(Casey, wages, [Tax("federal", wages, federal), Ss(wages, Math.Round(wages * 0.062m, 2)), Mc(wages, Math.Round(wages * 0.0145m, 2))]);

    [Fact]
    public void ShortfallNoLaterPayWroteOffLapsesAtItsDeadline()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 7, 15), ShortSocialSecurity()));
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 10, 16), CaseyPay(1_000m, 100m)));

        var third = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);
        var fourth = UsFormFigures.Form941(data, Year, 4, Efw2TestCompany.Rates);

        // No pay collected the 43.53 by 10 August, so it is uncollected from then, in the third quarter.
        Assert.Equal(-43.53m, Amount(third, "9"));
        Assert.Equal(168.30m - 43.53m, Amount(third, "12"));
        Assert.DoesNotContain(fourth, l => l.Line == "9");
        Assert.Equal(253m, Amount(fourth, "12"));
        Assert.Equal(0m, UsFormFigures.TipAdjustmentHeldBack(data, Year, 3, Efw2TestCompany.Rates));
    }

    [Fact]
    public void ALapsedShortfallComesOffTheNextPayDayOnScheduleB()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 7, 15), ShortSocialSecurity()));
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 8, 14), CaseyPay(1_000m, 100m)));

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        // The 43.53 lapses on 10 August, a day with no pay, so it comes off 14 August's 253.00.
        Assert.Equal(168.30m, Amount(lines, "B 2026-07-15"));
        Assert.Equal(209.47m, Amount(lines, "B 2026-08-14"));
        Assert.Equal(377.77m, Amount(lines, "12"));
        Assert.Equal(Amount(lines, "12"), Amount(lines, "B total"));
    }

    [Fact]
    public void ADecemberShortfallLapsesAtYearEndAndComesOffTheLatestDaysFirst()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 10, 16), CaseyPay(1_000m, 100m)));
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 12, 4), ShortSocialSecurity()));
        data.PayRuns.Add(Run("PR-003", new DateTime(Year, 12, 11), CaseyPay(100m, 0m)));

        var fourth = UsFormFigures.Form941(data, Year, 4, Efw2TestCompany.Rates);

        // A December shortfall can be collected until 31 December, after the last pay day, so it takes 11 December's 15.30 and 28.23 of 4 December's 168.30.
        Assert.Equal(-43.53m, Amount(fourth, "9"));
        Assert.Equal(253m, Amount(fourth, "B 2026-10-16"));
        Assert.Equal(140.07m, Amount(fourth, "B 2026-12-04"));
        Assert.Equal(0m, Amount(fourth, "B 2026-12-11"));
        Assert.Equal(393.07m, Amount(fourth, "12"));
        Assert.Equal(Amount(fourth, "12"), Amount(fourth, "B total"));
    }

    [Fact]
    public void ALapseLargerThanTheQuartersTaxKeepsLine12AtZero()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 9, 20), ShortSocialSecurity()));
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 10, 16), CaseyPay(100m, 0m)));

        var fourth = UsFormFigures.Form941(data, Year, 4, Efw2TestCompany.Rates);

        // The 43.53 lapses on 10 October against 15.30 of fourth-quarter tax, so 15.30 comes off and 28.23 is held back for a 941-X.
        Assert.Equal(-15.30m, Amount(fourth, "9"));
        Assert.Equal(0m, Amount(fourth, "10"));
        Assert.Equal(0m, Amount(fourth, "12"));
        Assert.Equal(0m, Amount(fourth, "B 2026-10-16"));
        Assert.Equal(0m, Amount(fourth, "B total"));
        Assert.Equal(28.23m, UsFormFigures.TipAdjustmentHeldBack(data, Year, 4, Efw2TestCompany.Rates));
    }

    /// <summary>Dana's $1,000 of pay on 15 October, the first after July's shortfall, which writes it off.</summary>
    private static PayRun WriteOffOctober() =>
        Run("PR-003", new DateTime(Year, 10, 15),
            TipLine(Dana, 1_000m, [Tax("federal", 1_000m, 80m), Ss(1_000m, 62m, writtenOff: 43.53m), Mc(1_000m, 14.50m, writtenOff: 14.50m)]));

    /// <summary>Casey's $10,000 of pay on 11 September: 1,500.00 of income tax and 3,030.00 of liability in all.</summary>
    private static PayRun CaseySeptember() =>
        Run("PR-002", new DateTime(Year, 9, 11),
            TipLine(Casey, 10_000m, [Tax("federal", 10_000m, 1_500m), Ss(10_000m, 620m), Mc(10_000m, 145m)]));

    [Fact]
    public void AWriteOffInALaterQuarterStaysInTheQuarterItLapsed()
    {
        var data = NoRuns();
        data.PayRuns.Add(ShortJuly());
        var filed = UsFormFigures.MarkFiled(data, UsFormKind.Form941, Year, 3, null, UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates));

        data.PayRuns.Add(WriteOffOctober());
        var third = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);
        var fourth = UsFormFigures.Form941(data, Year, 4, Efw2TestCompany.Rates);

        Assert.Equal(-58.03m, Amount(third, "9"));
        Assert.DoesNotContain(fourth, l => l.Line == "9");
        Assert.Equal(233m, Amount(fourth, "12"));
        Assert.Empty(UsFormFigures.ChangedSinceFiled(data, filed, third, Efw2TestCompany.Rates));
    }

    [Fact]
    public void ALaterWriteOffComesOffTheMonthOnLine16()
    {
        var data = NoRuns();
        data.PayRuns.Add(ShortJuly());
        data.PayRuns.Add(CaseySeptember());
        data.PayRuns.Add(WriteOffOctober());

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        // The 58.03 lapses on 10 August, a month with no pay, so it comes off September's 3,030.00.
        Assert.Equal(168.30m, Amount(lines, "16 month 1"));
        Assert.Equal(0m, Amount(lines, "16 month 2"));
        Assert.Equal(2_971.97m, Amount(lines, "16 month 3"));
        Assert.Equal(Amount(lines, "12"), Amount(lines, "16 total"));
    }

    [Fact]
    public void ALaterWriteOffOnForm944ComesOffWhenItLapsed()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.FilesForm944 = true;
        data.PayRuns.Add(ShortJuly());
        data.PayRuns.Add(CaseySeptember());
        data.PayRuns.Add(WriteOffOctober());

        var monthly = UsFormFigures.Form944(data, Year, Efw2TestCompany.Rates);
        data.Settings.Company.UsPayroll.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        var semiweekly = UsFormFigures.Form944(data, Year, Efw2TestCompany.Rates);

        Assert.Equal(-58.03m, Amount(monthly, "6"));
        Assert.Equal((0m, 2_971.97m, 233m), (Amount(monthly, "13h"), Amount(monthly, "13i"), Amount(monthly, "13j")));
        Assert.Equal(Amount(monthly, "9"), Amount(monthly, "13m"));
        Assert.Equal((2_971.97m, 233m), (Amount(semiweekly, "945-A 2026-09-11"), Amount(semiweekly, "945-A 2026-10-15")));
        Assert.Equal(Amount(semiweekly, "9"), Amount(semiweekly, "945-A total"));
    }

    [Fact]
    public void MonthlyDepositorMonthGoesToZero()
    {
        var data = NoRuns();
        data.PayRuns.Add(ShortJuly());

        // 11 August: 14.70 of income tax and 7.65 each way on $100, a 30.00 month against the 58.03 written off.
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 8, 11),
            TipLine(Dana, 100m, [Tax("federal", 100m, 14.70m), Ss(100m, 6.20m, writtenOff: 43.53m), Mc(100m, 1.45m, writtenOff: 14.50m)])));
        data.PayRuns.Add(Run("PR-003", new DateTime(Year, 9, 11),
            TipLine(Casey, 10_000m, [Tax("federal", 10_000m, 1_500m), Ss(10_000m, 620m), Mc(10_000m, 145m)])));

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        Assert.Equal(168.30m, Amount(lines, "16 month 1"));
        Assert.Equal(0m, Amount(lines, "16 month 2"));

        // September's 3,030.00 less the 28.03 August could not absorb.
        Assert.Equal(3_001.97m, Amount(lines, "16 month 3"));
        Assert.Equal(3_170.27m, Amount(lines, "12"));
        Assert.Equal(Amount(lines, "12"), Amount(lines, "16 total"));
    }

    [Fact]
    public void Form944CarriesTips()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.FilesForm944 = true;
        data.Settings.Company.UsPayroll.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        data.PayRuns.Add(ShortJuly());
        data.PayRuns.Add(WriteOffAugust());

        var lines = UsFormFigures.Form944(data, Year, Efw2TestCompany.Rates);

        Assert.Equal((1_100m, 136.40m), (Amount(lines, "4a wages"), Amount(lines, "4a")));
        Assert.Equal((1_000m, 124m), (Amount(lines, "4b wages"), Amount(lines, "4b")));
        Assert.Equal((2_100m, 60.90m), (Amount(lines, "4c wages"), Amount(lines, "4c")));
        Assert.Equal(321.30m, Amount(lines, "4e"));
        Assert.Equal(401.30m, Amount(lines, "5"));
        Assert.Equal(-58.03m, Amount(lines, "6"));
        Assert.Equal(343.27m, Amount(lines, "9"));
        Assert.Equal(168.30m, Amount(lines, "945-A 2026-07-15"));
        Assert.Equal(174.97m, Amount(lines, "945-A 2026-08-11"));
        Assert.Equal(Amount(lines, "9"), Amount(lines, "945-A total"));

        // Line 6's tip part is not a fractions-of-cents figure, so it is no reason to check the amounts typed.
        Assert.False(UsFormFigures.FractionsOfCentsLookOff(data, Year, null, Amount(lines, "6"), Efw2TestCompany.Rates));
    }

    [Fact]
    public void Form944Line13CarriesTheAdjustmentToTheNextMonth()
    {
        var data = NoRuns();
        data.Settings.Company.UsPayroll!.FilesForm944 = true;
        data.PayRuns.Add(ShortJuly());
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 8, 11),
            TipLine(Dana, 100m, [Tax("federal", 100m, 14.70m), Ss(100m, 6.20m, writtenOff: 43.53m), Mc(100m, 1.45m, writtenOff: 14.50m)])));
        data.PayRuns.Add(Run("PR-003", new DateTime(Year, 9, 11),
            TipLine(Casey, 10_000m, [Tax("federal", 10_000m, 1_500m), Ss(10_000m, 620m), Mc(10_000m, 145m)])));

        var lines = UsFormFigures.Form944(data, Year, Efw2TestCompany.Rates);

        Assert.Equal(168.30m, Amount(lines, "13g"));
        Assert.Equal(0m, Amount(lines, "13h"));
        Assert.Equal(3_001.97m, Amount(lines, "13i"));
        Assert.Equal(Amount(lines, "9"), Amount(lines, "13m"));
    }

    [Fact]
    public void UntaxedTipsStayOffEveryForm()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 1_019.99m,
                [Tax("federal", 1_000m, 80m), Ss(1_000m, 62m), Mc(1_000m, 14.50m), Tax("futa", 1_000m, 0m, 6m), Tax("sui:OH", 1_000m, 0m, 27m)],
                cashTips: 19.99m)));

        var form941 = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);
        var form940 = UsFormFigures.Form940(data, Year, Efw2TestCompany.Rates);
        var ohio = UsFormFigures.StateQuarter(data, "OH", Year, 3, UsFormKind.StateUnemployment, Efw2TestCompany.Rates);

        Assert.Equal(1_000m, Amount(form941, "2"));
        Assert.Equal(1_000m, Amount(form941, "5a wages"));
        Assert.DoesNotContain(form941, l => l.Line is "5b wages" or "5b" or "9");
        Assert.Equal(1_000m, Amount(form941, "5c wages"));
        Assert.Equal(1_000m, Amount(form940, "3"));
        Assert.Equal(0m, Amount(form940, "4"));
        Assert.Equal(1_000m, Amount(ohio, "unemployment gross"));
    }

    [Fact]
    public void TipsAreFutaWages()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 7_500m,
                [Tax("federal", 7_500m, 900m), Ss(7_500m, 465m, tipWages: 500m), Mc(7_500m, 108.75m, tipWages: 500m), Tax("futa", 7_000m, 0m, 42m)],
                cardTips: 500m, taxedCard: 500m)));

        var lines = UsFormFigures.Form940(data, Year, Efw2TestCompany.Rates);

        Assert.Equal(7_500m, Amount(lines, "3"));
        Assert.Equal(0m, Amount(lines, "4"));
        Assert.Equal(500m, Amount(lines, "5"));
        Assert.Equal(7_000m, Amount(lines, "7"));
        Assert.Equal(42m, Amount(lines, "8"));
    }
}
