using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Texas has no wage income tax. Figures: Texas Labor Code 201.082 (9,000 base), 204.006 (2.6% floor for a new employer), 204.121 (0.1% training assessment), 40 TAC 815.109 (due the last day of the month after the quarter), Attorney General new hire page (20 days).
public class TxStateRatesTests
{
    public static IEnumerable<object[]> Editions() => [["2026-07"], ["2027-01"]];

    private static UsStateRates Texas(string edition) =>
        UsTestEditions.Load(edition).StateFor("TX", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    [Theory]
    [MemberData(nameof(Editions))]
    public void Texas_HasNoIncomeTaxDepositsOrReciprocity(string edition)
    {
        UsStateRates tx = Texas(edition);

        Assert.False(tx.HasIncomeTax);
        Assert.Equal("Texas", tx.Name);
        Assert.Empty(tx.Deposits);
        Assert.Empty(tx.Reciprocity);
        Assert.False(tx.ResidentCredit);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Unemployment_IsNineThousandAtTwoPointSixPercentWithNoEmployeeShare(string edition)
    {
        UsUnemploymentRates sui = Texas(edition).Unemployment;

        Assert.Equal(9000m, sui.WageBase);
        Assert.Equal(0.026m, sui.NewEmployerRate);
        Assert.Equal(0m, sui.EmployeeRate);
        Assert.Equal("lastDayOfMonthAfterQuarter", sui.Due.Rule);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Programs_AreTheTrainingAssessmentAndTheCompanyAssignedObligationAssessment(string edition)
    {
        UsStateRates tx = Texas(edition);

        UsProgramRates etia = Assert.Single(tx.Programs, p => p.Code == "ETIA");
        Assert.Equal(0.001m, etia.EmployerRate);
        Assert.Equal(0m, etia.EmployeeRate);
        Assert.Equal(9000m, etia.WageBase);
        UsProgramRates uoa = Assert.Single(tx.Programs, p => p.Code == "UOA");
        Assert.True(uoa.EmployerRateByCompany);
        Assert.Equal(0m, uoa.EmployerRate);
        Assert.All(tx.Programs, p => Assert.Equal("sui:TX", p.Agency.Id));
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void NewHire_IsTwentyDaysAtTheAttorneyGeneralPage(string edition)
    {
        UsNewHire hire = Texas(edition).NewHire;

        Assert.Equal(20, hire.Days);
        Assert.Equal("https://www.texasattorneygeneral.gov/child-support/employers/new-hire-reporting", hire.Url);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Agencies_AndSourcesAreNamed(string edition)
    {
        UsStateRates tx = Texas(edition);

        Assert.Equal("Texas Workforce Commission", tx.UnemploymentAgency.Name);
        Assert.NotEmpty(tx.Sources);
        Assert.All(tx.Sources, s => Assert.StartsWith("https://", s.Url));
    }

    [Fact]
    public void Edition2027_IsMarkedCarriedForward()
    {
        Assert.True(Texas("2027-01").CarriedForward);
        Assert.False(Texas("2026-07").CarriedForward);
    }

    [Fact]
    public void Engine_ChargesUnemploymentAndTrainingAssessmentOnlyUnderTheBase()
    {
        // 9,000 - 8,800 = 200 taxable; 200 x 2.6% = 5.20 unemployment; 200 x 0.1% = 0.20 training assessment.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("TX");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes =
            [
                new UsTaxAmount { Code = "sui:TX", TaxableWages = 8800m, Withheld = 0m },
                new UsTaxAmount { Code = "program:TX:ETIA", TaxableWages = 8800m, Withheld = 0m },
            ],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 2000m, yearToDate: ytd));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:TX");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(5.20m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        UsTaxLine etia = Assert.Single(result.Taxes, t => t.Code == "program:TX:ETIA");
        Assert.Equal(200m, etia.TaxableWages);
        Assert.Equal(0.20m, etia.Employer);
        Assert.Equal("sui:TX", etia.AgencyId);
        Assert.DoesNotContain(result.Taxes, t => t.Code == "state:TX");
        Assert.Contains(result.Taxes, t => t.Code == "program:TX:UOA");
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }

    [Fact]
    public void Engine_ChargesTheFullBaseOnTheFirstPay()
    {
        // First pay of 10,000: 9,000 x 2.6% = 234.00 unemployment; 9,000 x 0.1% = 9.00 training assessment; the obligation assessment is 0 until the owner types the company's rate.
        UsPayResult result = new UsPayrollEngine().Calculate(Input(Employee("TX"), UsTestEditions.Load("2026-07"), 10000m));

        Assert.Equal(234.00m, Assert.Single(result.Taxes, t => t.Code == "sui:TX").Employer);
        Assert.Equal(9.00m, Assert.Single(result.Taxes, t => t.Code == "program:TX:ETIA").Employer);
        Assert.Equal(0m, Assert.Single(result.Taxes, t => t.Code == "program:TX:UOA").Employer);
    }
}
