using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// New Hampshire has no wage income tax. Figures: NHES tax rates page (14,000 base; new employer 2.7% less the quarter's Fund Balance Reduction), NHES tax rate chart (1.00% reduction for 2026 Q3 and Q4, so 1.7%), OCSE matrix (20 days).
public class NhStateRatesTests
{
    public static IEnumerable<object[]> Editions() => [["2026-07"], ["2027-01"]];

    private static UsStateRates NewHampshire(string edition) =>
        UsTestEditions.Load(edition).StateFor("NH", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    [Theory]
    [MemberData(nameof(Editions))]
    public void NewHampshire_HasNoIncomeTaxAndNoPrograms(string edition)
    {
        UsStateRates nh = NewHampshire(edition);

        Assert.False(nh.HasIncomeTax);
        Assert.Equal("New Hampshire", nh.Name);
        Assert.Empty(nh.Programs);
        Assert.Empty(nh.Deposits);
        Assert.Empty(nh.Reciprocity);
        Assert.False(nh.ResidentCredit);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Unemployment_IsFourteenThousandAtOnePointSevenPercentWithNoEmployeeShare(string edition)
    {
        // 2.7% new employer rate minus the 1.00% Fund Balance Reduction = 1.7%.
        UsUnemploymentRates sui = NewHampshire(edition).Unemployment;

        Assert.Equal(14000m, sui.WageBase);
        Assert.Equal(0.017m, sui.NewEmployerRate);
        Assert.Equal(0m, sui.EmployeeRate);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void NewHire_IsTwentyDays(string edition)
    {
        Assert.Equal(20, NewHampshire(edition).NewHire.Days);
        Assert.StartsWith("https://www.nhes.nh.gov/", NewHampshire(edition).NewHire.Url);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Agencies_AndSourcesAreNamed(string edition)
    {
        UsStateRates nh = NewHampshire(edition);

        Assert.Equal("New Hampshire Employment Security", nh.UnemploymentAgency.Name);
        Assert.Equal("sui:NH", nh.UnemploymentAgency.Id);
        Assert.NotEmpty(nh.Sources);
        Assert.All(nh.Sources, s => Assert.StartsWith("https://", s.Url));
    }

    [Fact]
    public void Engine_ChargesUnemploymentOnlyUnderTheBaseAndNoStateTax()
    {
        // 14,000 - 13,500 = 500 taxable; 500 x 1.7% = 8.50. No state income tax line and no program lines.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("NH");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:NH", TaxableWages = 13500m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 2000m, yearToDate: ytd));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:NH");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(8.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal("sui:NH", sui.AgencyId);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("state:") || t.Code.StartsWith("program:"));
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }

    [Fact]
    public void Engine_ChargesTheFullBaseOnTheFirstPay()
    {
        // First pay of 20,000: 14,000 x 1.7% = 238.00.
        UsPayResult result = new UsPayrollEngine().Calculate(Input(Employee("NH"), UsTestEditions.Load("2026-07"), 20000m));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:NH");
        Assert.Equal(14000m, sui.TaxableWages);
        Assert.Equal(238.00m, sui.Employer);
    }
}
