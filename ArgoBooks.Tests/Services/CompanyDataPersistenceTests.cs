using System.Collections;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Every collection on <see cref="CompanyData"/> survives a save and a reopen.
///
/// The general form of <see cref="PayrollPersistenceTests"/>. Saving is a hand-written list of
/// one write per collection, and a collection missing from that list is written nowhere and
/// reported nowhere: the app reads and writes it all session and drops it on close. That is how
/// employees and pay runs were lost. Reflecting over the collections rather than listing them
/// means a new one is covered the day it is added, not the day someone remembers this file.
/// </summary>
public class CompanyDataPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(
        Path.GetTempPath(), $"argo-persist-{Guid.NewGuid():N}.argo");

    private readonly List<string> _temps = [];

    private static FileService Service() =>
        new(new CompressionService(), new FooterService(), new EncryptionService());

    private static List<PropertyInfo> Collections() =>
        typeof(CompanyData)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType.IsGenericType
                        && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
            .OrderBy(p => p.Name)
            .ToList();

    /// <summary>
    /// One element of whatever the list holds, left at its defaults. The question here is
    /// whether the collection reaches the file at all, not whether a given field survives.
    /// </summary>
    private static object Element(Type elementType) =>
        elementType == typeof(string)
            ? "round-trip"
            : Activator.CreateInstance(elementType)
              ?? throw new InvalidOperationException(
                  $"{elementType.Name} cannot be constructed, so this test cannot cover it.");

    [Fact]
    public async Task EveryCollection_SurvivesASaveAndReopen()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Persistence Co");

        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        List<PropertyInfo> collections = Collections();
        Assert.NotEmpty(collections);

        foreach (PropertyInfo property in collections)
        {
            // A list that stays null until first used, such as the filed US forms, is given one here.
            if (property.GetValue(data) is not IList list)
            {
                list = (IList)Activator.CreateInstance(property.PropertyType)!;
                property.SetValue(data, list);
            }

            list.Add(Element(property.PropertyType.GetGenericArguments()[0]));
        }

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        // A second open, which is what closing and reopening the app does.
        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        List<string> lost = collections
            .Where(p => p.GetValue(loaded) is not IList { Count: > 0 })
            .Select(p => p.Name)
            .ToList();

        Assert.True(
            lost.Count == 0,
            "Nothing writes these to the company file, so they are lost when it closes: "
            + string.Join(", ", lost)
            + ". Each needs a write in FileService.SaveCompanyDataAsync and a matching read in "
            + "LoadCompanyDataAsync.");
    }

    [Fact]
    public async Task CarsTripsAndMileageYears_SurviveSaveAndLoad()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Mileage Co");
        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        var created = new DateTime(2025, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        var updated = new DateTime(2025, 4, 3, 11, 0, 0, DateTimeKind.Utc);
        data.Cars.Add(new Car
        {
            Id = "CAR-00001", Name = "Honda Civic", Kind = CarKind.Personal, OwnerEmployeeId = "EMP-001",
            OwnerName = "Sam Lee", CreatedAt = created, UpdatedAt = updated
        });
        data.IdCounters.Car = 1;
        data.Trips.Add(new Trip
        {
            Id = "TRIP-00001", Date = new DateTime(2025, 4, 1), WhereTo = "Client office", Purpose = "Meeting",
            Distance = 12.5m, PhoneUid = "phone-1", CreatedAt = created, UpdatedAt = updated,
            CarId = "CAR-00001", DriverEmployeeId = "EMP-001", DriverName = "Sam Lee",
            PaidByExpenseId = "PUR-2025-00001", PaidByPayRunId = "PR-0001", PaidAmount = 9.13m
        });
        data.MileageYears.Add(new MileageYear
        {
            Year = 2025, CarId = "CAR-00001", OdometerStart = 41800m, OdometerEnd = 53000.5m
        });
        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        Car car = Assert.Single(loaded.Cars);
        Assert.Equal(("CAR-00001", "Honda Civic", CarKind.Personal, "EMP-001", "Sam Lee"),
            (car.Id, car.Name, car.Kind, car.OwnerEmployeeId, car.OwnerName));
        Assert.Equal((created, updated), (car.CreatedAt, car.UpdatedAt));
        Assert.Equal(1, loaded.IdCounters.Car);

        Trip trip = Assert.Single(loaded.Trips);
        Assert.Equal(("TRIP-00001", new DateTime(2025, 4, 1), "Client office", "Meeting", 12.5m, "phone-1"),
            (trip.Id, trip.Date, trip.WhereTo, trip.Purpose, trip.Distance, trip.PhoneUid));
        Assert.Equal(created, trip.CreatedAt);
        Assert.Equal(updated, trip.UpdatedAt);
        Assert.Equal(("CAR-00001", "EMP-001", "Sam Lee", "PUR-2025-00001", "PR-0001", 9.13m),
            (trip.CarId, trip.DriverEmployeeId, trip.DriverName, trip.PaidByExpenseId, trip.PaidByPayRunId, trip.PaidAmount));
        MileageYear year = Assert.Single(loaded.MileageYears);
        Assert.Equal((2025, "CAR-00001", 41800m, 53000.5m),
            (year.Year, year.CarId, year.OdometerStart, year.OdometerEnd));
    }

    [Fact]
    public async Task AFileWithoutTrips_OpensWithEmptyLists()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Old Co");
        string temp = await Open(service);

        // A company file written before the mileage log has none of its JSON files.
        File.Delete(Path.Combine(temp, "cars.json"));
        File.Delete(Path.Combine(temp, "trips.json"));
        File.Delete(Path.Combine(temp, "mileageYears.json"));

        CompanyData data = await service.LoadCompanyDataAsync(temp);

        Assert.Empty(data.Cars);
        Assert.Empty(data.Trips);
        Assert.Empty(data.MileageYears);
    }

    private async Task<string> Open(FileService service)
    {
        string temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    public void Dispose()
    {
        foreach (string temp in _temps)
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); }
            catch { /* A temp directory left behind is not worth failing a test run over. */ }
        }

        try { if (File.Exists(_file)) File.Delete(_file); }
        catch { /* As above. */ }

        GC.SuppressFinalize(this);
    }
}
