using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class UsPayrollModelTests
{
    private static string Serialize(CompanyData data) => JsonSerializer.Serialize(data, FileService.JsonOptions);

    private static CompanyData Deserialize(string json) =>
        JsonSerializer.Deserialize<CompanyData>(json, FileService.JsonOptions)!;

    [Fact]
    public void FileWithoutUsDataRoundTripsUnchanged()
    {
        var data = new CompanyData();
        data.Employees.Add(new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "AB" });
        data.PayRuns.Add(new PayRun { Id = "PR-001", Lines = [new PayRunLine { EmployeeId = "EMP-001" }] });

        string json = Serialize(data);

        foreach (string key in new[] { "\"us\"", "\"usPayroll\"", "\"usFiledForms\"", "\"usRemittanceExpenseIds\"", "\"earlierThisYear\"" })
            Assert.DoesNotContain(key, json);

        CompanyData back = Deserialize(json);
        Assert.Null(back.Employees[0].Us);
        Assert.Null(back.Employees[0].EarlierThisYear);
        Assert.Null(back.PayRuns[0].Lines[0].Us);
        Assert.Null(back.UsFiledForms);
    }

    [Fact]
    public void UsEmployeeRoundTrips()
    {
        var data = new CompanyData();
        data.Employees.Add(new Employee
        {
            Id = "EMP-002",
            Name = "Sam Lee",
            Province = "TX",
            Us = new UsEmployee
            {
                W4 = new UsW4 { FilingStatus = UsFilingStatus.MarriedJointly, DependentsAmount = 2000m },
                Deductions =
                [
                    new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 5m, IsPercentOfGross = true },
                    new UsDeduction { Kind = UsDeductionKind.Hsa, Amount = 50m },
                ],
                SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerHoursWorked, HoursEarned = 1m, PerHoursWorked = 30m, Cap = 40m },
                WorkLocalAreaIds = ["a", "b"],
            },
        });

        UsEmployee us = Deserialize(Serialize(data)).Employees[0].Us!;

        Assert.Equal(UsFilingStatus.MarriedJointly, us.W4.FilingStatus);
        Assert.Equal(2000m, us.W4.DependentsAmount);
        Assert.Equal(2, us.Deductions.Count);
        Assert.Equal(UsDeductionKind.Traditional401k, us.Deductions[0].Kind);
        Assert.Equal(5m, us.Deductions[0].Amount);
        Assert.True(us.Deductions[0].IsPercentOfGross);
        Assert.Equal(UsDeductionKind.Hsa, us.Deductions[1].Kind);
        Assert.Equal(50m, us.Deductions[1].Amount);
        Assert.False(us.Deductions[1].IsPercentOfGross);
        Assert.Equal(1m, us.SickLeave!.HoursEarned);
        Assert.Equal(30m, us.SickLeave.PerHoursWorked);
        Assert.Equal(40m, us.SickLeave.Cap);
        Assert.Equal(["a", "b"], us.WorkLocalAreaIds);
    }

    [Fact]
    public void PreviewIsOnInDebug() => Assert.True(PayrollPreview.Enabled);
}
