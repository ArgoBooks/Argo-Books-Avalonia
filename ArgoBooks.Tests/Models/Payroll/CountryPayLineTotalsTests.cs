using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Models.Payroll;

/// <summary>A South African, Singapore or Irish line's government amounts reach the run totals that the reports, the dashboard and the phone read, and none of it is counted as owed to CRA.</summary>
public class CountryPayLineTotalsTests
{
    private const decimal Gross = 5_000m;

    private static PayrollStatutoryLine Statutory(string code, string agency, decimal employee, decimal employer) =>
        new() { Code = code, Name = code, AgencyId = agency, AgencyName = agency, Employee = employee, Employer = employer, Wages = Gross };

    private static PayRun RunOf(PayRunLine line) => new() { Id = "PR-0001", Lines = [line] };

    [Fact]
    public void ASingaporeLine_AddsItsCpfAndSdlToTheRunTotals()
    {
        var line = new PayRunLine
        {
            EmployeeId = "EMP-001",
            GrossPay = Gross,
            NetPay = Gross - 600m,
            Sg = new SgPayLine { Statutory = [Statutory("cpf", "cpf", 600m, 360m), Statutory("sdl", "cpf", 0m, 10m)] },
        };
        PayRun run = RunOf(line);

        Assert.Equal(970m, line.SgRemittance);
        Assert.Equal(970m, line.TotalRemittance);
        Assert.Equal(0m, line.CraRemittance);
        Assert.Equal(0m, line.ZaRemittance);
        Assert.Equal(370m, line.EmployerShare);
        Assert.Equal(600m, run.TotalWithheld);
        Assert.Equal(370m, run.TotalEmployerShare);
        Assert.Equal(970m, run.TotalRemittance);
        Assert.Equal(0m, run.CraRemittance);
        Assert.Equal(Gross + 370m, run.TotalCost);
    }

    [Fact]
    public void AnIrishLine_AddsWhatIsOwedToTheRunTotals_AndLeavesItsBenefitsOutOfTheCost()
    {
        var line = new PayRunLine
        {
            EmployeeId = "EMP-001",
            GrossPay = Gross + 337.50m,
            NetPay = 3_642.12m,
            Ie = new IePayLine
            {
                CashPay = Gross,
                NotionalPay = 337.50m,
                Statutory = [Statutory("income-tax", "revenue", 1_005.83m, 0m), Statutory("prsi", "revenue", 232.18m, 0m), Statutory("pension", "pension:prsa", 100m, 50m)],
            },
        };
        PayRun run = RunOf(line);

        Assert.Equal(1_388.01m, line.IeRemittance);
        Assert.Equal(1_388.01m, line.TotalRemittance);
        Assert.Equal(0m, line.CraRemittance);
        Assert.Equal(0m, line.SgRemittance);
        Assert.Equal(0m, line.ZaRemittance);
        Assert.Equal(50m, line.EmployerShare);
        Assert.Equal(337.50m, line.NotionalPay);
        Assert.Equal(337.50m, run.TotalNotionalPay);
        Assert.Equal(1_338.01m, run.TotalWithheld);
        Assert.Equal(50m, run.TotalEmployerShare);
        Assert.Equal(1_388.01m, run.TotalRemittance);
        Assert.Equal(0m, run.CraRemittance);
        Assert.Equal(Gross + 50m, run.TotalCost);
    }

    [Fact]
    public void ALineFromAnotherCountry_HasNoNotionalPay()
    {
        var line = new PayRunLine { EmployeeId = "EMP-001", GrossPay = Gross, NetPay = Gross };

        Assert.Equal(0m, line.NotionalPay);
        Assert.Equal(0m, line.IeRemittance);
        Assert.Equal(Gross, RunOf(line).TotalCost);
    }

    [Fact]
    public void ASouthAfricanLine_AddsItsPayeUifAndSdlToTheRunTotals()
    {
        var line = new PayRunLine
        {
            EmployeeId = "EMP-001",
            GrossPay = Gross,
            NetPay = Gross - 1_000m,
            Za = new ZaPayLine { Statutory = [Statutory("paye", "sars", 950m, 0m), Statutory("uif", "sars", 50m, 50m)] },
        };
        PayRun run = RunOf(line);

        Assert.Equal(1_050m, line.ZaRemittance);
        Assert.Equal(1_050m, line.TotalRemittance);
        Assert.Equal(0m, line.CraRemittance);
        Assert.Equal(0m, line.SgRemittance);
        Assert.Equal(50m, line.EmployerShare);
        Assert.Equal(1_000m, run.TotalWithheld);
        Assert.Equal(50m, run.TotalEmployerShare);
        Assert.Equal(1_050m, run.TotalRemittance);
        Assert.Equal(0m, run.CraRemittance);
        Assert.Equal(Gross + 50m, run.TotalCost);
    }

    [Fact]
    public void TheThreeSums_ComeFromTheStatutoryLines()
    {
        var sg = new SgPayLine { Statutory = [Statutory("cpf", "cpf", 600m, 360m), Statutory("cdac", "cpf", 1m, 0m)] };
        var za = new ZaPayLine { Statutory = [Statutory("uif", "sars", 50m, 50m), Statutory("sdl", "sars", 0m, 50m)] };
        var ie = new IePayLine { Statutory = [Statutory("prsi", "revenue", 28.28m, 74.10m), Statutory("myfuturefund", "naersa", 9.75m, 9.75m)] };

        Assert.Equal((961m, 601m, 360m), (sg.TotalStatutory, sg.EmployeeShare, sg.EmployerShare));
        Assert.Equal((121.88m, 38.03m, 83.85m), (ie.TotalStatutory, ie.EmployeeShare, ie.EmployerShare));
        Assert.Equal((150m, 50m, 100m), (za.TotalStatutory, za.EmployeeShare, za.EmployerShare));
    }

    [Fact]
    public void Negated_FlipsEveryAmountAndKeepsTheNames()
    {
        PayrollStatutoryLine line = Statutory("cpf", "cpf", 600m, 360m);

        PayrollStatutoryLine negated = line.Negated();

        Assert.Equal((-600m, -360m, -Gross), (negated.Employee, negated.Employer, negated.Wages));
        Assert.Equal((line.Code, line.Name, line.AgencyId, line.AgencyName), (negated.Code, negated.Name, negated.AgencyId, negated.AgencyName));
    }

    [Fact]
    public void FilingRecords_AreEmptyUntilSomethingIsRecorded_AndCopiesAreTheirOwn()
    {
        var sg = new SgPayrollFilingRecords();
        var za = new ZaPayrollFilingRecords();
        var ie = new IePayrollFilingRecords();
        Assert.True(sg.IsEmpty);
        Assert.True(za.IsEmpty);
        Assert.True(ie.IsEmpty);

        sg.Payments.Add(new PayrollPayment { Id = "PAY-1", AgencyId = "cpf", Amount = 970m, ExpenseId = "EXP-1" });
        za.Returns.Add(new PayrollFiledReturn { Kind = "emp201", Key = "2026-12", FiledOn = new DateTime(2027, 1, 7) });
        Assert.False(sg.IsEmpty);
        Assert.False(za.IsEmpty);
        ie.Payments.Add(new PayrollPayment { Id = "PAY-2", AgencyId = "revenue", Amount = 1_388.01m, ExpenseId = "EXP-2" });
        Assert.False(ie.IsEmpty);

        SgPayrollFilingRecords sgCopy = sg.Copy();
        ZaPayrollFilingRecords zaCopy = za.Copy();
        IePayrollFilingRecords ieCopy = ie.Copy();
        sgCopy.Payments[0].Amount = 1m;
        zaCopy.Returns.Clear();
        ieCopy.Payments[0].Amount = 1m;

        Assert.Equal(970m, sg.Payments[0].Amount);
        Assert.Single(za.Returns);
        Assert.Equal(1_388.01m, ie.Payments[0].Amount);
    }
}
