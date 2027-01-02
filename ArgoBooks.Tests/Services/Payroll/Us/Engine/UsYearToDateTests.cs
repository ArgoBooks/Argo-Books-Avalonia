using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

public class UsYearToDateTests
{
    private static readonly DateTime PayDate = new(2026, 9, 15);

    private static Employee Employee(string id = "EMP-001") => new() { Id = id, Name = "Pat Doe", Province = "NJ", Us = new UsEmployee() };

    private static PayRun Run(string id, DateTime payDate, PayRunStatus status, string employeeId = "EMP-001", decimal gross = 1000m,
        decimal bonus = 0m) => new()
    {
        Id = id,
        PayDate = payDate,
        Status = status,
        Lines =
        [
            new PayRunLine
            {
                EmployeeId = employeeId,
                GrossPay = gross,
                Bonus = bonus,
                Us = new UsPayLine
                {
                    EmployerHsa = 25m,
                    Taxes =
                    [
                        new UsTaxLine { Code = "social-security", Employee = 62m, Employer = 62m, TaxableWages = gross },
                        new UsTaxLine { Code = "sui:NJ", Employer = 30m, TaxableWages = gross },
                    ],
                    Deductions = [new UsDeductionLine { Kind = UsDeductionKind.Traditional401k, Amount = 50m }],
                },
            },
        ],
    };

    private static CompanyData Data(Employee employee, params PayRun[] runs)
    {
        var data = new CompanyData();
        data.Employees.Add(employee);
        data.PayRuns.AddRange(runs);
        return data;
    }

    [Fact]
    public void ApprovedRunsOfTheYearAddUpPerTaxCode()
    {
        Employee employee = Employee();
        CompanyData data = Data(employee,
            Run("PR-001", new DateTime(2026, 1, 15), PayRunStatus.Approved, bonus: 200m),
            Run("PR-002", new DateTime(2026, 2, 15), PayRunStatus.Approved));

        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        Assert.Equal(2000m, ytd.Gross);
        Assert.Equal(200m, ytd.Supplemental);
        Assert.Equal(2000m, ytd.WagesFor("social-security"));
        Assert.Equal(124m, ytd.EmployeeFor("social-security"));
        Assert.Equal(124m, ytd.EmployerFor("social-security"));
        Assert.Equal(60m, ytd.EmployerFor("sui:NJ"));
        Assert.Equal(0m, ytd.EmployeeFor("sui:NJ"));
        Assert.Equal(100m, ytd.DeductedFor(UsDeductionKind.Traditional401k));
        Assert.Equal(50m, ytd.EmployerHsa);
        Assert.Equal(0m, ytd.WagesFor("medicare"));
    }

    [Fact]
    public void DraftsOtherYearsOtherEmployeesAndTheExcludedRunDontCount()
    {
        Employee employee = Employee();
        PayRun current = Run("PR-005", PayDate, PayRunStatus.Approved);
        CompanyData data = Data(employee,
            Run("PR-001", new DateTime(2026, 3, 1), PayRunStatus.Approved),
            Run("PR-002", new DateTime(2026, 4, 1), PayRunStatus.Draft),
            Run("PR-003", new DateTime(2025, 12, 31), PayRunStatus.Approved),
            Run("PR-004", new DateTime(2026, 5, 1), PayRunStatus.Approved, employeeId: "EMP-002"),
            current);

        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, current);

        Assert.Equal(1000m, ytd.Gross);
        Assert.Equal(1000m, ytd.WagesFor("social-security"));
    }

    [Fact]
    public void AVoidedRunAndItsReversalCancel()
    {
        Employee employee = Employee();
        PayRun voided = Run("PR-002", new DateTime(2026, 6, 1), PayRunStatus.Approved, gross: 3000m);
        CompanyData data = Data(employee, Run("PR-001", new DateTime(2026, 3, 1), PayRunStatus.Approved), voided);

        Assert.NotNull(new UsPayrollService().Void(data, voided));
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        Assert.Equal(PayRunStatus.Void, voided.Status);
        Assert.Equal(1000m, ytd.Gross);
        Assert.Equal(1000m, ytd.WagesFor("social-security"));
        Assert.Equal(62m, ytd.EmployeeFor("social-security"));
        Assert.Equal(50m, ytd.DeductedFor(UsDeductionKind.Traditional401k));
        Assert.Equal(25m, ytd.EmployerHsa);
    }

    [Fact]
    public void EarlierThisYearCountsForItsYear()
    {
        // The form takes one paid figure per tax: FUTA's and unemployment's are the employer's, the rest the employee's.
        Employee employee = Employee();
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 3, 31),
            GrossPay = 5000m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "federal", TaxableWages = 4800m, Withheld = 400m },
                new UsTaxAmount { Code = "futa", TaxableWages = 5000m, Withheld = 30m },
                new UsTaxAmount { Code = "sui:NJ", TaxableWages = 5000m, Withheld = 150m },
            ],
            UsDeductions = [new UsDeductionAmount { Kind = UsDeductionKind.Hsa, Amount = 200m }],
        };
        CompanyData data = Data(employee, Run("PR-001", new DateTime(2026, 7, 1), PayRunStatus.Approved));

        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        Assert.Equal(6000m, ytd.Gross);
        Assert.Equal(4800m, ytd.WagesFor("federal"));
        Assert.Equal(400m, ytd.EmployeeFor("federal"));
        Assert.Equal(30m, ytd.EmployerFor("futa"));
        Assert.Equal(0m, ytd.EmployeeFor("futa"));
        Assert.Equal(6000m, ytd.WagesFor("sui:NJ"));
        Assert.Equal(180m, ytd.EmployerFor("sui:NJ"));
        Assert.Equal(200m, ytd.DeductedFor(UsDeductionKind.Hsa));
    }

    [Fact]
    public void FederalTaxOnRegularWagesCountsApprovedRunsAndEarlierThisYear()
    {
        // The "Earlier this year" form has no bonus split, so its federal tax counts as withheld from regular wages: 38.08 + 400 = 438.08.
        Employee employee = Employee();
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            UsTaxes = [new UsTaxAmount { Code = "federal", TaxableWages = 4800m, Withheld = 400m }],
        };
        PayRun regular = Run("PR-001", new DateTime(2026, 3, 1), PayRunStatus.Approved);
        regular.Lines[0].Us!.FederalRegularWithholding = 38.08m;
        PayRun draft = Run("PR-002", new DateTime(2026, 4, 1), PayRunStatus.Draft);
        draft.Lines[0].Us!.FederalRegularWithholding = 100m;

        UsYearToDate ytd = UsYearToDate.For(Data(employee, regular, draft), employee, PayDate, null);

        Assert.Equal(438.08m, ytd.FederalRegularWithholding);
    }

    [Fact]
    public void EarlierThisYearForAnotherYearIsIgnored()
    {
        Employee employee = Employee();
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2025,
            GrossPay = 5000m,
            UsTaxes = [new UsTaxAmount { Code = "social-security", TaxableWages = 5000m, Withheld = 310m }],
        };

        UsYearToDate ytd = UsYearToDate.For(Data(employee), employee, PayDate, null);

        Assert.Equal(0m, ytd.Gross);
        Assert.Equal(0m, ytd.WagesFor("social-security"));
    }
}
