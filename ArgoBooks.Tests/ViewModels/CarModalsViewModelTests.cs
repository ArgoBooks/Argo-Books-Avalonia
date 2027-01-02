using System.Reflection;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class CarModalsViewModelTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private CarModalsViewModel AddBusinessCar(string name, decimal? start, decimal? end, int year = 2026)
    {
        var modals = new CarModalsViewModel();
        modals.OpenAddCar(year);
        modals.FormName = name;
        modals.FormIsBusiness = true;
        modals.FormOdometerStart = start;
        modals.FormOdometerEnd = end;
        modals.SaveFormCommand.Execute(null);
        return modals;
    }

    private Car AddCarWithTrip()
    {
        var car = new Car { Id = "CAR-00001", Name = "Ford F-150", Kind = CarKind.Business };
        Company.Cars.Add(car);
        Company.Trips.Add(new Trip { Id = "TRP-00001", Date = new DateTime(2026, 3, 2), WhereTo = "Client", Purpose = "Meeting", Distance = 40m, CarId = car.Id });
        return car;
    }

    /// <summary>Starts a delete, presses the dialog's main button, which confirms a delete or closes a notice, and returns what the dialog said.</summary>
    private static string Delete(CarModalsViewModel modals, Car car)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = modals.DeleteCar(car);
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
    public void AddCar_Business_SavesItsReadingsForTheYear()
    {
        var modals = AddBusinessCar("Ford F-150", 12400m, 24100m);

        var car = Assert.Single(Company.Cars);
        Assert.Equal("CAR-00001", car.Id);
        Assert.Equal("Ford F-150", car.Name);
        Assert.Equal(CarKind.Business, car.Kind);
        var readings = Assert.Single(Company.MileageYears);
        Assert.Equal(car.Id, readings.CarId);
        Assert.Equal(2026, readings.Year);
        Assert.Equal(12400m, readings.OdometerStart);
        Assert.Equal(24100m, readings.OdometerEnd);
        Assert.False(modals.IsFormOpen);
    }

    [Fact]
    public void AddCar_Business_WithoutReadings_MakesNoReadingsRow()
    {
        AddBusinessCar("Ford F-150", null, null);

        Assert.Single(Company.Cars);
        Assert.Empty(Company.MileageYears);
    }

    [Fact]
    public void AddCar_Personal_NeedsSomeoneToPay()
    {
        Company.Employees.Add(new Employee { Id = "EMP-00001", Name = "Sam Lee" });
        var modals = new CarModalsViewModel();
        modals.OpenAddCar(2026);
        modals.FormName = "Sam's Corolla";
        modals.FormIsBusiness = false;

        modals.SaveFormCommand.Execute(null);
        Assert.Empty(Company.Cars);
        Assert.True(modals.IsFormOpen);
        Assert.NotNull(modals.FormOwnerError);

        modals.FormOwnerEmployee = modals.OwnerOptions.Single(o => o.Id == null);
        modals.FormOwnerName = "  ";
        modals.SaveFormCommand.Execute(null);
        Assert.Empty(Company.Cars);
        Assert.NotNull(modals.FormOwnerError);

        modals.FormOwnerEmployee = modals.OwnerOptions.Single(o => o.Id == "EMP-00001");
        modals.SaveFormCommand.Execute(null);

        var car = Assert.Single(Company.Cars);
        Assert.Equal(CarKind.Personal, car.Kind);
        Assert.Equal("EMP-00001", car.OwnerEmployeeId);
        Assert.Equal("Sam Lee", car.OwnerName);
        Assert.Empty(Company.MileageYears);
        Assert.False(modals.IsFormOpen);
    }

    [Fact]
    public void AddCar_Personal_ForSomeoneNotOnPayroll_KeepsTheTypedName()
    {
        var modals = new CarModalsViewModel();
        modals.OpenAddCar(2026);
        modals.FormName = "Jo's truck";
        modals.FormIsBusiness = false;
        modals.FormOwnerEmployee = modals.OwnerOptions.Single(o => o.Id == null);
        modals.FormOwnerName = " Jo Smith ";
        modals.SaveFormCommand.Execute(null);

        var car = Assert.Single(Company.Cars);
        Assert.Null(car.OwnerEmployeeId);
        Assert.Equal("Jo Smith", car.OwnerName);
    }

    [Fact]
    public void DeleteCar_WithTrips_IsRefused()
    {
        var car = AddCarWithTrip();
        var modals = new CarModalsViewModel();
        modals.OpenCars(2026);
        Assert.False(Assert.Single(modals.Cars).CanDelete);

        var message = Delete(modals, car);

        Assert.Single(Company.Cars);
        Assert.Equal("Delete this car's trips or move them to another car first.", message);
    }

    [Fact]
    public void DeleteCar_TakesItsReadingsToo_AndUndoBringsThemBack()
    {
        AddBusinessCar("Ford F-150", 12400m, 24100m);
        var car = Company.Cars.Single();
        Company.MileageYears.Add(new MileageYear { Year = 2025, CarId = car.Id, OdometerStart = 1000m, OdometerEnd = 12400m });
        var modals = new CarModalsViewModel();

        Delete(modals, car);
        Assert.Empty(Company.Cars);
        Assert.Empty(Company.MileageYears);

        Undo();
        Assert.Single(Company.Cars);
        Assert.Equal(2, Company.MileageYears.Count);
        Redo();
        Assert.Empty(Company.Cars);
        Assert.Empty(Company.MileageYears);
    }

    [Fact]
    public void AddCar_Undo_TakesItAway()
    {
        AddBusinessCar("Ford F-150", 12400m, 24100m);

        Undo();
        Assert.Empty(Company.Cars);
        Assert.Empty(Company.MileageYears);

        Redo();
        Assert.Single(Company.Cars);
        Assert.Single(Company.MileageYears);
    }

    [Fact]
    public void EditCar_ClearingBothReadings_RemovesTheRow_AsOneUndoStep()
    {
        AddBusinessCar("Ford F-150", 12400m, 24100m);
        var car = Company.Cars.Single();
        var modals = new CarModalsViewModel();

        modals.OpenEditCar(car, 2026);
        Assert.Equal(12400m, modals.FormOdometerStart);
        modals.FormName = "Work truck";
        modals.FormOdometerStart = null;
        modals.FormOdometerEnd = null;
        modals.SaveFormCommand.Execute(null);

        Assert.Equal("Work truck", car.Name);
        Assert.Empty(Company.MileageYears);

        Undo();
        Assert.Equal("Ford F-150", car.Name);
        var readings = Assert.Single(Company.MileageYears);
        Assert.Equal(24100m, readings.OdometerEnd);
    }

    [Fact]
    public void EditCar_WritesTheFirstReadingsRow_WithoutAddingAnother()
    {
        var car = new Car { Id = "CAR-00001", Name = "Ford F-150", Kind = CarKind.Business };
        Company.Cars.Add(car);
        var first = new MileageYear { Year = 2026, CarId = car.Id, OdometerStart = 100m };
        Company.MileageYears.Add(first);
        Company.MileageYears.Add(new MileageYear { Year = 2026, CarId = car.Id, OdometerStart = 900m });
        var modals = new CarModalsViewModel();

        modals.OpenEditCar(car, 2026);
        Assert.Equal(100m, modals.FormOdometerStart);
        modals.FormOdometerEnd = 5000m;
        modals.SaveFormCommand.Execute(null);

        Assert.Equal(2, Company.MileageYears.Count);
        Assert.Equal(5000m, first.OdometerEnd);
    }

    [Fact]
    public void Kind_IsLocked_OnceTheCarHasTrips()
    {
        var car = AddCarWithTrip();
        var modals = new CarModalsViewModel();

        modals.OpenEditCar(car, 2026);
        Assert.False(modals.CanChangeKind);
        Assert.False(modals.CanChangeOwner);

        modals.FormIsBusiness = false;
        modals.SaveFormCommand.Execute(null);
        Assert.Equal(CarKind.Business, car.Kind);

        Company.Trips.Clear();
        modals.OpenEditCar(car, 2026);
        Assert.True(modals.CanChangeKind);
        Assert.True(modals.CanChangeOwner);
    }

    [Fact]
    public void Fuel_IsAskedOnlyWhereTheRateDependsOnIt_AndSavedOnAPersonalCar()
    {
        var modals = new CarModalsViewModel();
        modals.OpenAddCar(2026);
        Assert.False(modals.ShowFuel);

        Company.Settings.Company.Country = "New Zealand";
        modals.OpenAddCar(2026);
        Assert.True(modals.ShowFuel);
        Assert.Equal(nameof(CarFuel.Petrol), modals.FormFuel?.Id);

        modals.FormName = "Sam's car";
        modals.FormIsBusiness = false;
        modals.FormOwnerEmployee = modals.OwnerOptions.Single(o => o.Id == null);
        modals.FormOwnerName = "Sam";
        modals.FormFuel = modals.FuelOptions.Single(o => o.Id == nameof(CarFuel.Electric));
        modals.SaveFormCommand.Execute(null);

        var car = Assert.Single(Company.Cars);
        Assert.Equal(CarFuel.Electric, car.Fuel);

        modals.OpenEditCar(car, 2026);
        Assert.Equal(nameof(CarFuel.Electric), modals.FormFuel?.Id);
    }

    [Fact]
    public void Size_IsAskedOnlyInABandedCountry_ShowsTheDefault_AndIsSavedOnAPersonalCar()
    {
        var modals = new CarModalsViewModel();
        modals.OpenAddCar(2026);
        Assert.False(modals.ShowSize);

        Company.Settings.Company.Country = "Ireland";
        modals.OpenAddCar(2026);
        Assert.True(modals.ShowSize);
        Assert.True(modals.ShowFuel);
        Assert.Equal(3, modals.SizeOptions.Count);
        Assert.Equal(nameof(CarSize.Engine1201To1500), modals.FormSize?.Id);

        Company.Settings.Company.Country = "France";
        modals.OpenAddCar(2026);
        Assert.Equal(5, modals.SizeOptions.Count);
        Assert.Equal(nameof(CarSize.Cv5), modals.FormSize?.Id);

        modals.FormName = "Sam's car";
        modals.FormIsBusiness = false;
        modals.FormOwnerEmployee = modals.OwnerOptions.Single(o => o.Id == null);
        modals.FormOwnerName = "Sam";
        modals.FormSize = modals.SizeOptions.Single(o => o.Id == nameof(CarSize.Cv7OrMore));
        modals.SaveFormCommand.Execute(null);

        var car = Assert.Single(Company.Cars);
        Assert.Equal(CarSize.Cv7OrMore, car.Size);

        modals.OpenEditCar(car, 2026);
        Assert.Equal(nameof(CarSize.Cv7OrMore), modals.FormSize?.Id);
    }

    [Fact]
    public void Size_InPoland_OffersTwoEngineSizes_WithOver900Picked()
    {
        Company.Settings.Company.Country = "Poland";
        var modals = new CarModalsViewModel();
        modals.OpenAddCar(2026);

        Assert.True(modals.ShowSize);
        Assert.True(modals.ShowFuel);
        Assert.Equal([nameof(CarSize.EngineUpTo900), nameof(CarSize.EngineOver900)], modals.SizeOptions.Select(o => o.Id));
        Assert.Equal(nameof(CarSize.EngineOver900), modals.FormSize?.Id);
        Assert.Contains("hydrogen", modals.SizeHint);
    }
}
