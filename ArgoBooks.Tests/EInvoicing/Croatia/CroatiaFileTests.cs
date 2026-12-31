using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Croatia.CroatiaBusinessKit;

namespace ArgoBooks.Tests.EInvoicing.Croatia;

/// <summary>Argo's HR-CIUS eRačuns checked against the UBL schema and read back, and the Croatian fields of an official sample read.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class CroatiaFileTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public CroatiaFileTests() => EInvoicingRelease.Set(EInvoiceCountry.Croatia, true);

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void AnInvoiceAnExemptInvoiceACreditNoteAndACorrectedInvoice_PassTheUblSchema()
    {
        var data = Business(EInvoiceRouteChoice.FileExport);
        var invoice = Invoice();
        IssueAsSent(data, invoice);
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var (credit, _) = Correct(data, invoice, CorrectionKind.CreditPart, 1);

        var exemptData = Business(EInvoiceRouteChoice.FileExport);
        var exempt = Invoice(withExemptLine: true);
        IssueAsSent(exemptData, exempt);
        exempt.EInvoice!.Status = EInvoiceStatus.Accepted;
        var (corrected, correctedIssue) = Correct(exemptData, exempt, CorrectionKind.ChargeMore, 3);

        // The HRFISK20 extension has no published XSD, so the UBL schema checks it only laxly.
        NoSchemaErrors("invoice", invoice.EInvoice.File!);
        NoSchemaErrors("exempt invoice", exempt.EInvoice.File!);
        NoSchemaErrors("credit note", credit.EInvoice!.File!);
        NoSchemaErrors("corrected invoice", corrected.EInvoice!.File!);
        Assert.Contains("HRFISK20Data", Encoding.UTF8.GetString(exempt.EInvoice.File!));
        Assert.Equal(("CreditNote", EInvoiceTypeCodes.Corrected), (XDocument.Load(new MemoryStream(credit.EInvoice.File!)).Root!.Name.LocalName, correctedIssue.Document!.TypeCode));
    }

    [Fact]
    public void AnOfficialSample_ReadsItsCroatianFields()
    {
        var name = "eRacun-Oslobodjeno-PDV.xml";
        var read = EInvoiceModules.TryRead(File.ReadAllBytes(EInvoiceTestData.Fixture("Croatia", name)), name)!;

        Assert.Equal(("12345678901", "Operater1", "P1"), (read.Country.Croatia?.OperatorOib, read.Country.Croatia?.OperatorMark, read.Country.Croatia?.ProcessType));
        Assert.Equal(((TimeOnly?)new TimeOnly(12, 0), "12345678901", "9934"), (read.IssueTime, read.Seller.ElectronicAddress?.Value, read.Seller.ElectronicAddress?.Scheme));
        var line = Assert.Single(read.Lines);
        Assert.Equal(("E", "HR:E", "62.20.20", "CG"), (line.VatCategory, line.VatCategoryName, Assert.Single(line.Classifications).Value, line.Classifications[0].Scheme));
        Assert.Equal("HR00 123456", Assert.Single(read.PaymentInstructions).RemittanceInformation);
        var vat = Assert.Single(read.VatBreakdown);
        Assert.Equal(("E", "Oslobođeno PDV čl..."), (vat.Category, vat.ExemptionReason));
    }

    [Fact]
    public void ArgosOwnInvoiceAndCreditNote_ReadBackWithNothingLost()
    {
        var data = Business(EInvoiceRouteChoice.FileExport);
        var invoice = Invoice(withExemptLine: true);
        var issue = IssueAsSent(data, invoice);

        var read = ReadsBack(issue.Document!, invoice.EInvoice!.File!);
        Assert.Equal(("1/ZG1/1", "HR" + CroatiaTestKit.SellerOib, CroatiaTestKit.SellerOib, CroatiaTestKit.SellerOib, "HR" + CroatiaTestKit.BuyerOib, CroatiaTestKit.BuyerOib),
            (read.Number, read.Seller.VatId, read.Seller.TaxRegistrationId, read.Seller.ElectronicAddress?.Value, read.Buyer.VatId, read.Buyer.ElectronicAddress?.Value));
        Assert.Equal([("62.10.11", "HR:PDV25"), ("62.20.30", "HR:PDV25"), ("85.59.01", "HR:E")],
            read.Lines.Select(l => (Assert.Single(l.Classifications).Value, l.VatCategoryName)));
        Assert.Equal(("VATEX-EU-132", 1137.50m), (read.VatBreakdown.Single(v => v.Category == EInvoiceVatCategories.Exempt).ExemptionReasonCode, read.Totals.Payable));
        Assert.Equal(("58", "HR00 1-1-1"), (read.PaymentInstructions[0].MeansCode, read.PaymentInstructions[0].RemittanceInformation));
        Assert.Equal((CroatiaTestKit.OperatorOib, "Ana Horvat", "P1"), (read.Country.Croatia!.OperatorOib, read.Country.Croatia.OperatorMark, read.Country.Croatia.ProcessType));

        invoice.EInvoice.Status = EInvoiceStatus.Accepted;
        var (note, noteIssue) = Correct(data, invoice, CorrectionKind.CreditPart, 1);

        var credit = ReadsBack(noteIssue.Document!, note.EInvoice!.File!);
        Assert.Equal((EInvoiceTypeCodes.CreditNote, "P9", 375m), (credit.TypeCode, credit.Country.Croatia!.ProcessType, credit.Totals.Payable));
        var cited = Assert.Single(credit.PrecedingInvoices);
        Assert.Equal(("1/ZG1/1", (DateOnly?)new DateOnly(2027, 3, 10)), (cited.Number, cited.IssueDate));
    }

    private static void NoSchemaErrors(string what, byte[] file)
    {
        var errors = EInvoiceSchemas.Ubl(file);
        Assert.True(errors.Count == 0, what + ": " + string.Join("; ", errors));
    }

    /// <summary>Reads the file Argo wrote and checks it holds everything the document it was written from held.</summary>
    private static EInvoiceDocument ReadsBack(EInvoiceDocument written, byte[] file)
    {
        var read = EInvoiceModules.TryRead(file, "eRacun.xml")!;
        Assert.Equal((written.Number, written.TypeCode, written.IssueDate, written.IssueTime, written.DueDate, written.Currency),
            (read.Number, read.TypeCode, read.IssueDate, read.IssueTime, read.DueDate, read.Currency));
        SameParty(written.Seller, read.Seller, seller: true);
        SameParty(written.Buyer, read.Buyer, seller: false);
        var (wc, rc) = (written.Country.Croatia!, read.Country.Croatia!);
        Assert.Equal((wc.OperatorOib, wc.OperatorMark, wc.ProcessType), (rc.OperatorOib, rc.OperatorMark, rc.ProcessType));

        Assert.Equal(written.Lines.Count, read.Lines.Count);
        for (var i = 0; i < written.Lines.Count; i++)
        {
            var (w, r) = (written.Lines[i], read.Lines[i]);
            Assert.Equal((w.Id, w.Name, w.Quantity, w.UnitCode, w.NetPrice, w.NetAmount, w.VatCategory, w.VatRate),
                (r.Id, r.Name, r.Quantity, r.UnitCode, r.NetPrice, r.NetAmount, r.VatCategory, r.VatRate));
            Assert.Equal(w.VatCategoryName, r.VatCategoryName);
            Assert.Equal(w.Classifications.Select(c => (c.Value, c.Scheme)), r.Classifications.Select(c => (c.Value, c.Scheme)));
        }

        var (wt, rt) = (written.Totals, read.Totals);
        Assert.Equal((wt.LineNetTotal, wt.AllowanceTotal, wt.ChargeTotal, wt.TaxExclusive, wt.TaxTotal, wt.TaxInclusive, wt.Prepaid, wt.Rounding),
            (rt.LineNetTotal, rt.AllowanceTotal, rt.ChargeTotal, rt.TaxExclusive, rt.TaxTotal, rt.TaxInclusive, rt.Prepaid, rt.Rounding));
        Assert.Equal(wt.Payable, rt.Payable);
        Assert.Equal(written.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount, v.ExemptionReasonCode, v.ExemptionReason)),
            read.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount, v.ExemptionReasonCode, v.ExemptionReason)));
        Assert.Equal(written.PrecedingInvoices.Select(p => (p.Number, p.IssueDate)), read.PrecedingInvoices.Select(p => (p.Number, p.IssueDate)));
        Assert.Equal(written.PaymentInstructions.Select(p => (p.MeansCode, p.RemittanceInformation, string.Join(",", p.CreditTransfers.Select(t => t.AccountId)))),
            read.PaymentInstructions.Select(p => (p.MeansCode, p.RemittanceInformation, string.Join(",", p.CreditTransfers.Select(t => t.AccountId)))));
        return read;
    }

    private static void SameParty(EInvoiceParty written, EInvoiceParty read, bool seller)
    {
        Assert.Equal((written.Name, written.VatId, written.LegalRegistrationId?.Value), (read.Name, read.VatId, read.LegalRegistrationId?.Value));
        if (seller)
            Assert.Equal(written.TaxRegistrationId, read.TaxRegistrationId);
        Assert.Equal((written.ElectronicAddress?.Value, written.ElectronicAddress?.Scheme), (read.ElectronicAddress?.Value, read.ElectronicAddress?.Scheme));
        var (a, b) = (written.Address, read.Address);
        Assert.Equal((a.Line1, a.Line2, a.City, a.PostCode, a.Subdivision, a.CountryCode), (b.Line1, b.Line2, b.City, b.PostCode, b.Subdivision, b.CountryCode));
    }
}
