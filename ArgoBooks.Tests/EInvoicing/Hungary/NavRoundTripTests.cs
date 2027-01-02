using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

/// <summary>The invoice data Argo reports to NAV reads back through NAV's reader with nothing lost, for an invoice and a change to it.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class NavRoundTripTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public NavRoundTripTests() => EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);

    public void Dispose() => _scope.Dispose();

    private static (CompanyData Data, Invoice Invoice) Issued()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.LineItems.Add(new LineItem { Description = "Csomagolás", Quantity = 4, UnitPrice = 500m, TaxCodeId = "HU:standard", Unit = "Pack" });
        (invoice.Subtotal, invoice.TaxAmount, invoice.Total, invoice.Balance) = (71000m, 17190m, 88190m, 88190m);
        EInvoicingKit.Issue(data, invoice);
        return (data, invoice);
    }

    [Fact]
    public void AnInvoice_KeepsItsPartiesLinesUnitsVatRowsAndTotals()
    {
        var (_, invoice) = Issued();
        var file = invoice.EInvoice!.File!;
        AssertValid(file);

        var read = new NavInvoiceDataReader().Read(file);

        Assert.Equal((invoice.InvoiceNumber, new DateOnly(2027, 3, 10), "HUF"), (read.Number, read.IssueDate, read.Currency));
        Assert.Equal(new DateOnly(2027, 3, 18), read.DueDate);
        Assert.Equal(("Duna Kereskedelmi Kft.", "12345678-2-41", "HU12345678"), (read.Seller.Name, read.Seller.TaxRegistrationId, read.Seller.VatId));
        Assert.Equal(("Fő utca 1.", "Budapest", "1011", "HU"), (read.Seller.Address.Line1, read.Seller.Address.City, read.Seller.Address.PostCode, read.Seller.Address.CountryCode));
        Assert.Equal(("Tisza Szolgáltató Zrt.", "87654321-2-13", false), (read.Buyer.Name, read.Buyer.TaxRegistrationId, read.Buyer.IsConsumer));
        Assert.Equal(("Petőfi Sándor utca 12.", "Szeged", "6720", "HU"), (read.Buyer.Address.Line1, read.Buyer.Address.City, read.Buyer.Address.PostCode, read.Buyer.Address.CountryCode));

        Assert.Equal(
        [
            ("Tanácsadás", 3m, "HUR", 20000m, 60000m, EInvoiceVatCategories.Standard, (decimal?)27m),
            ("Szakkönyv", 2m, "C62", 4500m, 9000m, EInvoiceVatCategories.Standard, (decimal?)5m),
            ("Csomagolás", 4m, "XPK", 500m, 2000m, EInvoiceVatCategories.Standard, (decimal?)27m)
        ], read.Lines.Select(l => (l.Name, l.Quantity, l.UnitCode, l.NetPrice, l.NetAmount, l.VatCategory, l.VatRate)));
        Assert.Equal([(EInvoiceVatCategories.Standard, 5m, 9000m, 450m), (EInvoiceVatCategories.Standard, 27m, 62000m, 16740m)],
            read.VatBreakdown.OrderBy(v => v.Rate).Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)));
        Assert.Equal((71000m, 71000m, 17190m, 88190m, 88190m),
            (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive, read.Totals.Payable));
    }

    [Fact]
    public void AChange_KeepsTheInvoiceItModifiesItsIndexAndTheDifference()
    {
        var (data, invoice) = Issued();
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After![0].Quantity = 1;
        EInvoiceCorrections.Issue(data, invoice, note);
        var file = note.EInvoice!.File!;
        AssertValid(file);

        var read = new NavInvoiceDataReader().Read(file);

        Assert.Equal((note.Number, new DateOnly(2027, 3, 10)), (read.Number, read.IssueDate));
        Assert.Equal(EInvoiceTypeCodes.Corrected, read.TypeCode);
        Assert.Equal(invoice.InvoiceNumber, Assert.Single(read.PrecedingInvoices).Number);
        Assert.Equal(("MODIFY", (int?)1, false), (read.Country.Hungary!.Operation, read.Country.Hungary.ModificationIndex, read.Country.Hungary.ModifyWithoutMaster));
        Assert.Equal(("Duna Kereskedelmi Kft.", "12345678-2-41"), (read.Seller.Name, read.Seller.TaxRegistrationId));
        Assert.Equal(("Tisza Szolgáltató Zrt.", "87654321-2-13"), (read.Buyer.Name, read.Buyer.TaxRegistrationId));

        var line = Assert.Single(read.Lines);
        Assert.Equal(("Tanácsadás", -2m, "HUR", 20000m, -40000m, (decimal?)27m), (line.Name, line.Quantity, line.UnitCode, line.NetPrice, line.NetAmount, line.VatRate));
        var row = Assert.Single(read.VatBreakdown);
        Assert.Equal((EInvoiceVatCategories.Standard, 27m, -40000m, -10800m), (row.Category, row.Rate, row.TaxableAmount, row.TaxAmount));
        Assert.Equal((-40000m, -10800m, -50800m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive));
    }
}
