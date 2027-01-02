using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class MileagePageViewModelTests : ModalViewModelTestBase
{
    private Car AddCar(string id, CarKind kind, string ownerName = "")
    {
        var car = new Car { Id = id, Name = id, Kind = kind, OwnerName = ownerName };
        Company.Cars.Add(car);
        return car;
    }

    private void Drive(Car car) =>
        Company.Trips.Add(new Trip
        {
            Id = $"TRP-{Company.Trips.Count + 1:D5}", CarId = car.Id, Date = DateTime.Today, WhereTo = "Client", Purpose = "Meeting", Distance = 10m
        });

    private static T OnPage<T>(Func<MileagePageViewModel, T> read)
    {
        var page = new MileagePageViewModel();
        try
        {
            page.LoadTrips();
            return read(page);
        }
        finally
        {
            page.Cleanup();
        }
    }

    /// <summary>Outside Canada and the US no trip has a price until the rate is typed, yet the table already shows the person as owed.</summary>
    [Fact]
    public void OwedCard_CountsSomeoneWhoseTripsHaveNoRateYet()
    {
        Company.Settings.Company.Country = "BR";
        Drive(AddCar("CAR-00001", CarKind.Personal, "Pat"));

        var (amount, people, canPayBack) = OnPage(p => (p.OwedText, p.OwedPeopleText, p.CanPayBack));

        Assert.Equal(CurrencyService.Format(0m), amount);
        Assert.Equal("1 person", people);
        Assert.True(canPayBack);
    }

    [Fact]
    public void ReadingsHint_IsHidden_WithOnlyPersonalCars()
    {
        Drive(AddCar("CAR-00001", CarKind.Personal, "Pat"));

        Assert.Equal(string.Empty, OnPage(p => p.ReadingsHint));
    }

    [Fact]
    public void ReadingsHint_Shows_ForABusinessCarWithoutReadings()
    {
        Drive(AddCar("CAR-00001", CarKind.Business));
        AddCar("CAR-00002", CarKind.Personal, "Pat");

        Assert.Equal("Add the odometer readings in Cars.", OnPage(p => p.ReadingsHint));
    }
}
