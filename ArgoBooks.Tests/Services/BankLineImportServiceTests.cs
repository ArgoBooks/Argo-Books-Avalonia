using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class BankLineImportServiceTests
{
    [Fact]
    public void CreateFromLines_MoneyOut_AttachesProduct_AndMarksLineMatched()
    {
        var data = new CompanyData();
        data.Products.Add(new Product { Id = "PRD-001", Name = "Office Supplies", Type = CategoryType.Expense, CategoryId = "CAT-PUR-001" });

        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2026, 4, 5), Description = "AMZN MKTP", Amount = -38.20m };
        var resolution = new BankLineResolution { Line = line, Type = BookRecordType.Expense, ProductId = "PRD-001" };

        var result = new BankLineImportService().CreateFromLines(data, [resolution]);

        Assert.Single(data.Expenses);
        Assert.Equal(38.20m, data.Expenses[0].Total);
        // The product (which carries the category) is attached to the line item.
        Assert.Equal("PRD-001", data.Expenses[0].LineItems[0].ProductId);
        Assert.True(data.Expenses[0].BankMatched);
        Assert.Equal("L1", data.Expenses[0].BankMatchedLineId);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        Assert.Single(result.CreatedTransactions);
    }

    [Fact]
    public void CreateFromLines_MarksEachRecordWithTheImportItCameFrom()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2026, 4, 5), Description = "Deposit", Amount = 12m };
        var resolution = new BankLineResolution { Line = line, Type = BookRecordType.Revenue };

        new BankLineImportService().CreateFromLines(data, [resolution], linkToBankLine: false, ImportTracking.BankPdf);

        Assert.Equal(ImportTracking.BankPdf, data.Revenues[0].ImportSource);
    }

    [Fact]
    public void CreateFromLines_NewSupplierAndProduct_AutoCreatesBoth_WithCategory()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L2", Date = new DateTime(2026, 4, 9), Description = "NEW VENDOR", Amount = -10m };
        var resolution = new BankLineResolution
        {
            Line = line,
            Type = BookRecordType.Expense,
            NewCounterpartyName = "New Vendor Ltd",
            NewProductName = "Fasteners",
            NewProductCategoryName = "Materials"
        };

        var result = new BankLineImportService().CreateFromLines(data, [resolution]);

        Assert.Single(data.Suppliers);
        Assert.Equal("New Vendor Ltd", data.Suppliers[0].Name);
        Assert.Equal(data.Suppliers[0].Id, data.Expenses[0].SupplierId);

        var product = Assert.Single(data.Products);
        Assert.Equal("Fasteners", product.Name);
        Assert.Equal(CategoryType.Expense, product.Type);

        var category = Assert.Single(data.Categories);
        Assert.Equal("Materials", category.Name);
        Assert.Equal(category.Id, product.CategoryId);
        Assert.Equal(product.Id, data.Expenses[0].LineItems[0].ProductId);

        Assert.Contains(result.CreatedEntities, e => e is Supplier);
        Assert.Contains(result.CreatedEntities, e => e is Product);
        Assert.Contains(result.CreatedEntities, e => e is Category);
    }

    // A category id that does not exist must not be stamped on as a dangling reference, and should resolve by name instead.
    [Fact]
    public void CreateFromLines_UnresolvableCategoryIdWithName_ResolvesByNameNotDangling()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L9", Date = new DateTime(2026, 5, 1), Description = "ATM WITHDRAWAL", Amount = -20m };
        var resolution = new BankLineResolution
        {
            Line = line,
            Type = BookRecordType.Expense,
            NewProductName = "Cash",
            ProductCategoryId = "CAT-PUR-999",       // an id that isn't a real category
            NewProductCategoryName = "Bank Fees"
        };

        new BankLineImportService().CreateFromLines(data, [resolution]);

        var product = Assert.Single(data.Products);
        Assert.NotEqual("CAT-PUR-999", product.CategoryId);            // not the dangling id
        Assert.NotNull(data.GetCategory(product.CategoryId ?? ""));    // resolves to a real category
        Assert.Equal("Bank Fees", data.GetCategory(product.CategoryId ?? "")!.Name);
    }

    // No usable category name and only an unresolvable id: the product must end up with no category
    // rather than a dangling id (so no blank-category rule gets learned).
    [Fact]
    public void CreateFromLines_UnresolvableCategoryIdNoName_LeavesCategoryUnset()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L10", Date = new DateTime(2026, 5, 2), Description = "ATM WITHDRAWAL", Amount = -20m };
        var resolution = new BankLineResolution
        {
            Line = line,
            Type = BookRecordType.Expense,
            NewProductName = "Cash",
            ProductCategoryId = "CAT-PUR-999"
        };

        new BankLineImportService().CreateFromLines(data, [resolution]);

        var product = Assert.Single(data.Products);
        Assert.True(string.IsNullOrEmpty(product.CategoryId));
    }

    [Fact]
    public void CreateFromLines_DuplicateNewProduct_CreatesOnlyOne()
    {
        var data = new CompanyData();
        var l1 = new BankStatementLine { Id = "A", Date = new DateTime(2026, 4, 1), Description = "SHELL 1", Amount = -20m };
        var l2 = new BankStatementLine { Id = "B", Date = new DateTime(2026, 4, 2), Description = "SHELL 2", Amount = -25m };
        var resolutions = new[]
        {
            new BankLineResolution { Line = l1, Type = BookRecordType.Expense, NewProductName = "Fuel", NewProductCategoryName = "Vehicle" },
            new BankLineResolution { Line = l2, Type = BookRecordType.Expense, NewProductName = "Fuel", NewProductCategoryName = "Vehicle" }
        };

        new BankLineImportService().CreateFromLines(data, resolutions);

        // Both lines reuse a single created product + category.
        Assert.Single(data.Products);
        Assert.Single(data.Categories);
        Assert.Equal(2, data.Expenses.Count);
        Assert.Equal(data.Products[0].Id, data.Expenses[0].LineItems[0].ProductId);
        Assert.Equal(data.Products[0].Id, data.Expenses[1].LineItems[0].ProductId);
    }

    [Fact]
    public void CreateFromLines_MoneyIn_CreatesRevenue()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L3", Date = new DateTime(2026, 4, 6), Description = "STRIPE", Amount = 1200m };
        var resolution = new BankLineResolution { Line = line, Type = BookRecordType.Revenue };

        new BankLineImportService().CreateFromLines(data, [resolution]);

        Assert.Single(data.Revenues);
        Assert.Equal(1200m, data.Revenues[0].Total);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
    }

    [Fact]
    public void CreateFromLines_LinkToBankLineFalse_CreatesPlainTransaction()
    {
        var data = new CompanyData();
        data.Products.Add(new Product { Id = "PRD-001", Name = "Office", Type = CategoryType.Expense });
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2026, 4, 5), Description = "AMZN", Amount = -10m };
        var resolution = new BankLineResolution { Line = line, Type = BookRecordType.Expense, ProductId = "PRD-001" };

        new BankLineImportService().CreateFromLines(data, [resolution], linkToBankLine: false);

        Assert.Single(data.Expenses);
        Assert.False(data.Expenses[0].BankMatched);
        Assert.Null(data.Expenses[0].BankMatchedLineId);
        Assert.Equal(BankLineMatchStatus.Unmatched, line.MatchStatus); // unchanged from default
    }

    private static CompanyData CadCompany()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "CAD";
        return data;
    }

    private static BankLineResolution Outflow(DateTime date) => new()
    {
        Line = new BankStatementLine { Id = "L1", Date = date, Description = "HOSTING", Amount = -100m },
        Type = BookRecordType.Expense
    };

    private static decimal? NoRate(string currency, DateTime date) => null;

    // Calculations.md Rule 4: a CAD company's -100.00 line is CAD 100 converted at the line's own
    // date, not filed as 100 USD.
    [Fact]
    public void CreateFromLines_NonUsdCompany_ConvertsAtTheLinesOwnDate()
    {
        var data = CadCompany();
        var date = new DateTime(2026, 3, 10);
        DateTime? rateDate = null;
        decimal? CadAt75Cents(string currency, DateTime d)
        {
            rateDate = d;
            return currency == "CAD" ? 0.75m : null;
        }

        new BankLineImportService(CadAt75Cents).CreateFromLines(data, [Outflow(date)], linkToBankLine: false);

        var expense = Assert.Single(data.Expenses);
        Assert.Equal("CAD", expense.OriginalCurrency);
        Assert.Equal(100m, expense.Total);
        Assert.Equal(75m, expense.TotalUSD);
        Assert.Equal(75m, expense.UnitPriceUSD);
        Assert.False(expense.IsPendingConversion);
        Assert.Equal(date, rateDate);
    }

    [Fact]
    public void CreateFromLines_NonUsdCompany_NoRateForTheDate_MarksPendingAndQueues()
    {
        var data = CadCompany();
        var date = new DateTime(2026, 3, 10);

        new BankLineImportService(NoRate).CreateFromLines(data, [Outflow(date)], linkToBankLine: false);

        var expense = Assert.Single(data.Expenses);
        Assert.True(expense.IsPendingConversion);
        Assert.Equal(0m, expense.TotalUSD);
        Assert.Equal(100m, expense.Total);
        var entry = Assert.Single(data.PendingConversions);
        Assert.Equal(expense.Id, entry.TransactionId);
        Assert.Equal("Expense", entry.TransactionType);
        Assert.Equal("CAD", entry.OriginalCurrency);
        Assert.Equal(date, entry.TransactionDate);
        Assert.Equal(100m, entry.Total);
        Assert.Equal(100m, entry.UnitPrice);
    }

    [Fact]
    public void CreateFromLines_UsdCompany_IsItsOwnUsdBase_WithoutAskingForARate()
    {
        var data = new CompanyData(); // USD by default
        static decimal? NoCallExpected(string currency, DateTime date) =>
            throw new InvalidOperationException("A USD company needs no exchange rate.");

        new BankLineImportService(NoCallExpected).CreateFromLines(data, [Outflow(new DateTime(2026, 3, 10))], linkToBankLine: false);

        var expense = Assert.Single(data.Expenses);
        Assert.Equal(100m, expense.TotalUSD);
        Assert.Equal(100m, expense.UnitPriceUSD);
        Assert.False(expense.IsPendingConversion);
        Assert.Empty(data.PendingConversions);
    }

    // Undo removes the import's rows, so the conversions it queued must go too: nothing else
    // prunes an entry whose row is gone, so it would be retried forever.
    [Fact]
    public void Undo_RemovesTheConversionsTheImportQueued_AndRedoQueuesThemAgain()
    {
        var data = CadCompany();
        var unrelated = new ArgoBooks.Core.Models.Common.PendingConversion
        {
            TransactionId = "PUR-2020-00001", TransactionType = "Expense", OriginalCurrency = "CAD"
        };
        data.PendingConversions.Add(unrelated);

        var creation = new BankLineImportService(NoRate).CreateFromLines(data, [Outflow(new DateTime(2026, 3, 10))], linkToBankLine: false);
        var id = Assert.Single(data.Expenses).Id;
        Assert.Contains(data.PendingConversions, p => p.TransactionId == id);

        creation.Undo(data);

        Assert.Empty(data.Expenses);
        Assert.DoesNotContain(data.PendingConversions, p => p.TransactionId == id);
        Assert.Contains(unrelated, data.PendingConversions);

        creation.Redo(data);

        Assert.Single(data.Expenses);
        Assert.Contains(data.PendingConversions, p => p.TransactionId == id);
    }

    // An import's rows can be linked to statement lines directly, or matched to them afterwards.
    // Undo must free those lines rather than leave them Matched to rows that no longer exist.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Undo_ReleasesStatementLinesMatchedToItsRows_AndRedoRelinksThem(bool linkToBankLine)
    {
        var data = new CompanyData();
        var date = new DateTime(2026, 4, 5);
        var statementLine = new BankStatementLine { Id = "S1", Date = date, Description = "AMZN MKTP", Amount = -38.20m };
        data.BankImportSessions.Add(new BankImportSession { Id = "SESSION", Lines = [statementLine] });

        var resolutionLine = linkToBankLine
            ? statementLine
            : new BankStatementLine { Id = "PARSED", Date = date, Description = "AMZN MKTP", Amount = -38.20m };
        var creation = new BankLineImportService().CreateFromLines(data,
            [new BankLineResolution { Line = resolutionLine, Type = BookRecordType.Expense }], linkToBankLine);
        if (!linkToBankLine)
            new BankMatchingService().MatchDeterministic([statementLine], data, new BankMatchingOptions());
        var expense = Assert.Single(data.Expenses);
        Assert.Equal(expense.Id, statementLine.MatchedRecordId);

        creation.Undo(data);

        Assert.Equal(BankLineMatchStatus.Unmatched, statementLine.MatchStatus);
        Assert.Null(statementLine.MatchedRecordId);

        creation.Redo(data);

        Assert.Equal(BankLineMatchStatus.Matched, statementLine.MatchStatus);
        Assert.Equal(expense.Id, statementLine.MatchedRecordId);
        Assert.True(expense.BankMatched);
        Assert.Equal("S1", expense.BankMatchedLineId);
    }

    [Theory]
    [InlineData("statement.csv", "statement.csv")]
    [InlineData(null, "Bank statement")]
    public void CreateFromLines_OwnerMoneyLine_IsTaggedWithTheStatementFile(string? importSource, string expected)
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2026, 4, 5), Description = "OWNER", Amount = 100m };

        new BankLineImportService().CreateFromLines(
            data, [new BankLineResolution { Line = line, Type = BookRecordType.OwnerMoney }], importSource: importSource);

        Assert.Equal(expected, Assert.Single(data.OwnerMoney).ImportSource);
    }

    [Fact]
    public void CreateFromLines_OwnerMoneyLineOfZero_CreatesNoEntry()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2026, 4, 5), Description = "OWNER", Amount = 0m };

        var creation = new BankLineImportService().CreateFromLines(data, [new BankLineResolution { Line = line, Type = BookRecordType.OwnerMoney }]);

        Assert.Empty(data.OwnerMoney);
        Assert.Empty(creation.CreatedOwnerMoney);
        Assert.Null(line.MatchedRecordId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Undo_ReleasesStatementLinesMatchedToItsOwnerMoney_AndRedoRelinksThem(bool linkToBankLine)
    {
        var data = new CompanyData();
        var date = new DateTime(2026, 4, 5);
        var statementLine = new BankStatementLine { Id = "S1", Date = date, Description = "OWNER DRAW", Amount = -500m };
        data.BankImportSessions.Add(new BankImportSession { Id = "SESSION", Lines = [statementLine] });

        var resolutionLine = linkToBankLine
            ? statementLine
            : new BankStatementLine { Id = "PARSED", Date = date, Description = "OWNER DRAW", Amount = -500m };
        var creation = new BankLineImportService().CreateFromLines(data,
            [new BankLineResolution { Line = resolutionLine, Type = BookRecordType.OwnerMoney }], linkToBankLine);
        if (!linkToBankLine)
            new BankMatchingService().MatchDeterministic([statementLine], data, new BankMatchingOptions());
        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal(OwnerMoneyDirection.Out, entry.Direction);
        Assert.Empty(data.Expenses);
        Assert.Equal(BookRecordType.OwnerMoney, statementLine.MatchedRecordType);
        Assert.Equal(entry.Id, statementLine.MatchedRecordId);

        creation.Undo(data);

        Assert.Empty(data.OwnerMoney);
        Assert.Equal(BankLineMatchStatus.Unmatched, statementLine.MatchStatus);
        Assert.Null(statementLine.MatchedRecordId);

        creation.Redo(data);

        Assert.Same(entry, Assert.Single(data.OwnerMoney));
        Assert.Equal(BankLineMatchStatus.Matched, statementLine.MatchStatus);
        Assert.Equal(entry.Id, statementLine.MatchedRecordId);
        Assert.True(entry.BankMatched);
        Assert.Equal("S1", entry.BankMatchedLineId);
    }

    [Fact]
    public void AnIndianCompanysUpiLineBecomesAUpiRecordWithItsUtr()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2027, 1, 4), Description = "UPI/436812045781/CAFE MOCHA HOSP/cafemocha@okhdfcbank/Payment", Amount = 42_480m };

        new BankLineImportService().CreateFromLines(data, [new BankLineResolution { Line = line, Type = BookRecordType.Revenue }]);

        Assert.Equal(PaymentMethod.Upi, data.Revenues[0].PaymentMethod);
        Assert.Equal("436812045781", data.Revenues[0].ReferenceNumber);
    }

    [Fact]
    public void OtherCompaniesKeepTheirImportedRecordsAsTheyWere()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2027, 1, 4), Description = "UPI/436812045781/CAFE MOCHA HOSP/cafemocha@okhdfcbank/Payment", Amount = 42_480m };

        new BankLineImportService().CreateFromLines(data, [new BankLineResolution { Line = line, Type = BookRecordType.Revenue }]);

        Assert.NotEqual(PaymentMethod.Upi, data.Revenues[0].PaymentMethod);
        Assert.Equal(string.Empty, data.Revenues[0].ReferenceNumber);
    }
}

/// <summary>A bank line gives only the total that left or reached the account, so its tax is worked out from inside that total.</summary>
public class BankLineImportTaxTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA", "GB", "IN", "US");

    private static decimal? AnyRate(string currency, DateTime date) => 0.7m;

    private static CompanyData Company(string country, string region, string? agencyId, string registeredIn, string currency)
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = currency;
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = region;
        if (agencyId != null)
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = registeredIn, AgencyId = agencyId, IsHome = true });
        return data;
    }

    private static CompanyData Ontario(bool registered = true) =>
        Company("Canada", "Ontario", registered ? "ca-cra" : null, "CA", "CAD");

    private static (Transaction Record, BankImportCreation Creation) Import(CompanyData data, decimal amount, string? taxCodeId = null)
    {
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2026, 4, 5), Description = "STAPLES 1234", Amount = amount };
        var resolution = new BankLineResolution
        {
            Line = line,
            Type = amount < 0 ? BookRecordType.Expense : BookRecordType.Revenue,
            TaxCodeId = taxCodeId
        };
        var creation = new BankLineImportService(AnyRate, Rules).CreateFromLines(data, [resolution], linkToBankLine: false);
        return (Assert.Single(creation.CreatedTransactions), creation);
    }

    [Fact]
    public void AnOntarioPurchaseOf113_ImportsAs100PlusA13InputTaxCredit()
    {
        var data = Ontario();

        var expense = (Expense)Import(data, -113m).Record;

        Assert.Equal("CA:hst-on", expense.TaxCodeId);
        Assert.True(expense.PricesIncludeTax);
        Assert.Equal(113.00m, expense.Total);
        Assert.Equal(13.00m, expense.TaxAmount);
        var part = Assert.Single(expense.TaxParts);
        Assert.Equal(13.00m, part.Amount);
        Assert.Equal(100.00m, part.Taxable);
        var rule = PurchaseTax.RuleFor(data, Rules);
        Assert.Equal(13.00m, PurchaseTax.Claimable(expense, rule));
        Assert.Equal(100.00m, PurchaseTax.Cost(expense, rule));
    }

    [Fact]
    public void AnOntarioSaleOf113_ImportsWithItsTaxSplitOut()
    {
        var revenue = (Revenue)Import(Ontario(), 113m).Record;

        Assert.Equal("CA:hst-on", revenue.TaxCodeId);
        Assert.True(revenue.PricesIncludeTax);
        Assert.Equal(113.00m, revenue.Total);
        Assert.Equal(13.00m, revenue.TaxAmount);
        var part = Assert.Single(revenue.TaxParts);
        Assert.Equal(13.00m, part.Amount);
        Assert.Equal(100.00m, part.Taxable);
    }

    [Theory]
    [InlineData(-113, "CA:none")]
    [InlineData(113, "CA:none")]
    public void ACompanyNotRegisteredForSalesTax_ImportsNoTax(decimal amount, string code)
    {
        var record = Import(Ontario(registered: false), amount).Record;

        Assert.Equal(code, record.TaxCodeId);
        Assert.Equal(0m, record.TaxAmount);
        Assert.Empty(record.TaxParts);
        Assert.Equal(113.00m, record.Total);
    }

    [Fact]
    public void ACodePickedForTheLine_IsKept()
    {
        var expense = (Expense)Import(Ontario(), -105m, "CA:gst").Record;

        Assert.Equal("CA:gst", expense.TaxCodeId);
        Assert.Equal(5.00m, expense.TaxAmount);
        Assert.Equal(105.00m, expense.Total);
    }

    [Theory]
    [InlineData("Canada", "Quebec", "ca-rq", "CA", "CAD", "114.98", "14.98", "14.98")]
    [InlineData("Canada", "British Columbia", "ca-cra", "CA", "CAD", "112", "12", "5")]
    [InlineData("United Kingdom", "", "gb-hmrc", "GB", "GBP", "120", "20", "20")]
    [InlineData("India", "Karnataka", "in-gst", "IN", "INR", "118", "18", "18")]
    [InlineData("United States", "Texas", "us-tx", "US", "USD", "106.25", "6.25", "0")]
    public void APurchaseAnywhere_TakesItsTaxFromInsideTheTotal_AndClaimsWhatTheRulesAllow(
        string country, string region, string agencyId, string registeredIn, string currency, string paid, string tax, string claimed)
    {
        var data = Company(country, region, agencyId, registeredIn, currency);

        var expense = (Expense)Import(data, -Money(paid)).Record;

        Assert.NotNull(expense.TaxCodeId);
        Assert.Equal(Money(paid), expense.Total);
        Assert.Equal(Money(tax), expense.TaxAmount);
        Assert.Equal(Money(tax), expense.TaxParts.Sum(p => p.Amount));
        Assert.Equal(Money(claimed), PurchaseTax.Claimable(expense, PurchaseTax.RuleFor(data, Rules)));
    }

    private static decimal Money(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void UndoingAnImportThatMadeANoTaxCode_TakesTheCodeAwayAgain()
    {
        var data = Company("Atlantis", "", null, "", "USD");

        var (record, creation) = Import(data, -50m);
        var made = Assert.Single(data.TaxCodes);
        Assert.Equal(made.Id, record.TaxCodeId);

        creation.Undo(data);
        Assert.Empty(data.TaxCodes);

        creation.Redo(data);
        Assert.Same(made, Assert.Single(data.TaxCodes));
    }
}
