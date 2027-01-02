using System.Text;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.MexicoCancelKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The corrective window on a stamped CFDI issuing what its buttons promise, and the details window on a CFDI the SAT cancelled.</summary>
public sealed class MexicoCancelWindowTests : ModalViewModelTestBase, IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly List<(string Name, byte[] Content)> _saved = [];
    private bool _sent;

    public MexicoCancelWindowTests() => EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);

    public new void Dispose()
    {
        _scope.Dispose();
        base.Dispose();
    }

    private Invoice Stamped()
    {
        Mexican(Company);
        return MexicoCancelKit.Stamped(Company);
    }

    private EInvoiceCorrectionModalViewModel Correction() => new(() => Today)
    {
        RunOutbox = () =>
        {
            _sent = true;
            return Task.CompletedTask;
        }
    };

    [Fact]
    public async Task CancellingInFull_SendsTheChosenMotive_WithNoReasonToGive()
    {
        var invoice = Stamped();
        var window = Correction();
        window.Open(Company, invoice, CorrectionKind.CancelInFull);
        Assert.Equal(("02", "Send the cancellation to the SAT"), (window.SatMotive?.Value, window.IssueButtonText));

        window.SatMotive = window.SatMotives.Single(m => m.Value == "03");
        await window.IssueAndSendCommand.ExecuteAsync(null);

        Assert.Null(window.ErrorMessage);
        Assert.True(_sent);
        var note = Assert.Single(Company.CorrectionNotes!);
        Assert.Equal((CorrectionNoteStatus.Issued, "03"), (note.Status, note.SatMotive));
        Assert.Equal(("03", CancelFakeFacturapi.InvoiceId), (Request(note.EInvoice!).Motive, Request(note.EInvoice!).InvoiceId));
    }

    [Fact]
    public async Task StandingPaymentComplements_StopTheCancellationInTheWindow()
    {
        var invoice = Stamped();
        PaymentWithComplement(Company, invoice);
        var window = Correction();
        window.Open(Company, invoice, CorrectionKind.CancelInFull);

        Assert.Equal(CfdiCancellationMessages.ComplementsStanding, window.SatBlockText);
        await window.IssueAndSendCommand.ExecuteAsync(null);

        Assert.Equal(CfdiCancellationMessages.ComplementsStanding, window.ErrorMessage);
        Assert.False(_sent);
        Assert.True(Company.CorrectionNotes is null or { Count: 0 });
    }

    [Fact]
    public async Task FixingDetails_CancelsUnderMotive01_AndDraftsTheReplacement()
    {
        var invoice = Stamped();
        var window = Correction();
        window.Open(Company, invoice, CorrectionKind.FixDetails);
        Assert.Equal(("01", "Stamp and send", false), (window.SatMotive?.Value, window.IssueButtonText, window.CanChooseSatMotive));

        await window.IssueAndSendCommand.ExecuteAsync(null);

        var note = Assert.Single(Company.CorrectionNotes!);
        Assert.Equal("01", note.SatMotive);
        Assert.Equal("01", Request(note.EInvoice!).Motive);
        var replacement = Company.GetInvoice(note.ReplacementInvoiceId!)!;
        Assert.Equal((InvoiceStatus.Draft, invoice.Id), (replacement.Status, replacement.EInvoiceDetails!.PrecedingInvoiceId));
        Assert.Null(replacement.EInvoice);
    }

    [Fact]
    public void ACreditNote_CarriesNoMotive()
    {
        var invoice = Stamped();
        var window = Correction();
        window.Open(Company, invoice, CorrectionKind.CancelInFull);

        window.IsCreditPart = true;

        Assert.False(window.ShowsSatCancellation);
        Assert.Null(window.Note!.SatMotive);
    }

    [Fact]
    public async Task ACfdiTheSatCancelled_ShowsAsCancelled_AndOffersItsAcuse()
    {
        var invoice = Stamped();
        var record = invoice.EInvoice!;
        record.Log(Today, FacturapiMessages.CancelRequested);
        record.Log(Today, FacturapiMessages.Cancelled);
        record.Receipts.Add(new EInvoiceReceipt { At = Today, Kind = CfdiCancellation.AcuseKind, FileName = "A-0046-acuse.xml", Content = Encoding.UTF8.GetBytes(CancelFakeFacturapi.Acuse) });
        var window = new EInvoiceDetailsModalViewModel(() => Today)
        {
            SaveFile = (name, content) =>
            {
                _saved.Add((name, content));
                return Task.FromResult(true);
            },
            RenderQr = _ => null,
            RunOutbox = () => Task.CompletedTask
        };

        window.Open(Company, invoice);

        Assert.Equal("Cancelled", window.StatusText);
        Assert.StartsWith("The SAT cancelled the CFDI on", window.Sentence);
        Assert.Equal("Cancelled with the SAT, so it stays as it is.", window.LockLine);
        var keys = window.Actions.Select(a => a.Key).ToList();
        Assert.Contains(EInvoiceDetailsModalViewModel.DownloadAcuse, keys);
        Assert.DoesNotContain(EInvoiceDetailsModalViewModel.Correct, keys);

        await window.RunCommand.ExecuteAsync(window.Actions.First(a => a.Key == EInvoiceDetailsModalViewModel.DownloadAcuse));

        Assert.Equal("A-0046-acuse.xml", Assert.Single(_saved).Name);
    }
}
