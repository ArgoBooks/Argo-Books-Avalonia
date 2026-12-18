using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsYearEndModalViewModelTests : ModalViewModelTestBase
{
    [Fact]
    public void MarkAsFiledUndoesAndRedoes()
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "OH", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        var rates = UsTestPayroll.Rates();
        var service = UsTestPayroll.Service(rates);
        var run = service.CreateDraft(Company, new DateTime(2027, 2, 5), new DateTime(2027, 1, 23), new DateTime(2027, 2, 5))!;
        Company.PayRuns.Add(run);
        service.ApproveAndRecord(Company, run);
        var window = new UsYearEndModalViewModel(rates);
        window.Open();

        window.Form941!.MarkFiledCommand.Execute(null);

        Assert.True(window.Form941.IsFiled);
        Assert.Equal(UsFormKind.Form941, Assert.Single(Company.UsFiledForms!).Form);

        Undo();
        Assert.Null(Company.UsFiledForms);
        Assert.False(window.Form941.IsFiled);

        Redo();
        Assert.Single(Company.UsFiledForms!);
        Assert.True(window.Form941.IsFiled);
    }

    [Fact]
    public void AStateWithNoIncomeTaxGetsOnlyItsUnemploymentReport()
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "OH", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        Company.Employees.Add(new Employee
        {
            Id = "EMP-002", Name = "Sam Cruz", Province = "TX", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        var rates = UsTestPayroll.Rates();
        var service = UsTestPayroll.Service(rates);
        var run = service.CreateDraft(Company, new DateTime(2027, 2, 5), new DateTime(2027, 1, 23), new DateTime(2027, 2, 5))!;
        Company.PayRuns.Add(run);
        service.ApproveAndRecord(Company, run);
        var window = new UsYearEndModalViewModel(rates);
        window.Open();

        Assert.Equal(["Ohio", "Texas"], window.StateSections.Select(s => s.Title));
        Assert.Equal([UsFormKind.StateWithholding, UsFormKind.StateUnemployment],
            window.StateSections[0].Blocks.Select(b => b.Kind));
        Assert.Equal(UsFormKind.StateUnemployment, Assert.Single(window.StateSections[1].Blocks).Kind);
        Assert.Equal("OH", Assert.Single(window.StateYearBlocks).Jurisdiction);
    }

    [Fact]
    public void StateWorksheetRowsNameEachEmployeeAndProgram()
    {
        Efw2TestCompany.Fill(Company);
        Company.PayRuns.Clear();
        Company.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(2026, 8, 14),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 2_000m,
                [
                    new UsTaxLine { Code = "state:CA", AgencyId = "state:CA", TaxableWages = 2_000m, Employee = 60m },
                    new UsTaxLine { Code = "sui:CA", AgencyId = "sui:CA", TaxableWages = 2_000m, Employer = 68m },
                    new UsTaxLine
                    {
                        Code = "program:CA:SDI", Name = "California State Disability Insurance", AgencyId = "state:CA",
                        TaxableWages = 2_000m, Employee = 26m,
                    },
                ],
                [], province: "CA")));
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        var california = window.StateSections.Single(s => s.Title == "California");
        var labels = california.Blocks.SelectMany(b => b.Rows).Select(r => r.Label).ToList();

        Assert.Contains("Casey R Jones, SSN ending 6789: Gross wages", labels);
        Assert.Contains("Casey R Jones, SSN ending 6789: State income tax withheld", labels);
        Assert.Contains("California State Disability Insurance: withheld from pay", labels);
        Assert.Contains("California State Disability Insurance: taxable wages", labels);
    }

    [Fact]
    public void AChangedBox13TickReadsAsTickedOrNot()
    {
        Efw2TestCompany.Fill(Company);
        var dana = Company.Employees.Single(e => e.Id == "EMP-002");
        dana.Us!.StatutoryEmployee = true;
        UsFormFigures.MarkFiled(Company, UsFormKind.W2, Efw2TestCompany.Year, null, null,
            UsFormFigures.W2Lines(UsFormFigures.W2s(Company, Efw2TestCompany.Year, Efw2TestCompany.Rates)));
        dana.Us.StatutoryEmployee = false;
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        var change = Assert.Single(window.W2Filing!.Changes);
        Assert.Equal(("Ticked", "Not ticked"), (change.Filed, change.Now));
    }
}
