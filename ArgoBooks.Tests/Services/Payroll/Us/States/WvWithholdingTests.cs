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

// The guides (IT-100.2A tables, March 2026) carry no worked examples, so each expectation is hand arithmetic on the published percentage tables, rounded to a whole dollar as the state's page says.
public class WvWithholdingTests
{
    private static readonly UsStateRates Rates = UsTestEditions.Load("2026-07").States["WV"][0];

    private static UsStateForm Form(int exemptions, bool lowerRate = false) => new()
    {
        Fields = new Dictionary<string, string>
        {
            ["exemptions"] = exemptions.ToString(),
            ["lowerRate"] = lowerRate ? "true" : "false",
        },
    };

    private static decimal Tax(decimal wages, int periods, UsStateForm form, decimal supplemental = 0m) =>
        new WvWithholding().Withhold(new UsStateWithholdingInput(Rates, wages, supplemental, periods, new DateTime(2026, 7, 15),
            form, new UsW4(), 0m, 0m, 0m, 0m, true, "WV"));

    [Fact]
    public void IsImplemented_AndNamesTheCertificateFields()
    {
        var wv = new WvWithholding();
        Assert.True(wv.IsImplemented);
        Assert.Equal(["exemptions", "lowerRate"], wv.FormFields.Select(f => f.Key));
    }

    [Theory]
    // Table 1 weekly two earner, 1,000 - 2 x 38.46 = 923.08; over 866: 28.14 + 4.58% x 57.08 = 30.7543 -> 31
    [InlineData(1000, 52, 2, false, 31)]
    // Table 1 weekly one earner, 600 - 38.46 = 561.54; over 481: 12.17 + 3.16% x 80.54 = 14.7151 -> 15
    [InlineData(600, 52, 1, true, 15)]
    // Table 2 biweekly two earner, 2,000 - 0; over 1,731: 56.27 + 4.58% x 269 = 68.5902 -> 69
    [InlineData(2000, 26, 0, false, 69)]
    // Table 2 biweekly one earner, 1,500 - 3 x 76.92 = 1,269.24; over 962: 24.34 + 3.16% x 307.24 = 34.0492 -> 34
    [InlineData(1500, 26, 3, true, 34)]
    // Table 3 semimonthly one earner, 3,000 - 2 x 83.33 = 2,833.34; over 2,500: 81.26 + 4.58% x 333.34 = 96.527 -> 97
    [InlineData(3000, 24, 2, true, 97)]
    // Table 4 monthly two earner, 5,000 - 4 x 166.67 = 4,333.32; over 3,750: 121.91 + 4.58% x 583.32 = 148.6257 -> 149
    [InlineData(5000, 12, 4, false, 149)]
    // Table 5 annual one earner, 50,000 - 2 x 2,000 = 46,000; over 40,000: 1,106.50 + 4.22% x 6,000 = 1,359.70 -> 1,360
    [InlineData(50000, 1, 2, true, 1360)]
    // Table 5 annual two earner top bracket, 100,000; over 45,000: 1,462.88 + 4.58% x 55,000 = 3,981.88 -> 3,982
    [InlineData(100000, 1, 0, false, 3982)]
    // Table 6 daily two earner, 300 - 7.66 = 292.34; over 173: 5.61 + 4.58% x 119.34 = 11.0756 -> 11
    [InlineData(300, 260, 1, false, 11)]
    // Table 1 weekly two earner lowest bracket, 40: 2.11% x 40 = 0.844 -> 1 (the IT-100.2B row 40 to 44 shows 1)
    [InlineData(40, 52, 0, false, 1)]
    // Table 1 weekly, 70 - 2 x 38.46 is below zero, so nothing is withheld (the IT-100.2B row 68 to 72 shows 0 for 2 allowances)
    [InlineData(70, 52, 2, false, 0)]
    // Table 4 monthly, 150 - 166.67 is below zero
    [InlineData(150, 12, 1, true, 0)]
    // Quarterly has no table: annualized 24,000 - 2,000 = 22,000, two earner over 18,750: 474.38 + 3.16% x 3,250 = 577.08; / 4 = 144.27 -> 144
    [InlineData(6000, 4, 1, false, 144)]
    public void PercentageMethod_MatchesTheTables(decimal wages, int periods, int exemptions, bool lowerRate, decimal expected)
    {
        Assert.Equal(expected, Tax(wages, periods, Form(exemptions, lowerRate)));
    }

    [Theory]
    // Regular 2,000 biweekly one earner: over 1,538: 42.54 + 4.22% x 462 = 62.0364. Annual 52,000 -> 57,000 on the annual one earner table: 4.22% x 5,000 = 211.00. Total 273.0364 -> 273
    [InlineData(2000, 5000, 0, 273)]
    // Same regular 62.0364. Annual 52,000 = 1,106.50 + 4.22% x 12,000 = 1,612.90; 62,000 = 1,950.50 + 4.58% x 2,000 = 2,042.10; difference 429.20. Total 491.2364 -> 491
    [InlineData(2000, 10000, 0, 491)]
    // 2 exemptions: regular 2,000 - 153.84 = 1,846.16; 42.54 + 4.22% x 308.16 = 55.5444. Annual 52,000 - 4,000 = 48,000 -> 58,000: 4.22% x 10,000 = 422.00. Total 477.5444 -> 478
    [InlineData(2000, 10000, 2, 478)]
    public void Supplemental_IsTheExtraTaxOnTheAnnualTable(decimal wages, decimal bonus, int exemptions, decimal expected)
    {
        Assert.Equal(expected, Tax(wages, 26, Form(exemptions, true), bonus));
    }

    [Fact]
    public void BonusOnly_StartsFromZeroStandardPay()
    {
        // No regular wages: annual 0 -> 5,000 on the annual two earner table: 2.11% x 5,000 = 105.50 -> 106
        Assert.Equal(106m, Tax(0m, 26, Form(0), 5000m));
    }

    [Fact]
    public void LowerRateBox_UsesTheOneEarnerTable()
    {
        // Weekly 1,000, 0 exemptions: two earner 28.14 + 4.58% x 134 = 34.2772 -> 34; one earner over 769: 21.27 + 4.22% x 231 = 31.0182 -> 31
        Assert.Equal(34m, Tax(1000m, 52, Form(0)));
        Assert.Equal(31m, Tax(1000m, 52, Form(0, true)));
    }

    [Fact]
    public void EngineRun_ShowsStateAndUnemploymentCrossingTheWageBase_WithNoPrograms()
    {
        // Biweekly 3,000, 2 exemptions, two earner: 3,000 - 153.84 = 2,846.16; over 1,731: 56.27 + 4.58% x 1,115.16 = 107.3443 -> 107.
        // Unemployment: 9,500 - 9,000 earlier = 500 taxable x 2.5% = 12.50.
        Employee employee = Employee("WV", us: new UsEmployee { StateForm = Form(2) });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:WV", TaxableWages = 9000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        UsPayResult result = new UsPayrollEngine(new UsStateWithholdingRegistry())
            .Calculate(Input(employee, rates, 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:WV");
        Assert.Equal(107m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:WV");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(12.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
    }
}
