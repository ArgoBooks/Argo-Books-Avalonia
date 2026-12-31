using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.MexicoCancelKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>Which CFDI a new one relates to and with which c_TipoRelacion code: 01 for a credit note, 02 for a debit note, 04 for a replacement.</summary>
public sealed class MexicoCancelRelationsTests
{
    private static CorrectionNote Numbered(CompanyData data, Invoice invoice, CorrectionKind kind, string number)
    {
        var note = Note(data, invoice, kind);
        note.Id = number;
        note.Number = number;
        (data.CorrectionNotes ??= []).Add(note);
        return note;
    }

    private static EInvoiceDocument Document(string number, string typeCode) => new() { Number = number, TypeCode = typeCode };

    [Fact]
    public void ACreditNote_RelatesToTheInvoiceWith01()
    {
        var data = Company();
        var invoice = Stamped(data);
        Numbered(data, invoice, CorrectionKind.CreditPart, "A-0042");

        var relation = Assert.Single(CfdiRelations.For(data, Document("A-0042", EInvoiceTypeCodes.CreditNote)));

        Assert.Equal(("01", CancelFakeFacturapi.Uuid), (relation.Relationship, Assert.Single(relation.Uuids)));
    }

    [Fact]
    public void ADebitNote_RelatesToTheInvoiceWith02()
    {
        var data = Company();
        var invoice = Stamped(data);
        Numbered(data, invoice, CorrectionKind.ChargeMore, "A-0042");

        var relation = Assert.Single(CfdiRelations.For(data, Document("A-0042", EInvoiceTypeCodes.DebitNote)));

        Assert.Equal(("02", CancelFakeFacturapi.Uuid), (relation.Relationship, Assert.Single(relation.Uuids)));
    }

    [Fact]
    public void AReplacement_RelatesToTheCfdiItReplacesWith04()
    {
        var data = Company();
        var invoice = Stamped(data);
        data.Invoices.Add(new Invoice
        {
            Id = "INV-2", InvoiceNumber = "A-0047", CustomerId = "CUS-1", Status = InvoiceStatus.Draft,
            EInvoiceDetails = new InvoiceEInvoiceDetails { PrecedingInvoiceId = invoice.Id }
        });

        var relation = Assert.Single(CfdiRelations.For(data, Document("A-0047", EInvoiceTypeCodes.Invoice)));

        Assert.Equal(("04", CancelFakeFacturapi.Uuid), (relation.Relationship, Assert.Single(relation.Uuids)));
        Assert.Empty(CfdiCancellation.Check(data, Document("A-0047", EInvoiceTypeCodes.Invoice)));
    }

    [Fact]
    public void APlainInvoice_RelatesToNothing()
    {
        var data = Company();
        Stamped(data);

        Assert.Empty(CfdiRelations.For(data, Document("A-0041", EInvoiceTypeCodes.Invoice)));
        Assert.Empty(CfdiCancellation.Check(data, Document("A-0041", EInvoiceTypeCodes.Invoice)));
    }

    [Fact]
    public void ANoteOnAnInvoiceWithNoFolioFiscal_RelatesToNothingAndIsStopped()
    {
        var data = Company();
        var invoice = Stamped(data);
        Numbered(data, invoice, CorrectionKind.CreditPart, "A-0042");
        invoice.EInvoice!.Ids.Uuid = null;

        Assert.Empty(CfdiRelations.For(data, Document("A-0042", EInvoiceTypeCodes.CreditNote)));
        var problem = Assert.Single(CfdiCancellation.Check(data, Document("A-0042", EInvoiceTypeCodes.CreditNote)));
        Assert.Equal(CfdiCancellationMessages.NotStamped, problem.Meaning);
    }

    [Fact]
    public void ACreditNoteOnACancelledCfdi_IsStopped()
    {
        var data = Company();
        var invoice = Stamped(data);
        Numbered(data, invoice, CorrectionKind.CreditPart, "A-0042");
        invoice.EInvoice!.Log(Today, FacturapiMessages.Cancelled);

        var problem = Assert.Single(CfdiCancellation.Check(data, Document("A-0042", EInvoiceTypeCodes.CreditNote)));

        Assert.Equal((EInvoiceProblemSource.Check, CfdiCancellationMessages.AlreadyCancelled), (problem.Source, problem.Meaning));
    }
}
