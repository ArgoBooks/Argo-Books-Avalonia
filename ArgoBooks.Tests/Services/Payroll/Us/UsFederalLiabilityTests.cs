using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>The liability lines of Forms 941, 944 and 940 on hand-made 2026 pay runs: line 7 and 6 for fractions of cents, 941 line 16, Schedule B, 944 line 13 and 940 Part 5.</summary>
public class UsFederalLiabilityTests
{
    private const int Year = Efw2TestCompany.Year;

    private static decimal Line(IReadOnlyList<UsFormLine> lines, string line) => lines.Single(l => l.Line == line).Amount;

    private static CompanyData Empty()
    {
        var data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        return data;
    }

    /// <summary>$10,000 of wages with $1,500 withheld: a liability of 1,500 + 1,240 + 290 = 3,030.00.</summary>
    private static PayRun Big(string id, DateTime payDate) =>
        Efw2TestCompany.Run(id, payDate,
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 10_000m,
                [Efw2TestCompany.Tax("federal", 10_000m, 1_500m), Efw2TestCompany.Tax("social-security", 10_000m, 620m, 620m),
                    Efw2TestCompany.Tax("medicare", 10_000m, 145m, 145m)],
                []));

    /// <summary>Two employees on $1,000.10 each, whose Social Security rounds up a cent each pay against the quarter's total.</summary>
    private static PayRun Rounded(string id, DateTime payDate)
    {
        PayRunLine Pay(string employeeId, string name) =>
            Efw2TestCompany.Line(employeeId, name, 1_000.10m,
                [Efw2TestCompany.Tax("federal", 1_000.10m, 100m), Efw2TestCompany.Tax("social-security", 1_000.10m, 62.01m, 62.01m),
                    Efw2TestCompany.Tax("medicare", 1_000.10m, 14.50m, 14.50m)],
                []);

        return Efw2TestCompany.Run(id, payDate, Pay("EMP-001", "Casey R Jones"), Pay("EMP-002", "Dana Smith Jr."));
    }

    [Fact]
    public void Form941Line7BringsLine12ToWhatWasWithheldAndDeposited()
    {
        var data = Empty();
        data.PayRuns.Add(Rounded("PR-001", new DateTime(Year, 8, 14)));
        var irs = UsRemittances.Owed(data, new DateTime(Year, 8, 20)).Single(o => o.AgencyId == "irs");
        UsRemittances.Record(data, irs, new DateTime(Year, 8, 20));

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        // 5a: 2,000.20 x 0.124 = 248.02; 5c: 2,000.20 x 0.029 = 58.01; line 6 = 200.00 + 248.02 + 58.01.
        Assert.Equal(506.03m, Line(lines, "6"));

        // Pub. 15 section 13: 124.02 Social Security withheld against 2,000.20 x 0.062 = 124.01, and Medicare 29.00 against 29.00.
        Assert.Equal(0.01m, Line(lines, "7"));
        Assert.Equal(506.04m, Line(lines, "10"));
        Assert.Equal(506.04m, Line(lines, "12"));
        Assert.Equal(Line(lines, "12"), Line(lines, "13"));
    }

    [Fact]
    public void Form941Line16SplitsAMonthlyDepositorsQuarterByMonth()
    {
        var data = Empty();
        data.PayRuns.Add(Big("PR-001", new DateTime(Year, 7, 17)));
        data.PayRuns.Add(Big("PR-002", new DateTime(Year, 8, 14)));
        data.PayRuns.Add(Big("PR-003", new DateTime(Year, 9, 11)));

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        Assert.Equal(3_030m, Line(lines, "16 month 1"));
        Assert.Equal(3_030m, Line(lines, "16 month 2"));
        Assert.Equal(3_030m, Line(lines, "16 month 3"));

        // The Form 941 instructions: the total liability for the quarter on line 16 must equal line 12.
        Assert.Equal(9_090m, Line(lines, "16 total"));
        Assert.Equal(Line(lines, "12"), Line(lines, "16 total"));
        Assert.DoesNotContain(lines, l => l.Line.StartsWith("B ", StringComparison.Ordinal));
    }

    [Fact]
    public void Form941Line16IsLeftOffUnderTwentyFiveHundred()
    {
        var lines = UsFormFigures.Form941(Efw2TestCompany.Create(), Year, 3, Efw2TestCompany.Rates);

        Assert.True(Line(lines, "12") < 2_500m);
        Assert.DoesNotContain(lines, l => l.Line.StartsWith("16 ", StringComparison.Ordinal));
    }

    [Fact]
    public void ScheduleBTakesOverOnceTheNextDayRuleMakesAMonthlyDepositorSemiweekly()
    {
        var data = Empty();
        data.PayRuns.Add(Big("PR-001", new DateTime(Year, 5, 15)));
        data.PayRuns.Add(Efw2TestCompany.Run("PR-002", new DateTime(Year, 7, 17),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 300_000m, [Efw2TestCompany.Tax("federal", 300_000m, 100_000m)], [])));
        data.PayRuns.Add(Big("PR-003", new DateTime(Year, 8, 14)));
        data.PayRuns.Add(Big("PR-004", new DateTime(Year, 10, 16)));

        var second = UsFormFigures.Form941(data, Year, 2, Efw2TestCompany.Rates);
        var third = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);
        var fourth = UsFormFigures.Form941(data, Year, 4, Efw2TestCompany.Rates);

        // Pub. 15 section 11: $100,000 owed on 17 July makes the employer semiweekly from the next day, so Schedule B replaces line 16.
        Assert.Contains(second, l => l.Line == "16 total");
        Assert.DoesNotContain(second, l => l.Line.StartsWith("B ", StringComparison.Ordinal));
        Assert.Equal(100_000m, Line(third, "B 2026-07-17"));
        Assert.Equal(Line(third, "12"), Line(third, "B total"));
        Assert.DoesNotContain(third, l => l.Line.StartsWith("16 ", StringComparison.Ordinal));
        Assert.Equal(Line(fourth, "12"), Line(fourth, "B total"));
    }

    [Fact]
    public void ANextDayDayLastYearMakesThisYearsFirstQuarterAScheduleBQuarter()
    {
        var data = Empty();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 11, 13),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 300_000m, [Efw2TestCompany.Tax("federal", 300_000m, 100_000m)], [])));
        data.PayRuns.Add(Big("PR-002", new DateTime(Year + 1, 2, 12)));

        var first = UsFormFigures.Form941(data, Year + 1, 1, Efw2TestCompany.Rates);

        // Pub. 15 section 11: a monthly depositor stays semiweekly through the calendar year after the $100,000 day.
        Assert.Equal(3_030m, Line(first, "B 2027-02-12"));
        Assert.Equal(Line(first, "12"), Line(first, "B total"));
        Assert.DoesNotContain(first, l => l.Line.StartsWith("16 ", StringComparison.Ordinal));
    }

    [Fact]
    public void Form944Line6AndLine13GiveTheYearsLiabilityByMonth()
    {
        var data = Empty();
        data.Settings.Company.UsPayroll!.FilesForm944 = true;
        data.PayRuns.Add(Rounded("PR-001", new DateTime(Year, 2, 13)));
        data.PayRuns.Add(Big("PR-002", new DateTime(Year, 11, 13)));

        var lines = UsFormFigures.Form944(data, Year, Efw2TestCompany.Rates);

        // 4a: 12,000.20 x 0.124 = 1,488.02; 4c: 12,000.20 x 0.029 = 348.01; line 5 = 1,700.00 + 1,488.02 + 348.01.
        Assert.Equal(3_536.03m, Line(lines, "5"));

        // 744.02 Social Security withheld against 12,000.20 x 0.062 = 744.01, and Medicare 174.00 against 174.00.
        Assert.Equal(0.01m, Line(lines, "6"));
        Assert.Equal(3_536.04m, Line(lines, "7"));
        Assert.Equal(3_536.04m, Line(lines, "9"));

        Assert.Equal(506.04m, Line(lines, "13b"));
        Assert.Equal(3_030m, Line(lines, "13k"));
        Assert.Equal(0m, Line(lines, "13a"));
        Assert.Equal(Line(lines, "9"), Line(lines, "13m"));
        Assert.Equal(13, lines.Count(l => l.Line.StartsWith("13", StringComparison.Ordinal)));
    }

    [Fact]
    public void ASemiweeklyForm944FilerGetsForm945AInsteadOfLine13()
    {
        var data = Empty();
        data.Settings.Company.UsPayroll!.FilesForm944 = true;
        data.PayRuns.Add(Big("PR-001", new DateTime(Year, 5, 15)));
        data.PayRuns.Add(Efw2TestCompany.Run("PR-002", new DateTime(Year, 7, 17),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 300_000m, [Efw2TestCompany.Tax("federal", 300_000m, 100_000m)], [])));
        data.PayRuns.Add(Big("PR-003", new DateTime(Year, 8, 14)));

        var lines = UsFormFigures.Form944(data, Year, Efw2TestCompany.Rates);

        // The Form 944 instructions: a semiweekly schedule depositor completes Form 945-A instead of line 13, and its line M must equal line 9.
        Assert.Equal(3_030m, Line(lines, "945-A 2026-05-15"));
        Assert.Equal(100_000m, Line(lines, "945-A 2026-07-17"));
        Assert.Equal(3_030m, Line(lines, "945-A month 5"));
        Assert.Equal(100_000m, Line(lines, "945-A month 7"));
        Assert.Equal(3_030m, Line(lines, "945-A month 8"));
        Assert.Equal(0m, Line(lines, "945-A month 1"));
        Assert.Equal(Line(lines, "9"), Line(lines, "945-A total"));
        Assert.DoesNotContain(lines, l => l.Line.StartsWith("13", StringComparison.Ordinal));
    }

    [Fact]
    public void Line7BeyondWhatRoundingExplainsIsFlaggedForChecking()
    {
        var data = Empty();
        data.PayRuns.Add(Rounded("PR-001", new DateTime(Year, 8, 14)));
        var rounded = Line(UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates), "7");

        Assert.False(UsFormFigures.FractionsOfCentsLookOff(data, Year, 3, rounded, Efw2TestCompany.Rates));

        // Earlier this year Social Security typed as 62.00 instead of 620.00 on $10,000 of wages.
        data.Employees.Single(e => e.Id == "EMP-002").EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 7, 31),
            GrossPay = 10_000m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "social-security", TaxableWages = 10_000m, Withheld = 62m },
                new UsTaxAmount { Code = "medicare", TaxableWages = 10_000m, Withheld = 145m },
            ],
        };
        var mistyped = Line(UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates), "7");

        Assert.Equal(-557.99m, mistyped);
        Assert.True(UsFormFigures.FractionsOfCentsLookOff(data, Year, 3, mistyped, Efw2TestCompany.Rates));
        Assert.True(UsFormFigures.FractionsOfCentsLookOff(data, Year, null,
            Line(UsFormFigures.Form944(data, Year, Efw2TestCompany.Rates), "6"), Efw2TestCompany.Rates));
    }

    [Fact]
    public void Form940Part5GivesEachQuartersFutaLiabilityWithTheCreditReductionInTheFourth()
    {
        PayRunLine California(string id, decimal wages) =>
            Efw2TestCompany.Line(id, id, wages,
                [Efw2TestCompany.Tax("futa", wages, 0m, Math.Round(wages * 0.006m, 2)), Efw2TestCompany.Tax("sui:CA", wages, 0m, 0m)],
                [], province: "CA");

        var data = new CompanyData();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 2, 13),
            California("EMP-001", 4_000m), California("EMP-002", 4_000m), California("EMP-003", 4_000m), California("EMP-004", 4_000m)));
        data.PayRuns.Add(Efw2TestCompany.Run("PR-002", new DateTime(Year, 8, 14),
            California("EMP-001", 3_000m), California("EMP-002", 3_000m), California("EMP-003", 3_000m), California("EMP-004", 3_000m)));

        var lines = UsFormFigures.Form940(data, Year, Efw2TestCompany.Rates);

        // 28,000 of FUTA wages: 168.00 at 0.6%, and California's 0.015 credit reduction of 420.00.
        Assert.Equal(588m, Line(lines, "12"));
        Assert.Equal(96m, Line(lines, "16a")); // 16,000 x 0.006
        Assert.Equal(0m, Line(lines, "16b"));
        Assert.Equal(72m, Line(lines, "16c")); // 12,000 x 0.006
        Assert.Equal(420m, Line(lines, "16d"));
        Assert.Equal(588m, Line(lines, "17"));
    }

    [Fact]
    public void Form940Part5IsLeftOffAtFiveHundredOrLess()
    {
        var lines = UsFormFigures.Form940(Efw2TestCompany.Create(), Year, Efw2TestCompany.Rates);

        Assert.DoesNotContain(lines, l => l.Line.StartsWith("16", StringComparison.Ordinal) || l.Line == "17");
    }
}
