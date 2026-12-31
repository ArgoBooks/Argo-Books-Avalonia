using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.MexicoCancelKit;
using Says = ArgoBooks.Core.EInvoicing.Mexican.CfdiCancellationMessages;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>What stops a cancellation before it goes to the SAT, and the request file it is sent as.</summary>
public sealed class MexicoCancelChecksTests
{
    private static (CorrectionNote Note, EInvoiceDocument Document) Cancellation(CompanyData data, Invoice invoice, CorrectionKind kind = CorrectionKind.CancelInFull,
        string? motive = null, DateTime? date = null, string number = "A-0046")
    {
        var note = Note(data, invoice, kind, motive, date);
        note.Id = number;
        note.Number = number;
        (data.CorrectionNotes ??= []).Add(note);
        return (note, new EInvoiceDocument { Number = number, TypeCode = EInvoiceTypeCodes.CreditNote });
    }

    private static List<string> Meanings(CompanyData data, EInvoiceDocument document) => CfdiCancellation.Check(data, document).Select(p => p.Meaning).ToList();

    [Theory]
    [InlineData(null)]
    [InlineData("02")]
    [InlineData("03")]
    public void ACancellationInFull_WithMotive02Or03_GoesAhead(string? motive)
    {
        var data = Company();
        var (_, document) = Cancellation(data, Stamped(data), motive: motive);

        Assert.Empty(CfdiCancellation.Check(data, document));
    }

    [Fact]
    public void StandingPaymentComplements_StopTheCancellation()
    {
        var data = Company();
        var invoice = Stamped(data);
        PaymentWithComplement(data, invoice);
        var (_, document) = Cancellation(data, invoice);

        var problem = Assert.Single(CfdiCancellation.Check(data, document));

        Assert.Equal((EInvoiceProblemSource.Check, "ARGO-MX-COMPLEMENTS", Says.ComplementsStanding), (problem.Source, problem.Code, problem.Meaning));
        Assert.Equal("This invoice has payments with payment complements. Cancel those complements first, then cancel the invoice.", Says.ComplementsStanding);
    }

    [Fact]
    public void CancelledOrRefusedPaymentComplements_DontStopIt()
    {
        var data = Company();
        var invoice = Stamped(data);
        PaymentWithComplement(data, invoice).EInvoice!.Log(Today, FacturapiMessages.Cancelled);
        var refused = PaymentWithComplement(data, invoice, EInvoiceStatus.Rejected);
        refused.Id = "PAY-2";
        var (_, document) = Cancellation(data, invoice);

        Assert.Empty(CfdiCancellation.Check(data, document));
    }

    [Fact]
    public void Motive01_IsOnlyForAReplacement()
    {
        var data = Company();
        var invoice = Stamped(data);
        var (_, inFull) = Cancellation(data, invoice, motive: "01");

        Assert.Equal([Says.MotiveOneOnlyForReplacing], Meanings(data, inFull));

        var other = Company();
        var (note, replacing) = Cancellation(other, Stamped(other), CorrectionKind.FixDetails, motive: "03");
        Assert.Empty(CfdiCancellation.Check(other, replacing));
        Assert.Equal("01", CfdiCancellation.MotiveOf(note));
    }

    [Fact]
    public void AMotiveTheSatDoesntHave_IsStopped()
    {
        var data = Company();
        var (_, document) = Cancellation(data, Stamped(data), motive: "05");

        var problem = Assert.Single(CfdiCancellation.Check(data, document));

        Assert.Equal((Says.MotiveUnknown, "SatMotive"), (problem.Meaning, problem.Field?.Name));
    }

    [Fact]
    public void Motive04_IsOnlyForAGlobalInvoiceToTheGeneralPublic()
    {
        var data = Company();
        var (_, named) = Cancellation(data, Stamped(data), motive: "04");
        Assert.Equal([Says.MotiveFourOnlyForGlobal], Meanings(data, named));

        var global = Company();
        var (_, toPublic) = Cancellation(global, Stamped(global, customer: "CUS-GP"), motive: "04");
        Assert.Empty(CfdiCancellation.Check(global, toPublic));
    }

    [Fact]
    public void AfterTheSatsLastDay_TheCancellationIsStopped()
    {
        var data = Company();
        var invoice = Stamped(data);
        var (_, lastDay) = Cancellation(data, invoice, date: new DateTime(2028, 3, 31));
        Assert.Empty(CfdiCancellation.Check(data, lastDay));

        var (_, dayAfter) = Cancellation(data, invoice, date: new DateTime(2028, 4, 1), number: "A-0047");
        var problem = Assert.Single(CfdiCancellation.Check(data, dayAfter));
        Assert.Equal((Says.DeadlinePassed, Says.DeadlinePassedStep), (problem.Meaning, problem.WhatToDo.Single()));
    }

    [Fact]
    public void APersonsCfdi_CanBeCancelledThroughApril()
    {
        var data = Company(sellerRfc: "CACX7605101P8");
        var (_, document) = Cancellation(data, Stamped(data), date: new DateTime(2028, 4, 30));

        Assert.Empty(CfdiCancellation.Check(data, document));
    }

    [Fact]
    public void AnInvoiceWithNoFolioFiscal_HasNothingToCancel()
    {
        var data = Company();
        var invoice = Stamped(data);
        invoice.EInvoice!.Ids.Uuid = null;
        var (_, document) = Cancellation(data, invoice);

        Assert.Equal([Says.NotStamped], Meanings(data, document));
    }

    [Fact]
    public void ASecondCancellation_IsStoppedWhileTheFirstIsWithTheSat_AndGoesOnceItWasRefused()
    {
        var data = Company();
        var invoice = Stamped(data);
        var (first, _) = Cancellation(data, invoice);
        first.Status = CorrectionNoteStatus.Issued;
        first.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Mexico, Status = EInvoiceStatus.Sending };
        var (_, second) = Cancellation(data, invoice, number: "A-0047");

        Assert.Equal([Says.AlreadyCancelling], Meanings(data, second));

        first.EInvoice.Status = EInvoiceStatus.Rejected;
        Assert.Empty(CfdiCancellation.Check(data, second));
    }

    [Fact]
    public void AnInvoiceTheSatCancelled_CantBeCancelledAgain()
    {
        var data = Company();
        var invoice = Stamped(data);
        invoice.EInvoice!.Log(Today, FacturapiMessages.Cancelled);
        var (_, document) = Cancellation(data, invoice);

        Assert.Equal([Says.AlreadyCancelled], Meanings(data, document));
    }

    [Theory]
    [InlineData(CorrectionKind.CancelInFull, null, "02")]
    [InlineData(CorrectionKind.CancelInFull, "03", "03")]
    [InlineData(CorrectionKind.FixDetails, null, "01")]
    public void TheRequestFile_HoldsFacturapisIdAndTheMotive(CorrectionKind kind, string? motive, string expected)
    {
        var data = Company();
        var (_, document) = Cancellation(data, Stamped(data), kind, motive);
        var record = new EInvoiceRecord { Ids = new EInvoiceIdentifiers { FacturapiId = "left from the last try" } };

        var file = CfdiCancellation.Write(data, document, record);

        Assert.Equal(("A-0046-cancelacion.json", EInvoiceFormat.Cfdi40, "application/json"), (file.FileName, file.Format, file.MediaType));
        Assert.Equal($$"""{"invoice_id":"{{CancelFakeFacturapi.InvoiceId}}","motive":"{{expected}}"}""", System.Text.Encoding.UTF8.GetString(file.Content));
        Assert.Null(record.Ids.FacturapiId);
        var request = CfdiCancellationRequest.Read(file.Content)!;
        Assert.Equal($"/invoices/{CancelFakeFacturapi.InvoiceId}?motive={expected}", request.Path);
    }
}
