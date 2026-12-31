using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Tests.Services.EInvoicing;
using Org.BouncyCastle.Cms;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

public class SdiReceiptTests
{
    private const string SampleFile = "ITHVQWPH73P42H501Y_00022.xml";

    /// <summary>An official sample receipt, renamed to be about another file and with that file's hash.</summary>
    internal static byte[] Receipt(string code, string fileName, byte[]? file = null)
    {
        var text = File.ReadAllText(ItalyTestData.Fixture($"ITHVQWPH73P42H501Y_00022_{code}_001.xml"));
        text = text.Replace(SampleFile, fileName);
        if (file != null)
            text = text.Replace("ef912599ea43cddf0c9ee59e30e38b2a91f0793ef046e61aa120a9d3ee0b5992", Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant());
        return Encoding.UTF8.GetBytes(text);
    }

    internal static byte[] P7m(byte[] content) =>
        new CmsSignedDataGenerator().Generate(new CmsProcessableByteArray(content), true).GetEncoded();

    private static EInvoiceRecord Exported(string fileName = "IT01234567897_00041.xml") => new()
    {
        Country = EInvoiceCountry.Italy,
        Status = EInvoiceStatus.Exported,
        FileName = fileName,
        File = Encoding.UTF8.GetBytes("<FatturaElettronica/>"),
        IssuedAt = new DateTime(2026, 12, 15, 9, 11, 0, DateTimeKind.Utc)
    };

    [Fact]
    public void SampleReceipts_AreRead()
    {
        Assert.True(SdiReceipts.TryRead(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00022_RC_001.xml"), out var rc));
        Assert.True(SdiReceipts.TryRead(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00022_NS_001.xml"), out var ns));
        Assert.True(SdiReceipts.TryRead(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00022_MC_001.xml"), out var mc));
        Assert.True(SdiReceipts.TryRead(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00022_MT_001.xml"), out var mt));

        Assert.Equal(SdiReceiptKind.Delivered, rc.Kind);
        Assert.Equal("724999", rc.SdiId);
        Assert.Equal(SampleFile, rc.FileName);
        Assert.Equal(new DateTime(2018, 6, 16, 16, 34, 0, DateTimeKind.Utc), rc.ReceivedAt);
        Assert.Equal(new DateTime(2018, 6, 16, 16, 35, 42, DateTimeKind.Utc), rc.DeliveredAt);
        Assert.Equal(SdiReceiptKind.Rejected, ns.Kind);
        Assert.Equal(new SdiError("00002", "Nome file duplicato", null), Assert.Single(ns.Errors));
        Assert.Equal(SdiReceiptKind.NotDelivered, mc.Kind);
        Assert.Equal(new DateTime(2018, 6, 17), mc.DeliveredAt!.Value.Date);
        Assert.Equal(SdiReceiptKind.Metadata, mt.Kind);
        Assert.Equal("0000000", mt.CodiceDestinatario);
        Assert.False(SdiReceipts.TryRead(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00023.xml"), out _));
    }

    [Fact]
    public void ReceiptInsideAP7m_IsRead_BinaryOrBase64()
    {
        var plain = ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00022_RC_001.xml");
        var signed = P7m(plain);

        Assert.True(SdiReceipts.TryRead(signed, out var fromBinary));
        Assert.True(SdiReceipts.TryRead(Encoding.ASCII.GetBytes(Convert.ToBase64String(signed)), out var fromBase64));
        Assert.Equal("724999", fromBinary.SdiId);
        Assert.Equal("724999", fromBase64.SdiId);
        Assert.Equal(plain, SignedFiles.Unwrap(signed));
    }

    [Fact]
    public void FileNames_AreToldApart()
    {
        Assert.True(SdiReceipts.IsReceiptName("ITHVQWPH73P42H501Y_00022_RC_001.xml"));
        Assert.True(SdiReceipts.IsReceiptName("IT01234567897_0000A_NS_001.xml.p7m"));
        Assert.False(SdiReceipts.IsReceiptName("IT01234567897_00041.xml"));
        Assert.True(SdiReceipts.IsInvoiceName("IT01234567897_00041.xml"));
        Assert.True(SdiReceipts.IsInvoiceName("IT01234567897_00041.xml.p7m"));
        Assert.False(SdiReceipts.IsInvoiceName("ITHVQWPH73P42H501Y_00022_RC_001.xml"));
    }

    [Fact]
    public void MarkSent_ThenDeliveredReceipt_AcceptsTheInvoice()
    {
        var data = new CompanyData();
        var record = Exported();
        var sentAt = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

        Assert.True(ItalyReceipts.MarkSent(data, record, sentAt));
        Assert.Equal(EInvoiceStatus.Sending, record.Status);
        Assert.True(record.IsLocked);
        Assert.False(ItalyReceipts.MarkSent(data, record, sentAt));

        var receipt = Receipt("RC", record.FileName!, record.File);
        Assert.Equal(SdiReceiptAdded.Added, ItalyReceipts.AddReceipt(data, record, receipt, "IT01234567897_00041_RC_001.xml", sentAt.AddHours(2)));
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal("724999", record.Ids.SdiIdentifier);
        Assert.Equal("RC", Assert.Single(record.Receipts).Kind);
        Assert.Equal(SdiReceipts.DeliveredText, record.History.Last().Text);
    }

    [Fact]
    public void RejectionReceipt_OpensTheInvoiceWithPlainProblemsAndADeadline()
    {
        var data = new CompanyData();
        var record = Exported();
        var at = new DateTime(2026, 12, 12, 15, 20, 0, DateTimeKind.Utc);

        Assert.Equal(SdiReceiptAdded.Added, ItalyReceipts.AddReceipt(data, record, P7m(Receipt("NS", record.FileName!, record.File)), "x_NS_001.xml.p7m", at));

        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        Assert.False(record.IsLocked);
        var problem = Assert.Single(record.Problems);
        Assert.Equal("00002", problem.Code);
        Assert.Equal(EInvoiceProblemSource.TaxSystem, problem.Source);
        Assert.Equal("SdI already has a file with this name.", problem.Meaning);
        Assert.Equal(new DateTime(2026, 12, 17), record.Deadline!.Value.Date);
        Assert.Equal("Rejected by SdI (notice NS, code 00002)", record.History.Last().Text);
    }

    [Fact]
    public void Receipt_ForAnotherFileOrCopy_IsRefused()
    {
        var data = new CompanyData();
        var record = Exported();

        Assert.Equal(SdiReceiptAdded.OtherFile, ItalyReceipts.AddReceipt(data, record, Receipt("RC", "IT01234567897_00040.xml", record.File), "a.xml", DateTime.UtcNow));
        Assert.Equal(SdiReceiptAdded.OtherFile, ItalyReceipts.AddReceipt(data, record, Receipt("RC", record.FileName!), "a.xml", DateTime.UtcNow));
        Assert.Equal(SdiReceiptAdded.NotAReceipt, ItalyReceipts.AddReceipt(data, record, Encoding.UTF8.GetBytes("not xml"), "a.xml", DateTime.UtcNow));
        Assert.Equal(SdiReceiptAdded.NotAReceipt, ItalyReceipts.AddReceipt(data, record, Receipt("MT", record.FileName!, record.File), "a.xml", DateTime.UtcNow));
        Assert.Equal(EInvoiceStatus.Exported, record.Status);
    }

    [Fact]
    public void TypedReceipt_RecordsTheOutcomeAndCodes()
    {
        var data = new CompanyData();
        var rejected = Exported();
        var delivered = Exported();
        var at = new DateTime(2026, 12, 12, 15, 20, 0, DateTimeKind.Utc);

        Assert.True(ItalyReceipts.AddTypedReceipt(data, rejected, SdiTypedOutcome.Rejected, "18427093301", ["00305", " 00305 "], at));
        Assert.True(ItalyReceipts.AddTypedReceipt(data, delivered, SdiTypedOutcome.NotDelivered, "18427093302", null, at));

        Assert.Equal(EInvoiceStatus.Rejected, rejected.Status);
        Assert.Equal("18427093301", rejected.Ids.SdiIdentifier);
        var problem = Assert.Single(rejected.Problems);
        Assert.Equal("The customer's partita IVA isn't in the Agenzia delle Entrate's register.", problem.Meaning);
        Assert.Equal("TaxNumber", problem.Field!.Name);
        Assert.Equal("Rejected by SdI (notice NS, code 00305)", rejected.History.Last().Text);
        Assert.Equal(EInvoiceStatus.AcceptedNotDelivered, delivered.Status);
        Assert.Empty(delivered.Receipts);
    }

    [Collection(EInvoicingStaticsCollection.Name)]
    public class Resending
    {
        [Fact]
        public void RejectedInvoice_GoesAgainWithTheSameNumberAndDateUnderANewFileName()
        {
            using var scope = new EInvoicingScope();
            EInvoiceModules.Override(EInvoiceCountry.Italy, ItalyTestData.Module());
            try
            {
                var (data, invoice) = ItalyTestData.Company();
                data.Invoices.Clear();
                invoice.IssueDate = EInvoicingKit.IssueDay;
                invoice.DueDate = EInvoicingKit.IssueDay.AddDays(30);
                var first = EInvoicingKit.Issue(data, invoice).Record!;
                var number = invoice.InvoiceNumber;
                ItalyReceipts.MarkSent(data, first, scope.Clock.GetUtcNow().UtcDateTime);
                ItalyReceipts.AddTypedReceipt(data, first, SdiTypedOutcome.Rejected, "18427093301", ["00305"], scope.Clock.GetUtcNow().UtcDateTime);
                Assert.Equal("IT01234567897_00002.xml", ItalyFiles.NextFileName(data));

                var again = EInvoiceIssuer.Resubmit(data, invoice);

                Assert.NotNull(again);
                Assert.False(again.Stopped);
                Assert.Equal(number, invoice.InvoiceNumber);
                Assert.Equal(EInvoicingKit.IssueDay, invoice.IssueDate);
                Assert.Equal("IT01234567897_00002.xml", invoice.EInvoice!.FileName);
                Assert.Equal(EInvoiceStatus.Exported, invoice.EInvoice.Status);
                Assert.Contains(invoice.EInvoice.History, h => h.Text.StartsWith("Rejected by SdI", StringComparison.Ordinal));
            }
            finally
            {
                EInvoiceModules.Override(EInvoiceCountry.Italy, null);
            }
        }
    }
}
