using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Greek;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Greece.GreeceTestKit;

namespace ArgoBooks.Tests.EInvoicing.Greece;

/// <summary>The myDATA reader on AADE's RequestDocs sample, and Argo's own InvoicesDoc files read back with nothing lost.</summary>
public sealed class MyDataReaderTests
{
    private static (decimal Quantity, string Unit, decimal Price, decimal Net, string Category, decimal? Rate)[] Lines(EInvoiceDocument document) =>
        document.Lines.Select(l => (l.Quantity, l.UnitCode, l.NetPrice, l.NetAmount, l.VatCategory, l.VatRate)).ToArray();

    private static (string Category, decimal Rate, decimal Taxable, decimal Tax)[] Breakdown(EInvoiceDocument document) =>
        document.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)).OrderBy(v => v.Rate).ToArray();

    private static (string? Line1, string? PostCode, string? City, string Country) Address(EInvoiceParty party) =>
        (party.Address.Line1, party.Address.PostCode, party.Address.City, party.Address.CountryCode);

    private static byte[] Written(Core.Data.CompanyData data, EInvoiceDocument document) =>
        new GreeceModule().Write(data, document, new EInvoiceRecord { Country = EInvoiceCountry.Greece }).Content;

    [Fact]
    public void TheRequestDocsSample_GivesBothPartiesTheLineTheVatAndTheCitedMarks()
    {
        var (invoices, _) = MyDataReader.Requested(File.ReadAllBytes(Fixture("MyData", "request-doc-response.xml")));
        var read = new MyDataReader().Read(invoices[0].File);

        Assert.Equal(("Ακμή ΑΕ", "EL888888888"), (read.Seller.Name, read.Seller.VatId));
        Assert.Equal(("28ης Οκτωβρίου 54A", "44458", "Ηράκλειο", "GR"), Address(read.Seller));
        Assert.Equal(("Παπαδόπουλος ΑΕ", "EL999999999", false), (read.Buyer.Name, read.Buyer.VatId, read.Buyer.IsConsumer));
        Assert.Equal(("Τσιμισκή 52A", "33333", "Χανιά", "GR"), Address(read.Buyer));
        Assert.Equal((new DateOnly(2020, 4, 8), EInvoiceTypeCodes.Invoice, "1.1", "EUR"), (read.IssueDate, read.TypeCode, read.Country.Greece!.InvoiceType, read.Currency));
        Assert.Equal(1, read.Country.Greece.Branch);
        Assert.Equal([(1m, "C62", 5000m, 5000m, EInvoiceVatCategories.Standard, (decimal?)24m)], Lines(read));
        Assert.Equal([(EInvoiceVatCategories.Standard, 24m, 5000m, 1200m)], Breakdown(read));
        Assert.Equal((5000m, 5060m, 1200m), (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal));
        Assert.Equal(["8000000165487234", "8000000165487568", "8000000165487101"], read.PrecedingInvoices.Select(p => p.SystemId ?? "").ToArray());
        Assert.Throws<FormatException>(() => new MyDataReader().Read(invoices[1].File));
    }

    [Fact]
    public void TheSamplesFeesAndStampDuty_ComeInAsChargesTheExpenseKeepsAsItsFee()
    {
        var (invoices, _) = MyDataReader.Requested(File.ReadAllBytes(Fixture("MyData", "request-doc-response.xml")));
        var read = new MyDataReader().Read(invoices[0].File);

        Assert.Equal([("Fees", 50m), ("Stamp duty", 10m)], read.AllowancesCharges.Select(c => (c.Reason!, c.Amount)));
        Assert.All(read.AllowancesCharges, c => Assert.Equal((true, EInvoiceVatCategories.OutOfScope), (c.IsCharge, c.VatCategory)));
        Assert.Equal((60m, 5060m, 6260m, 6000m), (read.Totals.ChargeTotal, read.Totals.TaxExclusive, read.Totals.TaxInclusive, read.Totals.Payable));

        var item = new IncomingEInvoice { Country = EInvoiceCountry.Greece, File = invoices[0].File, Number = read.Number };
        var expense = IncomingExpenses.Add(Company(), item, new IncomingExpenseChoices(), Options.Rules, (_, _) => 1.08m).Expense;

        Assert.Equal((5000m, 60m, 1200m, 6260m), (expense.Amount, expense.Fee, expense.TaxAmount, expense.Total));
    }

    [Fact]
    public void ArgosInvoicesDoc_ReadsBackWithTheBuyerUnitsLinesVatAndTotals()
    {
        var data = Company(route: EInvoiceRouteChoice.FileExport);
        var invoice = Invoice(data);
        invoice.LineItems[0].Unit = "kg";
        var document = Prepared(data, invoice);
        var xml = Written(data, document);
        var read = new MyDataReader().Read(xml);

        AssertValid(xml);
        Assert.Equal(("EL" + BuyerAfm, false), (read.Buyer.VatId, read.Buyer.IsConsumer));
        Assert.Equal(("Οδός Πανεπιστημίου 15", "10671", "Αθήνα", "GR"), Address(read.Buyer));
        Assert.Equal(document.Buyer.VatId, read.Buyer.VatId);
        Assert.Equal(document.Seller.VatId, read.Seller.VatId);
        Assert.Equal(
            [
                (2m, "KGM", 40m, 80m, EInvoiceVatCategories.Standard, (decimal?)13m),
                (1m, "C62", 10m, 10m, EInvoiceVatCategories.Standard, (decimal?)24m)
            ],
            Lines(read));
        Assert.Equal(Lines(document), Lines(read));
        Assert.Equal([(EInvoiceVatCategories.Standard, 13m, 80m, 10.40m), (EInvoiceVatCategories.Standard, 24m, 10m, 2.40m)], Breakdown(read));
        Assert.Equal(Breakdown(document), Breakdown(read));
        Assert.Equal((90m, 12.80m, 102.80m, 102.80m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive, read.Totals.Payable));
        Assert.Equal((document.Totals.TaxExclusive, document.Totals.TaxTotal, document.Totals.Payable), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.Payable));
        Assert.Equal((document.Currency, document.IssueDate, "1.1"), (read.Currency, read.IssueDate, read.Country.Greece!.InvoiceType));
    }

    [Fact]
    public void ArgosCreditNote_ReadsBackAsA51CitingTheMark()
    {
        var data = Company(route: EInvoiceRouteChoice.FileExport);
        var invoice = Invoice(data);
        var keptOneBottle = new[] { invoice.LineItems[0].Clone(), invoice.LineItems[1].Clone() };
        keptOneBottle[0].Quantity = 1;
        var credit = EInvoiceBuilder.FromCorrection(data, invoice, keptOneBottle, EInvoiceTypeCodes.CreditNote,
            "PC-0007", IssueDay.AddDays(2), "Επιστροφή μίας φιάλης", Mark, Options);
        new GreeceModule().Prepare(data, credit);
        var xml = Written(data, credit);
        var read = new MyDataReader().Read(xml);

        AssertValid(xml);
        Assert.Equal((EInvoiceTypeCodes.CreditNote, "5.1", Mark), (read.TypeCode, read.Country.Greece!.InvoiceType, read.Country.Greece.CorrelatedMark));
        Assert.Equal(Mark, Assert.Single(read.PrecedingInvoices).SystemId);
        Assert.Equal(("PC-0007", IssueDay.AddDays(2)), (read.Number, read.IssueDate.ToDateTime(TimeOnly.MinValue)));
        Assert.Equal(("EL" + BuyerAfm, "10671"), (read.Buyer.VatId, read.Buyer.Address.PostCode));
        Assert.Equal([(1m, "C62", 40m, 40m, EInvoiceVatCategories.Standard, (decimal?)13m)], Lines(read));
        Assert.Equal([(EInvoiceVatCategories.Standard, 13m, 40m, 5.20m)], Breakdown(read));
        Assert.Equal((40m, 5.20m, 45.20m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.Payable));
    }
}
