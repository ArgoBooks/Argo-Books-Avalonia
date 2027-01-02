using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Sync;
using Xunit;

namespace ArgoBooks.Tests.Services.Sync;

public class CaptureIngestServiceTests
{
    private static CompanyData NewCompany() => new();

    private static CapturedTransaction NewExpenseDto() => new()
    {
        Type = CapturedTransactionType.Expense,
        SupplierOrCustomer = "Office Depot",
        Date = new DateTime(2026, 6, 1),
        Total = 54.00m,
        Tax = 4.00m,
        LineItems =
        [
            new CapturedLineItem { Description = "Printer paper", Quantity = 2, UnitPrice = 25.00m, Total = 50.00m, ProductName = "Printer paper" }
        ],
        ImageBase64 = Convert.ToBase64String([1, 2, 3, 4])
    };

    private static CapturedTransaction NewRevenueDto() => new()
    {
        Type = CapturedTransactionType.Revenue,
        SupplierOrCustomer = "Acme Corp",
        Date = new DateTime(2026, 6, 2),
        Total = 220.00m,
        Tax = 20.00m,
        LineItems =
        [
            new CapturedLineItem { Description = "Consulting", Quantity = 1, UnitPrice = 200.00m, Total = 200.00m, ProductName = null }
        ]
    };

    [Fact]
    public void Ingest_Expense_AddsExpenseAndLinkedMobileReceipt()
    {
        var data = NewCompany();
        var tx = NewExpenseDto();

        var expenseId = CaptureIngestService.Ingest(data, tx);

        Assert.Single(data.Expenses);
        var expense = data.Expenses.Single();
        Assert.Equal(expenseId, expense.Id);
        Assert.StartsWith("PUR-", expense.Id);
        Assert.Equal(54.00m, expense.Total);
        Assert.Equal(4.00m, expense.TaxAmount);
        Assert.Equal(50.00m, expense.Amount);
        Assert.Equal(new DateTime(2026, 6, 1), expense.Date);
        Assert.Single(expense.LineItems);

        Assert.Single(data.Receipts);
        var receipt = data.Receipts.Single();
        Assert.Equal("Mobile", receipt.Source);
        Assert.Equal(expense.Id, receipt.TransactionId);
        Assert.Equal("Expense", receipt.TransactionType);
        Assert.Equal(54.00m, receipt.Amount);
        Assert.Equal(expense.ReceiptId, receipt.Id);
        Assert.False(string.IsNullOrEmpty(receipt.FileData));

        Assert.Equal(1, data.IdCounters.Expense);
        Assert.Equal(1, data.IdCounters.Receipt);
    }

    [Fact]
    public void Ingest_Revenue_AddsRevenueAndLinkedMobileReceipt()
    {
        var data = NewCompany();
        var tx = NewRevenueDto();

        var revenueId = CaptureIngestService.Ingest(data, tx);

        Assert.Single(data.Revenues);
        var revenue = data.Revenues.Single();
        Assert.Equal(revenueId, revenue.Id);
        Assert.StartsWith("REV-", revenue.Id);
        Assert.Equal(220.00m, revenue.Total);
        Assert.Equal(20.00m, revenue.TaxAmount);
        Assert.Equal(200.00m, revenue.Amount);
        Assert.Equal(Core.Enums.RevenuePaymentStatus.Paid, revenue.PaymentStatus);

        Assert.Single(data.Receipts);
        var receipt = data.Receipts.Single();
        Assert.Equal("Mobile", receipt.Source);
        Assert.Equal(revenue.Id, receipt.TransactionId);
        Assert.Equal("Revenue", receipt.TransactionType);
        Assert.Equal(220.00m, receipt.Amount);
        Assert.Null(receipt.FileData);

        Assert.Equal(1, data.IdCounters.Revenue);
        Assert.Equal(1, data.IdCounters.Receipt);
    }

    [Fact]
    public void Ingest_MatchesLineItemToExistingProductByName()
    {
        var data = NewCompany();
        var product = new Core.Models.Entities.Product { Id = "PRD-00001", Name = "Printer paper" };
        data.Products.Add(product);

        var tx = NewExpenseDto();
        CaptureIngestService.Ingest(data, tx);

        var expense = data.Expenses.Single();
        Assert.Equal(product.Id, expense.LineItems.Single().ProductId);
    }

    [Fact]
    public void Ingest_WithZeroTotal_ThrowsArgumentException()
    {
        var data = NewCompany();
        var tx = NewExpenseDto();
        tx.Total = 0;

        var ex = Assert.Throws<ArgumentException>(() => CaptureIngestService.Ingest(data, tx));
        Assert.Equal("tx", ex.ParamName);
        Assert.StartsWith("Captured transaction total must be positive.", ex.Message);

        Assert.Empty(data.Expenses);
        Assert.Empty(data.Receipts);
    }

    // The scan often reads a total and no items. The receipt must still arrive: a refusal is
    // taken for an unreadable capture and deleted from the phone's queue.
    [Fact]
    public void Ingest_WithNoLineItems_KeepsTheReceiptAsOneLineForTheWholeAmount()
    {
        var data = NewCompany();
        var tx = NewExpenseDto();
        tx.LineItems = [];

        CaptureIngestService.Ingest(data, tx);

        var expense = Assert.Single(data.Expenses);
        Assert.Equal(54.00m, expense.Total);
        var line = Assert.Single(expense.LineItems);
        Assert.Equal("Office Depot", line.Description);
        Assert.Equal(50.00m, line.UnitPrice);
        Assert.NotNull(Assert.Single(data.Receipts).FileData);
    }

    [Fact]
    public void Ingest_SameScanUidTwice_CreatesOnlyOneTransaction()
    {
        var data = NewCompany();
        var tx = NewExpenseDto();
        tx.ScanUid = "11111111-1111-1111-1111-111111111111";

        var firstId = CaptureIngestService.Ingest(data, tx);
        var secondId = CaptureIngestService.Ingest(data, tx);

        Assert.NotNull(firstId);
        Assert.Null(secondId);
        Assert.Single(data.Expenses);
        Assert.Single(data.Receipts);
        Assert.Single(data.IngestedScanUids);
        Assert.Equal(tx.ScanUid, data.IngestedScanUids[0]);
    }

    [Fact]
    public void Ingest_WithoutScanUid_DoesNotDeDuplicate()
    {
        var data = NewCompany();
        var tx = NewExpenseDto();
        // ScanUid left at its default (empty) - de-dupe must be a no-op so it doesn't matter which
        // captures happen to omit it.

        CaptureIngestService.Ingest(data, tx);
        CaptureIngestService.Ingest(data, tx);

        Assert.Equal(2, data.Expenses.Count);
        Assert.Empty(data.IngestedScanUids);
    }

    [Fact]
    public void Ingest_DifferentScanUids_CreatesBothTransactions()
    {
        var data = NewCompany();
        var tx1 = NewExpenseDto();
        tx1.ScanUid = "11111111-1111-1111-1111-111111111111";
        var tx2 = NewExpenseDto();
        tx2.ScanUid = "22222222-2222-2222-2222-222222222222";

        CaptureIngestService.Ingest(data, tx1);
        CaptureIngestService.Ingest(data, tx2);

        Assert.Equal(2, data.Expenses.Count);
        Assert.Equal(2, data.IngestedScanUids.Count);
    }

    private static CapturedTransaction NewTripDto(decimal distance = 12.35m, string whereTo = "Client office") => new()
    {
        Date = new DateTime(2026, 6, 3),
        ScanUid = "abc",
        Trip = new CapturedTrip
        {
            Date = new DateTime(2026, 6, 3, 14, 30, 0),
            WhereTo = whereTo,
            Purpose = "Site visit",
            Distance = distance
        }
    };

    [Fact]
    public void PhoneTrip_IsAddedAsATrip()
    {
        var data = NewCompany();

        var id = CaptureIngestService.Ingest(data, NewTripDto());

        Assert.Equal("TRIP-00001", id);
        var trip = Assert.Single(data.Trips);
        Assert.Equal("TRIP-00001", trip.Id);
        Assert.Equal(12.4m, trip.Distance);
        Assert.Equal("abc", trip.PhoneUid);
        Assert.Equal(new DateTime(2026, 6, 3), trip.Date);
        Assert.Equal("Client office", trip.WhereTo);
        Assert.Equal("Site visit", trip.Purpose);
        Assert.Empty(data.Expenses);
        Assert.Empty(data.Revenues);
        Assert.Empty(data.Receipts);
        Assert.Contains("abc", data.IngestedScanUids);
    }

    [Fact]
    public void PhoneTrip_SentTwice_IsAddedOnce()
    {
        var data = NewCompany();
        CaptureIngestService.Ingest(data, NewTripDto());

        Assert.Null(CaptureIngestService.Ingest(data, NewTripDto()));
        Assert.Single(data.Trips);

        // The list of ingested ids drops its oldest once it is full, and the trip still knows the phone's id.
        data.IngestedScanUids.Remove("abc");

        Assert.Null(CaptureIngestService.Ingest(data, NewTripDto()));
        Assert.Single(data.Trips);
    }

    [Theory]
    [InlineData(0, "Client office")]
    [InlineData(12.4, " ")]
    public void PhoneTrip_WithNoDistance_IsRejected(decimal distance, string whereTo)
    {
        var data = NewCompany();

        Assert.Throws<ArgumentException>(() => CaptureIngestService.Ingest(data, NewTripDto(distance, whereTo)));

        Assert.Empty(data.Trips);
        Assert.Empty(data.Cars);
        Assert.Empty(data.Expenses);
        Assert.Empty(data.IngestedScanUids);
    }

    [Fact]
    public void IngestTrip_UsesTheMainCar()
    {
        var data = NewCompany();
        var truck = new Car { Id = "CAR-00001", Name = "Truck", Kind = CarKind.Business };
        var van = new Car { Id = "CAR-00002", Name = "Van", Kind = CarKind.Business };
        data.Cars.AddRange([truck, van]);
        data.Trips.Add(new Trip { Id = "TRIP-00001", CarId = truck.Id, Date = new DateTime(2026, 1, 5), Distance = 10m });
        data.Trips.Add(new Trip { Id = "TRIP-00002", CarId = van.Id, Date = new DateTime(2026, 5, 5), Distance = 10m });

        var id = CaptureIngestService.Ingest(data, NewTripDto());

        var trip = Assert.Single(data.Trips, t => t.Id == id);
        Assert.Equal(van.Id, trip.CarId);
        Assert.Null(trip.DriverEmployeeId);
        Assert.Equal("You", MileageLog.DriverName(data, trip));
        Assert.Equal(2, data.Cars.Count);
    }

    [Fact]
    public void IngestTrip_MakesMyCar_WhenNoneExist()
    {
        var data = NewCompany();

        CaptureIngestService.Ingest(data, NewTripDto());

        var car = Assert.Single(data.Cars);
        Assert.Equal("My car", car.Name);
        Assert.Equal(CarKind.Business, car.Kind);
        Assert.Equal(car.Id, Assert.Single(data.Trips).CarId);
    }

    [Fact]
    public void IngestTrip_MakesMyCar_WhenOnlyPersonalCarsExist()
    {
        var data = NewCompany();
        var civic = new Car { Id = "CAR-00001", Name = "Civic", Kind = CarKind.Personal, OwnerName = "Sam Lee" };
        data.Cars.Add(civic);

        var id = CaptureIngestService.Ingest(data, NewTripDto());

        var trip = Assert.Single(data.Trips, t => t.Id == id);
        var car = MileageLog.CarOf(data, trip);
        Assert.NotSame(civic, car);
        Assert.Equal(("My car", CarKind.Business), (car!.Name, car.Kind));
        Assert.Equal("You", MileageLog.DriverName(data, trip));
    }

    [Fact]
    public void Ingest_PrintedTaxLines_GiveTheExpenseTheirCodeAndAmounts()
    {
        var data = NewCompany();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "BC";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true
        });
        var tx = NewExpenseDto();
        tx.Date = new DateTime(2027, 3, 15);
        tx.Total = 56.00m;
        tx.Tax = 6.00m;
        tx.TaxLines = [new ArgoBooks.Core.Services.ScannedTaxLine("GST", 2.50m, null), new ArgoBooks.Core.Services.ScannedTaxLine("PST", 3.50m, null)];

        CaptureIngestService.Ingest(data, tx, ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));

        var expense = Assert.Single(data.Expenses);
        Assert.Equal("CA:gst-pst-bc", expense.TaxCodeId);
        Assert.Equal([2.50m, 3.50m], expense.TaxParts.Select(p => p.Amount));
        Assert.Equal(6.00m, expense.TaxAmount);
        Assert.Equal(56.00m, expense.Total);
    }

    [Fact]
    public void Ingest_ACaptureWithTaxButNoTaxLines_KeepsItsTax()
    {
        var data = NewCompany();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "Quebec";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-rq", IsHome = true
        });
        var tx = NewExpenseDto();
        tx.Date = new DateTime(2027, 3, 15);
        tx.Total = 57.00m;
        tx.Tax = 7.00m;
        tx.TaxLines = null;

        CaptureIngestService.Ingest(data, tx, ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));

        var expense = Assert.Single(data.Expenses);
        Assert.Equal("CA:gst-qst", expense.TaxCodeId);
        Assert.Equal(7.00m, expense.TaxParts.Sum(p => p.Amount));
        Assert.Equal(7.00m, expense.TaxAmount);
        Assert.Equal(57.00m, expense.Total);
    }

    [Fact]
    public void Ingest_ACaptureWithNoTax_InACountryWhosePricesIncludeTax_WorksTheTaxOutFromInside()
    {
        var data = NewCompany();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true
        });
        var tx = NewExpenseDto();
        tx.Date = new DateTime(2027, 7, 15);
        tx.Total = 121.00m;
        tx.Tax = 0m;
        tx.TaxLines = null;
        tx.LineItems = [];

        CaptureIngestService.Ingest(data, tx, ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service());

        var expense = Assert.Single(data.Expenses);
        Assert.Equal("ZZ:standard", expense.TaxCodeId);
        Assert.True(expense.PricesIncludeTax);
        Assert.Equal(21.00m, expense.TaxAmount);
        Assert.Equal(121.00m, expense.Total);
        Assert.Equal(21.00m, expense.TaxParts.Sum(p => p.Amount));
    }
}
