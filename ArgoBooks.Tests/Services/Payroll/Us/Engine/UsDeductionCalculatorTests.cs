using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

// Limits from the 2026-07 edition: 401(k) 24,500 + 8,000; SIMPLE 17,000 + 4,000; HSA 4,400 or 8,750 + 1,000 at 55; Roth threshold 150,000.
public class UsDeductionCalculatorTests
{
    private static UsPayrollRateTable Rates => UsTestEditions.Load("2026-07");

    private static UsDeduction Deduction(UsDeductionKind kind, decimal amount, bool percent = false,
        UsHsaCoverage coverage = UsHsaCoverage.SelfOnly) =>
        new() { Kind = kind, Amount = amount, IsPercentOfGross = percent, HsaCoverage = coverage };

    private static UsYearToDate Deducted(UsDeductionKind kind, decimal amount, decimal employerHsa = 0m) => new()
    {
        Deductions = new Dictionary<UsDeductionKind, decimal> { [kind] = amount },
        EmployerHsa = employerHsa,
    };

    private static List<UsDeductionLine> Calculate(UsEmployee us, decimal gross, UsYearToDate? ytd = null, decimal employerHsa = 0m,
        decimal priorYearWages = 0m, int? employees = null) =>
        UsDeductionCalculator.Calculate(us, gross, Rates, ytd ?? new UsYearToDate(), employerHsa, priorYearWages, employees);

    [Fact]
    public void A401kReachingItsLimitMidPayDeductsOnlyTheRemainder()
    {
        var us = new UsEmployee { Deductions = [Deduction(UsDeductionKind.Traditional401k, 500m)] };

        var line = Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.Traditional401k, 24300m)));

        Assert.Equal(200m, line.Amount);
    }

    [Fact]
    public void A401kCatchUpRaisesTheLimitAt50()
    {
        // 24,500 + 8,000 = 32,500, so the whole 500 fits after 24,300.
        var us = new UsEmployee { Age50OrOlder = true, Deductions = [Deduction(UsDeductionKind.Traditional401k, 500m)] };

        Assert.Equal(500m, Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.Traditional401k, 24300m))).Amount);
    }

    [Theory]
    [InlineData(150000.01, 200)]
    [InlineData(150000, 500)]
    public void NoPreTaxCatchUpPastTheRothThreshold(double priorYearWages, double expected)
    {
        var us = new UsEmployee { Age50OrOlder = true, Deductions = [Deduction(UsDeductionKind.Traditional401k, 500m)] };

        var line = Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.Traditional401k, 24300m), priorYearWages: (decimal)priorYearWages));

        Assert.Equal((decimal)expected, line.Amount);
    }

    [Fact]
    public void ASimpleIraStopsAtItsLimitWithTheCatchUp()
    {
        // 17,000 + 4,000 = 21,000; 20,900 already in leaves 100.
        var us = new UsEmployee { Age50OrOlder = true, Deductions = [Deduction(UsDeductionKind.SimpleIra, 500m)] };

        Assert.Equal(100m, Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.SimpleIra, 20900m))).Amount);
    }

    [Fact]
    public void ASimpleIraKeepsItsCatchUpPastTheRothThreshold()
    {
        // 26 U.S.C. 414(v)(7)(C) leaves SIMPLE plans out of the Roth-only rule, so the limit stays 21,000 and 100 still fits.
        var us = new UsEmployee { Age50OrOlder = true, Deductions = [Deduction(UsDeductionKind.SimpleIra, 500m)] };

        var line = Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.SimpleIra, 20900m), priorYearWages: 150000.01m));

        Assert.Equal(100m, line.Amount);
    }

    [Theory]
    [InlineData(false, 18000, 100)]
    [InlineData(true, 21900, 50)]
    public void AnEmployerWith25OrFewerEmployeesGetsTheHigherSimpleIraLimit(bool age50, double before, double expected)
    {
        // Notice 2025-67: 18,100 for certain eligible employers, and a catch-up of 3,850 at 50: 18,100 + 3,850 = 21,950.
        var us = new UsEmployee { Age50OrOlder = age50, Deductions = [Deduction(UsDeductionKind.SimpleIra, 500m)] };

        var line = Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.SimpleIra, (decimal)before), employees: 25));

        Assert.Equal((decimal)expected, line.Amount);
    }

    [Fact]
    public void AnEmployerWithMoreThan25EmployeesKeepsTheUsualSimpleIraLimit()
    {
        // 17,000 + 4,000 = 21,000; 20,900 already in leaves 100.
        var us = new UsEmployee { Age50OrOlder = true, Deductions = [Deduction(UsDeductionKind.SimpleIra, 500m)] };

        Assert.Equal(100m, Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.SimpleIra, 20900m), employees: 26)).Amount);
    }

    [Theory]
    [InlineData("2026-07", 18100, 3850)]
    [InlineData("2027-01", 19100, 3850)]
    public void TheEditionsHoldTheSmallEmployerSimpleIraFigures(string edition, double annual, double catchUp)
    {
        // Notice 2025-67 and Notice 2026-66: section 408(p)(2)(E)(i)(I) or (II) and section 414(v)(2)(B)(iii).
        UsDeductionLimit simple = UsTestEditions.Load(edition).Deductions.Limits[UsDeductionKind.SimpleIra];

        Assert.Equal((decimal)annual, simple.SmallEmployerAnnual);
        Assert.Equal((decimal)catchUp, simple.SmallEmployerCatchUp);
        Assert.Equal(25, simple.SmallEmployerMaxEmployees);
    }

    [Theory]
    [InlineData(UsHsaCoverage.SelfOnly, false, 4400)]
    [InlineData(UsHsaCoverage.Family, false, 8750)]
    [InlineData(UsHsaCoverage.SelfOnly, true, 5400)]
    [InlineData(UsHsaCoverage.Family, true, 9750)]
    public void AnHsaStopsAtItsCoverageLimit(UsHsaCoverage coverage, bool age55, double expected)
    {
        var us = new UsEmployee { Age55OrOlder = age55, Deductions = [Deduction(UsDeductionKind.Hsa, 10000m, coverage: coverage)] };

        Assert.Equal((decimal)expected, Assert.Single(Calculate(us, 20000m)).Amount);
    }

    [Fact]
    public void TheHsaCatchUpWaitsFor55()
    {
        var us = new UsEmployee { Age50OrOlder = true, Deductions = [Deduction(UsDeductionKind.Hsa, 10000m)] };

        Assert.Equal(4400m, Assert.Single(Calculate(us, 20000m)).Amount);
    }

    [Fact]
    public void TheEmployersHsaContributionsUseUpTheSameLimit()
    {
        // 4,400 - 4,000 already paid in by the employer - 100 this pay = 300 left.
        var us = new UsEmployee { Deductions = [Deduction(UsDeductionKind.Hsa, 500m)] };

        var line = Assert.Single(Calculate(us, 2000m, new UsYearToDate { EmployerHsa = 4000m }, employerHsa: 100m));

        Assert.Equal(300m, line.Amount);
    }

    [Fact]
    public void APercentOfGrossRoundsToTheCent()
    {
        // 5% of 1,234.57 = 61.7285.
        var us = new UsEmployee { Deductions = [Deduction(UsDeductionKind.Traditional401k, 5m, percent: true)] };

        Assert.Equal(61.73m, Assert.Single(Calculate(us, 1234.57m)).Amount);
    }

    [Fact]
    public void AHealthPremiumHasNoYearlyLimit()
    {
        var us = new UsEmployee { Deductions = [Deduction(UsDeductionKind.Section125Health, 1000m)] };

        Assert.Equal(1000m, Assert.Single(Calculate(us, 2000m, Deducted(UsDeductionKind.Section125Health, 50000m))).Amount);
    }

    [Fact]
    public void DeductionsStopAtTheGrossPayLeft()
    {
        var us = new UsEmployee
        {
            Deductions = [Deduction(UsDeductionKind.Traditional401k, 1500m), Deduction(UsDeductionKind.Section125Health, 1000m)],
        };

        Assert.Equal([1500m, 500m], Calculate(us, 2000m).Select(d => d.Amount).ToArray());
    }

    [Fact]
    public void TwoDeductionsOfOneKindShareItsLimit()
    {
        var us = new UsEmployee
        {
            Deductions = [Deduction(UsDeductionKind.Traditional401k, 300m), Deduction(UsDeductionKind.Traditional401k, 300m)],
        };

        Assert.Equal([300m, 200m], Calculate(us, 2000m, Deducted(UsDeductionKind.Traditional401k, 24000m)).Select(d => d.Amount).ToArray());
    }

    [Fact]
    public void DeductionsComeOffRegularPayBeforeTheBonus()
    {
        // 800 of 401(k) against 500 regular and 1,000 bonus: regular 0, bonus 700 for federal; Social Security keeps both.
        UsDeductionLine[] lines = [new UsDeductionLine { Kind = UsDeductionKind.Traditional401k, Amount = 800m }];

        UsWages federal = UsDeductionCalculator.TaxableWages(Rates, lines, 500m, 1000m, UsTaxKind.Federal);
        UsWages socialSecurity = UsDeductionCalculator.TaxableWages(Rates, lines, 500m, 1000m, UsTaxKind.SocialSecurity);

        Assert.Equal(new UsWages(0m, 700m), federal);
        Assert.Equal(new UsWages(500m, 1000m), socialSecurity);
    }

    [Fact]
    public void AStateOverrideChangesOnlyTheColumnsItNames()
    {
        UsStateRates state = JsonSerializer.Deserialize<UsStateRates>(
            """{ "state": "PA", "deductionTaxability": { "Traditional401k": { "state": false } } }""", UsRateJson.Options)!;
        UsDeductionRules rules = Rates.Deductions;

        Assert.False(UsDeductionCalculator.Lowers(rules, state, UsDeductionKind.Traditional401k, UsTaxKind.State));
        Assert.True(UsDeductionCalculator.Lowers(rules, state, UsDeductionKind.Traditional401k, UsTaxKind.Local));
        Assert.True(UsDeductionCalculator.Lowers(rules, state, UsDeductionKind.Traditional401k, UsTaxKind.Federal));
        Assert.True(UsDeductionCalculator.Lowers(rules, null, UsDeductionKind.Traditional401k, UsTaxKind.State));
        Assert.True(UsDeductionCalculator.Lowers(rules, state, UsDeductionKind.Hsa, UsTaxKind.State));
    }

    [Fact]
    public void AKindTheEditionDoesNotListLowersNothing()
    {
        Assert.False(UsDeductionCalculator.Lowers(new UsDeductionRules(), null, UsDeductionKind.Hsa, UsTaxKind.Federal));
    }
}
