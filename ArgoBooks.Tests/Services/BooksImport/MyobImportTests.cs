using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services.BooksImport;
using Xunit;
using static ArgoBooks.Tests.Services.BooksImport.BooksImportTestKit;

namespace ArgoBooks.Tests.Services.BooksImport;

/// <summary>Moving a business's books from MYOB AccountRight, using the text files its File > Export Data writes.</summary>
public class MyobImportTests
{
    private static readonly string[] AllFiles = Fixtures("Myob", "ACCOUNTS.TXT", "TAXCODES.TXT", "CUSTOMERS.TXT", "SUPPLIERS.TXT", "EMPLOYEE.TXT",
        "ITEMS.TXT", "ITEMSALE.TXT", "SERVSALE.TXT", "SERVPUR.TXT", "SPENDMNY.TXT", "RECMNY.TXT", "JOURNAL.TXT");

    [Theory]
    [InlineData("ACCOUNTS.TXT", BooksFileKind.Accounts)]
    [InlineData("TAXCODES.TXT", BooksFileKind.TaxCodes)]
    [InlineData("CUSTOMERS.TXT", BooksFileKind.Customers)]
    [InlineData("SUPPLIERS.TXT", BooksFileKind.Suppliers)]
    [InlineData("EMPLOYEE.TXT", BooksFileKind.Employees)]
    [InlineData("ITEMS.TXT", BooksFileKind.Items)]
    [InlineData("ITEMSALE.TXT", BooksFileKind.SalesInvoices)]
    [InlineData("SERVSALE.TXT", BooksFileKind.SalesInvoices)]
    [InlineData("SERVPUR.TXT", BooksFileKind.Bills)]
    [InlineData("SPENDMNY.TXT", BooksFileKind.SpendMoney)]
    [InlineData("RECMNY.TXT", BooksFileKind.ReceiveMoney)]
    [InlineData("JOURNAL.TXT", BooksFileKind.Journals)]
    public void EachExport_IsRecognisedByItsHeadings(string file, BooksFileKind kind)
    {
        Assert.Equal(kind, MyobExportReader.Recognize(Fixture("Myob", file)));
    }

    [Fact]
    public void AXeroFile_IsNotTakenForAMyobExport()
    {
        Assert.Equal(BooksFileKind.Unknown, MyobExportReader.Recognize(Fixture("Xero", "SalesInvoices.csv")));
    }

    [Fact]
    public void TheAccountsList_LeavesOutHeaders_AndGivesTheBankBalance()
    {
        var export = MyobExportReader.Read(AllFiles);

        Assert.Equal(22, export.Accounts.Count);
        Assert.Equal(BooksAccountClass.Bank, export.Account("1-1110")!.Class);
        Assert.Equal(BooksAccountClass.Liability, export.Account("2-2000")!.Class);
        Assert.True(export.Account("6-9000")!.Inactive);
        var opening = Assert.IsType<BooksOpeningBalance>(export.OpeningBalance);
        Assert.Equal(12595.67m, opening.Amount);
        Assert.Equal(2, opening.Accounts);
    }

    [Fact]
    public void Sales_AreSplitAtBlankLines_WithFreightTermsAndInclusiveAmounts()
    {
        var export = MyobExportReader.Read(AllFiles);
        var sales = export.Documents.Where(d => d.IsSale).ToDictionary(d => d.Number);

        var school = sales["00000101"];
        Assert.Equal(2, school.Lines.Count);
        Assert.Equal(20m, school.Freight);
        Assert.Equal(85m, school.Tax);
        Assert.Equal(935m, school.Total);
        Assert.Equal(new DateTime(2026, 12, 3), school.DueDate);

        Assert.Equal("Mary Thompson", sales["00000102"].ContactName);
        Assert.Equal(new DateTime(2027, 1, 15), sales["00000102"].DueDate);
        Assert.Equal(BooksDocumentState.QuoteOrOrder, sales["00000103"].State);

        var council = sales["00000104"];
        Assert.Equal([1000m, 50m], council.Lines.Select(l => l.Amount));
        Assert.Equal(1155m, council.Total);
        Assert.Equal(new DateTime(2027, 1, 20), council.DueDate);
        Assert.Equal("42000", council.Lines[0].AccountCode);
    }

    [Fact]
    public void AnInclusiveSellingPrice_IsStoredBeforeTax()
    {
        var export = MyobExportReader.Read(AllFiles);

        Assert.Equal(11m, export.Items.Single(i => i.Code == "GUM-150").SalePrice);
        Assert.True(export.Items.Single(i => i.Code == "GUM-150").Stocked);
        Assert.Equal(65m, export.Items.Single(i => i.Code == "LAND-HR").SalePrice);
    }

    [Fact]
    public void Journals_ThatMoveMoneyComeInAsSpending_AndOthersAreNoted()
    {
        var export = MyobExportReader.Read(AllFiles);

        var interest = export.Money.Single(m => m.Memo == "Overdraft interest charged");
        Assert.False(interest.MoneyIn);
        Assert.Equal(8m, interest.Lines.Single().Amount);
        Assert.Equal(1, export.Notes.Single(n => n.Kind == BooksNoteKind.Journals).Count);
        Assert.Contains(export.Notes, n => n.Kind == BooksNoteKind.Employees);
        Assert.Equal(2, export.Notes.Single(n => n.Kind == BooksNoteKind.QuotesAndOrders).Count);
    }

    [Fact]
    public void TheSummary_NotesMoneyThatHasNoPlaceInArgo()
    {
        var export = MyobExportReader.Read(AllFiles);

        var summary = BooksImporter.Summarize(Australia(), export);

        Assert.Equal(4, summary.NewCustomers);
        Assert.Equal(4, summary.NewSuppliers);
        Assert.Equal(3, summary.Invoices);
        Assert.Equal(3, summary.Bills);
        Assert.Equal(1, summary.UnpaidBills);
        Assert.Equal(3, summary.MoneyOut);
        Assert.Equal(2, summary.MoneyIn);
        Assert.Equal(2, summary.OwnerEntries);
        Assert.Equal(1, summary.Notes.Single(n => n.Kind == BooksNoteKind.OtherAccountMovements).Count);
        Assert.Contains(summary.TaxMatches, m => m.SourceCode == "GS1" && m.CodeId == "AU:gst");
        Assert.Contains(summary.TaxMatches, m => m.SourceCode == "ITS" && m.CodeId == "AU:input-taxed");
        Assert.DoesNotContain(summary.Notes, n => n.Kind == BooksNoteKind.XeroBankTransactions);
    }

    [Fact]
    public void AnAustralianImport_BringsInCardsSalesPurchasesAndBankMoney()
    {
        var data = Australia();

        var outcome = Import(data, MyobExportReader.Read(AllFiles));

        Assert.Equal(EntityStatus.Inactive, data.Customers.Single(c => c.Name == "Old Customer Pty Ltd").Status);
        var school = data.Customers.Single(c => c.Name == "Greenacre Primary School");
        Assert.Equal("72 321 456 987", school.TaxNumber);
        Assert.Equal("Greenacre", school.Address.City);
        Assert.Equal("Daniel Ortiz", data.Suppliers.Single(s => s.Name == "Native Nursery Wholesale").ContactPerson);
        Assert.Empty(data.Employees);

        var schoolInvoice = data.Invoices.Single(i => i.InvoiceNumber == "00000101");
        Assert.Equal(830m, schoolInvoice.Subtotal);
        Assert.Equal(20m, schoolInvoice.ShippingAmount);
        Assert.Equal(935m, schoolInvoice.Total);
        Assert.Equal(InvoiceStatus.Paid, schoolInvoice.Status);
        Assert.All(schoolInvoice.LineItems, l => Assert.Equal("AU:gst", l.TaxCodeId));
        Assert.Equal(3, data.Invoices.Count);

        var sign = data.Expenses.Single(e => e.ReferenceNumber == "SSC-118");
        Assert.Equal(300m, sign.Amount);
        Assert.Equal(330m, sign.Total);
        Assert.Equal(new DateTime(2026, 11, 19), sign.DueDate);
        var power = data.Expenses.Single(e => e.ReferenceNumber == "1001");
        Assert.Equal(264m, power.Total);
        Assert.Equal("AU:gst", power.TaxCodeId);
        Assert.Equal(data.Suppliers.Single(s => s.Name == "AGL Energy").Id, power.SupplierId);
        Assert.Equal(6, data.Expenses.Count);

        var market = data.Revenues.Single(r => r.ReferenceNumber == "CR000001");
        Assert.Equal(600m, market.Amount);
        Assert.Equal(660m, market.Total);
        Assert.Equal(RevenuePaymentStatus.Paid, market.PaymentStatus);

        Assert.Contains(data.OwnerMoney, o => o.Direction == OwnerMoneyDirection.Out && o.Amount == 500m);
        Assert.Contains(data.OwnerMoney, o => o.Direction == OwnerMoneyDirection.In && o.Amount == 2000m);
        Assert.Equal(12595.67m, data.Settings.OpeningBalance!.Amount);
        Assert.True(outcome.OpeningBalanceSet);
        Assert.Contains(data.Categories, c => c.Name == "Sales - Plants" && c.Type == CategoryType.Revenue);
        Assert.DoesNotContain(data.Categories, c => c.Name == "Old Telephone Account");
    }

    [Fact]
    public void ImportingTheSameFilesAgain_AddsNothing()
    {
        var data = Australia();
        Import(data, MyobExportReader.Read(AllFiles));
        var counts = (data.Customers.Count, data.Suppliers.Count, data.Invoices.Count, data.Expenses.Count, data.Revenues.Count, data.OwnerMoney.Count);

        Import(data, MyobExportReader.Read(AllFiles));

        Assert.Equal(counts, (data.Customers.Count, data.Suppliers.Count, data.Invoices.Count, data.Expenses.Count, data.Revenues.Count, data.OwnerMoney.Count));
    }

    [Fact]
    public void UndoingTheImport_TakesItsOpeningBalanceAway()
    {
        var data = Australia();
        var before = App.CreateCompanyDataSnapshot(data);

        Import(data, MyobExportReader.Read(AllFiles));
        App.RestoreCompanyDataFromSnapshot(data, before);

        Assert.Null(data.Settings.OpeningBalance);
        Assert.Empty(data.Invoices);
    }

    [Fact]
    public void ANewZealandImport_MatchesEachGstCode()
    {
        var data = Company("New Zealand", "NZ", "nz-ird", "NZD");

        Import(data, MyobExportReader.Read([Fixture("Myob", "NZ", "SERVSALE.TXT")]));

        var invoice = data.Invoices.Single();
        Assert.Equal(["NZ:gst", "NZ:zero", "NZ:exempt"], invoice.LineItems.Select(l => l.TaxCodeId));
        Assert.Equal(315m, invoice.Total);
    }
}
