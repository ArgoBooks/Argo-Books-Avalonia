using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Pay from before the company used the app: the employer's HSA, qualified overtime, program shares, and home-state and local rows.</summary>
public class UsEarlierThisYearTests
{
    private const int Year = 2026;

    private static EarlierThisYear Earlier() => new()
    {
        Year = Year,
        PaidThrough = new DateTime(Year, 5, 31),
        GrossPay = 10_000m,
        EmployerHsa = 800m,
        QualifiedOvertime = 150m,
        UsTaxes =
        [
            new UsTaxAmount { Code = "federal", TaxableWages = 9_500m, Withheld = 900m },
            new UsTaxAmount { Code = "social-security", TaxableWages = 10_000m, Withheld = 620m },
            new UsTaxAmount { Code = "medicare", TaxableWages = 10_000m, Withheld = 145m },
            new UsTaxAmount { Code = "state:NJ", TaxableWages = 9_500m, Withheld = 200m },
            new UsTaxAmount { Code = "state:PA", TaxableWages = 10_000m, Withheld = 107m },
            new UsTaxAmount { Code = "program:NJ:FLI", TaxableWages = 10_000m, Withheld = 23m, Employer = 5m },
            new UsTaxAmount { Code = "local:PA-510101", TaxableWages = 10_000m, Withheld = 375m },
        ],
        UsDeductions = [new UsDeductionAmount { Kind = UsDeductionKind.Hsa, Amount = 500m }],
    };

    private static CompanyData Data(Employee employee)
    {
        var data = new CompanyData();
        data.Employees.Add(employee);
        return data;
    }

    [Fact]
    public void TheYearToDateCarriesTheEmployersEarlierHsaAndEachProgramsEmployerShare()
    {
        Employee employee = Employee("NJ", "PA");
        employee.EarlierThisYear = Earlier();

        UsYearToDate ytd = UsYearToDate.For(Data(employee), employee, PayDate, null);

        Assert.Equal(800m, ytd.EmployerHsa);
        Assert.Equal(10_000m, ytd.WagesFor("program:NJ:FLI"));
        Assert.Equal(23m, ytd.EmployeeFor("program:NJ:FLI"));
        Assert.Equal(5m, ytd.EmployerFor("program:NJ:FLI"));
        Assert.Equal(10_000m, ytd.WagesFor("state:PA"));
        Assert.Equal(107m, ytd.EmployeeFor("state:PA"));
        Assert.Equal(375m, ytd.EmployeeFor("local:PA-510101"));
    }

    [Fact]
    public void TheEmployersEarlierHsaUsesUpTheHsaLimit()
    {
        // 2026 self-only limit 4,400 less 3,500 deducted and 800 from the employer leaves 100 of the 500 asked.
        Employee employee = Employee("TX", us: new UsEmployee
        {
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Hsa, Amount = 500m }],
        });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            EmployerHsa = 800m,
            UsDeductions = [new UsDeductionAmount { Kind = UsDeductionKind.Hsa, Amount = 3_500m }],
        };
        UsYearToDate ytd = UsYearToDate.For(Data(employee), employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine(new FakeStates()).Calculate(
            Input(employee, Edition(State("TX", hasIncomeTax: false)), 2_000m, yearToDate: ytd));

        Assert.Equal(100m, Assert.Single(result.Deductions).Amount);
    }

    [Fact]
    public void BlankFutaAndUnemploymentRowsCountTheEarlierPayTowardTheirWageBases()
    {
        // New Jersey 2026: 30,000 earlier leaves 14,800 of the 44,800 base, at the worker's 0.425% = 62.90; the 401(k) lowers neither tax.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("NJ");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 6, 30),
            GrossPay = 30_000m,
            UsTaxes = [new UsTaxAmount { Code = "futa" }, new UsTaxAmount { Code = "sui:NJ" }],
            UsDeductions = [new UsDeductionAmount { Kind = UsDeductionKind.Traditional401k, Amount = 3_000m }],
            UsSharesApart = true,
        };
        UsYearToDate ytd = UsYearToDate.For(Data(employee), employee, PayDate, null, rates);

        UsPayResult result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("NJ", 0.02m)))
            .Calculate(Input(employee, rates, 20_000m, yearToDate: ytd));

        Assert.Equal(0m, result.Taxes.Where(t => t.Code == "futa").Sum(t => t.Employer));
        UsTaxLine unemployment = Assert.Single(result.Taxes, t => t.Code == "sui:NJ");
        Assert.Equal(14_800m, unemployment.TaxableWages);
        Assert.Equal(62.90m, unemployment.Employee);
    }

    [Fact]
    public void TheW2AddsTheEarlierEmployerHsaQualifiedOvertimeAndHomeStateAndLocalRows()
    {
        // Box 12 W: 500 deducted + 800 from the employer = 1,300; TT is the 150 typed.
        Employee employee = Employee("NJ", "PA");
        employee.Us!.Ssn = "123456789";
        employee.EarlierThisYear = Earlier();

        UsW2 w2 = Assert.Single(UsFormFigures.W2s(Data(employee), Year, UsTestPayroll.Rates()));

        Assert.Equal(1_300m, w2.Box12.Single(b => b.Code == "W").Amount);
        Assert.Equal(150m, w2.Box12.Single(b => b.Code == "TT").Amount);
        UsW2State pa = Assert.Single(w2.States, s => s.State == "PA");
        Assert.Equal(10_000m, pa.Wages);
        Assert.Equal(107m, pa.Tax);
        UsW2Local philadelphia = Assert.Single(w2.Locals);
        Assert.Equal(10_000m, philadelphia.Wages);
        Assert.Equal(375m, philadelphia.Tax);
    }

    [Fact]
    public void ACompanyFileFromBeforeTheseFieldsLoadsThemAsZero()
    {
        const string old = """{"year":2026,"grossPay":100,"usTaxes":[{"code":"program:NJ:FLI","taxableWages":100,"withheld":1}]}""";

        EarlierThisYear earlier = JsonSerializer.Deserialize<EarlierThisYear>(old)!;

        Assert.Equal(0m, earlier.EmployerHsa);
        Assert.Equal(0m, earlier.QualifiedOvertime);
        Assert.Equal(0m, Assert.Single(earlier.UsTaxes).Employer);
    }

    [Fact]
    public void ACopyKeepsTheNewFigures()
    {
        EarlierThisYear copy = Earlier().Clone();

        Assert.Equal(800m, copy.EmployerHsa);
        Assert.Equal(150m, copy.QualifiedOvertime);
        Assert.Equal(5m, copy.UsTaxes.Single(t => t.Code == "program:NJ:FLI").Employer);
    }
}
