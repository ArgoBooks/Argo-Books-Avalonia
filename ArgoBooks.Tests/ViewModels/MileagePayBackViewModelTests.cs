using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class MileagePayBackViewModelTests : ModalViewModelTestBase
{
    private Car SamsCar()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "AB";
        Company.Settings.Localization.Currency = "CAD";
        var sam = new Employee { Id = "EMP-001", Name = "Sam Lee", Province = "AB" };
        Company.Employees.Add(sam);
        var car = new Car { Id = "CAR-00001", Name = "Sam's Corolla", Kind = CarKind.Personal, OwnerEmployeeId = sam.Id, OwnerName = sam.Name };
        Company.Cars.Add(car);
        return car;
    }

    private Trip Drive(Car car, DateTime date, decimal km)
    {
        var trip = new Trip
        {
            Id = $"TRP-{Company.Trips.Count + 1:D5}",
            CarId = car.Id,
            Date = date,
            Distance = km,
            WhereTo = "Client",
            CreatedAt = new DateTime(2026, 1, 1).AddSeconds(Company.Trips.Count),
        };
        Company.Trips.Add(trip);
        return trip;
    }

    [Fact]
    public void RecordPayment_AddsTheExpenseAndUndoTakesItAway()
    {
        var car = SamsCar();
        var july = Drive(car, new DateTime(2026, 7, 20), 100m);
        var august = Drive(car, new DateTime(2026, 8, 10), 50m);
        var vm = new MileagePayBackViewModel();

        vm.Open();
        var person = Assert.Single(vm.People);
        vm.ChoosePersonCommand.Execute(person);
        vm.RecordPaymentCommand.Execute(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal(109.50m, expense.Total);
        Assert.Equal("Mileage for Sam Lee: 2 trips, 150 km", expense.Description);
        Assert.Equal(DateTime.Today, expense.Date);
        Assert.All([july, august], t => Assert.Equal(expense.Id, t.PaidByExpenseId));
        Assert.Equal("Add mileage payment to 'Sam Lee'", App.UndoRedoManager.UndoDescription);
        Assert.False(vm.IsOpen);

        Undo();

        Assert.Empty(Company.Expenses);
        Assert.False(MileagePayback.IsPaid(Company, july));
        Assert.False(MileagePayback.IsPaid(Company, august));
        Assert.Equal(109.50m, Assert.Single(MileagePayback.Owed(Company, DateTime.Today)).Amount);

        Redo();

        Assert.Same(expense, Assert.Single(Company.Expenses));
        Assert.True(MileagePayback.IsPaid(Company, july));
        Assert.True(MileagePayback.IsPaid(Company, august));
    }

    [Fact]
    public void PaymentDate_LeavesOutLaterTrips()
    {
        var car = SamsCar();
        var july = Drive(car, new DateTime(2026, 7, 20), 100m);
        var august = Drive(car, new DateTime(2026, 8, 10), 50m);
        var later = Drive(car, new DateTime(2026, 8, 20), 30m);
        var vm = new MileagePayBackViewModel();
        vm.Open();
        Assert.Equal(131.40m, Assert.Single(vm.People).Amount);

        vm.PaymentDate = new DateTimeOffset(new DateTime(2026, 8, 14));

        Assert.Equal(109.50m, Assert.Single(vm.People).Amount);
        Assert.Equal(2, vm.Trips.Count);
        vm.RecordPaymentCommand.Execute(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal(109.50m, expense.Total);
        Assert.Equal(new DateTime(2026, 8, 14), expense.Date);
        Assert.True(MileagePayback.IsPaid(Company, july));
        Assert.True(MileagePayback.IsPaid(Company, august));
        Assert.False(MileagePayback.IsPaid(Company, later));
    }

    [Fact]
    public void RecordPayment_StaysOffWhenNoTripHasARate()
    {
        var car = SamsCar();
        Drive(car, new DateTime(2030, 2, 1), 100m);
        var vm = new MileagePayBackViewModel();
        vm.Open();

        vm.PaymentDate = new DateTimeOffset(new DateTime(2030, 2, 28));

        var person = Assert.Single(vm.People);
        Assert.Same(person, vm.SelectedPerson);
        Assert.Equal(0m, person.Amount);
        Assert.Equal(["There's no rate for 2030 yet."], vm.NoRateNotes);
        Assert.False(vm.CanRecord);

        vm.RecordPaymentCommand.Execute(null);

        Assert.Empty(Company.Expenses);
        Assert.Null(App.UndoRedoManager.UndoDescription);
    }

    [Fact]
    public void RecordPayment_PaysNobodyElse_WhenTheChosenPersonWasPaidMeanwhile()
    {
        var samsCar = SamsCar();
        var patsCar = new Car { Id = "CAR-00002", Name = "Pat's Civic", Kind = CarKind.Personal, OwnerName = "Pat Doe" };
        Company.Cars.Add(patsCar);
        Drive(samsCar, new DateTime(2026, 7, 20), 100m);
        var patsTrip = Drive(patsCar, new DateTime(2026, 7, 21), 40m);
        var vm = new MileagePayBackViewModel();
        vm.Open();
        Assert.Equal(2, vm.People.Count);
        vm.ChoosePersonCommand.Execute(vm.People.Single(p => p.Name == "Sam Lee"));

        MileagePayback.RecordPayment(Company, MileagePayback.OwedTo(Company, "EMP-001", DateTime.Today)!, DateTime.Today);
        vm.RecordPaymentCommand.Execute(null);

        Assert.Single(Company.Expenses);
        Assert.False(MileagePayback.IsPaid(Company, patsTrip));
        Assert.Null(App.UndoRedoManager.UndoDescription);
        Assert.Equal("Pat Doe", Assert.Single(vm.People).Name);
        Assert.True(vm.IsOpen);
    }

    [Fact]
    public void TypingTheRate_PricesTheTrips()
    {
        var car = SamsCar();
        Company.Settings.Company.Country = "GB";
        Drive(car, new DateTime(2026, 2, 1), 100m);
        var vm = new MileagePayBackViewModel();
        vm.Open();
        Assert.True(vm.ShowRate);
        Assert.False(vm.CanRecord);

        vm.Rate = 0.45m;

        Assert.Equal(0.45m, Company.Settings.MileageRate);
        Assert.Equal(45.00m, Assert.Single(vm.People).Amount);
        Assert.Empty(vm.NoRateNotes);
        Assert.True(vm.CanRecord);
    }

    [Fact]
    public void InCanada_ThereIsNoRateBox()
    {
        Drive(SamsCar(), new DateTime(2026, 2, 1), 100m);
        var vm = new MileagePayBackViewModel();

        vm.Open();

        Assert.False(vm.ShowRate);
    }
}
