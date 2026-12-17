using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Mileage on the pay run window: shown ticked, taken off when unticked, and paid once on approval.</summary>
public class PayRunModalsMileageTests : ModalViewModelTestBase
{
    private static Employee Salaried(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Province = "AB",
        PayType = PayType.Salary,
        PayRate = 52_000m,
        PayFrequency = PayFrequency.Biweekly,
    };

    /// <summary>Sam is owed 109.50 for two trips up to 14 August, and has a third trip after it. Dana has no car of her own.</summary>
    private (Trip July, Trip August, Trip Later) SamsTrips()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "AB";
        Company.Settings.Localization.Currency = "CAD";
        var sam = Salaried("EMP-001", "Sam Lee");
        Company.Employees.Add(sam);
        Company.Employees.Add(Salaried("EMP-002", "Dana Smith"));
        var car = new Car { Id = "CAR-00001", Name = "Sam's Corolla", Kind = CarKind.Personal, OwnerEmployeeId = sam.Id, OwnerName = sam.Name };
        Company.Cars.Add(car);

        Trip Drive(DateTime date, decimal km)
        {
            var trip = new Trip { Id = $"TRP-{Company.Trips.Count + 1:D5}", CarId = car.Id, Date = date, Distance = km };
            Company.Trips.Add(trip);
            return trip;
        }

        return (Drive(new DateTime(2026, 7, 20), 100m), Drive(new DateTime(2026, 8, 10), 50m), Drive(new DateTime(2026, 8, 20), 30m));
    }

    private static PayRunModalsViewModel OnStepTwo()
    {
        var vm = new PayRunModalsViewModel();
        vm.OpenRunModal();
        vm.PayDate = new DateTimeOffset(new DateTime(2026, 8, 14));
        vm.PeriodStart = new DateTimeOffset(new DateTime(2026, 8, 1));
        vm.PeriodEnd = new DateTimeOffset(new DateTime(2026, 8, 14));
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);
        return vm;
    }

    private static PayRunAmountRow Row(PayRunModalsViewModel vm, string employeeId) => vm.AmountRows.Single(r => r.EmployeeId == employeeId);

    private PayRunLine SamsLine() => Assert.Single(Company.PayRuns).Lines.Single(l => l.EmployeeId == "EMP-001");

    [Fact]
    public void OwedMileage_ShowsTickedOnlyForTheOneOwed()
    {
        SamsTrips();

        var vm = OnStepTwo();

        Assert.True(Row(vm, "EMP-001").IncludeMileage);
        Assert.NotEmpty(Row(vm, "EMP-001").MileageText);
        Assert.Empty(Row(vm, "EMP-002").MileageText);
    }

    [Fact]
    public void UntickingMileage_TakesItOffTheLine()
    {
        var (july, august, _) = SamsTrips();
        var vm = OnStepTwo();

        Row(vm, "EMP-001").IncludeMileage = false;
        vm.NextCommand.Execute(null);

        Assert.False(vm.ReviewRows.Single(r => r.EmployeeName == "Sam Lee").HasMileage);
        Assert.False(vm.HasMileage);

        vm.NextCommand.Execute(null);

        var line = SamsLine();
        Assert.Equal(0m, line.Mileage);
        Assert.Empty(line.MileageTrips);
        Assert.Equal(line.NetPay, Company.Expenses.Single(e => e.Id == line.ExpenseId).Total);
        Assert.False(MileagePayback.IsPaid(Company, july));
        Assert.False(MileagePayback.IsPaid(Company, august));
    }

    [Fact]
    public void TickingMileageAgain_PutsItBack()
    {
        SamsTrips();
        var vm = OnStepTwo();
        Row(vm, "EMP-001").IncludeMileage = false;

        Row(vm, "EMP-001").IncludeMileage = true;
        vm.NextCommand.Execute(null);

        Assert.True(vm.ReviewRows.Single(r => r.EmployeeName == "Sam Lee").HasMileage);
        Assert.True(vm.HasMileage);
    }

    [Fact]
    public void UntickingAndTickingAgain_LeavesPayAndDeductionsAlone()
    {
        SamsTrips();
        var payDate = new DateTime(2026, 8, 14);
        var before = new PayrollService().CreateDraft(Company, payDate, new DateTime(2026, 8, 1), payDate)!.Lines.Single(l => l.EmployeeId == "EMP-001");
        var vm = OnStepTwo();

        Row(vm, "EMP-001").IncludeMileage = false;
        Row(vm, "EMP-001").IncludeMileage = true;
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);

        var line = SamsLine();
        Assert.Equal(
            (before.GrossPay, before.CppEmployee, before.Cpp2Employee, before.EiEmployee, before.QpipEmployee,
                before.FederalTax, before.ProvincialTax, before.NetPay),
            (line.GrossPay, line.CppEmployee, line.Cpp2Employee, line.EiEmployee, line.QpipEmployee,
                line.FederalTax, line.ProvincialTax, line.NetPay));
        Assert.Equal(109.50m, line.Mileage);
        Assert.Equal(line.NetPay + 109.50m, line.TotalPaid);
    }

    [Fact]
    public void SteppingBack_KeepsMileageUnticked()
    {
        SamsTrips();
        var vm = OnStepTwo();
        Row(vm, "EMP-001").IncludeMileage = false;

        vm.BackCommand.Execute(null);
        vm.NextCommand.Execute(null);

        Assert.False(Row(vm, "EMP-001").IncludeMileage);
        vm.NextCommand.Execute(null);
        Assert.False(vm.HasMileage);
    }

    [Fact]
    public void ApprovingWithMileage_MarksTheTripsPaid()
    {
        var (july, august, later) = SamsTrips();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);
        Assert.True(vm.ReviewRows.Single(r => r.EmployeeName == "Sam Lee").HasMileage);
        Assert.False(vm.ReviewRows.Single(r => r.EmployeeName == "Dana Smith").HasMileage);
        Assert.True(vm.HasMileage);

        vm.NextCommand.Execute(null);

        var run = Assert.Single(Company.PayRuns);
        var line = SamsLine();
        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Equal(109.50m, line.Mileage);
        Assert.Equal(line.NetPay + 109.50m, Company.Expenses.Single(e => e.Id == line.ExpenseId).Total);
        Assert.Equal(run.Id, july.PaidByPayRunId);
        Assert.Equal((run.PayDate, 73.00m), MileagePayback.PaidDetail(Company, july));
        Assert.Equal((run.PayDate, 36.50m), MileagePayback.PaidDetail(Company, august));
        Assert.False(MileagePayback.IsPaid(Company, later));

        Undo();

        Assert.False(MileagePayback.IsPaid(Company, july));
        Assert.False(MileagePayback.IsPaid(Company, august));
    }

    [Fact]
    public void UndoingTheApprovalAndTheDelete_LeavesTheTripsPaidByTheRestoredPayBack()
    {
        var (july, august, _) = SamsTrips();
        var payBack = new MileagePayBackViewModel();
        payBack.Open();
        payBack.PaymentDate = new DateTimeOffset(new DateTime(2026, 8, 14));
        payBack.RecordPaymentCommand.Execute(null);
        var payment = Assert.Single(Company.Expenses);
        new ExpenseModalsViewModel().DeleteExpense(payment.Id);
        Assert.True(MileagePayback.IsOwed(Company, july));

        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);
        Assert.Equal(109.50m, SamsLine().Mileage);

        Undo();
        Undo();

        Assert.Contains(payment, Company.Expenses);
        Assert.Empty(Company.PayRuns);
        Assert.All([july, august], t => Assert.Equal(payment.Id, t.PaidByExpenseId));
        Assert.Equal((payment.Date, 73.00m), MileagePayback.PaidDetail(Company, july));
        Assert.Equal((payment.Date, 36.50m), MileagePayback.PaidDetail(Company, august));
        Assert.Null(MileagePayback.OwedTo(Company, "EMP-001", new DateTime(2026, 8, 14)));
    }

    [Fact]
    public void PayBackWhileTheRunIsOpen_IsNotPaidAgainOnApproval()
    {
        var (july, august, later) = SamsTrips();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);
        Assert.True(vm.HasMileage);

        var payBack = new MileagePayBackViewModel();
        payBack.Open();
        payBack.PaymentDate = new DateTimeOffset(new DateTime(2026, 8, 14));
        payBack.RecordPaymentCommand.Execute(null);
        var payment = Assert.Single(Company.Expenses);

        vm.NextCommand.Execute(null);

        var line = SamsLine();
        Assert.Equal(0m, line.Mileage);
        Assert.Empty(line.MileageTrips);
        Assert.Equal(line.NetPay, Company.Expenses.Single(e => e.Id == line.ExpenseId).Total);
        Assert.All([july, august], t => Assert.Equal((payment.Id, (string?)null), (t.PaidByExpenseId, t.PaidByPayRunId)));
        Assert.False(MileagePayback.IsPaid(Company, later));
    }
}
