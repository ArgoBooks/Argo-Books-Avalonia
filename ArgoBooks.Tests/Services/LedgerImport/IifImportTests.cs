using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services.LedgerImport;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.LedgerImport;

/// <summary>Imports the sample QuickBooks Desktop and Reckon IIF exports into a Texas and a Sydney company.</summary>
public class IifImportTests
{
    private static readonly SalesTaxRulesService UsRules = SalesTaxTestRules.Service("US");
    private static readonly SalesTaxRulesService AuRules = SalesTaxTestRules.Service("AU");

    private static LedgerFile QuickBooks(CompanyData data) => IifReader.Read(
        [(LedgerImportFixtures.Text("quickbooks-lists.iif"), "quickbooks-lists.iif"), (LedgerImportFixtures.Text("quickbooks-transactions.iif"), "quickbooks-transactions.iif")],
        LedgerText.For(data));

    private static (CompanyData Data, LedgerImportPlan Plan, LedgerImportResult Result) ImportQuickBooks(Action<CompanyData>? setUp = null)
    {
        var data = LedgerImportFixtures.Texas();
        setUp?.Invoke(data);
        var plan = LedgerImporter.Plan(data, QuickBooks(data));
        return (data, plan, LedgerImporter.Import(data, plan, rules: UsRules));
    }

    [Fact]
    public void AnIifFile_IsToldApartFromOtherText()
    {
        Assert.True(IifReader.IsIif(LedgerImportFixtures.Text("quickbooks-transactions.iif")));
        Assert.True(IifReader.IsIif(LedgerImportFixtures.Text("reckon.iif")));
        Assert.False(IifReader.IsIif("Date,Description,Amount\n2026-10-01,Coffee,4.50"));
    }

    [Fact]
    public void TheListFile_GivesAccountsByKind_AndFoldsJobsIntoTheirCustomer()
    {
        var file = QuickBooks(LedgerImportFixtures.Texas());

        Assert.Equal(LedgerSource.QuickBooksDesktop, file.Source);
        Assert.Equal(LedgerAccountKind.Bank, file.Account("Checking")!.Kind);
        Assert.Equal(LedgerAccountKind.Tax, file.Account("Sales Tax Payable")!.Kind);
        Assert.Equal(LedgerAccountKind.Income, file.Account("Landscaping Services:Design")!.Kind);
        Assert.Equal(LedgerAccountKind.CostOfSales, file.Account("Cost of Goods Sold")!.Kind);
        Assert.True(file.Account("Utilities:Water")!.IsCategory);
        Assert.False(file.Account("Checking")!.IsCategory);

        Assert.Equal(["Garcia, Maria", "Riverside Dental", "Cash Customer"], file.Customers.Select(c => c.Name));
        var garcia = file.Customers[0];
        Assert.Equal("Austin", garcia.City);
        Assert.Equal("TX", garcia.State);
        Assert.Equal("78704", garcia.PostalCode);
        Assert.Equal("maria.garcia@example.com", garcia.Email);
        Assert.Equal("Riverside Dental", file.Documents.Single(d => d.Number == "1041").Party);
    }

    [Fact]
    public void AListsOnlyExport_BringsInContactsItemsAndCategories_AndReportsBankBalances()
    {
        var data = LedgerImportFixtures.Texas();
        var plan = LedgerImporter.Plan(data, IifReader.Read(LedgerImportFixtures.Text("quickbooks-lists.iif"), "quickbooks-lists.iif", LedgerText.For(data)));
        var result = LedgerImporter.Import(data, plan, rules: UsRules);

        Assert.Equal(3, result.Customers);
        Assert.Equal(4, result.Suppliers);
        Assert.Equal(4, result.Products);
        Assert.Equal(11, result.Categories);
        Assert.Empty(data.Invoices);
        Assert.Contains("$12,500.00", plan.LeftOut.Single(l => l.What == "Checking").Reason);
        Assert.Contains(plan.LeftOut, l => l.What == "Truck");
        Assert.DoesNotContain(plan.LeftOut, l => l.What == "Accounts Receivable");
    }

    [Fact]
    public void Items_ComeInWithTheirPricesAndAccounts_AndGroupsAreReported()
    {
        var file = QuickBooks(LedgerImportFixtures.Texas());

        var mulch = file.Item("Mulch")!;
        Assert.False(mulch.IsService);
        Assert.Equal(45m, mulch.Price);
        Assert.Equal("Cost of Goods Sold", mulch.CostAccount);
        Assert.True(file.Item("Lawn Mowing")!.IsService);
        Assert.Null(file.Item("Spring Package"));
        Assert.Null(file.Item("Austin Sales Tax"));
        Assert.Contains(file.LeftOut, l => l.What == "Spring Package");
    }

    [Fact]
    public void MonthFirstDates_AreReadSo_EvenWithTheHeadersYearFirstExportDate()
    {
        var file = QuickBooks(LedgerImportFixtures.Texas());

        var invoice = file.Documents.Single(d => d.Number == "1041");
        Assert.Equal(new DateTime(2026, 10, 5), invoice.Date);
        Assert.Equal(new DateTime(2026, 11, 4), invoice.DueDate);
    }

    [Theory]
    [InlineData("1,200.50", "1200.50")]
    [InlineData("(64.18)", "-64.18")]
    [InlineData("$97.43", "97.43")]
    [InlineData("", "0")]
    public void Amounts_ReadCommasDollarsAndBrackets(string text, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), IifReader.Amount(text));

    [Fact]
    public void ThePlan_SummarisesTheFile_AndChangesNothing()
    {
        var data = LedgerImportFixtures.Texas();
        var t = LedgerText.For(data);
        var plan = LedgerImporter.Plan(data, QuickBooks(data), t);

        Assert.Empty(data.Invoices);
        Assert.Empty(data.Customers);
        var rows = plan.Rows(t).ToDictionary(r => r.Title);
        Assert.Equal(3, rows["Customers"].Count);
        Assert.Equal(5, rows["Suppliers"].Count);
        Assert.Equal(3, rows["Invoices"].Count);
        Assert.Contains("$1,522.90", rows["Invoices"].Detail);
        Assert.Equal(2, rows["Sales paid on the spot"].Count);
        Assert.Equal(2, rows["Customer payments"].Count);
        Assert.Equal(2, rows["Bills"].Count);
        Assert.Equal(3, rows["Expenses"].Count);
        Assert.Equal(1, rows["Bill payments"].Count);
        Assert.Equal(11, rows["Categories"].Count);
    }

    [Fact]
    public void WhatCannotComeIn_IsReportedInPlainWords()
    {
        var (_, plan, _) = ImportQuickBooks();

        string Reason(string what) => plan.LeftOut.First(l => l.What.Contains(what)).Reason;
        Assert.Contains("Record it as a return or refund", Reason("Credit memo 1043"));
        Assert.Contains("quotes", Reason("Estimate EST-9"));
        Assert.Contains("between your own accounts", Reason("Transfer"));
        Assert.Contains("Tax payments", Reason("Tax payment 5014"));
        Assert.Contains("balance sheet", Reason("Journal entry JE-15"));
        Assert.Contains("Payroll", Reason("Employees"));
        Assert.Contains(plan.LeftOut, l => l.What.Contains("Bank deposits of customer payments"));
    }

    [Fact]
    public void Invoices_ComeInWithTheirTax_AndPaymentsPayTheOldestFirst()
    {
        var (data, _, result) = ImportQuickBooks();

        Assert.Equal(3, result.Invoices);
        var courtyard = data.Invoices.Single(i => i.Id == "1041");
        Assert.Equal(data.Customers.Single(c => c.Name == "Riverside Dental").Id, courtyard.CustomerId);
        Assert.Equal(1090m, courtyard.Subtotal);
        Assert.Equal(42.90m, courtyard.TaxAmount);
        Assert.Equal(1132.90m, courtyard.Total);
        Assert.All(courtyard.LineItems, l => Assert.Equal("custom:us-tx-8.25", l.TaxCodeId));
        Assert.Equal(532.90m, courtyard.Balance);

        var mowing = data.Invoices.Single(i => i.Id == "1042");
        Assert.Equal(0m, mowing.Balance);
        var check = data.Payments.Single(p => p.InvoiceId == "1042");
        Assert.Equal(PaymentMethod.Check, check.PaymentMethod);
        Assert.Equal("2231", check.ReferenceNumber);

        var markedPaid = data.Invoices.Single(i => i.Id == "1044");
        Assert.Equal(0m, markedPaid.Balance);
        Assert.Contains("QuickBooks Desktop", data.Payments.Single(p => p.InvoiceId == "1044").Notes);
        Assert.All(data.Revenues.Where(r => r.InvoiceId != null), r => Assert.Equal(LedgerImporter.IifSource, r.ImportSource));
    }

    [Fact]
    public void SalesReceiptsAndInterest_BecomeSalesInTheirCategories()
    {
        var (data, _, _) = ImportQuickBooks();

        var receipt = data.Revenues.Single(r => r.ReferenceNumber == "2007");
        Assert.Equal(97.43m, receipt.Total);
        Assert.Equal(7.43m, receipt.TaxAmount);
        Assert.Equal(PaymentMethod.CreditCard, receipt.PaymentMethod);

        var interest = data.Revenues.Single(r => r.Total == 4.12m);
        var product = data.Products.Single(p => p.Id == interest.LineItems[0].ProductId);
        Assert.Equal("Interest Income", data.Categories.Single(c => c.Id == product.CategoryId).Name);
    }

    [Fact]
    public void BillsChecksAndCardCharges_BecomeExpenses_AndABillPaymentPaysItsBill()
    {
        var (data, _, result) = ImportQuickBooks();

        Assert.Equal(2, result.Bills);
        Assert.Equal(3, result.Expenses);
        var nursery = data.Expenses.Single(e => e.ReferenceNumber == "INV-88412");
        Assert.Equal(940m, nursery.Total);
        Assert.Equal(new DateTime(2026, 10, 17), nursery.PaidDate);
        // Stock bought into the inventory account is filed under the item's cost account.
        Assert.All(nursery.LineItems, l => Assert.Equal("Cost of Goods Sold", data.Products.Single(p => p.Id == l.ProductId).Name));

        var water = data.Expenses.Single(e => e.ReferenceNumber == "UB-20261120");
        Assert.Equal(new DateTime(2026, 12, 10), water.DueDate);
        Assert.Null(water.PaidDate);
        var waterCategory = data.Categories.Single(c => c.Id == data.Products.Single(p => p.Id == water.LineItems[0].ProductId).CategoryId);
        Assert.Equal("Water", waterCategory.Name);
        Assert.Equal("Utilities", data.Categories.Single(c => c.Id == waterCategory.ParentId).Name);

        var rent = data.Expenses.Single(e => e.ReferenceNumber == "5013");
        Assert.Null(rent.DueDate);
        Assert.Equal("Austin Yard Space", data.Suppliers.Single(s => s.Id == rent.SupplierId).Name);
        Assert.Contains(data.Expenses, e => e.ReferenceNumber == "JE-14" && e.Total == 300m);
    }

    [Fact]
    public void ACustomerAlreadyInArgoBooks_IsMatchedByEmail()
    {
        var (data, plan, _) = ImportQuickBooks(d => d.Customers.Add(new Customer { Id = "CUS-900", Name = "Maria Garcia", Email = "maria.garcia@example.com" }));

        Assert.Equal(1, plan.MatchedCustomers);
        Assert.Equal("CUS-900", data.Invoices.Single(i => i.Id == "1042").CustomerId);
        Assert.Single(data.Customers, c => c.Email == "maria.garcia@example.com");
    }

    [Fact]
    public void ImportingTheSameFilesAgain_BringsInNothingTwice()
    {
        var (data, _, _) = ImportQuickBooks();
        int invoices = data.Invoices.Count, revenues = data.Revenues.Count, expenses = data.Expenses.Count, payments = data.Payments.Count;

        var again = LedgerImporter.Plan(data, QuickBooks(data));
        Assert.True(again.IsEmpty);
        LedgerImporter.Import(data, again, rules: UsRules);

        Assert.Equal(invoices, data.Invoices.Count);
        Assert.Equal(revenues, data.Revenues.Count);
        Assert.Equal(expenses, data.Expenses.Count);
        Assert.Equal(payments, data.Payments.Count);
        Assert.Contains(again.LeftOut, l => l.What.Contains("1041") && l.Reason.Contains("already in Argo Books"));
    }

    [Fact]
    public void AFileSavedWithDayFirstDates_IsReadDayFirst()
    {
        // Excel in Australia saves the dates of an opened IIF file day first, as Reckon's KBA 1328 describes.
        const string text = "!TRNS\tTRNSTYPE\tDATE\tACCNT\tNAME\tAMOUNT\tDOCNUM\n!SPL\tTRNSTYPE\tDATE\tACCNT\tNAME\tAMOUNT\tDOCNUM\n!ENDTRNS\n"
                            + "TRNS\tINVOICE\t14/09/2026\tAccounts Receivable\tBondi Beach Cafe\t110.00\tINV-1\n"
                            + "SPL\tINVOICE\t14/09/2026\tSales\t\t-110.00\t\nENDTRNS\n"
                            + "TRNS\tINVOICE\t03/10/2026\tAccounts Receivable\tBondi Beach Cafe\t50.00\tINV-2\n"
                            + "SPL\tINVOICE\t03/10/2026\tSales\t\t-50.00\t\nENDTRNS\n";

        var file = IifReader.Read(text, "sales.iif");

        Assert.Equal(new DateTime(2026, 9, 14), file.Documents.Single(d => d.Number == "INV-1").Date);
        Assert.Equal(new DateTime(2026, 10, 3), file.Documents.Single(d => d.Number == "INV-2").Date);
    }

    [Fact]
    public void AReckonFile_ReadsItsAustralianTaxCodes()
    {
        var data = LedgerImportFixtures.Sydney();
        var file = IifReader.Read(LedgerImportFixtures.Text("reckon.iif"), "reckon.iif", LedgerText.For(data));
        var plan = LedgerImporter.Plan(data, file);
        LedgerImporter.Import(data, plan, rules: AuRules);

        Assert.Equal(LedgerSource.Reckon, file.Source);
        Assert.Equal("Reckon Accounts", plan.ProgramName);
        var invoice = data.Invoices.Single();
        Assert.Equal(new DateTime(2026, 9, 14), invoice.IssueDate);
        Assert.Equal(["AU:gst-free", "AU:gst"], invoice.LineItems.Select(l => l.TaxCodeId));
        Assert.Equal(15m, invoice.TaxAmount);
        Assert.Equal(585m, invoice.Total);

        var bill = data.Expenses.Single();
        Assert.Equal("AU:gst", bill.TaxCodeId);
        Assert.Equal(20m, bill.TaxAmount);
        Assert.Equal(220m, bill.Total);
        Assert.Equal("51 824 753 556", data.Suppliers.Single().TaxNumber);
    }
}
