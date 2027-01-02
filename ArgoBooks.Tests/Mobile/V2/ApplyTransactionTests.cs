using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>expense.add and revenue.add book what the desktop's own receipt flow books for the same receipt.</summary>
public class ApplyTransactionTests
{
    [Fact]
    public void ExpenseAdd_BooksTheSameFiguresAsTheDesktopsReceiptFlow()
    {
        var data = ApplyKit.Company("EUR");
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase());

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, op));

        var twin = ApplyKit.Company("EUR");
        CaptureIngestService.Ingest(twin, new CapturedTransaction
        {
            Type = CapturedTransactionType.Expense,
            SupplierOrCustomer = "Office Depot",
            Date = new DateTime(2026, 11, 20),
            Total = 54.00m,
            Tax = 4.00m,
            LineItems = [new CapturedLineItem { Description = "Printer paper", Quantity = 2, UnitPrice = 25.00m, Total = 50.00m }],
            ScanUid = "twin"
        }, rateFor: ApplyKit.Rate);

        var expense = Assert.Single(data.Expenses);
        var expected = Assert.Single(twin.Expenses);
        Assert.Equal(expected.Date, expense.Date);
        Assert.Equal(expected.Total, expense.Total);
        Assert.Equal(expected.TaxAmount, expense.TaxAmount);
        Assert.Equal(expected.Amount, expense.Amount);
        Assert.Equal(expected.TaxRate, expense.TaxRate);
        Assert.Equal(expected.Quantity, expense.Quantity);
        Assert.Equal("EUR", expense.OriginalCurrency);
        Assert.Equal(expected.TotalUSD, expense.TotalUSD);
        Assert.Equal(expected.UnitPriceUSD, expense.UnitPriceUSD);
        Assert.Equal(expected.TaxAmountUSD, expense.TaxAmountUSD);
        Assert.False(expense.IsPendingConversion);

        Assert.Equal(op.OpId, expense.PhoneUid);
        Assert.Equal(PaymentMethod.CreditCard, expense.PaymentMethod);
        Assert.Equal(ImportTracking.ReceiptScan, expense.ImportSource);
        var supplier = Assert.Single(data.Suppliers);
        Assert.Equal("Office Depot", supplier.Name);
        Assert.Equal(supplier.Id, expense.SupplierId);

        var line = Assert.Single(expense.LineItems);
        var expectedLine = Assert.Single(expected.LineItems);
        Assert.Null(line.ProductId);
        Assert.Equal(expectedLine.Description, line.Description);
        Assert.Equal(expectedLine.Quantity, line.Quantity);
        Assert.Equal(expectedLine.UnitPrice, line.UnitPrice);
        Assert.Empty(data.Products);
        Assert.Empty(data.Categories);

        var receipt = Assert.Single(data.Receipts);
        Assert.Equal(expense.ReceiptId, receipt.Id);
        Assert.Equal(expense.Id, receipt.TransactionId);
        Assert.Equal("Expense", receipt.TransactionType);
        Assert.Equal("Mobile", receipt.Source);
        Assert.Equal("image/jpeg", receipt.FileType);
        Assert.Equal(ApplyKit.Photo(), receipt.FileData);
        Assert.Equal(op.OpId, receipt.PhoneUid);

        var item = Assert.Single(batch.Items);
        Assert.Equal(PhoneItemOutcome.Booked, item.Outcome);
        Assert.True(item.CanAcknowledge);
        Assert.True(batch.Changed);
        Assert.Contains(op.OpId, data.PhoneSync.AppliedOpIds);
        var result = Assert.Single(data.PhoneSync.RecentResults);
        Assert.Equal(PhoneOpStatus.Booked, result.Status);
        Assert.Equal(PhoneRecordKinds.Expense, result.RecordKind);
        Assert.Equal(expense.Id, result.RecordId);
        Assert.Equal("Office Depot", result.RecordLabel);
    }

    [Fact]
    public void RevenueAdd_ForAKnownCustomer_IsAPaidSaleFiledUnderThatCustomer()
    {
        var data = ApplyKit.Company();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Acme Corp" });
        var op = ApplyKit.Op(PhoneOpKinds.RevenueAdd, new TransactionAddData
        {
            Date = new DateOnly(2026, 11, 21),
            CounterpartyId = "CUS-001",
            Description = "Consulting",
            Subtotal = 200m,
            Tax = 26m,
            Total = 226m,
            PaymentMethod = "BankTransfer"
        });

        ApplyKit.Apply(data, ApplyKit.Item(1, op));

        var revenue = Assert.Single(data.Revenues);
        Assert.Equal("CUS-001", revenue.CustomerId);
        Assert.Equal(200m, revenue.Subtotal);
        Assert.Equal(200m, revenue.Amount);
        Assert.Equal(26m, revenue.TaxAmount);
        Assert.Equal(226m, revenue.Total);
        Assert.Equal(RevenuePaymentStatus.Paid, revenue.PaymentStatus);
        Assert.Equal(PaymentMethod.BankTransfer, revenue.PaymentMethod);
        Assert.Equal("USD", revenue.OriginalCurrency);
        Assert.Equal(226m, revenue.TotalUSD);
        Assert.Single(data.Customers);
        Assert.Empty(data.Receipts);

        var line = Assert.Single(revenue.LineItems);
        Assert.Equal("Consulting", line.Description);
        Assert.Equal(200m, line.UnitPrice);
        Assert.Null(line.ProductId);
        Assert.Empty(data.Products);
        Assert.Empty(data.Categories);
    }

    [Fact]
    public void ExpenseAdd_WithNoCategory_KeepsEachItemByNameWithoutMakingProducts()
    {
        var data = ApplyKit.Company();
        data.Categories.Add(new Category { Id = "CAT-EXP-001", Name = "Advertising", Type = CategoryType.Expense });
        var purchase = ApplyKit.Purchase();
        purchase.Lines =
        [
            new PhoneLine { Description = "Printer paper", Quantity = 2, UnitPrice = 20m },
            new PhoneLine { Description = "Toner", Quantity = 1, UnitPrice = 10m }
        ];

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, purchase)));

        var expense = Assert.Single(data.Expenses);
        Assert.Equal(["Printer paper", "Toner"], expense.LineItems.Select(l => l.Description));
        Assert.All(expense.LineItems, l => Assert.Null(l.ProductId));
        Assert.Empty(data.Products);
        Assert.Single(data.Categories);
        Assert.Equal(50m, expense.Amount);
        Assert.Equal(54m, expense.Total);
    }

    [Fact]
    public void ExpenseAdd_KeepsAPricedLineWithNoNameAsItem()
    {
        var data = ApplyKit.Company();
        var purchase = ApplyKit.Purchase();
        purchase.Lines =
        [
            new PhoneLine { Description = "Printer paper", Quantity = 1, UnitPrice = 30m },
            new PhoneLine { Description = "  ", Quantity = 2, UnitPrice = 10m },
            new PhoneLine { Description = "", Quantity = 1, UnitPrice = 0m }
        ];

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, purchase)));

        var expense = Assert.Single(data.Expenses);
        Assert.Equal(2, expense.LineItems.Count);
        var unnamed = expense.LineItems[1];
        Assert.Equal("Item", unnamed.Description);
        Assert.Equal(2m, unnamed.Quantity);
        Assert.Equal(10m, unnamed.UnitPrice);
        Assert.Null(unnamed.ProductId);
        Assert.Equal(purchase.Total - purchase.Tax, expense.LineItems.Sum(l => l.Quantity * l.UnitPrice));
        Assert.Equal(50m, expense.Amount);
        Assert.Empty(data.Products);
    }

    [Fact]
    public void ExpenseAdd_TypedInAForeignCurrency_IsBookedTheSameAsAScannedOne()
    {
        var typed = ApplyKit.Company("USD");
        var manual = ApplyKit.Purchase();
        manual.Source = PhoneOpSources.Manual;
        manual.Receipt = null;
        manual.Currency = "eur";
        var scanned = ApplyKit.Company("USD");
        var scan = ApplyKit.Purchase();
        scan.Receipt = null;
        scan.Currency = "EUR";

        ApplyKit.Apply(typed, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, manual)));
        ApplyKit.Apply(scanned, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, scan)));

        var a = Assert.Single(typed.Expenses);
        var b = Assert.Single(scanned.Expenses);
        Assert.Equal("EUR", a.OriginalCurrency);
        Assert.Equal(b.OriginalCurrency, a.OriginalCurrency);
        Assert.Equal(b.Total, a.Total);
        Assert.Equal(b.TotalUSD, a.TotalUSD);
        Assert.Equal(b.TaxAmountUSD, a.TaxAmountUSD);
        Assert.Equal(b.IsPendingConversion, a.IsPendingConversion);
        Assert.Null(a.ImportSource);
    }

    [Fact]
    public void TheSnapshotListsEveryCurrencyTheDesktopBooksIn()
    {
        var snapshot = SnapshotBuilderV2.Build(ApplyKit.Company(), SnapshotV2TestSupport.Context());

        Assert.Equal(CurrencyInfo.All.Keys.Order(StringComparer.Ordinal), snapshot.Capabilities.Currencies.Select(c => c.Code));
        var euro = Assert.Single(snapshot.Capabilities.Currencies, c => c.Code == "EUR");
        Assert.Equal("Euro", euro.Name);
        Assert.Equal(0, Assert.Single(snapshot.Capabilities.Currencies, c => c.Code == "JPY").DecimalPlaces);
    }

    [Fact]
    public void ExpenseAdd_TakesTheTaxCodeTheDesktopMatchesFromThePrintedTaxLines()
    {
        var rules = SalesTaxTestRules.Service("CA");
        var data = Ontario();
        var purchase = ApplyKit.Purchase();
        purchase.Subtotal = 100m;
        purchase.Tax = 13m;
        purchase.Total = 113m;
        purchase.Lines = [new PhoneLine { Description = "Printer paper", Quantity = 1, UnitPrice = 100m }];
        purchase.TaxLines = [new ScannedTaxLine("HST", 13m, 13m)];
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, purchase);

        ApplyKit.Apply(ApplyKit.Applier(data, rules: rules), ApplyKit.Item(1, op));

        var expense = Assert.Single(data.Expenses);
        var reference = new Expense { Date = expense.Date, SupplierId = expense.SupplierId, Amount = 100m, TaxAmount = 13m, Total = 113m };
        ScannedTaxMatcher.Apply(Ontario(), reference, purchase.TaxLines, rules, newScan: true);
        Assert.NotNull(reference.TaxCodeId);
        Assert.Equal(reference.TaxCodeId, expense.TaxCodeId);
        Assert.Equal(reference.TaxParts.Select(p => (p.PartId, p.Amount)), expense.TaxParts.Select(p => (p.PartId, p.Amount)));
        Assert.Equal(13m, expense.TaxAmount);
        Assert.Equal(113m, expense.Total);
    }

    [Fact]
    public void ExpenseAdd_PicksAnExistingSupplierAndProductByName()
    {
        var data = ApplyKit.Company();
        data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "office depot" });
        data.Categories.Add(new Category { Id = "CAT-EXP-001", Name = "Supplies", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "PRD-001", Name = "Printer Paper", Type = CategoryType.Expense, CategoryId = "CAT-EXP-001" });

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase())));

        var expense = Assert.Single(data.Expenses);
        Assert.Equal("SUP-001", expense.SupplierId);
        Assert.Equal("PRD-001", Assert.Single(expense.LineItems).ProductId);
        Assert.Single(data.Suppliers);
        Assert.Single(data.Products);
        Assert.Single(data.Categories);
    }

    [Fact]
    public void ExpenseAdd_WithNoLines_IsOneLineForTheWholeAmount()
    {
        var data = ApplyKit.Company();
        var purchase = ApplyKit.Purchase();
        purchase.Lines = [];
        purchase.Description = "";

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, purchase)));

        var line = Assert.Single(Assert.Single(data.Expenses).LineItems);
        Assert.Equal("Office Depot", line.Description);
        Assert.Equal(1, line.Quantity);
        Assert.Equal(50m, line.UnitPrice);
        Assert.Null(line.ProductId);
        Assert.Empty(data.Products);
    }

    [Theory]
    [InlineData(0, 0, "CreditCard", null)]
    [InlineData(54, 4, "Barter", null)]
    [InlineData(54, 4, "2", null)]
    [InlineData(54, 4, "CreditCard", "XYZ")]
    public void ExpenseAdd_ThatDoesNotAddUp_IsRejectedAsInvalid(decimal total, decimal tax, string method, string? currency)
    {
        var data = ApplyKit.Company();
        var purchase = ApplyKit.Purchase();
        purchase.Total = total;
        purchase.Tax = tax;
        purchase.PaymentMethod = method;
        purchase.Currency = currency;
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, purchase);

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, op));

        Assert.Equal(PhoneItemOutcome.Rejected, Assert.Single(batch.Items).Outcome);
        Assert.Equal(PhoneOpCodes.Invalid, Assert.Single(data.PhoneSync.RecentResults).Code);
        Assert.Empty(data.Expenses);
        Assert.Empty(data.Suppliers);
        Assert.Empty(data.Receipts);
        Assert.DoesNotContain(op.OpId, data.PhoneSync.AppliedOpIds);
    }

    [Fact]
    public void ExpenseAdd_ForASupplierNoLongerInTheBooks_IsNotFound()
    {
        var data = ApplyKit.Company();
        var purchase = ApplyKit.Purchase();
        purchase.CounterpartyId = "SUP-404";
        purchase.CounterpartyName = null;

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, purchase)));

        Assert.Equal(PhoneOpCodes.NotFound, Assert.Single(data.PhoneSync.RecentResults).Code);
        Assert.Empty(data.Expenses);
    }

    [Fact]
    public void ExpenseAdd_InAFiledSalesTaxPeriod_IsAConflict()
    {
        var data = ApplyKit.Company();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 10, 1), PeriodEnd = new DateTime(2026, 12, 31),
            DueDate = new DateTime(2027, 1, 30), PaidDate = new DateTime(2027, 1, 10), Currency = "USD"
        });

        ApplyKit.Apply(data, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase())));

        Assert.Equal(PhoneOpCodes.Conflict, Assert.Single(data.PhoneSync.RecentResults).Code);
        Assert.Empty(data.Expenses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSnapshotMarksAFiledPeriodLockedExactlyWhenTheDesktopRefusesItsDates(bool reopened)
    {
        var data = ApplyKit.Company();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 7, 1), PeriodEnd = new DateTime(2026, 9, 30),
            DueDate = new DateTime(2026, 10, 30), PaidDate = new DateTime(2026, 10, 10), Currency = "USD", Unlocked = reopened
        });

        var snapshot = SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context());

        var row = Assert.Single(snapshot.Figures.SalesTax, r => r.Filed);
        Assert.Equal(!reopened, row.Locked);
        Assert.DoesNotContain(snapshot.Figures.SalesTax, r => !r.Filed && r.Locked);
        foreach (var day in new[] { new DateTime(2026, 6, 30), new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), new DateTime(2026, 10, 1) })
        {
            var date = DateOnly.FromDateTime(day);
            var phoneRefuses = snapshot.Figures.SalesTax.Any(r => r.Locked && r.PeriodStart <= date && date <= r.PeriodEnd);
            Assert.Equal(FiledPeriodLock.IsLocked(data, day), phoneRefuses);
        }
    }

    private static Core.Data.CompanyData Ontario()
    {
        var data = ApplyKit.Company("CAD");
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "Ontario";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true });
        return data;
    }
}
