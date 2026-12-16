using System.Reflection;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class MileageModalsViewModelTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private Car AddCar(string id, string name, CarKind kind = CarKind.Business, string? ownerId = null, string ownerName = "")
    {
        var car = new Car { Id = id, Name = name, Kind = kind, OwnerEmployeeId = ownerId, OwnerName = ownerName };
        Company.Cars.Add(car);
        return car;
    }

    private static void Fill(MileageModalsViewModel modals)
    {
        modals.FormDate = new DateTimeOffset(new DateTime(2026, 3, 2));
        modals.FormWhereTo = "Client";
        modals.FormPurpose = "Meeting";
        modals.FormDistanceText = "40";
    }

    private Trip AddPaidTrip(Car car)
    {
        Company.Expenses.Add(new Expense { Id = "EXP-00001" });
        var trip = new Trip
        {
            Id = "TRP-00001", Date = new DateTime(2026, 3, 2), WhereTo = "Client", Purpose = "Meeting",
            Distance = 40m, CarId = car.Id, PaidByExpenseId = "EXP-00001"
        };
        Company.Trips.Add(trip);
        return trip;
    }

    /// <summary>Starts a delete, presses the dialog's main button, and returns what the dialog said.</summary>
    private static string Delete(MileageModalsViewModel modals, Trip trip)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = modals.DeleteTrip(trip);
            var message = dialog.Message;
            if (dialog.IsOpen)
                dialog.PrimaryActionCommand.Execute(null);
            return message;
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    [Fact]
    public void Save_StoresTheCarAndDriver()
    {
        AddCar("CAR-00001", "Ford F-150");
        var van = AddCar("CAR-00002", "Van");
        Company.Employees.Add(new Employee { Id = "EMP-00001", Name = "Sam Lee" });
        var modals = new MileageModalsViewModel();
        modals.OpenAddModal();
        Fill(modals);
        modals.FormCar = modals.CarOptions.First(o => o.Id == van.Id);
        modals.FormDriver = modals.DriverOptions.First(o => o.Id == "EMP-00001");
        modals.SaveFormCommand.Execute(null);

        var trip = Assert.Single(Company.Trips);
        Assert.Equal(van.Id, trip.CarId);
        Assert.Equal("EMP-00001", trip.DriverEmployeeId);
        Assert.Equal("Sam Lee", trip.DriverName);
    }

    [Fact]
    public void Save_SomeoneElse_StoresOnlyTheTypedName()
    {
        AddCar("CAR-00001", "Ford F-150");
        Company.Employees.Add(new Employee { Id = "EMP-00001", Name = "Sam Lee" });
        var modals = new MileageModalsViewModel();
        modals.OpenAddModal();
        Fill(modals);
        modals.FormDriver = modals.DriverOptions.First(o => o.Id == null);
        modals.FormDriverName = "Pat";
        modals.SaveFormCommand.Execute(null);

        var trip = Assert.Single(Company.Trips);
        Assert.Null(trip.DriverEmployeeId);
        Assert.Equal("Pat", trip.DriverName);
    }

    [Fact]
    public void NewTrip_WithNoTrips_DefaultsToTheMainCar()
    {
        AddCar("CAR-00001", "Corolla", CarKind.Personal, ownerName: "Sam Lee");
        var van = AddCar("CAR-00002", "Van");
        var modals = new MileageModalsViewModel();

        modals.OpenAddModal();

        Assert.Equal(van.Id, modals.FormCar?.Id);
        Assert.True(modals.ShowCarPicker);
    }

    /// <summary>Typing in a staff member's trips one after another keeps their car picked.</summary>
    [Fact]
    public void NewTrip_DefaultsToTheCarOfTheLastTripSaved()
    {
        var ford = AddCar("CAR-00001", "Ford F-150");
        var corolla = AddCar("CAR-00002", "Corolla", CarKind.Personal, "EMP-00001", "Sam Lee");
        Company.Employees.Add(new Employee { Id = "EMP-00001", Name = "Sam Lee" });
        Company.Trips.Add(new Trip
        {
            Id = "TRP-00001", Date = new DateTime(2026, 6, 1), WhereTo = "A", Purpose = "B", Distance = 5m, CarId = ford.Id,
            CreatedAt = new DateTime(2026, 1, 1)
        });
        var modals = new MileageModalsViewModel();
        modals.OpenAddModal();
        Fill(modals);
        modals.FormCar = modals.CarOptions.First(o => o.Id == corolla.Id);
        modals.SaveFormCommand.Execute(null);

        modals.OpenAddModal();

        Assert.Equal(corolla.Id, modals.FormCar?.Id);
    }

    [Fact]
    public void PersonalCar_TripIsDrivenByItsOwner()
    {
        AddCar("CAR-00001", "Ford F-150");
        var corolla = AddCar("CAR-00002", "Corolla", CarKind.Personal, "EMP-00001", "Sam Lee");
        Company.Employees.Add(new Employee { Id = "EMP-00001", Name = "Sam Lee" });
        var modals = new MileageModalsViewModel();
        modals.OpenAddModal();
        Fill(modals);
        modals.FormCar = modals.CarOptions.First(o => o.Id == corolla.Id);

        Assert.False(modals.ShowDriverPicker);
        Assert.Equal("Driven by Sam Lee", modals.DrivenByText);

        modals.SaveFormCommand.Execute(null);

        var trip = Assert.Single(Company.Trips);
        Assert.Equal("EMP-00001", trip.DriverEmployeeId);
        Assert.Equal("Sam Lee", trip.DriverName);
    }

    [Fact]
    public void PaidTrip_LocksDateDistanceAndCar()
    {
        var car = AddCar("CAR-00001", "Ford F-150");
        var trip = AddPaidTrip(car);
        var modals = new MileageModalsViewModel();

        modals.OpenEditModal(trip);

        Assert.True(modals.IsPaid);
        Assert.False(modals.CanEditPaidFields);
        Assert.Equal("This trip has been paid back.", modals.PaidText);
    }

    [Fact]
    public void PaidTrip_CannotBeDeleted()
    {
        var car = AddCar("CAR-00001", "Ford F-150");
        var trip = AddPaidTrip(car);

        var message = Delete(new MileageModalsViewModel(), trip);

        Assert.Equal("This trip has been paid back.", message);
        Assert.Contains(trip, Company.Trips);
    }
}
