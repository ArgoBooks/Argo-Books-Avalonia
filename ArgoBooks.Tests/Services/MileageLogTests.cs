using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class MileageLogTests
{
    private static CompanyData Company(string? country = "Canada") =>
        new() { Settings = { Company = { Country = country } } };

    private static Car AddCar(CompanyData data, string name, CarKind kind = CarKind.Business)
    {
        var car = new Car { Id = new IdGenerator(data).NextCarId(), Name = name, Kind = kind };
        data.Cars.Add(car);
        return car;
    }

    private static Trip Drive(CompanyData data, Car? car, DateTime date, decimal distance)
    {
        var trip = new Trip { Id = $"TRIP-{Guid.NewGuid():N}", CarId = car?.Id ?? string.Empty, Date = date, Distance = distance };
        data.Trips.Add(trip);
        return trip;
    }

    private static void Readings(CompanyData data, Car? car, int year, decimal? start, decimal? end) =>
        data.MileageYears.Add(new MileageYear { Year = year, CarId = car?.Id ?? string.Empty, OdometerStart = start, OdometerEnd = end });

    [Fact]
    public void BusinessUse_IsTripsOverTheReadings()
    {
        var data = Company();
        var van = AddCar(data, "Van");
        Drive(data, van, new DateTime(2025, 3, 1), 4000m);
        Drive(data, van, new DateTime(2025, 6, 1), 4420m);
        Readings(data, van, 2025, 41800m, 53000m);

        var summary = MileageLog.For(data, 2025);

        Assert.Equal(8420m, summary.BusinessDistance);
        Assert.Equal(11200m, summary.TotalDistance);
        Assert.Equal(75.2m, summary.BusinessPercent);
        Assert.Equal(75.2m, summary.LogPercent);
        Assert.Equal(1, summary.BusinessCarCount);
    }

    [Fact]
    public void BusinessUse_NeedsBothReadings()
    {
        var data = Company();
        var van = AddCar(data, "Van");
        Drive(data, van, new DateTime(2025, 3, 1), 100m);
        Readings(data, van, 2025, 41800m, null);

        var summary = MileageLog.For(data, 2025);

        Assert.False(summary.HasReadings);
        Assert.Null(summary.TotalDistance);
        Assert.Null(summary.BusinessPercent);
        Assert.True(summary.MissingReadings);
    }

    [Fact]
    public void TripsAboveTheReadings_HaveNoPercent()
    {
        var data = Company();
        var van = AddCar(data, "Van");
        Drive(data, van, new DateTime(2025, 3, 1), 500m);
        Readings(data, van, 2025, 1000m, 1300m);

        var summary = MileageLog.For(data, 2025);

        Assert.True(summary.TripsExceedReadings);
        Assert.Null(summary.BusinessPercent);
    }

    [Fact]
    public void EndNotAboveStart_WithTrips_IsTripsAboveTheReadings()
    {
        var data = Company();
        var van = AddCar(data, "Van");
        Drive(data, van, new DateTime(2025, 3, 1), 50m);
        Readings(data, van, 2025, 1000m, 900m);

        var summary = MileageLog.For(data, 2025);
        var car = MileageLog.ForCar(data, van, 2025);

        Assert.Null(summary.TotalDistance);
        Assert.True(summary.TripsExceedReadings);
        Assert.True(car.ReadingsBackwards);
        Assert.True(car.TripsExceedReadings);
    }

    [Fact]
    public void TripsInOtherYears_AreNotCounted()
    {
        var data = Company();
        var van = AddCar(data, "Van");
        Drive(data, van, new DateTime(2024, 12, 31), 10m);
        Drive(data, van, new DateTime(2025, 1, 1), 20m);

        Assert.Equal(1, MileageLog.For(data, 2024).TripCount);
        Assert.Equal(10m, MileageLog.For(data, 2024).BusinessDistance);
        Assert.Equal(1, MileageLog.For(data, 2025).TripCount);
        Assert.Equal(20m, MileageLog.For(data, 2025).BusinessDistance);
    }

    [Fact]
    public void For_CombinesBusinessCars()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        AddCar(data, "Spare");
        Drive(data, truck, new DateTime(2025, 3, 1), 600m);
        Drive(data, van, new DateTime(2025, 4, 1), 300m);
        Readings(data, truck, 2025, 0m, 1000m);
        Readings(data, van, 2025, 5000m, 6000m);

        var summary = MileageLog.For(data, 2025);

        Assert.Equal(900m, summary.BusinessDistance);
        Assert.Equal(2000m, summary.TotalDistance);
        Assert.Equal(45.0m, summary.BusinessPercent);
        Assert.Equal(2, summary.BusinessCarCount);
        Assert.Equal(60.0m, MileageLog.ForCar(data, truck, 2025).BusinessPercent);
    }

    [Fact]
    public void For_ABusinessCarWithReadingsButNoTrips_LowersBusinessUse()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        AddCar(data, "Spare");
        var weekend = AddCar(data, "Weekend car");
        Drive(data, truck, new DateTime(2025, 3, 1), 600m);
        Drive(data, van, new DateTime(2025, 4, 1), 300m);
        Readings(data, truck, 2025, 0m, 1000m);
        Readings(data, van, 2025, 5000m, 6000m);
        Readings(data, weekend, 2025, 0m, 10000m);

        var summary = MileageLog.For(data, 2025);

        Assert.Equal(900m, summary.BusinessDistance);
        Assert.Equal(12000m, summary.TotalDistance);
        Assert.Equal(7.5m, summary.BusinessPercent);
        Assert.True(summary.HasReadings);
        Assert.Equal(3, summary.BusinessCarCount);
        Assert.Equal(2, summary.TripCount);
    }

    [Fact]
    public void For_LeavesOutPersonalCars()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        var civic = AddCar(data, "Civic", CarKind.Personal);
        Drive(data, truck, new DateTime(2025, 3, 1), 600m);
        Drive(data, van, new DateTime(2025, 4, 1), 300m);
        Drive(data, civic, new DateTime(2025, 5, 1), 200m);
        Readings(data, truck, 2025, 0m, 1000m);
        Readings(data, van, 2025, 5000m, 6000m);

        var summary = MileageLog.For(data, 2025);

        Assert.Equal(2, summary.TripCount);
        Assert.Equal(900m, summary.BusinessDistance);
        Assert.Equal(2, summary.BusinessCarCount);
        Assert.Equal(2, MileageLog.BusinessTripsIn(data, 2025).Count);
        Assert.Equal(3, MileageLog.TripsIn(data, 2025).Count);
    }

    [Fact]
    public void For_NoPercentWhenOneCarExceedsItsReadings()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        Drive(data, truck, new DateTime(2025, 3, 1), 1200m);
        Drive(data, van, new DateTime(2025, 4, 1), 100m);
        Readings(data, truck, 2025, 0m, 1000m);
        Readings(data, van, 2025, 0m, 5000m);

        var summary = MileageLog.For(data, 2025);

        Assert.True(summary.TripsExceedReadings);
        Assert.Null(summary.BusinessPercent);
    }

    [Fact]
    public void For_NoTotalWhenABusinessCarWithTripsHasNoReadings()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        Drive(data, truck, new DateTime(2025, 3, 1), 600m);
        Drive(data, van, new DateTime(2025, 4, 1), 300m);
        Readings(data, truck, 2025, 0m, 1000m);

        var summary = MileageLog.For(data, 2025);

        Assert.False(summary.HasReadings);
        Assert.Null(summary.TotalDistance);
        Assert.Null(summary.BusinessPercent);
        Assert.True(summary.MissingReadings);
    }

    [Fact]
    public void MainCar_IsTheBusinessCarOfTheLatestTrip()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        var civic = AddCar(data, "Civic", CarKind.Personal);
        Drive(data, van, new DateTime(2025, 6, 1), 10m).CreatedAt = new DateTime(2025, 6, 1, 9, 0, 0);
        Drive(data, truck, new DateTime(2025, 6, 1), 10m).CreatedAt = new DateTime(2025, 6, 1, 17, 0, 0);
        Drive(data, van, new DateTime(2025, 3, 1), 10m).CreatedAt = new DateTime(2025, 12, 1);
        Drive(data, civic, new DateTime(2025, 9, 1), 10m);

        Assert.Same(truck, MileageLog.MainCar(data));
    }

    [Fact]
    public void MainCar_WithoutTrips_IsTheFirstBusinessCar_NeverAPersonalOne()
    {
        var data = Company();
        Assert.Null(MileageLog.MainCar(data));

        var civic = AddCar(data, "Civic", CarKind.Personal);
        Drive(data, civic, new DateTime(2025, 3, 1), 10m);
        Assert.Null(MileageLog.MainCar(data));

        var van = AddCar(data, "Van");
        Assert.Same(van, MileageLog.MainCar(data));
    }

    [Fact]
    public void EnsureMainCar_MakesMyCar_WhenThereAreOnlyPersonalCars()
    {
        var data = Company();
        var civic = AddCar(data, "Civic", CarKind.Personal);

        var car = MileageLog.EnsureMainCar(data);

        Assert.NotSame(civic, car);
        Assert.Equal(("My car", CarKind.Business), (car.Name, car.Kind));
        Assert.Equal(2, data.Cars.Count);
    }

    [Fact]
    public void EnsureMainCar_MakesMyCar_WhenThereAreNone()
    {
        var data = Company();

        var car = MileageLog.EnsureMainCar(data);

        Assert.Equal("My car", car.Name);
        Assert.Equal(CarKind.Business, car.Kind);
        Assert.Equal("CAR-00001", car.Id);
        Assert.Same(car, Assert.Single(data.Cars));
        Assert.Same(car, MileageLog.EnsureMainCar(data));
        Assert.Single(data.Cars);
    }

    [Fact]
    public void AssignCarless_PutsTripsOnTheMainCar()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        Drive(data, truck, new DateTime(2025, 3, 1), 10m);
        Drive(data, van, new DateTime(2025, 8, 1), 10m);
        var carless = Drive(data, null, new DateTime(2025, 9, 1), 10m);
        Readings(data, null, 2025, 100m, 900m);

        Assert.True(MileageLog.AssignCarless(data));

        Assert.Equal(van.Id, carless.CarId);
        Assert.Equal(van.Id, Assert.Single(data.MileageYears).CarId);
        Assert.Equal(2, data.Cars.Count);
        Assert.False(MileageLog.AssignCarless(data));
    }

    [Fact]
    public void AssignCarless_MakesMyCar_ForTripsInACompanyWithNoCars()
    {
        var data = Company();
        Assert.False(MileageLog.AssignCarless(data));
        Assert.Empty(data.Cars);

        var trip = Drive(data, null, new DateTime(2025, 3, 1), 10m);
        Readings(data, null, 2025, 100m, 900m);

        Assert.True(MileageLog.AssignCarless(data));

        var car = Assert.Single(data.Cars);
        Assert.Equal("My car", car.Name);
        Assert.Equal(car.Id, trip.CarId);
        Assert.Equal(car.Id, data.MileageYears[0].CarId);
        Assert.Equal(10m, MileageLog.For(data, 2025).BusinessDistance);
    }

    [Fact]
    public void AssignCarless_NeverPutsTripsInAPersonalCar()
    {
        var data = Company();
        var civic = AddCar(data, "Civic", CarKind.Personal);
        var trip = Drive(data, null, new DateTime(2025, 3, 1), 10m);

        Assert.True(MileageLog.AssignCarless(data));

        var car = MileageLog.CarOf(data, trip);
        Assert.NotSame(civic, car);
        Assert.Equal(CarKind.Business, car!.Kind);
    }

    [Fact]
    public void AssignCarless_FixesTripsWithAMissingCar()
    {
        var data = Company();
        var van = AddCar(data, "Van");
        var kept = Drive(data, van, new DateTime(2025, 3, 1), 10m);
        var orphan = Drive(data, van, new DateTime(2025, 4, 1), 20m);
        orphan.CarId = "CAR-00099";

        Assert.Null(MileageLog.CarOf(data, orphan));
        Assert.Equal(10m, MileageLog.For(data, 2025).BusinessDistance);

        Assert.True(MileageLog.AssignCarless(data));

        Assert.Same(van, MileageLog.CarOf(data, orphan));
        Assert.Equal(van.Id, kept.CarId);
        Assert.Equal(30m, MileageLog.For(data, 2025).BusinessDistance);
    }

    [Fact]
    public void ReadingsFor_IsTheCarsOwnRowForTheYear()
    {
        var data = Company();
        var truck = AddCar(data, "Truck");
        var van = AddCar(data, "Van");
        Readings(data, truck, 2025, 0m, 1000m);
        Readings(data, van, 2025, 5000m, 6000m);
        Readings(data, van, 2024, 4000m, 5000m);

        Assert.Equal(5000m, MileageLog.ReadingsFor(data, van.Id, 2025)?.OdometerStart);
        Assert.Null(MileageLog.ReadingsFor(data, truck.Id, 2024));
    }

    [Fact]
    public void OwnerName_FallsBackToTheStoredName_WhenTheEmployeeIsGone()
    {
        var data = Company();
        var sam = new Employee { Id = "EMP-001", Name = "Sam Lee" };
        data.Employees.Add(sam);
        var civic = AddCar(data, "Civic", CarKind.Personal);
        civic.OwnerEmployeeId = sam.Id;
        civic.OwnerName = "Sam Lee";

        sam.Name = "Samantha Lee";
        Assert.Equal("Samantha Lee", MileageLog.OwnerName(data, civic));

        data.Employees.Remove(sam);
        Assert.Equal("Sam Lee", MileageLog.OwnerName(data, civic));
    }

    [Fact]
    public void DriverName_IsTheOwnerInAPersonalCar_ElseTheDriverOrYou()
    {
        var data = Company();
        data.Employees.Add(new Employee { Id = "EMP-001", Name = "Sam Lee" });
        var van = AddCar(data, "Van");
        var civic = AddCar(data, "Civic", CarKind.Personal);
        civic.OwnerName = "Jo Park";

        var mine = Drive(data, van, new DateTime(2025, 3, 1), 10m);
        var sams = Drive(data, van, new DateTime(2025, 3, 2), 10m);
        sams.DriverEmployeeId = "EMP-001";
        var typed = Drive(data, van, new DateTime(2025, 3, 3), 10m);
        typed.DriverName = "Alex Kim";
        var jos = Drive(data, civic, new DateTime(2025, 3, 4), 10m);
        jos.DriverEmployeeId = "EMP-001";

        Assert.Equal("You", MileageLog.DriverName(data, mine));
        Assert.Equal("Sam Lee", MileageLog.DriverName(data, sams));
        Assert.Equal("Alex Kim", MileageLog.DriverName(data, typed));
        Assert.Equal("Jo Park", MileageLog.DriverName(data, jos));
    }

    [Fact]
    public void Years_IncludeTheCurrentYear()
    {
        var data = Company();
        var van = AddCar(data, "Van");
        Drive(data, van, new DateTime(2023, 5, 1), 10m);
        Drive(data, van, new DateTime(DateTime.Today.Year, 1, 1), 10m);
        Readings(data, van, 2023, null, null);

        var years = MileageLog.Years(data);

        Assert.Equal([DateTime.Today.Year, 2023], years);
    }

    [Theory]
    [InlineData("United States", DistanceUnit.Miles)]
    [InlineData("Canada", DistanceUnit.Kilometres)]
    [InlineData("France", DistanceUnit.Kilometres)]
    public void Unit_FollowsTheCountry(string country, DistanceUnit expected) =>
        Assert.Equal(expected, MileageLog.UnitFor(Company(country)));

    [Fact]
    public void FormatDistance_BranchesOnOne()
    {
        Assert.Equal("8,420 km", MileageLog.FormatDistance(8420m, DistanceUnit.Kilometres));
        Assert.Equal("1 mile", MileageLog.FormatDistance(1m, DistanceUnit.Miles));
        Assert.Equal("12.5 miles", MileageLog.FormatDistance(12.5m, DistanceUnit.Miles));
        Assert.Equal("2 miles", MileageLog.FormatDistance(2m, DistanceUnit.Miles));
    }

    [Theory]
    [InlineData("United States", DistanceUnit.Miles)]
    [InlineData("United Kingdom", DistanceUnit.Miles)]
    [InlineData("Canada", DistanceUnit.Kilometres)]
    [InlineData("Australia", DistanceUnit.Kilometres)]
    public void UnitFor_FollowsTheCountry(string country, DistanceUnit unit)
    {
        Assert.Equal(unit, MileageLog.UnitFor(Company(country)));
    }

    [Theory]
    [InlineData("2.0.27", DistanceUnit.Kilometres)]
    [InlineData("1.0.0", DistanceUnit.Kilometres)]
    [InlineData("2.0.28", null)]
    public void KeepKilometresFromBefore_OnlyForUkTripsLoggedBeforeMiles(string savedBy, DistanceUnit? kept)
    {
        var data = Company("United Kingdom");
        data.Settings.AppVersion = savedBy;
        Drive(data, AddCar(data, "Van"), new DateTime(2026, 6, 1), 10m);

        MileageLog.KeepKilometresFromBefore(data);

        Assert.Equal(kept, data.Settings.MileageUnit);
    }

    [Fact]
    public void KeepKilometresFromBefore_LeavesOtherCompaniesAlone()
    {
        var empty = Company("United Kingdom");
        empty.Settings.AppVersion = "2.0.27";
        var canada = Company("Canada");
        canada.Settings.AppVersion = "2.0.27";
        Drive(canada, AddCar(canada, "Van"), new DateTime(2026, 6, 1), 10m);

        MileageLog.KeepKilometresFromBefore(empty);
        MileageLog.KeepKilometresFromBefore(canada);

        Assert.Null(empty.Settings.MileageUnit);
        Assert.Null(canada.Settings.MileageUnit);
    }

    [Fact]
    public void KeepUnitAcrossCountryChange_KeepsTheUnitTheTripsWereLoggedIn()
    {
        var data = Company("Canada");
        MileageLog.KeepUnitAcrossCountryChange(data, "Canada", "United Kingdom");
        Assert.Null(data.Settings.MileageUnit);

        Drive(data, AddCar(data, "Van"), new DateTime(2026, 6, 1), 10m);
        MileageLog.KeepUnitAcrossCountryChange(data, "Canada", "Australia");
        Assert.Null(data.Settings.MileageUnit);

        MileageLog.KeepUnitAcrossCountryChange(data, "Canada", "United Kingdom");
        data.Settings.Company.Country = "United Kingdom";
        Assert.Equal(DistanceUnit.Kilometres, MileageLog.UnitFor(data));
    }

    [Fact]
    public void Convert_BetweenMilesAndKilometres()
    {
        Assert.Equal(100m, MileageLog.Convert(160.9344m, DistanceUnit.Kilometres, DistanceUnit.Miles));
        Assert.Equal(160.9344m, MileageLog.Convert(100m, DistanceUnit.Miles, DistanceUnit.Kilometres));
        Assert.Equal(5m, MileageLog.Convert(5m, DistanceUnit.Miles, DistanceUnit.Miles));
    }
}
