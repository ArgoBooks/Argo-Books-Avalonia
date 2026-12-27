using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class MileagePaybackTests
{
    private static CompanyData Company(string country = "Canada", string province = "AB")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Localization.Currency = "CAD";
        return data;
    }

    private static Employee Staff(CompanyData data, string name, string province = "AB")
    {
        var employee = new Employee { Id = $"EMP-{data.Employees.Count + 1}", Name = name, Province = province };
        data.Employees.Add(employee);
        return employee;
    }

    private static Car PersonalCar(CompanyData data, Employee? owner, string? typedName = null)
    {
        var car = new Car
        {
            Id = new IdGenerator(data).NextCarId(),
            Name = "Car",
            Kind = CarKind.Personal,
            OwnerEmployeeId = owner?.Id,
            OwnerName = owner?.Name ?? typedName ?? string.Empty
        };
        data.Cars.Add(car);
        return car;
    }

    private static Car BusinessCar(CompanyData data)
    {
        var car = new Car { Id = new IdGenerator(data).NextCarId(), Name = "Van", Kind = CarKind.Business };
        data.Cars.Add(car);
        return car;
    }

    private static int _order;

    private static Trip Drive(CompanyData data, Car car, string date, decimal distance)
    {
        var trip = new Trip
        {
            Id = $"TRIP-{Guid.NewGuid():N}", CarId = car.Id, Date = DateTime.Parse(date), Distance = distance,
            CreatedAt = new DateTime(2026, 1, 1).AddSeconds(_order++)
        };
        data.Trips.Add(trip);
        return trip;
    }

    private static readonly DateTime Today = new(2026, 12, 31);

    private static (CompanyData Data, PersonOwed Person, Trip A, Trip B) Sam()
    {
        var data = Company();
        var sam = Staff(data, "Sam Lee");
        var car = PersonalCar(data, sam);
        var a = Drive(data, car, "2026-02-01", 4000m);
        var b = Drive(data, car, "2026-03-01", 2000m);
        return (data, MileagePayback.OwedTo(data, sam.Id, Today)!, a, b);
    }

    [Fact]
    public void Canada_FirstTierThenSecond()
    {
        var (_, person, _, _) = Sam();

        Assert.Equal([2920.00m, 1400.00m], person.Trips.Select(t => t.Amount));
        Assert.Equal(4320.00m, person.Amount);
    }

    [Fact]
    public void Canada_PaidKilometresCountFirst_EvenForAnEarlierTrip()
    {
        var data = Company();
        var sam = Staff(data, "Sam Lee");
        var car = PersonalCar(data, sam);
        var paid = Drive(data, car, "2026-06-01", 4500m);
        paid.PaidByExpenseId = "EXP-GONE";
        paid.PaidByPayRunId = null;
        data.Expenses.Add(new Core.Models.Transactions.Expense { Id = "EXP-GONE" });
        Drive(data, car, "2026-03-01", 1000m);

        var person = MileagePayback.OwedTo(data, sam.Id, Today)!;

        Assert.Equal(700.00m, person.Amount);
    }

    [Fact]
    public void Canada_TerritoryAddsFourCents()
    {
        var data = Company(province: "AB");
        var sam = Staff(data, "Sam Lee", "YT");
        Drive(data, PersonalCar(data, sam), "2026-02-01", 100m);

        Assert.Equal(77.00m, MileagePayback.OwedTo(data, sam.Id, Today)!.Amount);
    }

    [Fact]
    public void UnitedStates_UsesTheIrsRateForTheDate()
    {
        var data = Company("United States", "CA");
        var car = PersonalCar(data, null, "Pat");
        Drive(data, car, "2026-08-01", 100m);
        Drive(data, car, "2026-03-01", 100m);

        var person = MileagePayback.Owed(data, Today).Single();

        Assert.Equal([72.50m, 76.00m], person.Trips.Select(t => t.Amount));
    }

    [Fact]
    public void NoRateForTheYear_LeavesTheTripUnpriced()
    {
        var data = Company();
        var sam = Staff(data, "Sam Lee");
        var trip = Drive(data, PersonalCar(data, sam), "2028-02-01", 100m);

        var person = MileagePayback.OwedTo(data, sam.Id, new DateTime(2028, 12, 31))!;

        Assert.Same(trip, Assert.Single(person.Unpriced));
        Assert.Equal(0m, person.Amount);
    }

    [Fact]
    public void Elsewhere_UsesTheTypedRate()
    {
        var data = Company("Brazil", "");
        var car = PersonalCar(data, null, "Pat");
        Drive(data, car, "2026-02-01", 100m);

        var without = MileagePayback.Owed(data, Today).Single();
        Assert.Single(without.Unpriced);

        data.Settings.MileageRate = 0.45m;
        Assert.Equal(45.00m, MileagePayback.Owed(data, Today).Single().Amount);
    }

    [Fact]
    public void Owed_LeavesOutBusinessCarsAndPaidTrips()
    {
        var (data, _, a, _) = Sam();
        Drive(data, BusinessCar(data), "2026-02-01", 500m);
        a.PaidByExpenseId = "EXP-1";
        data.Expenses.Add(new Core.Models.Transactions.Expense { Id = "EXP-1" });

        var person = Assert.Single(MileagePayback.Owed(data, Today));

        Assert.Single(person.Trips);
        Assert.Equal(2000m, person.Distance);
    }

    [Fact]
    public void Owed_GroupsByOwner()
    {
        var data = Company();
        var sam = Staff(data, "Sam Lee");
        var ann = Staff(data, "Ann Bell");
        Drive(data, PersonalCar(data, sam), "2026-02-01", 10m);
        Drive(data, PersonalCar(data, sam), "2026-02-02", 10m);
        Drive(data, PersonalCar(data, ann), "2026-02-03", 10m);

        var owed = MileagePayback.Owed(data, Today);

        Assert.Equal(["Ann Bell", "Sam Lee"], owed.Select(p => p.Name));
        Assert.Equal(2, owed[1].Trips.Count);
    }

    [Fact]
    public void Owed_UpTo_LeavesOutLaterTrips()
    {
        var (data, _, _, _) = Sam();

        var person = Assert.Single(MileagePayback.Owed(data, new DateTime(2026, 2, 15)));

        Assert.Single(person.Trips);
    }

    [Fact]
    public void Owed_KeepsAnArchivedEmployeesTrips_UnderTheirName()
    {
        var (data, _, _, _) = Sam();
        data.Employees[0].IsArchived = true;

        var person = Assert.Single(MileagePayback.Owed(data, Today));
        Assert.Equal("Sam Lee", person.Name);
        Assert.Equal(2, person.Trips.Count);

        data.Employees.Clear();
        Assert.Equal("Sam Lee", Assert.Single(MileagePayback.Owed(data, Today)).Name);
    }

    [Fact]
    public void Owed_GroupsTypedNamesIgnoringCaseAndSpaces()
    {
        var data = Company();
        Drive(data, PersonalCar(data, null, "sam lee"), "2026-02-01", 10m);
        Drive(data, PersonalCar(data, null, "Sam Lee "), "2026-02-02", 10m);

        var person = Assert.Single(MileagePayback.Owed(data, Today));

        Assert.Equal(2, person.Trips.Count);
    }

    [Fact]
    public void Amounts_RoundToCentsPerTrip()
    {
        var data = Company();
        var sam = Staff(data, "Sam Lee");
        var car = PersonalCar(data, sam);
        Drive(data, car, "2026-02-01", 0.1m);
        Drive(data, car, "2026-02-02", 0.1m);

        var person = MileagePayback.OwedTo(data, sam.Id, Today)!;

        Assert.Equal([0.07m, 0.07m], person.Trips.Select(t => t.Amount));
        Assert.Equal(0.14m, person.Amount);
    }

    [Fact]
    public void RecordPayment_RecordsOneExpenseAndMarksTrips()
    {
        var (data, person, a, b) = Sam();

        var payment = MileagePayback.RecordPayment(data, person, new DateTime(2026, 4, 1));

        var expense = Assert.Single(data.Expenses);
        Assert.Same(expense, payment.Expense);
        Assert.Equal(4320.00m, expense.Total);
        Assert.Equal("Mileage for Sam Lee: 2 trips, 6,000 km", expense.Description);
        var product = data.GetProduct(expense.LineItems[0].ProductId!)!;
        Assert.Equal("Mileage paid back", product.Name);
        Assert.Equal("Mileage paid back", data.GetCategory(product.CategoryId!)!.Name);
        Assert.True(MileagePayback.IsPaid(data, a));
        Assert.True(MileagePayback.IsPaid(data, b));
        Assert.Equal(2920.00m, a.PaidAmount);
        Assert.Equal(1400.00m, b.PaidAmount);
        Assert.Empty(MileagePayback.Owed(data, Today));
    }

    [Fact]
    public void RecordPayment_UndoFreesTrips_AndRedoPaysAgain()
    {
        var (data, person, a, _) = Sam();
        var payment = MileagePayback.RecordPayment(data, person, new DateTime(2026, 4, 1));

        MileagePayback.Undo(data, payment);

        Assert.Empty(data.Expenses);
        Assert.False(MileagePayback.IsPaid(data, a));
        Assert.Null(a.PaidAmount);
        Assert.Null(a.PaidByExpenseId);

        MileagePayback.Redo(data, payment);

        Assert.Single(data.Expenses);
        Assert.True(MileagePayback.IsPaid(data, a));
        Assert.Equal(2920.00m, a.PaidAmount);
    }

    [Fact]
    public void DeletingThePaymentExpense_FreesTheTrips()
    {
        var (data, person, a, b) = Sam();
        var payment = MileagePayback.RecordPayment(data, person, new DateTime(2026, 4, 1));

        data.Expenses.Remove(payment.Expense);

        Assert.False(MileagePayback.IsPaid(data, a));
        Assert.True(MileagePayback.IsOwed(data, b));
    }

    [Fact]
    public void EnsureMileageProduct_ReusesTheStoredProduct_AfterARename()
    {
        var data = Company();
        var (productId, categoryId) = MileagePayback.EnsureMileageProduct(data);
        data.Products.Single().Name = "Car money";

        var again = MileagePayback.EnsureMileageProduct(data);

        Assert.Equal((productId, categoryId), again);
        Assert.Single(data.Products);
        Assert.Single(data.Categories);
    }

    /// <summary>The tax summary treats the whole mileage category as paid-back mileage, so it must not follow the product into the car costs.</summary>
    [Fact]
    public void EnsureMileageProduct_KeepsTheCategory_WhenTheProductMoves()
    {
        var data = Company();
        var (_, categoryId) = MileagePayback.EnsureMileageProduct(data);
        var vehicle = new Category { Id = "CAT-VEHICLE", Type = CategoryType.Expense, Name = "Motor vehicle expenses" };
        data.Categories.Add(vehicle);
        data.Products.Single().CategoryId = vehicle.Id;

        var again = MileagePayback.EnsureMileageProduct(data);

        Assert.Equal(categoryId, data.Settings.MileageCategoryId);
        Assert.Equal(categoryId, again.CategoryId);
    }

    [Fact]
    public void EnsureMileageProduct_MakesTheCategoryAgain_WhenItIsGone()
    {
        var data = Company();
        var (productId, categoryId) = MileagePayback.EnsureMileageProduct(data);
        data.Categories.RemoveAll(c => c.Id == categoryId);

        var again = MileagePayback.EnsureMileageProduct(data);

        Assert.Equal(productId, again.ProductId);
        Assert.Equal(MileagePayback.ProductName, data.GetCategory(again.CategoryId)?.Name);
        Assert.Equal(again.CategoryId, data.Settings.MileageCategoryId);
    }

    [Fact]
    public void UnitedKingdom_PaysPerMile_WithTheTierCountedFrom6April()
    {
        var data = Company("United Kingdom", "");
        var car = PersonalCar(data, null, "Pat");
        Drive(data, car, "2026-04-05", 9000m);
        Drive(data, car, "2026-04-06", 9000m);
        Drive(data, car, "2026-05-01", 2000m);

        var person = MileagePayback.Owed(data, Today).Single();

        Assert.Equal(DistanceUnit.Miles, MileageLog.UnitFor(data));
        Assert.Equal([4050.00m, 4950.00m, 550.00m + 250.00m], person.Trips.Select(t => t.Amount));
    }

    [Fact]
    public void UnitedKingdom_KilometresLoggedBefore_ArePaidAsMiles()
    {
        var data = Company("United Kingdom", "");
        data.Settings.MileageUnit = DistanceUnit.Kilometres;
        Drive(data, PersonalCar(data, null, "Pat"), "2026-06-01", 160.9344m);

        Assert.Equal(55.00m, MileagePayback.Owed(data, Today).Single().Amount);
    }

    [Fact]
    public void Australia_StopsAtTheCap_AndStartsAgainOn1July()
    {
        var data = Company("Australia", "NSW");
        var car = PersonalCar(data, null, "Pat");
        Drive(data, car, "2026-05-01", 4000m);
        Drive(data, car, "2026-06-01", 2000m);
        Drive(data, car, "2026-07-01", 100m);

        var person = MileagePayback.Owed(data, Today).Single();

        Assert.Equal([3520.00m, 880.00m, 91.00m], person.Trips.Select(t => t.Amount));
    }

    [Fact]
    public void Australia_GivesEachCarItsOwnCap()
    {
        var data = Company("Australia", "NSW");
        var first = PersonalCar(data, null, "Pat");
        var second = PersonalCar(data, null, "Pat");
        Drive(data, first, "2026-08-01", 5000m);
        Drive(data, second, "2026-09-01", 5000m);

        var person = MileagePayback.Owed(data, Today).Single();

        Assert.Equal([4550.00m, 4550.00m], person.Trips.Select(t => t.Amount));
    }

    [Fact]
    public void ADateBeforeThePublishedRates_UsesTheTypedRate()
    {
        var data = Company("Germany", "");
        data.Settings.MileageRate = 0.25m;
        Drive(data, PersonalCar(data, null, "Pat"), "2024-06-01", 100m);

        var person = MileagePayback.Owed(data, Today).Single();

        Assert.Empty(person.Unpriced);
        Assert.Equal(25.00m, person.Amount);
    }

    [Fact]
    public void NewZealand_UsesTheCarsFuel()
    {
        var data = Company("New Zealand", "");
        var petrol = PersonalCar(data, null, "Pat");
        var hybrid = PersonalCar(data, null, "Sam");
        hybrid.Fuel = CarFuel.Hybrid;
        Drive(data, petrol, "2026-06-01", 100m);
        Drive(data, hybrid, "2026-06-01", 100m);

        var owed = MileagePayback.Owed(data, Today);

        Assert.Equal(120.00m, owed.Single(p => p.Name == "Pat").Amount);
        Assert.Equal(90.00m, owed.Single(p => p.Name == "Sam").Amount);
    }

    [Fact]
    public void Germany_PaysOneRate_AndIgnoresTheTypedOne()
    {
        var data = Company("Germany", "");
        data.Settings.MileageRate = 0.99m;
        Drive(data, PersonalCar(data, null, "Pat"), "2026-06-01", 100m);

        Assert.Equal(30.00m, MileagePayback.Owed(data, Today).Single().Amount);
    }

    [Fact]
    public void Denmark_LowerRateAfter20000Km()
    {
        var data = Company("Denmark", "");
        Drive(data, PersonalCar(data, null, "Pat"), "2027-03-01", 20100m);

        Assert.Equal(20000m * 4.13m + 100m * 2.44m, MileagePayback.Owed(data, new DateTime(2027, 12, 31)).Single().Amount);
    }

    [Fact]
    public void Ireland_PaysEachKmAtItsOwnBand_CrossingBand1()
    {
        var data = Company("Ireland", "");
        var car = PersonalCar(data, null, "Pat");
        Drive(data, car, "2026-03-01", 1000m);
        Drive(data, car, "2026-04-01", 1000m);

        var person = MileagePayback.Owed(data, Today).Single();

        // The middle engine size is used for a car with none set: 500 km at 43.40 cent and 500 at 79.18.
        Assert.Equal([434.00m, 612.90m], person.Trips.Select(t => t.Amount));
    }

    [Fact]
    public void Ireland_CrossingBand2_AndCountedPerPersonAcrossCars()
    {
        var data = Company("Ireland", "");
        var first = PersonalCar(data, null, "Pat");
        var second = PersonalCar(data, null, "Pat");
        Drive(data, first, "2026-03-01", 5000m);
        Drive(data, second, "2026-04-01", 1000m);

        var person = MileagePayback.Owed(data, Today).Single();

        Assert.Equal([1500m * 0.4340m + 3500m * 0.7918m, 500m * 0.7918m + 500m * 0.3179m], person.Trips.Select(t => t.Amount));
    }

    [Fact]
    public void Ireland_UsesTheEngineSize_AndPaysElectricCarsTheMiddleRate()
    {
        var data = Company("Ireland", "");
        var large = PersonalCar(data, null, "Pat");
        large.Size = CarSize.Engine1501AndOver;
        var electric = PersonalCar(data, null, "Sam");
        electric.Size = CarSize.EngineUpTo1200;
        electric.Fuel = CarFuel.Electric;
        Drive(data, large, "2026-06-01", 100m);
        Drive(data, electric, "2026-06-01", 100m);

        var owed = MileagePayback.Owed(data, Today);

        Assert.Equal(51.82m, owed.Single(p => p.Name == "Pat").Amount);
        Assert.Equal(43.40m, owed.Single(p => p.Name == "Sam").Amount);
    }

    [Theory]
    [InlineData(3000, 1908.00)]
    [InlineData(12000, 5679.00)]
    public void France_PricesTheYearsTotalOnTheScale(int distance, double expected)
    {
        var data = Company("France", "");
        Drive(data, PersonalCar(data, null, "Pat"), "2026-06-01", distance);

        Assert.Equal((decimal)expected, MileagePayback.Owed(data, Today).Single().Amount);
    }

    [Fact]
    public void France_PaysWhatATripAddsToTheYear_Crossing5000And20000()
    {
        var data = Company("France", "");
        var car = PersonalCar(data, null, "Pat");
        Drive(data, car, "2026-02-01", 4000m);
        Drive(data, car, "2026-03-01", 2000m);
        Drive(data, car, "2026-04-01", 14000m);
        Drive(data, car, "2026-05-01", 5000m);

        var person = MileagePayback.Owed(data, Today).Single();

        // 4,000 x 0.636; then (6,000 x 0.357 + 1,395) less that; up to (20,000 x 0.357 + 1,395); then 25,000 x 0.427 less that.
        Assert.Equal([2544.00m, 993.00m, 4998.00m, 2140.00m], person.Trips.Select(t => t.Amount));
        Assert.Equal(25000m * 0.427m, person.Amount);
    }

    [Fact]
    public void France_CountsEachCarApart_AndAddsTwentyPercentForElectric()
    {
        var data = Company("France", "");
        var first = PersonalCar(data, null, "Pat");
        var electric = PersonalCar(data, null, "Pat");
        electric.Fuel = CarFuel.Electric;
        var hybrid = PersonalCar(data, null, "Sam");
        hybrid.Fuel = CarFuel.Hybrid;
        hybrid.Size = CarSize.Cv7OrMore;
        Drive(data, first, "2026-06-01", 3000m);
        Drive(data, electric, "2026-06-02", 3000m);
        Drive(data, hybrid, "2026-06-01", 1000m);

        var owed = MileagePayback.Owed(data, Today);

        Assert.Equal([1908.00m, 2289.60m], owed.Single(p => p.Name == "Pat").Trips.Select(t => t.Amount));
        Assert.Equal(697.00m, owed.Single(p => p.Name == "Sam").Amount);
    }

    [Fact]
    public void France_ADateBeforeTheScale_UsesTheTypedRate()
    {
        var data = Company("France", "");
        data.Settings.MileageRate = 0.5m;
        Drive(data, PersonalCar(data, null, "Pat"), "2021-06-01", 100m);

        Assert.Equal(50.00m, MileagePayback.Owed(data, Today).Single().Amount);
    }

    [Fact]
    public void Poland_PaysOneRatePerEngineSize_WithNoYearlyLimit()
    {
        var data = Company("Poland", "");
        var small = PersonalCar(data, null, "Pat");
        small.Size = CarSize.EngineUpTo900;
        var usual = PersonalCar(data, null, "Sam");
        Drive(data, small, "2026-06-01", 100m);
        Drive(data, usual, "2026-06-01", 30000m);
        Drive(data, usual, "2026-07-01", 100m);

        var owed = MileagePayback.Owed(data, Today);

        Assert.Equal(89.00m, owed.Single(p => p.Name == "Pat").Amount);
        Assert.Equal([34500.00m, 115.00m], owed.Single(p => p.Name == "Sam").Trips.Select(t => t.Amount));
    }

    [Fact]
    public void Poland_LeavesElectricCarsToTheTypedRate()
    {
        var data = Company("Poland", "");
        var electric = PersonalCar(data, null, "Pat");
        electric.Fuel = CarFuel.Electric;
        var trip = Drive(data, electric, "2026-06-01", 100m);

        Assert.Equal([trip], MileagePayback.Owed(data, Today).Single().Unpriced);

        data.Settings.MileageRate = 0.5m;
        var person = MileagePayback.Owed(data, Today).Single();
        Assert.Empty(person.Unpriced);
        Assert.Equal(50.00m, person.Amount);
    }
}
