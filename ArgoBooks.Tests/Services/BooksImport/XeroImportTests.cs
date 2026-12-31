using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services.BooksImport;
using Xunit;
using static ArgoBooks.Tests.Services.BooksImport.BooksImportTestKit;

namespace ArgoBooks.Tests.Services.BooksImport;

/// <summary>Moving a business's books from Xero, using the CSV exports and the Trial Balance report Xero produces.</summary>
public class XeroImportTests
{
    private static readonly string[] AllFiles = Fixtures("Xero", "ChartOfAccounts.csv", "Contacts.csv", "Items.csv", "SalesInvoices.csv", "Bills.csv");

    [Theory]
    [InlineData("ChartOfAccounts.csv", BooksFileKind.Accounts)]
    [InlineData("Contacts.csv", BooksFileKind.Contacts)]
    [InlineData("Items.csv", BooksFileKind.Items)]
    [InlineData("SalesInvoices.csv", BooksFileKind.SalesInvoices)]
    [InlineData("Bills.csv", BooksFileKind.Bills)]
    [InlineData("TrialBalance.xlsx", BooksFileKind.TrialBalance)]
    public void EachExport_IsRecognisedByItsHeadings(string file, BooksFileKind kind)
    {
        Assert.Equal(kind, XeroExportReader.Recognize(Fixture("Xero", file)));
    }

    [Fact]
    public void AMyobFile_IsNotTakenForAXeroExport()
    {
        Assert.Equal(BooksFileKind.Unknown, XeroExportReader.Recognize(Fixture("Myob", "ITEMSALE.TXT")));
    }

    [Fact]
    public void Invoices_AreGroupedFromTheirLines_WithTheirStateAndDiscount()
    {
        var export = XeroExportReader.Read(AllFiles);
        var sales = export.Documents.Where(d => d.IsSale).ToDictionary(d => d.Number);

        var first = sales["INV-0001"];
        Assert.Equal(BooksDocumentState.Open, first.State);
        Assert.Equal(2, first.Lines.Count);
        Assert.Equal(new DateTime(2026, 10, 5), first.Date);
        Assert.Equal(new DateTime(2026, 10, 19), first.DueDate);
        Assert.Equal(36m, first.Lines[1].Discount);
        Assert.Equal(324m, first.Lines[1].Amount);
        Assert.Equal(736.40m, first.AmountPaid);
        Assert.False(first.PricesIncludeTax);

        Assert.Equal(BooksDocumentState.CreditNote, sales["CN-0001"].State);
        Assert.Equal(BooksDocumentState.Void, sales["INV-0005"].State);
        Assert.Equal(BooksDocumentState.Draft, sales["INV-0004"].State);
        Assert.Equal(100m, sales["INV-0002"].AmountPaid);
        Assert.True(sales["INV-0006"].PricesIncludeTax);
    }

    [Fact]
    public void BillsWithThousandsCommas_AreRead()
    {
        var export = XeroExportReader.Read(AllFiles);
        var rent = export.Documents.Single(d => !d.IsSale && d.Number == "RENT-DEC");

        Assert.Equal(2640m, rent.Total);
        Assert.Equal(1000m, rent.AmountPaid);
        Assert.Equal(2400m, rent.Lines.Single().Amount);
        Assert.Equal(BooksDocumentState.Draft, export.Documents.Single(d => d.Number == "BR-1100").State);
    }

    [Fact]
    public void Contacts_TakeTheirSideFromTheTransactionsThatNameThem()
    {
        var export = XeroExportReader.Read(AllFiles);
        var contacts = export.Contacts.ToDictionary(c => c.Name);

        Assert.True(contacts["Bondi Beach Cafe"].IsCustomer);
        Assert.False(contacts["Bondi Beach Cafe"].IsSupplier);
        Assert.True(contacts["Coastal Realty"].IsSupplier);
        Assert.False(contacts["Coastal Realty"].IsCustomer);
        Assert.Equal("Bondi Beach", contacts["Bondi Beach Cafe"].City);
        Assert.Equal("Priya Shah", contacts["Beanstalk Roasters"].ContactPerson);
    }

    [Fact]
    public void TheTrialBalance_GivesTheBankBalance_FromTheDayAfterTheReport()
    {
        var export = XeroExportReader.Read([.. AllFiles, Fixture("Xero", "TrialBalance.xlsx")]);

        var opening = Assert.IsType<BooksOpeningBalance>(export.OpeningBalance);
        Assert.Equal(18450.25m, opening.Amount);
        Assert.Equal(new DateTime(2027, 1, 1), opening.Date);
        Assert.Equal(5, export.Notes.Single(n => n.Kind == BooksNoteKind.OtherBalances).Count);
    }

    [Fact]
    public void ATrialBalanceWithoutTheChart_SaysTheChartIsNeeded()
    {
        var export = XeroExportReader.Read([Fixture("Xero", "TrialBalance.xlsx")]);

        Assert.Null(export.OpeningBalance);
        Assert.Contains(export.Notes, n => n.Kind == BooksNoteKind.BalancesNeedChart);
    }

    [Fact]
    public void TheSummary_CountsWhatComesIn_AndMatchesPeopleByName()
    {
        var data = Australia();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Manly Surf Club" });
        var export = XeroExportReader.Read(AllFiles);

        var summary = BooksImporter.Summarize(data, export);

        Assert.Equal(2, summary.NewCustomers);
        Assert.Equal(1, summary.MatchedCustomers);
        Assert.Equal(3, summary.NewSuppliers);
        Assert.Equal(5, summary.Invoices);
        Assert.Equal(3, summary.Bills);
        Assert.Equal(6, summary.NewCategories);
        Assert.Equal("AUD", summary.Currency);
        Assert.Contains(summary.TaxMatches, m => m.SourceCode == "GST on Income" && m.CodeId == "AU:gst");
        Assert.Contains(summary.TaxMatches, m => m.SourceCode == "GST Free Income" && m.CodeId == "AU:gst-free");
        Assert.Contains(summary.Notes, n => n.Kind == BooksNoteKind.CreditNotes && n.Count == 1);
        Assert.Contains(summary.Notes, n => n.Kind == BooksNoteKind.DraftBills && n.Count == 1);
        Assert.Contains(summary.Notes, n => n.Kind == BooksNoteKind.PartlyPaidBills && n.Count == 1);
        Assert.Contains(summary.Notes, n => n.Kind == BooksNoteKind.PayrollHistory);
        Assert.Contains(summary.Notes, n => n.Kind == BooksNoteKind.XeroBankTransactions);
        Assert.Empty(data.Invoices);
    }

    [Fact]
    public void AnAustralianImport_BringsInInvoicesAndBills_WithTheirGstCodes()
    {
        var data = Australia();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Manly Surf Club" });

        Import(data, XeroExportReader.Read(AllFiles));

        Assert.Equal(3, data.Customers.Count);
        Assert.Single(data.Customers, c => c.Name == "Manly Surf Club");
        var bondi = data.Customers.Single(c => c.Name == "Bondi Beach Cafe");
        Assert.Equal("accounts@bondibeachcafe.com.au", bondi.Email);
        Assert.Equal("NSW", bondi.Address.State);

        var first = data.Invoices.Single(i => i.InvoiceNumber == "INV-0001");
        Assert.Equal(bondi.Id, first.CustomerId);
        Assert.Equal(704m, first.Subtotal);
        Assert.Equal(32.40m, first.TaxAmount);
        Assert.Equal(736.40m, first.Total);
        Assert.Equal(InvoiceStatus.Paid, first.Status);
        Assert.Equal(["AU:gst-free", "AU:gst"], first.LineItems.Select(l => l.TaxCodeId));
        Assert.Contains(data.Revenues, r => r.InvoiceId == first.Id);

        var partial = data.Invoices.Single(i => i.InvoiceNumber == "INV-0002");
        Assert.Equal("CUS-001", partial.CustomerId);
        Assert.Equal(InvoiceStatus.Partial, partial.Status);
        Assert.Equal(274m, partial.Balance);

        var inclusive = data.Invoices.Single(i => i.InvoiceNumber == "INV-0006");
        Assert.Equal(94m, inclusive.Subtotal);
        Assert.Equal(95.80m, inclusive.Total);
        Assert.Equal(InvoiceStatus.Draft, data.Invoices.Single(i => i.InvoiceNumber == "INV-0004").Status);
        Assert.DoesNotContain(data.Invoices, i => i.InvoiceNumber is "CN-0001" or "INV-0005");

        var office = data.Expenses.Single(e => e.ReferenceNumber == "POS-889");
        Assert.Equal(115.50m, office.Total);
        Assert.Equal(new DateTime(2026, 11, 22), office.DueDate);
        Assert.Null(office.PaidDate);
        Assert.Equal("AU:gst", office.TaxCodeId);
        var beans = data.Expenses.Single(e => e.ReferenceNumber == "October beans");
        Assert.Null(beans.DueDate);
        Assert.Equal(660m, beans.Total);
        Assert.Equal(3, data.Expenses.Count);

        var cup = data.Products.Single(p => p.Sku == "CUP-KEEP");
        Assert.Equal(18m, cup.UnitPrice);
        Assert.Equal("Sales", data.Categories.Single(c => c.Id == cup.CategoryId).Name);
        Assert.Contains(data.Categories, c => c.Name == "Advertising" && c.Type == CategoryType.Expense);
    }

    [Fact]
    public void ImportingTheSameFilesAgain_AddsNothing()
    {
        var data = Australia();
        Import(data, XeroExportReader.Read(AllFiles));
        var counts = (data.Customers.Count, data.Suppliers.Count, data.Products.Count, data.Invoices.Count, data.Expenses.Count, data.Revenues.Count);

        Import(data, XeroExportReader.Read(AllFiles));

        Assert.Equal(counts, (data.Customers.Count, data.Suppliers.Count, data.Products.Count, data.Invoices.Count, data.Expenses.Count, data.Revenues.Count));
    }

    [Fact]
    public void TheOpeningBalance_IsSetOnlyWhenTheCompanyHasNone()
    {
        var data = Australia();
        var outcome = Import(data, XeroExportReader.Read([.. AllFiles, Fixture("Xero", "TrialBalance.xlsx")]));

        Assert.True(outcome.OpeningBalanceSet);
        Assert.Equal(18450.25m, data.Settings.OpeningBalance!.Amount);
        Assert.Equal("AUD", data.Settings.OpeningBalance.Currency);

        var kept = Australia();
        kept.Settings.OpeningBalance = new Core.Models.OpeningBalance { Amount = 50m, Currency = "AUD", Date = new DateTime(2026, 7, 1) };
        Assert.False(Import(kept, XeroExportReader.Read([.. AllFiles, Fixture("Xero", "TrialBalance.xlsx")])).OpeningBalanceSet);
        Assert.Equal(50m, kept.Settings.OpeningBalance.Amount);
    }

    [Fact]
    public void ANewZealandImport_MatchesGstAndZeroRated()
    {
        var data = Company("New Zealand", "NZ", "nz-ird", "NZD");

        Import(data, XeroExportReader.Read([Fixture("Xero", "NZ", "SalesInvoices.csv")]));

        Assert.Equal("NZ:gst", data.Invoices.Single(i => i.InvoiceNumber == "INV-0101").LineItems.Single().TaxCodeId);
        Assert.Equal("NZ:zero", data.Invoices.Single(i => i.InvoiceNumber == "INV-0102").LineItems.Single().TaxCodeId);
        Assert.Equal(230m, data.Invoices.Single(i => i.InvoiceNumber == "INV-0101").Total);
    }

    [Fact]
    public void AUkImport_MatchesEachVatRate()
    {
        var data = Company("United Kingdom", "GB", "gb-hmrc", "GBP");

        Import(data, XeroExportReader.Read([Fixture("Xero", "UK", "SalesInvoices.csv")]));

        Assert.Equal(["GB:standard", "GB:reduced", "GB:zero"], data.Invoices.Single(i => i.InvoiceNumber == "INV-0201").LineItems.Select(l => l.TaxCodeId));
        Assert.Equal("GB:construction-reverse-charge-sale", data.Invoices.Single(i => i.InvoiceNumber == "INV-0202").LineItems.Single().TaxCodeId);
        Assert.Equal(150.50m, data.Invoices.Single(i => i.InvoiceNumber == "INV-0201").Total);
    }
}
