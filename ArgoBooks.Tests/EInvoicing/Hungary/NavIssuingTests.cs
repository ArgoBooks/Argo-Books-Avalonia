using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class NavIssuingTests : IDisposable
{
    private static readonly XNamespace D = NavXml.DataNs;
    private readonly EInvoicingScope _scope = new();

    public NavIssuingTests() => EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);

    public void Dispose() => _scope.Dispose();

    private static XElement Root(byte[] file) => XDocument.Load(new MemoryStream(file)).Root!;

    private static (Core.Data.CompanyData Data, Invoice Invoice) Issued()
    {
        var data = Company();
        var invoice = Invoice(data);
        var issue = EInvoicingKit.Issue(data, invoice);
        Assert.NotNull(issue.Record);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        return (data, invoice);
    }

    [Fact]
    public void AnInvoice_IsIssuedAsInvoiceDataWaitingToGoToNav()
    {
        var (_, invoice) = Issued();
        var record = invoice.EInvoice!;

        Assert.Equal(EInvoiceFormat.NavInvoiceData, record.Format);
        Assert.Equal(EInvoiceRouteKind.Direct, record.Route);
        Assert.StartsWith("NAV_", record.FileName);
        AssertValid(record.File!);
        Assert.Equal(EInvoiceDeadlines.ToSend(EInvoiceCountry.Hungary, IssueDay, false), record.Deadline);
        Assert.Equal(IssueDay.AddDays(3).AddTicks(-1), record.Deadline);
    }

    [Fact]
    public void CreditingPart_IsAModificationOfTheDifference()
    {
        var (data, invoice) = Issued();
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;

        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        var file = note.EInvoice!.File!;
        AssertValid(file);
        var root = Root(file);
        var reference = root.Descendants(D + "invoiceReference").Single();
        Assert.Equal(invoice.InvoiceNumber, reference.Element(D + "originalInvoiceNumber")!.Value);
        Assert.Equal("false", reference.Element(D + "modifyWithoutMaster")!.Value);
        Assert.Equal("1", reference.Element(D + "modificationIndex")!.Value);
        Assert.Equal(1, note.EInvoice.Ids.NavModificationIndex);
        Assert.Equal("MODIFY", issued.Issue.Document!.Country.Hungary!.Operation);

        var line = root.Descendants(D + "line").Single();
        Assert.Equal("-2", line.Element(D + "quantity")!.Value);
        Assert.Equal("3", line.Descendants(D + "lineNumberReference").Single().Value);
        Assert.Equal("CREATE", line.Descendants(D + "lineOperation").Single().Value);
        Assert.Equal("-40000.00", root.Descendants(D + "invoiceNetAmount").Single().Value);
        Assert.Equal("-10800.00", root.Descendants(D + "invoiceVatAmount").Single().Value);
    }

    [Fact]
    public void ALaterChange_TakesTheNextIndexAndContinuesTheLineNumbers()
    {
        var (data, invoice) = Issued();
        var first = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        first.After![0].Quantity = 2;
        EInvoiceCorrections.Issue(data, invoice, first);

        var second = EInvoiceCorrections.Start(data, invoice, CorrectionKind.ChargeMore, IssueDay.AddDays(2));
        second.After!.Add(new LineItem { Description = "Kiszállás", Quantity = 1, UnitPrice = 15000m, TaxCodeId = "HU:standard" });
        EInvoiceCorrections.Issue(data, invoice, second);

        var root = Root(second.EInvoice!.File!);
        AssertValid(second.EInvoice.File!);
        Assert.Equal("2", root.Descendants(D + "modificationIndex").Single().Value);
        Assert.Equal(["4"], root.Descendants(D + "lineNumberReference").Select(e => e.Value));
        Assert.Equal("15000.00", root.Descendants(D + "invoiceNetAmount").Single().Value);
    }

    [Fact]
    public void CancellingInFull_IsAStornoOfEveryLine()
    {
        var (data, invoice) = Issued();
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CancelInFull, IssueDay.AddDays(1));

        var issued = EInvoiceCorrections.Issue(data, invoice, note);

        var root = Root(note.EInvoice!.File!);
        AssertValid(note.EInvoice.File!);
        Assert.Equal("STORNO", issued.Issue.Document!.Country.Hungary!.Operation);
        Assert.Equal(["-3", "-2"], root.Descendants(D + "quantity").Select(e => e.Value));
        Assert.Equal(["3", "4"], root.Descendants(D + "lineNumberReference").Select(e => e.Value));
        Assert.Equal("-85650.00", root.Descendants(D + "invoiceGrossAmount").Single().Value);
    }

    [Fact]
    public void AChangeToAnInvoiceNeverReported_SaysSo()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.Status = InvoiceStatus.Sent;
        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Hungary, Status = EInvoiceStatus.NotNeeded };
        data.Invoices.Add(invoice);
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![1].Quantity = 1;

        EInvoiceCorrections.Issue(data, invoice, note);

        var root = Root(note.EInvoice!.File!);
        Assert.Equal("true", root.Descendants(D + "modifyWithoutMaster").Single().Value);
        Assert.Equal(["3"], root.Descendants(D + "lineNumberReference").Select(e => e.Value));
    }

    [Fact]
    public void ASellerWithoutAFullTaxNumber_IsStoppedBeforeSending()
    {
        var data = Company();
        data.Settings.Company.EInvoicing!.NationalTaxId = null;
        data.Settings.Company.SalesTaxRegistrations.Clear();
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.True(issue.Stopped);
        Assert.Contains(issue.Problems, p => p.Code == "HU-SELLER-TAX-NUMBER" && p.Field!.Target == EInvoiceFieldTarget.Company);
    }

    [Fact]
    public void AHungarianBusinessWithoutATaxNumber_IsStoppedBeforeSending()
    {
        var data = Company();
        data.Customers[0].TaxNumber = string.Empty;
        data.Customers[0].EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false };
        var invoice = Invoice(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.Contains(issue.Problems, p => p.Code == "HU-BUYER-TAX-NUMBER");
    }

    [Fact]
    public void DomesticReverseCharge_NeedsTheCustomersFullTaxNumber()
    {
        var data = Company();
        data.Customers[0].TaxNumber = "87654321";
        var invoice = Invoice(data);
        invoice.LineItems = [new LineItem { Description = "Építés", Quantity = 1, UnitPrice = 100000m, TaxCodeId = "HU:domestic-reverse-charge-sale" }];

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.Contains(issue.Problems, p => p.Code == "HU-REVERSE-CHARGE");
    }

    [Fact]
    public void ADuplicateNumber_IsStoppedBeforeSending()
    {
        var data = Company();
        data.Invoices.Add(Invoice(data, "OLD", "DUNA-2027-0001"));
        data.Invoices.Add(Invoice(data, "NEW", "DUNA-2027-0001"));

        var problems = new HungaryModule().Check(data, Core.EInvoicing.Building.EInvoiceBuilder.FromInvoice(data, data.Invoices[1]));

        Assert.Contains(problems, p => p.Code == "HU-NUMBER-UNIQUE");
    }
}
