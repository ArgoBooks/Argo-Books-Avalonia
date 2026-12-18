using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Florida has no wage income tax. Figures: Florida Department of Revenue reemployment tax pages (7,000 base, 2.7% new employer rate), section 409.2576 F.S. (20 days).
public class FlStateRatesTests
{
    public static IEnumerable<object[]> Editions() => [["2026-07"], ["2027-01"]];

    private static UsStateRates Florida(string edition) =>
        UsTestEditions.Load(edition).StateFor("FL", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    [Theory]
    [MemberData(nameof(Editions))]
    public void Florida_HasNoIncomeTaxAndNoPrograms(string edition)
    {
        UsStateRates fl = Florida(edition);

        Assert.False(fl.HasIncomeTax);
        Assert.Equal("Florida", fl.Name);
        Assert.Empty(fl.Programs);
        Assert.Empty(fl.Deposits);
        Assert.Empty(fl.Reciprocity);
        Assert.False(fl.ResidentCredit);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Unemployment_IsSevenThousandAtTwoPointSevenPercentWithNoEmployeeShare(string edition)
    {
        UsUnemploymentRates sui = Florida(edition).Unemployment;

        Assert.Equal(7000m, sui.WageBase);
        Assert.Equal(0.027m, sui.NewEmployerRate);
        Assert.Equal(0m, sui.EmployeeRate);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Unemployment_ReturnIsDueTheLastDayOfTheMonthAfterTheQuarter(string edition)
    {
        // The RT-6 dates are April 30, July 31, October 31 and January 31.
        Assert.Equal("lastDayOfMonthAfterQuarter", Florida(edition).Unemployment.Due.Rule);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void NewHire_IsTwentyDaysAtTheNewHireReportingCenter(string edition)
    {
        UsNewHire hire = Florida(edition).NewHire;

        Assert.Equal(20, hire.Days);
        Assert.Equal("https://servicesforemployers.floridarevenue.com/Pages/home.aspx", hire.Url);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Agencies_AndSourcesAreNamed(string edition)
    {
        UsStateRates fl = Florida(edition);

        Assert.Equal("Florida Department of Revenue", fl.UnemploymentAgency.Name);
        Assert.NotEmpty(fl.Sources);
        Assert.All(fl.Sources, s => Assert.StartsWith("https://", s.Url));
    }

    [Fact]
    public void Engine_ChargesUnemploymentOnlyUnderTheBaseAndNoStateTax()
    {
        // 7,000 - 6,800 = 200 taxable; 200 x 2.7% = 5.40. No state income tax line and no program lines.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("FL");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:FL", TaxableWages = 6800m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 2000m, yearToDate: ytd));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:FL");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(5.40m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal("sui:FL", sui.AgencyId);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("state:") || t.Code.StartsWith("program:"));
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }

    [Fact]
    public void Engine_ChargesTheFullBaseOnTheFirstPay()
    {
        // First pay of 10,000: 7,000 x 2.7% = 189.00.
        UsPayResult result = new UsPayrollEngine().Calculate(Input(Employee("FL"), UsTestEditions.Load("2026-07"), 10000m));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:FL");
        Assert.Equal(7000m, sui.TaxableWages);
        Assert.Equal(189.00m, sui.Employer);
    }
}
