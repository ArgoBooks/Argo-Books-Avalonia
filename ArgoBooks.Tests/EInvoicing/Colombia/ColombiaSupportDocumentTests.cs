using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Colombia.ColombiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

/// <summary>The documento soporte for a purchase from someone who doesn't invoice, numbered from its own DIAN resolution.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ColombiaSupportDocumentTests : IDisposable
{
    private readonly ColombiaScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Issue_NumbersItFromTheSupportResolutionAndQueuesItForDian()
    {
        var data = Company();
        var moras = DataicoPayloadTests.Purchase(data);

        var issue = EInvoiceIssuer.IssueSupportDocument(data, moras, new DateTime(2027, 1, 26))!;

        Assert.False(issue.Stopped);
        Assert.Equal(("05", "DSHL46", EInvoiceStatus.WaitingToSend), (moras.SelfInvoice!.DocumentType, moras.SelfInvoice.Number, moras.SelfInvoice.Record!.Status));
        Assert.Equal(47, data.Settings.EInvoicing!.Colombia!.Resolutions.Single(r => r.Document == DianResolutionKind.SupportDocument).Next);
        Assert.Single(data.EInvoiceOutbox!, i => i.DocumentId == moras.Id);
        Assert.Equal("DSHL46.json", moras.SelfInvoice.Record.FileName);
    }

    [Fact]
    public void Issue_StoppedByAMissingCedula_KeepsTheNumberFreeAndOffersItAgain()
    {
        var data = Company();
        data.Suppliers.Single().TaxNumber = string.Empty;
        var moras = DataicoPayloadTests.Purchase(data);

        var issue = EInvoiceIssuer.IssueSupportDocument(data, moras, new DateTime(2027, 1, 26))!;

        Assert.True(issue.Stopped);
        Assert.Equal("ARGO-CO-SELLER-ID", Assert.Single(issue.Problems).Code);
        Assert.Null(moras.SelfInvoice);
        Assert.Equal(46, data.Settings.EInvoicing!.Colombia!.Resolutions.Single(r => r.Document == DianResolutionKind.SupportDocument).Next);
        Assert.True(EInvoiceIssuer.SupportDocumentApplies(data, moras));
    }

    [Fact]
    public void Issue_WithNoSupportResolutionLeft_SaysSo()
    {
        var data = Company();
        data.Settings.EInvoicing!.Colombia!.Resolutions.RemoveAll(r => r.Document == DianResolutionKind.SupportDocument);
        var moras = DataicoPayloadTests.Purchase(data);

        var issue = EInvoiceIssuer.IssueSupportDocument(data, moras, new DateTime(2027, 1, 26))!;

        Assert.Equal("ARGO-CO-RESOLUTION", Assert.Single(issue.Problems).Code);
    }
}
