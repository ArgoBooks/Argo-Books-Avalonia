using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The details window's Download XML for a Mexican CFDI: the stamped XML from the "CFDI" receipt, and nothing before stamping.</summary>
[Collection("ModalViewModels")]
public sealed class MexicoPrintDownloadTests : ModalViewModelTestBase
{
    private const string Request = """{"customer":"cus_1","use":"G03","payment_form":"03","payment_method":"PUE"}""";

    private readonly List<(string Name, byte[] Content)> _saved = [];

    private EInvoiceDetailsModalViewModel Window() => new(() => new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc))
    {
        SaveFile = (name, content) =>
        {
            _saved.Add((name, content));
            return Task.FromResult(true);
        },
        OpenFile = (_, _) => Task.CompletedTask,
        CopyText = _ => Task.FromResult(true),
        RenderQr = _ => null,
        RunOutbox = () => Task.CompletedTask
    };

    private Invoice Issued(EInvoiceStatus status)
    {
        Company.Settings.Company.Country = "Mexico";
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Tequilera Los Altos, S.A. de C.V.", TaxNumber = "URE180429TM6" });
        var invoice = new Invoice
        {
            Id = "INV-41",
            InvoiceNumber = "A-0041",
            CustomerId = "CUS-1",
            IssueDate = new DateTime(2026, 12, 14),
            DueDate = new DateTime(2027, 1, 13),
            OriginalCurrency = "MXN",
            Total = 58000m,
            EInvoice = new EInvoiceRecord
            {
                Country = EInvoiceCountry.Mexico,
                Format = EInvoiceFormat.Cfdi40,
                Route = EInvoiceRouteKind.Provider,
                Status = status,
                File = System.Text.Encoding.UTF8.GetBytes(Request),
                FileName = "A-0041.json",
                IssuedAt = new DateTime(2026, 12, 14, 17, 31, 40, DateTimeKind.Utc)
            }
        };
        Company.Invoices.Add(invoice);
        return invoice;
    }

    private static void Stamp(EInvoiceRecord record, string fileName = "A-0041.xml")
    {
        record.Status = EInvoiceStatus.Accepted;
        record.Ids.Uuid = MexicoPrintStampTests.Uuid;
        record.Receipts.Add(new EInvoiceReceipt { Kind = CfdiStamp.ReceiptKind, FileName = fileName, Content = MexicoPrintStampTests.Fixture() });
    }

    [Fact]
    public async Task AStampedCfdi_DownloadsTheStampedXml_NotTheRequestSent()
    {
        var invoice = Issued(EInvoiceStatus.Sending);
        Stamp(invoice.EInvoice!);
        var window = Window();
        window.Open(Company, invoice);

        var download = Assert.Single(window.Actions, a => a.Key == EInvoiceDetailsModalViewModel.DownloadFile);
        Assert.Equal("Download XML", download.Text);
        await window.RunCommand.ExecuteAsync(download);

        var (name, content) = Assert.Single(_saved);
        Assert.Equal("A-0041.xml", name);
        Assert.Equal(MexicoPrintStampTests.Fixture(), content);
    }

    [Theory]
    [InlineData(EInvoiceStatus.WaitingToSend)]
    [InlineData(EInvoiceStatus.Sending)]
    [InlineData(EInvoiceStatus.Rejected)]
    public void BeforeStamping_NoDownloadIsOffered(EInvoiceStatus status)
    {
        var invoice = Issued(status);
        var window = Window();

        window.Open(Company, invoice);

        Assert.DoesNotContain(window.Actions, a => a.Key == EInvoiceDetailsModalViewModel.DownloadFile);
        Assert.Null(EInvoiceDetailsModalViewModel.DownloadOf(invoice.EInvoice));
    }

    [Fact]
    public async Task ACorrectiveCfdi_SavesItsStampedXml_UnderTheFolioFiscalWhenTheReceiptHasNoName()
    {
        var invoice = Issued(EInvoiceStatus.Sending);
        Stamp(invoice.EInvoice!, fileName: "");

        Assert.True(await Window().SaveFileAsync(invoice.EInvoice!));

        Assert.Equal($"{MexicoPrintStampTests.Uuid}.xml", Assert.Single(_saved).Name);
    }

    [Fact]
    public void AnotherCountry_StillDownloadsTheFileItSent()
    {
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Poland, File = [1, 2, 3], FileName = "FV-1.xml" };
        record.Receipts.Add(new EInvoiceReceipt { Kind = CfdiStamp.ReceiptKind, FileName = "other.xml", Content = [9] });

        var (name, content) = EInvoiceDetailsModalViewModel.DownloadOf(record)!.Value;
        Assert.Equal("FV-1.xml", name);
        Assert.Same(record.File, content);
    }
}
