using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.LedgerImport;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.LedgerImport;

/// <summary>Imports the sample TallyPrime masters and Day Book into a Pune company registered for GST.</summary>
public class TallyImportTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("IN");

    private static LedgerFile Tally(CompanyData data) => TallyXmlReader.Read(
        [(LedgerImportFixtures.Text("tally-masters.xml"), "tally-masters.xml"), (LedgerImportFixtures.Text("tally-daybook.xml"), "tally-daybook.xml")],
        LedgerText.For(data));

    private static (CompanyData Data, LedgerImportPlan Plan, LedgerImportResult Result) ImportTally()
    {
        var data = IndiaSampleBooks.Books();
        var plan = LedgerImporter.Plan(data, Tally(data));
        return (data, plan, LedgerImporter.Import(data, plan, rules: Rules));
    }

    [Fact]
    public void ATallyExport_IsToldApartFromOtherXml()
    {
        Assert.True(TallyXmlReader.IsTally(LedgerImportFixtures.Text("tally-daybook.xml")));
        Assert.False(TallyXmlReader.IsTally("<?xml version=\"1.0\"?><Invoice><ID>1</ID></Invoice>"));
    }

    [Fact]
    public void AUtf16Export_WithNoByteOrderMark_IsRead()
    {
        var text = LedgerImportFixtures.Text("tally-daybook.xml");
        var bytes = Encoding.Unicode.GetBytes(text);

        Assert.Equal(text, TallyXmlReader.Decode(bytes));
        Assert.Equal(Tally(IndiaSampleBooks.Books()).Documents.Count,
            TallyXmlReader.Read([(LedgerImportFixtures.Text("tally-masters.xml"), "m.xml"), (TallyXmlReader.Decode(bytes), "d.xml")]).Documents.Count);
    }

    [Fact]
    public void Ledgers_TakeTheirKindFromTheirGroup()
    {
        var file = Tally(IndiaSampleBooks.Books());

        Assert.Equal(LedgerSource.Tally, file.Source);
        Assert.Equal(LedgerAccountKind.Receivable, file.Account("Patil Hardware Stores")!.Kind);
        Assert.Equal(LedgerAccountKind.Payable, file.Account("Finolex Distributors")!.Kind);
        Assert.Equal(LedgerAccountKind.Income, file.Account("Sales GST 18%")!.Kind);
        Assert.Equal(LedgerAccountKind.Expense, file.Account("Shop Rent")!.Kind);
        Assert.Equal(LedgerAccountKind.Bank, file.Account("HDFC Bank Current A/c")!.Kind);
        Assert.Equal(LedgerAccountKind.RoundOff, file.Account("Round Off")!.Kind);
        Assert.Equal(LedgerTaxHead.Cgst, file.Account("Output CGST")!.TaxHead);
        Assert.Equal(LedgerTaxHead.Igst, file.Account("Input IGST")!.TaxHead);
    }

    [Fact]
    public void Parties_KeepTheirGstDetails_InBothTallyPrimeAndErp9Layouts()
    {
        var file = Tally(IndiaSampleBooks.Books());

        var patil = file.Customers.Single(c => c.Name == "Patil Hardware Stores");
        Assert.Equal("27AAJFP5521C1ZG", patil.TaxNumber);
        Assert.Equal("Maharashtra", patil.State);
        Assert.Equal("411030", patil.PostalCode);
        Assert.Equal("AAJFP5521C", patil.Pan);
        Assert.Equal("SGE/105", patil.OpeningBills.Single().Name);
        Assert.Equal(45000m, patil.OpeningBills.Single().Amount);

        var kaveri = file.Customers.Single(c => c.Name == "Kaveri Electricals");
        Assert.Equal("29AABCK7712M1Z5", kaveri.TaxNumber);
        Assert.Equal("Karnataka", kaveri.State);
        Assert.Equal("Net 45", file.Suppliers.Single(s => s.Name == "Finolex Distributors").PaymentTerms);
    }

    [Fact]
    public void StockItems_KeepTheirHsnRateAndUnit()
    {
        var file = Tally(IndiaSampleBooks.Books());

        var wire = file.Item("Finolex 1.5 sq mm FR Wire 90m")!;
        Assert.Equal("85444999", wire.Hsn);
        Assert.Equal(18m, wire.GstRate);
        Assert.Equal(2350m, wire.Price);
        Assert.Equal("NOS", wire.GstUnit);
        Assert.Equal("85362010", file.Item("Havells 32A MCB Double Pole")!.Hsn);
        Assert.Equal("MTR", file.Item("Conduit Pipe 25mm")!.GstUnit);
        Assert.True(file.Item("Electrical Installation Service")!.IsService);
    }

    [Fact]
    public void ThePlan_SummarisesTheDayBook_AndReportsWhatStaysOut()
    {
        var data = IndiaSampleBooks.Books();
        var invoices = data.Invoices.Count;
        var t = LedgerText.For(data);
        var plan = LedgerImporter.Plan(data, Tally(data), t);

        Assert.Equal(invoices, data.Invoices.Count);
        var rows = plan.Rows(t).ToDictionary(r => r.Title);
        Assert.Equal(3, rows["Invoices"].Count);
        Assert.Equal(1, rows["Credit notes"].Count);
        Assert.Equal(2, rows["Opening balances"].Count);
        Assert.Equal(1, rows["Supplier credits"].Count);

        string Reason(string what) => plan.LeftOut.First(l => l.What.Contains(what)).Reason;
        Assert.Contains("cancelled", Reason("SGE/2627/004"));
        Assert.Contains("bank and cash", Reason("CTR/001"));
        Assert.Contains("billed", Reason("SO/001"));
        Assert.Contains("Tax payments", Reason("PMT/003"));
        Assert.Contains("balance sheet", Reason("HDFC Bank Current A/c"));
        Assert.Contains("balance sheet", Reason("Ganesh Kulkarni Capital"));
    }

    [Fact]
    public void AnInvoiceInTheSameState_SplitsItsTaxIntoCgstAndSgst()
    {
        var (data, _, _) = ImportTally();

        var invoice = data.Invoices.Single(i => i.Id == "SGE/2627/001");
        Assert.Equal(36300m, invoice.Subtotal);
        Assert.Equal(42834m, invoice.Total);
        Assert.Equal("27", invoice.India!.PlaceOfSupply);
        Assert.Equal(DocumentKind.TaxInvoice, invoice.India.Kind);
        Assert.All(invoice.LineItems, l => Assert.Equal("IN:cgst-sgst-18", l.TaxCodeId));
        Assert.Equal([3267m, 3267m], invoice.TaxParts.Select(p => p.Amount));
        Assert.Equal("85444999", invoice.LineItems[0].HsnCode);
    }

    [Fact]
    public void AnInvoiceToAnotherState_ChargesIgst_AndKeepsTheRoundOff()
    {
        var (data, _, _) = ImportTally();

        var invoice = data.Invoices.Single(i => i.Id == "SGE/2627/002");
        Assert.Equal("29", invoice.India!.PlaceOfSupply);
        Assert.All(invoice.LineItems, l => Assert.Equal("IN:igst-18", l.TaxCodeId));
        Assert.Equal(3646.80m, invoice.TaxParts.Single().Amount);
        Assert.Equal(0.20m, invoice.India.RoundOff);
        Assert.Equal(23907m, invoice.Total);
        Assert.Equal("m", invoice.LineItems[1].Unit);
    }

    [Fact]
    public void ACreditNote_IsIssuedAgainstTheInvoiceItCorrects_UnderTallysNumber()
    {
        var (data, _, result) = ImportTally();

        Assert.Equal(1, result.Notes);
        var note = data.CorrectionNotes!.Single();
        Assert.Equal("CN/001", note.Number);
        Assert.Equal(DocumentKind.CreditNote, note.Kind);
        Assert.Equal(CorrectionNoteStatus.Issued, note.Status);
        Assert.Equal("SGE/2627/002", note.InvoiceId);
        Assert.Equal(1711m, note.Total);
        Assert.Equal(23907m - 1711m, data.Invoices.Single(i => i.Id == "SGE/2627/002").Balance);
    }

    [Fact]
    public void Receipts_PayTheBillTheyAreSetAgainst_IncludingAnOpeningBill()
    {
        var (data, _, _) = ImportTally();

        Assert.Equal(0m, data.Invoices.Single(i => i.Id == "SGE/2627/001").Balance);
        Assert.Equal(PaymentMethod.BankTransfer, data.Payments.Single(p => p.ReferenceNumber == "RCPT/001").PaymentMethod);

        var opening = data.Invoices.Single(i => i.Id == "SGE/105");
        Assert.Equal(0m, opening.TaxAmount);
        Assert.All(opening.LineItems, l => Assert.Equal("IN:none", l.TaxCodeId));
        Assert.Equal(0m, opening.Balance);
        Assert.Equal(11800m, data.Invoices.Single(i => i.Id == "SGE/2627/005").Balance);
    }

    [Fact]
    public void Purchases_BecomeBills_AndOnePaymentPaysTheTwoBillsItNames()
    {
        var (data, _, _) = ImportTally();

        var wire = data.Expenses.Single(e => e.ReferenceNumber == "FD/2627/1204");
        Assert.Equal(65490m, wire.Total);
        Assert.Equal(["CGST", "SGST/UTGST"], wire.TaxParts.Select(p => p.Name));
        Assert.Equal("FD/2627/1204", wire.Gst!.SupplierInvoiceNumber);
        Assert.Equal(new DateTime(2026, 5, 15), wire.PaidDate);
        Assert.Equal(new DateTime(2026, 5, 15), data.Expenses.Single(e => e.ReferenceNumber == "FD/2526/881").PaidDate);

        var havells = data.Expenses.Single(e => e.ReferenceNumber == "HGD/26/4471" && e.Total > 0);
        Assert.Equal(46728m, havells.Total);
        // Freight on the bill has no rate of its own and carries the tax the stock lines leave over.
        Assert.All(havells.LineItems, l => Assert.Equal("IN:igst-18", l.TaxCodeId));
        Assert.Null(havells.PaidDate);
    }

    [Fact]
    public void ADebitNoteToASupplier_IsASupplierCredit_AndAJournalToACreditorIsABill()
    {
        var (data, _, result) = ImportTally();

        Assert.Equal(1, result.SupplierCredits);
        var credit = data.Expenses.Single(e => e.Total < 0);
        Assert.Equal(-2832m, credit.Total);
        Assert.Equal(-432m, credit.TaxParts.Single().Amount);

        var freight = data.Expenses.Single(e => e.ReferenceNumber == "JV/001");
        Assert.Equal(850m, freight.Total);
        Assert.NotNull(freight.DueDate);
    }

    [Fact]
    public void CashSalesAndInterest_BecomeSales_AndPartiesKeepTheirGstStatus()
    {
        var (data, _, _) = ImportTally();

        var cash = data.Revenues.Single(r => r.ReferenceNumber == "SGE/2627/003");
        Assert.Equal(1003m, cash.Total);
        Assert.Equal([76.50m, 76.50m], cash.TaxParts.Select(p => p.Amount));
        Assert.Contains(data.Revenues, r => r.ReferenceNumber == "RCPT/003" && r.Total == 1240m);

        Assert.Equal(GstStatus.Registered, data.Customers.Single(c => c.Name == "Patil Hardware Stores").India!.GstStatus);
        Assert.Equal(GstStatus.Unregistered, data.Customers.Single(c => c.Name == "Anand Joshi").India!.GstStatus);
        Assert.Equal("24AAACH0351E1ZB", data.Suppliers.Single(s => s.Name == "Havells Gujarat Depot").India!.Gstin);
        var pipe = data.Products.Single(p => p.Name == "Conduit Pipe 25mm");
        Assert.Equal("39172390", pipe.India!.HsnCode);
        Assert.Equal("m", pipe.UnitOfMeasure);
        Assert.Equal("Sales GST 18%", data.Categories.Single(c => c.Id == pipe.CategoryId).Name);
    }

    [Fact]
    public void ImportingTheSameDayBookAgain_BringsInNothingTwice()
    {
        var (data, _, _) = ImportTally();
        int invoices = data.Invoices.Count, expenses = data.Expenses.Count, payments = data.Payments.Count;

        var again = LedgerImporter.Plan(data, Tally(data));
        Assert.True(again.IsEmpty);
        LedgerImporter.Import(data, again, rules: Rules);

        Assert.Equal(invoices, data.Invoices.Count);
        Assert.Equal(expenses, data.Expenses.Count);
        Assert.Equal(payments, data.Payments.Count);
        Assert.Single(data.CorrectionNotes!);
    }

    [Fact]
    public void ACompanyOutsideIndia_LeavesOutCreditNotes()
    {
        var data = LedgerImportFixtures.Sydney();
        var plan = LedgerImporter.Plan(data, Tally(data));

        Assert.Contains(plan.LeftOut, l => l.What.Contains("CN/001") && l.Reason.Contains("return or refund"));
        Assert.Equal(0, plan.Count(LedgerDocumentKind.CreditNote));
    }
}
