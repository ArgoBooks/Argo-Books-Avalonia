using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values come from the Missouri Department of Revenue's 2026 and 2027 withholding formula pages and tables (Form 4282 guide), worked by hand.
public class MoWithholdingTests
{
    private static readonly MoWithholding Mo = new();

    private static UsStateRates Rates(string edition = "2026-07") =>
        UsTestEditions.Load(edition).StateFor("MO", edition == "2026-07" ? new DateTime(2026, 8, 1) : new DateTime(2027, 2, 1))!;

    private static UsStateForm Form(string? status = null, decimal reduced = 0m)
    {
        var form = new UsStateForm();
        if (status != null)
        {
            form.Fields["filingStatus"] = status;
        }

        if (reduced > 0m)
        {
            form.Fields["reducedWithholding"] = reduced.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return form;
    }

    private static decimal Tax(decimal wages, int periods, string? status = null, decimal supplemental = 0m, decimal reduced = 0m,
        string edition = "2026-07") =>
        Mo.Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods, new DateTime(2026, 8, 1),
            Form(status, reduced), new UsW4(), 0m, 0m, 0m, 0m, true, "MO"));

    #region The guide's worked examples

    [Fact]
    public void Guide2026Example_MarriedSpouseWorks_35000A_Year_Monthly_Is_59()
    {
        // 35,000.04 - 16,100 = 18,900.04; 263 + 9,464.04 x 4.7% = 444.81 gives 707.81; / 12 = 58.98, so 59 (guide example).
        Assert.Equal(59m, Tax(2916.67m, 12));
    }

    [Fact]
    public void Guide2027Example_MarriedSpouseWorks_35000A_Year_Monthly_Is_57()
    {
        // 35,000.04 - 16,600 = 18,400.04; 273 + 8,656.04 x 4.7% = 406.83 gives 679.83; / 12 = 56.65, so 57 (guide example).
        Assert.Equal(57m, Tax(2916.67m, 12, edition: "2027-01"));
    }

    #endregion

    #region Hand-worked cases from the formula and the published tables

    [Theory]
    [InlineData(605, 52, "single", 10)] // weekly table 600-610 single: 31,460 - 16,100 = 15,360; 263 + 5,924 x 4.7% = 541.43; / 52 = 10.4
    [InlineData(605, 52, "headOfHousehold", 3)] // weekly table 600-610 HoH: 31,460 - 24,150 = 7,310; 27+34+40+47+23 = 171; / 52 = 3.3
    [InlineData(605, 52, "marriedSpouseNotWorking", 0)] // 31,460 - 32,200 is below zero
    [InlineData(1505, 52, "single", 53)] // weekly table 1500-1510 single: 78,260 - 16,100 = 62,160; 263 + 52,724 x 4.7% = 2,741.03; / 52 = 52.7
    [InlineData(1505, 52, "headOfHousehold", 45)] // 78,260 - 24,150 = 54,110; 263 + 44,674 x 4.7% = 2,362.68; / 52 = 45.4
    [InlineData(1505, 52, "marriedSpouseNotWorking", 38)] // 78,260 - 32,200 = 46,060; 263 + 36,624 x 4.7% = 1,984.33; / 52 = 38.2
    [InlineData(3015, 12, "single", 64)] // monthly table 3000-3030: 36,180 - 16,100 = 20,080; 263 + 10,644 x 4.7% = 763.27; / 12 = 63.6
    [InlineData(3015, 12, "headOfHousehold", 32)] // 36,180 - 24,150 = 12,030; 263 + 2,594 x 4.7% = 384.92; / 12 = 32.1
    [InlineData(3015, 12, "marriedSpouseNotWorking", 5)] // 36,180 - 32,200 = 3,980; 27 + 1,284 x 2.5% (32) = 59; / 12 = 4.9
    [InlineData(1502.5, 26, "single", 35)] // biweekly table 1495-1510: 39,065 - 16,100 = 22,965; 263 + 13,529 x 4.7% = 898.86; / 26 = 34.6
    [InlineData(1202.5, 24, "single", 17)] // semi-monthly table 1195-1210: 28,860 - 16,100 = 12,760; 263 + 3,324 x 4.7% = 419.23; / 24 = 17.5
    [InlineData(1202.5, 24, "headOfHousehold", 3)] // 28,860 - 24,150 = 4,710; 27 + 34 + 666 x 3% (20) = 81; / 24 = 3.4
    [InlineData(151.5, 260, "single", 4)] // daily table 150-153: 39,390 - 16,100 = 23,290; 263 + 13,854 x 4.7% = 914.14; / 260 = 3.5
    [InlineData(151.5, 260, "headOfHousehold", 2)] // 39,390 - 24,150 = 15,240; 263 + 5,804 x 4.7% = 535.79; / 260 = 2.1
    [InlineData(151.5, 260, "marriedSpouseNotWorking", 1)] // 39,390 - 32,200 = 7,190; 27+34+40+47+18 = 166; / 260 = 0.6
    [InlineData(300, 52, "single", 0)] // a wage too low to withhold: 15,600 is under the 16,100 deduction
    [InlineData(405, 52, "single", 2)] // weekly table 400-410: 21,060 - 16,100 = 4,960; 27 + 34 + 916 x 3% (27) = 88; / 52 = 1.7
    public void RegularWages(double wages, int periods, string status, int expected) =>
        Assert.Equal(expected, Tax((decimal)wages, periods, status));

    [Fact]
    public void ABlankFilingStatusIsTreatedAsSingle() =>
        Assert.Equal(64m, Tax(3015m, 12));

    #endregion

    #region Supplemental pay and the certificate's line 3

    [Fact]
    public void Bonus_WithTaxOnTheRegularWages_IsTaxedWithThemAsOnePayment()
    {
        // Form 4282 section 7A: 4,015 x 12 = 48,180 - 16,100 = 32,080; 263 + 22,644 x 4.7% = 1,327.27; / 12 = 110.61, so 111.
        Assert.Equal(111m, Tax(3015m, 12, "single", supplemental: 1000m));

        // 1,300 x 26 = 33,800 - 16,100 = 17,700; 263 + 8,264 x 4.7% = 651.41; / 26 = 25.05, so 25, where 4.7% on the bonus would make it 27.
        Assert.Equal(25m, Tax(800m, 26, "single", supplemental: 500m));
    }

    [Fact]
    public void Bonus_WithNoTaxOnTheRegularWages_IsTaxedWithThemAsOnePayment()
    {
        // Weekly 300 withholds nothing; 300 + 200 = 500 x 52 = 26,000 - 16,100 = 9,900; 263 + 464 x 4.7% = 284.81; / 52 = 5.5 rounds to 5.
        Assert.Equal(5m, Tax(300m, 52, "single", supplemental: 200m));
    }

    [Fact]
    public void BonusPaidAlone_TakesTheFlatRate() =>
        Assert.Equal(47m, Tax(0m, 12, "single", supplemental: 1000m)); // 1,000 x 4.7%

    [Fact]
    public void ReducedWithholding_ReplacesTheStandardAmount() =>
        Assert.Equal(25m, Tax(3015m, 12, "single", reduced: 25m)); // line 3 amount

    [Fact]
    public void ReducedWithholding_AboveThePay_FallsBackToTheStandardAmount() =>
        Assert.Equal(64m, Tax(3015m, 12, "single", reduced: 5000m)); // the guide: more than is available uses the standard calculation

    #endregion

    #region The certificate

    [Fact]
    public void FormFields_AreTheCertificatesFilingStatusAndReducedWithholding()
    {
        Assert.Equal(["filingStatus", "reducedWithholding"], Mo.FormFields.Select(f => f.Key));
        Assert.Equal(["single", "marriedSpouseNotWorking", "headOfHousehold"], Mo.FormFields[0].Options!.Select(o => o.Key));
    }

    #endregion

    #region Through the engine

    [Fact]
    public void Engine_ChargesMissouriTax_AndUnemploymentUpToTheWageBase()
    {
        // Biweekly 1,502.5 single is 35 (above). 8,000 earlier unemployment wages leave 1,000 under the 9,000 base: 1,000 x 2.376% = 23.76. Missouri has no payroll programs.
        var employee = Employee("MO");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            UsTaxes = [new UsTaxAmount { Code = "sui:MO", TaxableWages = 8000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");

        UsPayResult result = new UsPayrollEngine(new FakeStates(Mo)).Calculate(Input(employee, rates, 1502.5m,
            yearToDate: UsYearToDate.For(data, employee, PayDate, null)));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:MO");
        Assert.Equal(35m, state.Employee);
        Assert.Equal("Missouri Department of Revenue", state.AgencyName);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:MO");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(23.76m, sui.Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
    }

    #endregion
}
