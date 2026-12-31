using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Romania.RomaniaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Romania;

/// <summary>The details window for a Romanian file the owner uploads in SPV: the upload index, ANAF's answer and its signed copy.</summary>
public sealed class RomaniaDetailsWindowTests : ModalViewModelTestBase
{
    private static readonly DateTime Now = new(2027, 3, 12, 10, 0, 0, DateTimeKind.Utc);
    private const string Index = "5001120362";
    private readonly List<(string Name, byte[] Content)> _saved = [];
    private (string Name, byte[] Content)? _picked;

    private EInvoiceDetailsModalViewModel Window() => new(() => Now)
    {
        SaveFile = (name, content) =>
        {
            _saved.Add((name, content));
            return Task.FromResult(true);
        },
        OpenFile = (_, _) => Task.CompletedTask,
        CopyText = _ => Task.FromResult(true),
        RenderQr = _ => null,
        RunOutbox = () => Task.CompletedTask,
        PickAnafAnswer = () => Task.FromResult(_picked)
    };

    private Invoice Exported()
    {
        Company.Settings.Company.Country = "Romania";
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Dacia Distribuție SRL", TaxNumber = "RO87654321" });
        var invoice = new Invoice
        {
            Id = "INV-1",
            InvoiceNumber = "FCT/2027/0001",
            CustomerId = "CUS-1",
            IssueDate = IssueDay,
            Total = 1573m,
            EInvoice = new EInvoiceRecord
            {
                Country = EInvoiceCountry.Romania,
                Status = EInvoiceStatus.Exported,
                Route = EInvoiceRouteKind.FileExport,
                Format = EInvoiceFormat.UblCiusRo,
                File = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"><cbc:ID xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">FCT/2027/0001</cbc:ID></Invoice>"""u8.ToArray(),
                FileName = "FCT_2027_0001.xml",
                IssuedAt = IssueDay
            }
        };
        Company.Invoices.Add(invoice);
        return invoice;
    }

    private static List<string> Keys(EInvoiceDetailsModalViewModel window) => window.Actions.Select(a => a.Key).ToList();

    private static Task Press(EInvoiceDetailsModalViewModel window, string key) => window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == key));

    [Fact]
    public async Task AValidatedFile_TakesItsUploadIndex_ThenAnafsAnswer_ThenOffersTheSignedCopy()
    {
        var invoice = Exported();
        var window = Window();
        window.Open(Company, invoice);
        Assert.Equal([EInvoiceDetailsModalViewModel.DownloadFile, EInvoiceDetailsModalViewModel.AddAnafAnswer, EInvoiceDetailsModalViewModel.AddUploadIndex], Keys(window));
        Assert.Contains("upload index", window.Sentence);

        await Press(window, EInvoiceDetailsModalViewModel.AddUploadIndex);
        Assert.True(window.IsUploadIndexPanelOpen);
        window.UploadIndex = "index 12";
        window.SaveUploadIndexCommand.Execute(null);
        Assert.Equal(EInvoiceStatus.Exported, invoice.EInvoice!.Status);
        Assert.NotNull(window.Message);

        window.UploadIndex = Index;
        window.SaveUploadIndexCommand.Execute(null);
        Assert.Equal((EInvoiceStatus.Sending, Index), (invoice.EInvoice.Status, invoice.EInvoice.Ids.AnafUploadIndex));
        Assert.False(window.IsUploadIndexPanelOpen);
        Assert.Equal([EInvoiceDetailsModalViewModel.DownloadFile, EInvoiceDetailsModalViewModel.AddAnafAnswer], Keys(window));
        Assert.Contains("SPV", window.Sentence);

        var signed = SignedZip(Index, invoice.EInvoice.File!);
        _picked = ("3001474424.zip", signed);
        await Press(window, EInvoiceDetailsModalViewModel.AddAnafAnswer);

        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice.Status);
        Assert.Contains("signed copy", window.Sentence);
        await Press(window, EInvoiceDetailsModalViewModel.DownloadSigned);
        Assert.Equal(("3001474424.zip", signed), Assert.Single(_saved));
    }

    [Fact]
    public async Task AnAnswerForAnotherUpload_IsTurnedAway()
    {
        var invoice = Exported();
        invoice.EInvoice!.Status = EInvoiceStatus.Sending;
        invoice.EInvoice.Ids.AnafUploadIndex = Index;
        var window = Window();
        window.Open(Company, invoice);
        _picked = ("1.zip", SignedZip("5009999999", invoice.EInvoice.File!));

        await Press(window, EInvoiceDetailsModalViewModel.AddAnafAnswer);

        Assert.Equal(EInvoiceStatus.Sending, invoice.EInvoice.Status);
        Assert.Equal("That answer is for a different upload.", window.Message);
    }
}
