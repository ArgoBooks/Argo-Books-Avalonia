using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>Reads the cars, trips and odometer readings of a company and works out how much of the driving was for business.</summary>
public static class MileageLog
{
    private const decimal KilometresPerMile = 1.609344m;

    /// <summary>The unit the company's trips are logged in.</summary>
    public static DistanceUnit UnitFor(CompanyData data) =>
        data.Settings.MileageUnit ?? UsualUnit(data.Settings.Company.Country);

    /// <summary>Miles in the United States and the United Kingdom, whose road distances and mileage rates are in miles, and kilometres everywhere else.</summary>
    public static DistanceUnit UsualUnit(string? country) =>
        Countries.Find(country)?.Code is "US" or "GB" ? DistanceUnit.Miles : DistanceUnit.Kilometres;

    public static decimal Convert(decimal distance, DistanceUnit from, DistanceUnit to) =>
        from == to ? distance
        : to == DistanceUnit.Miles ? distance / KilometresPerMile
        : distance * KilometresPerMile;

    /// <summary>Whether the company has logged any driving, which is what ties its distances to a unit.</summary>
    public static bool HasDriving(CompanyData data) => data.Trips.Count > 0 || data.MileageYears.Count > 0;

    /// <summary>Keeps kilometres for a United Kingdom company that logged trips before its log moved to miles, so its distances keep their meaning.</summary>
    public static void KeepKilometresFromBefore(CompanyData data)
    {
        var settings = data.Settings;
        if (settings.MileageUnit != null || !HasDriving(data) || UsualUnit(settings.Company.Country) != DistanceUnit.Miles
            || CraFormat.IsUnitedStates(settings.Company.Country))
            return;
        if (Version.TryParse(settings.AppVersion, out var saved) && saved >= MilesInTheUnitedKingdom)
            return;
        settings.MileageUnit = DistanceUnit.Kilometres;
    }

    /// <summary>The first version that logs United Kingdom trips in miles.</summary>
    public static readonly Version MilesInTheUnitedKingdom = new(2, 0, 28);

    /// <summary>Keeps the unit the trips were logged in when a company with trips moves to a country that uses the other unit.</summary>
    public static void KeepUnitAcrossCountryChange(CompanyData data, string? oldCountry, string? newCountry)
    {
        if (data.Settings.MileageUnit == null && HasDriving(data) && UsualUnit(oldCountry) != UsualUnit(newCountry))
            data.Settings.MileageUnit = UsualUnit(oldCountry);
    }

    public static string UnitText(DistanceUnit unit, decimal distance) =>
        unit == DistanceUnit.Kilometres ? "km" : distance == 1m ? "mile" : "miles";

    /// <summary>The number with thousands separators and at most one decimal place.</summary>
    public static string FormatNumber(decimal value) =>
        value.ToString("#,##0.#", CultureInfo.InvariantCulture);

    public static string FormatDistance(decimal distance, DistanceUnit unit) =>
        $"{FormatNumber(distance)} {UnitText(unit, distance)}";

    public static decimal RoundDistance(decimal value) =>
        Math.Round(value, 1, MidpointRounding.AwayFromZero);

    /// <summary>The trips made in a year, newest first.</summary>
    public static IReadOnlyList<Trip> TripsIn(CompanyData data, int year) =>
        data.Trips
            .Where(t => t.Date.Year == year)
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.CreatedAt)
            .ToList();

    /// <summary>The trips made in a year in the business's own cars, newest first.</summary>
    public static IReadOnlyList<Trip> BusinessTripsIn(CompanyData data, int year)
    {
        var business = data.Cars.Where(c => c.Kind == CarKind.Business).Select(c => c.Id).ToHashSet();
        return TripsIn(data, year).Where(t => business.Contains(t.CarId)).ToList();
    }

    public static MileageYear? ReadingsFor(CompanyData data, string carId, int year) =>
        data.MileageYears.FirstOrDefault(y => y.CarId == carId && y.Year == year);

    public static CarSummary ForCar(CompanyData data, Car car, int year)
    {
        var trips = data.Trips.Where(t => t.CarId == car.Id && t.Date.Year == year).ToList();
        var readings = ReadingsFor(data, car.Id, year);
        var hasReadings = readings is { OdometerStart: not null, OdometerEnd: not null };
        decimal? total = hasReadings && readings!.OdometerEnd > readings.OdometerStart
            ? readings.OdometerEnd - readings.OdometerStart
            : null;

        return new CarSummary(car, trips.Count, trips.Sum(t => t.Distance), hasReadings, total);
    }

    /// <summary>The business cars with trips or both readings in the year taken together, since their costs are claimed as one pool.</summary>
    public static MileageSummary For(CompanyData data, int year)
    {
        var cars = data.Cars
            .Where(c => c.Kind == CarKind.Business)
            .Select(c => ForCar(data, c, year))
            .Where(c => c.TripCount > 0 || c.HasReadings)
            .ToList();
        var hasReadings = cars.Count > 0 && cars.All(c => c.HasReadings);
        decimal? total = cars.Count > 0 && cars.All(c => c.TotalDistance != null)
            ? cars.Sum(c => c.TotalDistance!.Value)
            : null;

        return new MileageSummary(year, UnitFor(data), cars.Sum(c => c.TripCount), cars.Sum(c => c.BusinessDistance),
            hasReadings, total, cars.Any(c => c.TripsExceedReadings), cars.Count);
    }

    /// <summary>Copies what the PDF prints for a year, with owed trips priced as of the end of the year.</summary>
    public static MileageLogReport Report(CompanyData data, int year)
    {
        var unit = UnitFor(data);
        var businessCars = data.Cars
            .Where(c => c.Kind == CarKind.Business)
            .Select(c => ForCar(data, c, year))
            .Where(c => c.TripCount > 0 || c.HasReadings)
            .ToList();
        var readings = businessCars
            .Select(c => ReadingsFor(data, c.Car.Id, year))
            .OfType<MileageYear>()
            .Select(y => y.Clone())
            .ToList();

        var businessTrips = BusinessTripsIn(data, year)
            .OrderBy(t => t.Date).ThenBy(t => t.CreatedAt)
            .Select(t => new MileageReportTrip(t.Date, CarOf(data, t)?.Name ?? string.Empty, DriverName(data, t), t.WhereTo, t.Purpose, t.Distance))
            .ToList();

        var owed = MileagePayback.Owed(data, new DateTime(year, 12, 31));
        var prices = owed.SelectMany(p => p.Trips).ToDictionary(p => p.Trip.Id, p => p.Amount);
        var people = TripsIn(data, year)
            .Select(t => (Trip: t, Car: CarOf(data, t)))
            .Where(x => x.Car is { Kind: CarKind.Personal })
            .GroupBy(x => MileagePayback.PersonKey(x.Car!))
            .Select(g =>
            {
                var trips = g.OrderBy(x => x.Trip.Date).ThenBy(x => x.Trip.CreatedAt)
                    .Select(x =>
                    {
                        var paid = MileagePayback.PaidDetail(data, x.Trip);
                        decimal? amount = paid?.Amount ?? (prices.TryGetValue(x.Trip.Id, out var price) ? price : null);
                        return new MileageReportPaidTrip(x.Trip.Date, x.Car!.Name, x.Trip.WhereTo, x.Trip.Purpose, x.Trip.Distance, amount, paid?.PaidOn);
                    })
                    .ToList();
                return new MileageReportPerson(OwnerName(data, g.First().Car!).Trim(), trips);
            })
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var showDriver = businessTrips.Any(t => t.Driver != "You");
        return new MileageLogReport(year, For(data, year), businessCars, businessTrips, people,
            businessCars.Count > 1, showDriver, data.Settings.Localization.Currency, readings);
    }

    /// <summary>The trip's car, or null when its car ID is empty or names a car that is gone.</summary>
    public static Car? CarOf(CompanyData data, Trip trip) =>
        string.IsNullOrEmpty(trip.CarId) ? null : data.Cars.FirstOrDefault(c => c.Id == trip.CarId);

    /// <summary>The business car of the latest trip, else the first business car; never a personal car, so the owner's own driving is never owed to someone.</summary>
    public static Car? MainCar(CompanyData data)
    {
        var business = data.Cars.Where(c => c.Kind == CarKind.Business).ToList();
        var latest = data.Trips
            .Where(t => business.Any(c => c.Id == t.CarId))
            .MaxBy(t => (t.Date, t.CreatedAt));

        if (latest != null)
            return business.First(c => c.Id == latest.CarId);
        return business.FirstOrDefault();
    }

    /// <summary>The main car, making a business car named "My car" when the company has no business car.</summary>
    public static Car EnsureMainCar(CompanyData data)
    {
        if (MainCar(data) is { } main)
            return main;

        var car = new Car
        {
            Id = new IdGenerator(data).NextCarId(),
            Name = "My car",
            Kind = CarKind.Business,
            CreatedAt = DateTime.UtcNow
        };
        data.Cars.Add(car);
        return car;
    }

    /// <summary>Puts every trip and readings row whose car ID is empty or unknown on the main car, and says whether any were moved.</summary>
    public static bool AssignCarless(CompanyData data)
    {
        var known = data.Cars.Select(c => c.Id).ToHashSet();
        var trips = data.Trips.Where(t => !known.Contains(t.CarId)).ToList();
        var years = data.MileageYears.Where(y => !known.Contains(y.CarId)).ToList();
        if (trips.Count == 0 && years.Count == 0)
            return false;

        var carId = EnsureMainCar(data).Id;
        foreach (var trip in trips)
            trip.CarId = carId;
        foreach (var year in years)
            year.CarId = carId;
        return true;
    }

    /// <summary>The owner employee's current name, else the name stored on the car.</summary>
    public static string OwnerName(CompanyData data, Car car) =>
        FindEmployee(data, car.OwnerEmployeeId)?.Name ?? car.OwnerName;

    /// <summary>A personal car's owner, else the employee who drove, the typed name, or "You", which the screen translates.</summary>
    public static string DriverName(CompanyData data, Trip trip)
    {
        if (CarOf(data, trip) is { Kind: CarKind.Personal } car)
            return OwnerName(data, car);

        if (FindEmployee(data, trip.DriverEmployeeId) is { } driver)
            return driver.Name;

        return string.IsNullOrWhiteSpace(trip.DriverName) ? "You" : trip.DriverName;
    }

    /// <summary>The years with trips or readings, and the current year, newest first.</summary>
    public static IReadOnlyList<int> Years(CompanyData data) =>
        data.Trips.Select(t => t.Date.Year)
            .Concat(data.MileageYears.Select(y => y.Year))
            .Append(DateTime.Today.Year)
            .Distinct()
            .OrderDescending()
            .ToList();

    private static Models.Payroll.Employee? FindEmployee(CompanyData data, string? id) =>
        string.IsNullOrEmpty(id) ? null : data.Employees.FirstOrDefault(e => e.Id == id);
}
