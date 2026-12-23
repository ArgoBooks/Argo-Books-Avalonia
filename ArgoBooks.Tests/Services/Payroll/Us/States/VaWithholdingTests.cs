using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are the guide's worked examples (Rev. 10/26 p22 and the 2027 table's example) and hand arithmetic on its formula: T = G x P - (deduction + E1 x 930 + E2 x 800), W rounded to a whole dollar, then W / P to cents.
public class VaWithholdingTests
{
    private static readonly UsStateRates Rates = UsTestEditions.Load("2026-07").States["VA"][0];
    private static readonly UsStateRates Rates2027 = UsTestEditions.Load("2027-01").States["VA"][0];

    private static UsStateForm Form(int personal, int ageBlind = 0) => new()
    {
        Fields = new Dictionary<string, string>
        {
            ["personalExemptions"] = personal.ToString(),
            ["ageBlindExemptions"] = ageBlind.ToString(),
        },
    };

    private static decimal Tax(decimal wages, int periods, UsStateForm form, decimal supplemental = 0m, UsStateRates? rates = null,
        bool flatRateAllowed = true) =>
        new VaWithholding().Withhold(new UsStateWithholdingInput(rates ?? Rates, wages, supplemental, periods,
            new DateTime(2026, 7, 15), form, new UsW4(), 0m, 0m, 0m, 0m, true, "VA", FlatRateAllowed: flatRateAllowed));

    [Fact]
    public void IsImplemented_AndNamesTheCertificateFields()
    {
        var va = new VaWithholding();
        Assert.True(va.IsImplemented);
        Assert.Equal(["personalExemptions", "ageBlindExemptions"], va.FormFields.Select(f => f.Key));
    }

    [Fact]
    public void GuideExample_2026_SemiMonthly2649With5Exemptions()
    {
        // Guide p22: 63,576 - 13,400 = 50,176; 720 + 5.75% x 33,176 = 2,628; 2,628 / 24 = 109.50
        Assert.Equal(109.50m, Tax(2649m, 24, Form(5)));
    }

    [Fact]
    public void GuideExample_2027_SemiMonthly2649With5Exemptions()
    {
        // 2027 table example: 63,576 - 13,850 = 49,726; 720 + 5.75% x 32,726 = 2,602; 2,602 / 24 = 108.42
        Assert.Equal(108.42m, Tax(2649m, 24, Form(5), rates: Rates2027));
    }

    [Theory]
    // Weekly 800, 1 exemption: A 41,600; T 41,600 - 9,680 = 31,920; 720 + 5.75% x 14,920 = 1,577.90 -> 1,578; / 52
    [InlineData(800, 52, 1, 0, 30.35)]
    // Biweekly 1,500, 2 personal + 1 age/blind: A 39,000; T 39,000 - 11,410 = 27,590; 720 + 5.75% x 10,590 = 1,328.93 -> 1,329; / 26
    [InlineData(1500, 26, 2, 1, 51.12)]
    // Monthly 5,000, 3 exemptions: A 60,000; T 60,000 - 11,540 = 48,460; 720 + 5.75% x 31,460 = 2,528.95 -> 2,529; / 12
    [InlineData(5000, 12, 3, 0, 210.75)]
    // Weekly 300, 1 exemption, 5% bracket: A 15,600; T 5,920; 120 + 5% x 920 = 166; / 52
    [InlineData(300, 52, 1, 0, 3.19)]
    // Weekly 250, 1 exemption, 3% bracket: A 13,000; T 3,320; 60 + 3% x 320 = 69.60 -> 70; / 52
    [InlineData(250, 52, 1, 0, 1.35)]
    // Weekly 200, 1 exemption, 2% bracket: A 10,400; T 720; 2% x 720 = 14.40 -> 14; / 52
    [InlineData(200, 52, 1, 0, 0.27)]
    // Weekly 150, 1 exemption: A 7,800 is below 9,680, so nothing is withheld
    [InlineData(150, 52, 1, 0, 0)]
    // Annual 200,000, 1 exemption, top bracket: T 190,320; 720 + 5.75% x 173,320 = 10,685.90 -> 10,686; / 1
    [InlineData(200000, 1, 1, 0, 10686.00)]
    // Semimonthly 2,000, no exemptions: A 48,000; T 39,250; 720 + 5.75% x 22,250 = 1,999.375 -> 1,999; / 24
    [InlineData(2000, 24, 0, 0, 83.29)]
    // Weekly 1,000, no certificate (0 exemptions): A 52,000; T 43,250; 720 + 5.75% x 26,250 = 2,229.375 -> 2,229; / 52
    [InlineData(1000, 52, 0, 0, 42.87)]
    public void Formula_MatchesHandArithmetic(decimal wages, int periods, int personal, int ageBlind, double expected)
    {
        Assert.Equal(Math.Round((decimal)expected, 2), Tax(wages, periods, Form(personal, ageBlind)));
    }

    [Fact]
    public void Weekly800_2027_UsesTheHigherStandardDeduction()
    {
        // A 41,600; T 41,600 - 10,130 = 31,470; 720 + 5.75% x 14,470 = 1,552.03 -> 1,552; / 52 = 29.85
        Assert.Equal(29.85m, Tax(800m, 52, Form(1), rates: Rates2027));
    }

    [Fact]
    public void SupplementalWithRegularWages_IsAddedToTheGrossWages()
    {
        // Guide, Vacation Pay and Bonuses: biweekly 3,000, 1 exemption: A 78,000; T 68,320; 720 + 5.75% x 51,320 = 3,670.90 -> 3,671; / 26 = 141.19
        Assert.Equal(141.19m, Tax(2000m, 26, Form(1), 1000m));

        // Biweekly 1,000, 1 exemption: A 26,000; T 16,320; 120 + 5% x 11,320 = 686; / 26 = 26.38, where 2.69 plus 5.75% of the bonus would be 31.44
        Assert.Equal(26.38m, Tax(500m, 26, Form(1), 500m));
    }

    [Fact]
    public void SupplementalWithNoRegularTax_UsesTheDifferenceMethod()
    {
        // No regular wages: tax on 5,000 biweekly 1 exemption: A 130,000; T 120,320; 720 + 5.75% x 103,320 = 6,660.90 -> 6,661; / 26 = 256.19; less the tax on nothing, 0
        Assert.Equal(256.19m, Tax(0m, 26, Form(1), 5000m, flatRateAllowed: false));
    }

    [Fact]
    public void EngineRun_ShowsStateAndUnemploymentCrossingTheWageBase_WithNoPrograms()
    {
        // Biweekly 3,000, 2 exemptions: A 78,000; T 78,000 - 10,610 = 67,390; 720 + 5.75% x 50,390 = 3,617.43 -> 3,617; / 26 = 139.12.
        // Unemployment: 8,000 - 7,500 earlier = 500 taxable x 2.5% = 12.50.
        Employee employee = Employee("VA", us: new UsEmployee { StateForm = Form(2) });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:VA", TaxableWages = 7500m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        UsPayResult result = new UsPayrollEngine(new UsStateWithholdingRegistry())
            .Calculate(Input(employee, rates, 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:VA");
        Assert.Equal(139.12m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:VA");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(12.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
    }
}
