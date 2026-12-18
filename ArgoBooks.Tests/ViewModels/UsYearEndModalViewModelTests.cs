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
}
