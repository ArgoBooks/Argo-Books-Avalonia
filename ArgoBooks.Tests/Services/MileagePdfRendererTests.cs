using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class MileagePdfRendererTests
{
    private static void AssertPdf(byte[] pdf)
    {
        Assert.NotEmpty(pdf);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "AB";
        data.Settings.Localization.Currency = "CAD";
        return data;
    }

    private static Car AddCar(CompanyData data, string name, CarKind kind, string owner = "")
    {
        var car = new Car { Id = new IdGenerator(data).NextCarId(), Name = name, Kind = kind, OwnerName = owner };
        data.Cars.Add(car);
        return car;
    }

    private static Trip Drive(CompanyData data, Car car, string date, decimal distance)
    {
        var trip = new Trip
        {
            Id = $"TRIP-{Guid.NewGuid():N}", CarId = car.Id, Date = DateTime.Parse(date), Distance = distance,
            WhereTo = "Client", Purpose = "Meeting"
        };
        data.Trips.Add(trip);
        return trip;
    }

    [Fact]
    public void Render_ShowsEachBusinessCar()
    {
        var data = Company();
        var van = AddCar(data, "Van", CarKind.Business);
        var truck = AddCar(data, "Truck", CarKind.Business);
        Drive(data, van, "2025-03-04", 40m);
        Drive(data, truck, "2025-04-04", 60m);
        data.MileageYears.Add(new MileageYear { Year = 2025, CarId = van.Id, OdometerStart = 1000m, OdometerEnd = 2000m });

        var pdf = MileagePdfRenderer.Render(MileageLog.Report(data, 2025), new CompanyInfo { Name = "Acme" });

        AssertPdf(pdf);
        var report = MileageLog.Report(data, 2025);
        Assert.Equal(["Truck", "Van"], report.BusinessCars.Select(c => c.Car.Name).Order());
        Assert.Equal(1000m, report.BusinessCars.Single(c => c.Car.Name == "Van").TotalDistance);
        Assert.True(report.ShowCar);
    }

    [Fact]
    public void Render_ShowsTheCombinedBusinessUse_WithTwoCars()
    {
        var data = Company();
        var van = AddCar(data, "Van", CarKind.Business);
        var truck = AddCar(data, "Truck", CarKind.Business);
        Drive(data, van, "2025-03-04", 40m);
        Drive(data, truck, "2025-04-04", 60m);
        data.MileageYears.Add(new MileageYear { Year = 2025, CarId = van.Id, OdometerStart = 0m, OdometerEnd = 100m });
        data.MileageYears.Add(new MileageYear { Year = 2025, CarId = truck.Id, OdometerStart = 0m, OdometerEnd = 100m });

        var report = MileageLog.Report(data, 2025);
        var pdf = MileagePdfRenderer.Render(report, new CompanyInfo { Name = "Acme" });

        AssertPdf(pdf);
        Assert.Equal(2, report.Summary.BusinessCarCount);
        Assert.Equal(50m, report.Summary.BusinessPercent);
    }

    [Fact]
    public void Render_ListsPaidBackTripsPerPerson()
    {
        var data = Company();
        var sam = AddCar(data, "Sam's car", CarKind.Personal, "Sam Lee");
        var paid = Drive(data, sam, "2025-03-04", 10m);
        paid.PaidByExpenseId = "EXP-1";
        paid.PaidAmount = 7.2m;
        data.Expenses.Add(new Expense { Id = "EXP-1", Date = new DateTime(2025, 3, 31) });
        Drive(data, sam, "2025-05-05", 20m);

        var report = MileageLog.Report(data, 2025);

        var person = Assert.Single(report.People);
        Assert.Equal("Sam Lee", person.Name);
        Assert.Equal(2, person.Trips.Count);
        var first = person.Trips[0];
        Assert.Equal(new DateTime(2025, 3, 4), first.Date);
        Assert.Equal("Sam's car", first.Car);
        Assert.Equal(10m, first.Distance);
        Assert.Equal(7.2m, first.Amount);
        Assert.Equal(new DateTime(2025, 3, 31), first.PaidOn);
        var second = person.Trips[1];
        Assert.Equal(14.4m, second.Amount);
        Assert.Null(second.PaidOn);
        AssertPdf(MileagePdfRenderer.Render(report, new CompanyInfo { Name = "Acme" }));
    }

    [Fact]
    public void Report_UsesThePayRunLinesNotTheStalePayRunId()
    {
        var data = Company();
        var sam = AddCar(data, "Sam's car", CarKind.Personal, "Sam Lee");
        var trip = Drive(data, sam, "2025-03-04", 10m);
        trip.PaidByPayRunId = "PR-GONE";
        trip.PaidAmount = 99m;
        var line = new PayRunLine { EmployeeId = "EMP-1", MileageTrips = [new PaidTripAmount { TripId = trip.Id, Amount = 6.5m }] };
        data.PayRuns.Add(new PayRun { Id = "PR-VOID", Status = PayRunStatus.Void, PayDate = new DateTime(2025, 4, 1), Lines = [line] });

        var voided = Assert.Single(Assert.Single(MileageLog.Report(data, 2025).People).Trips);
        Assert.Null(voided.PaidOn);
        Assert.Equal(7.2m, voided.Amount);

        data.PayRuns.Add(new PayRun { Id = "PR-OK", Status = PayRunStatus.Approved, PayDate = new DateTime(2025, 4, 15), Lines = [line] });

        var paid = Assert.Single(Assert.Single(MileageLog.Report(data, 2025).People).Trips);
        Assert.Equal(new DateTime(2025, 4, 15), paid.PaidOn);
        Assert.Equal(6.5m, paid.Amount);
    }

    [Fact]
    public void Report_PricesOwedTripsAndKeepsPaidAmounts()
    {
        var data = Company();
        var sam = AddCar(data, "Sam's car", CarKind.Personal, "Sam Lee");
        var paid = Drive(data, sam, "2025-03-04", 10m);
        paid.PaidByExpenseId = "EXP-1";
        paid.PaidAmount = 1.23m;
        data.Expenses.Add(new Expense { Id = "EXP-1", Date = new DateTime(2025, 3, 31) });
        var owed = Drive(data, sam, "2025-05-05", 20m);
        var drive = Drive(data, AddCar(data, "Van", CarKind.Business), "2025-06-06", 5m);

        var report = MileageLog.Report(data, 2025);

        var person = Assert.Single(report.People);
        Assert.Equal("Sam Lee", person.Name);
        var first = person.Trips.Single(t => t.Date == paid.Date);
        Assert.Equal(1.23m, first.Amount);
        Assert.Equal(new DateTime(2025, 3, 31), first.PaidOn);
        var second = person.Trips.Single(t => t.Date == owed.Date);
        Assert.Equal(14.4m, second.Amount);
        Assert.Null(second.PaidOn);
        Assert.Equal(drive.Distance, Assert.Single(report.BusinessTrips).Distance);
    }

    /// <summary>The PDF goes to an accountant, so each amount carries the company's currency like every other money PDF.</summary>
    [Fact]
    public void PaidBackAmounts_ShowTheCompanyCurrency()
    {
        var data = Company();
        data.Settings.Company.Country = "GB";
        data.Settings.Localization.Currency = "GBP";
        data.Settings.MileageRate = 0.45m;
        Drive(data, AddCar(data, "Pat's car", CarKind.Personal, "Pat"), "2025-03-04", 16m);

        var report = MileageLog.Report(data, 2025);
        var trip = Assert.Single(Assert.Single(report.People).Trips);

        Assert.Equal("GBP", report.Currency);
        Assert.Equal("£7.20", MileagePdfRenderer.Money(report, trip.Amount!.Value));
        AssertPdf(MileagePdfRenderer.Render(report, new CompanyInfo { Name = "Acme" }));
    }

    [Fact]
    public void FileName_IsMileageAndTheYear()
    {
        Assert.Equal("Mileage-2025.pdf", MileagePdfRenderer.FileName(2025));
    }
}
