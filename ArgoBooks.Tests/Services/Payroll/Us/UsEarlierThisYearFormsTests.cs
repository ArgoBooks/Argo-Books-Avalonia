using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>Pay from before the company used the app, on the state worksheets and the W-2: program shares, unemployment shares and areas the tables lack.</summary>
public class UsEarlierThisYearFormsTests
{
    private const int Year = 2026;

    private static UsPayrollRateService NewJerseyRates()
    {
        UsStateRates newJersey = UsEngineTestData.State("NJ");
        newJersey.Programs =
        [
            new UsProgramRates
            {
                Code = "FLI",
                Name = "NJ Family Leave Insurance",
                Agency = new UsAgencyRef { Id = "sui:NJ", Name = "NJ Department of Labor and Workforce Development" },
                EmployeeRate = 0.0023m,
            },
        ];
        return UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", newJersey));
    }

    private static CompanyData Earlier(string state, params UsTaxAmount[] taxes)
    {
        var data = new CompanyData();
        data.Employees.Add(new Employee
        {
            Id = "EMP-001",
            Name = "Nia Park",
            Province = state,
            Address = new Address { State = state },
            Us = new UsEmployee { Ssn = "123-45-6789" },
            EarlierThisYear = new EarlierThisYear
            {
                Year = Year,
                PaidThrough = new DateTime(Year, 5, 31),
                GrossPay = 10_000m,
                UsTaxes = [.. taxes],
            },
        });
        return data;
    }

    [Fact]
    public void EarlierPayPaidInTheQuarterGoesOnThatQuartersReturnAndTheRestOnTheQuarterBefore()
    {
        CompanyData data = Earlier("NJ",
            new UsTaxAmount { Code = "federal", TaxableWages = 10_000m, Withheld = 1_000m },
            new UsTaxAmount { Code = "social-security", TaxableWages = 10_000m, Withheld = 620m });
        data.Employees[0].EarlierThisYear!.UsQuarter = new UsEarlierQuarter
        {
            GrossPay = 2_000m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "federal", TaxableWages = 2_000m, Withheld = 200m },
                new UsTaxAmount { Code = "social-security", TaxableWages = 2_000m, Withheld = 124m },
            ],
        };

        var april = UsFormFigures.Form941(data, Year, 2, NewJerseyRates());
        var january = UsFormFigures.Form941(data, Year, 1, NewJerseyRates());

        Assert.Equal(2_000m, april.Single(l => l.Line == "2").Amount);
        Assert.Equal(200m, april.Single(l => l.Line == "3").Amount);
        Assert.Equal(2_000m, april.Single(l => l.Line == "5a wages").Amount);
        Assert.Equal(8_000m, january.Single(l => l.Line == "2").Amount);
        Assert.Equal(800m, january.Single(l => l.Line == "3").Amount);
        Assert.Equal(10_000m, Assert.Single(UsFormFigures.W2s(data, Year, NewJerseyRates())).Box1);
    }

    [Fact]
    public void AnEarlierProgramAmountReachesItsStatesReportUnderTheProgramsAgency()
    {
        CompanyData data = Earlier("NJ", new UsTaxAmount { Code = "program:NJ:FLI", TaxableWages = 10_000m, Withheld = 23m, Employer = 5m });

        var quarter = UsFormFigures.StateQuarter(data, "NJ", Year, 2, UsFormKind.StateUnemployment, NewJerseyRates());

        UsFormLine employee = quarter.Single(l => l.Line == "program:NJ:FLI employee");
        Assert.Equal(23m, employee.Amount);
        Assert.Equal("NJ Family Leave Insurance", employee.Label);
        Assert.Equal(5m, quarter.Single(l => l.Line == "program:NJ:FLI employer").Amount);
        Assert.Equal(23m, Assert.Single(UsFormFigures.W2s(data, Year, NewJerseyRates())).Box14.Single(b => b.Label == "NJ FLI").Amount);
    }

    [Fact]
    public void AnEarlierEmployerOnlyProgramAmountReachesItsStatesReportAsTheEmployers()
    {
        UsStateRates columbia = UsEngineTestData.State("DC");
        columbia.Programs =
        [
            new UsProgramRates
            {
                Code = "PFL",
                Name = "DC Paid Family Leave",
                Agency = new UsAgencyRef { Id = "sui:DC", Name = "DC Department of Employment Services" },
                EmployerRate = 0.0075m,
            },
        ];
        UsPayrollRateService rates = UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", columbia));
        CompanyData data = Earlier("DC", new UsTaxAmount { Code = "program:DC:PFL", TaxableWages = 10_000m, Employer = 75m });

        var quarter = UsFormFigures.StateQuarter(data, "DC", Year, 2, UsFormKind.StateUnemployment, rates);

        Assert.Equal(75m, quarter.Single(l => l.Line == "program:DC:PFL employer").Amount);
        Assert.DoesNotContain(quarter, l => l.Line == "program:DC:PFL employee");
        Assert.Empty(Assert.Single(UsFormFigures.W2s(data, Year, rates)).Box14);
    }

    [Fact]
    public void AnEarlierEmployeeUnemploymentShareReachesBox14AndTheStatesReport()
    {
        CompanyData data = Earlier("NJ", new UsTaxAmount { Code = "sui:NJ", TaxableWages = 10_000m, Withheld = 42.50m, Employer = 300m });

        UsW2 w2 = Assert.Single(UsFormFigures.W2s(data, Year, NewJerseyRates()));
        var quarter = UsFormFigures.StateQuarter(data, "NJ", Year, 2, UsFormKind.StateUnemployment, NewJerseyRates());

        Assert.Equal(42.50m, w2.Box14.Single(b => b.Label == "NJ UI/WF/SWF").Amount);
        Assert.Equal(42.50m, quarter.Single(l => l.Line == "unemployment employee tax").Amount);
        Assert.Equal(300m, quarter.Single(l => l.Line == "unemployment tax").Amount);
    }

    [Fact]
    public void AnEarlierUnemploymentAmountWithNoEmployerFigureStaysTheEmployers()
    {
        CompanyData data = Earlier("PA", new UsTaxAmount { Code = "sui:PA", TaxableWages = 10_000m, Withheld = 270m });

        UsW2 w2 = Assert.Single(UsFormFigures.W2s(data, Year, UsTestPayroll.Rates()));
        var quarter = UsFormFigures.StateQuarter(data, "PA", Year, 2, UsFormKind.StateUnemployment, UsTestPayroll.Rates());

        Assert.Empty(w2.Box14);
        Assert.Equal(270m, quarter.Single(l => l.Line == "unemployment tax").Amount);
        Assert.DoesNotContain(quarter, l => l.Line == "unemployment employee tax");
    }

    [Fact]
    public void EarlierRowsWithTaxButBlankWagesPutTheEarlierPayOnTheW2And941()
    {
        // 10,000 earlier with a 500 401(k): boxes 1 and 16 and 941 line 2 are 9,500, and boxes 3 and 5 keep the 401(k), which lowers neither.
        CompanyData data = Earlier("OH",
            new UsTaxAmount { Code = "federal", Withheld = 1_000m },
            new UsTaxAmount { Code = "social-security", Withheld = 620m },
            new UsTaxAmount { Code = "medicare", Withheld = 145m },
            new UsTaxAmount { Code = "state:OH", Withheld = 285m });
        data.Employees[0].EarlierThisYear!.UsDeductions = [new UsDeductionAmount { Kind = UsDeductionKind.Traditional401k, Amount = 500m }];

        UsW2 w2 = Assert.Single(UsFormFigures.W2s(data, Year, UsTestPayroll.Rates()));

        Assert.Equal(9_500m, w2.Box1);
        Assert.Equal(1_000m, w2.Box2);
        Assert.Equal(10_000m, w2.Box3);
        Assert.Equal(620m, w2.Box4);
        Assert.Equal(10_000m, w2.Box5);
        Assert.Equal(9_500m, Assert.Single(w2.States).Wages);
        Assert.Equal(9_500m, UsFormFigures.Form941(data, Year, 2, UsTestPayroll.Rates()).Single(l => l.Line == "2").Amount);
    }

    [Fact]
    public void MarylandsPaidLineLeavesOutTheIrsWhenAnEarlierCountyIsMissingFromTheTables()
    {
        CompanyData data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 8, 14),
            Efw2TestCompany.Line("EMP-002", "Dana Smith Jr.", 1_000m,
                [Efw2TestCompany.Tax("federal", 1_000m, 100m), Efw2TestCompany.Tax("state:MD", 1_000m, 40m)], [], province: "MD")));
        foreach (UsAgencyOwed owed in UsRemittances.Owed(data, new DateTime(Year, 9, 30)))
            UsRemittances.Record(data, owed, new DateTime(Year, 9, 10));
        data.Employees[1].EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 5, 31),
            GrossPay = 500m,
            UsTaxes = [new UsTaxAmount { Code = "local:MD-99", TaxableWages = 500m, Withheld = 10m }],
        };

        var year = UsFormFigures.StateYear(data, "MD", Year, Efw2TestCompany.Rates);

        Assert.Equal(50m, year.Single(l => l.Line == "withholding tax").Amount);
        Assert.Equal(40m, year.Single(l => l.Line == "withholding paid").Amount);
    }
}
