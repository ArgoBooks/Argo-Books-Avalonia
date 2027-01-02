using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Spain.SpainTestKit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>Invoices and facturas rectificativas issued through the real Spanish module, each leaving a record chained to the one before.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class VerifactuIssuingTests : IDisposable
{
    private readonly SpainScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static XElement RecordOf(VerifactuLink link) => XElement.Parse(link.Xml);

    [Fact]
    public void FirstInvoice_LeavesAnF1RecordThatStartsTheChain()
    {
        var data = Company();
        var invoice = Coffee(data);

        Issue(data, invoice);

        var record = invoice.EInvoice!;
        var link = Assert.Single(data.Verifactu!);
        var xml = RecordOf(link);
        Assert.Equal(("F2027-0001", EInvoiceFormat.Verifactu, EInvoiceStatus.WaitingToSend), (invoice.InvoiceNumber, record.Format, record.Status));
        Assert.Equal((VerifactuLinkKind.Alta, "F1", 124.00m, 1364.00m), (link.Kind, link.InvoiceType, link.CuotaTotal, link.ImporteTotal));
        Assert.Equal("S", Value(xml, "PrimerRegistro"));
        Assert.Equal("2027-03-10T10:00:00+01:00", Value(xml, "FechaHoraHusoGenRegistro"));
        Assert.Equal("TOSTADORES DEL RASTRO SL", Value(xml, "NombreRazonEmisor"));
        Assert.Equal(("B87520938", "Café Botánico S.L."), (Value(xml.Descendants().Single(e => e.Name.LocalName == "IDDestinatario"), "NIF"),
            Value(xml.Descendants().Single(e => e.Name.LocalName == "IDDestinatario"), "NombreRazon")));
        Assert.Equal(["01", "01", "S1", "10.00", "1240.00", "124.00"],
            xml.Descendants().Single(e => e.Name.LocalName == "DetalleDesglose").Elements().Select(e => e.Value));
        Assert.Equal(("CA", "06", BusinessNumber, "AB", "01"),
            (Value(xml, "CodigoPais"), Value(xml, "IDType"), Value(xml, "ID"), Value(xml, "IdSistemaInformatico"), Value(xml, "NumeroInstalacion")));
        Assert.Equal(Verifactu.AltaHuella(Nif, "F2027-0001", IssueDay, "F1", 124m, 1364m, null, "2027-03-10T10:00:00+01:00"), link.Huella);
        Assert.Equal((link.Huella, "F1", link.RecordTime), (record.Ids.Huella, record.Ids.InvoiceType, record.Ids.RecordTime));
        Assert.Equal("https://prewww2.aeat.es/wlpl/TIKE-CONT/ValidarQR?nif=B82417692&numserie=F2027-0001&fecha=10-03-2027&importe=1364.00", record.Ids.QrUrl);
        Assert.Equal(link.Xml, Encoding.UTF8.GetString(record.File!));
        Assert.Equal("F2027-0001.xml", record.FileName);
        Assert.Equal(link.Huella, data.Settings.EInvoicing!.Spain!.LastHuella);
        Assert.Empty(VerifactuSchemas.Validate(xml));
    }

    [Fact]
    public void NextInvoice_QuotesTheRecordBeforeIt()
    {
        var data = Company();
        Issue(data, Coffee(data, "INV-1"));
        _scope.Clock.Advance(TimeSpan.FromMinutes(5));

        Issue(data, Coffee(data, "INV-2", kilos: 15.5m, customer: Tostada));

        var (first, second) = (data.Verifactu![0], data.Verifactu[1]);
        var previous = RecordOf(second).Descendants().Single(e => e.Name.LocalName == "RegistroAnterior");
        Assert.Equal([Nif, "F2027-0001", "10-03-2027", first.Huella], previous.Elements().Select(e => e.Value));
        Assert.Equal(first.Huella, second.PreviousHuella);
        Assert.Equal("2027-03-10T10:05:00+01:00", second.RecordTime);
        Assert.True(VerifactuChain.IsUnbroken(data));
        Assert.Empty(VerifactuSchemas.Validate(RecordOf(second)));
    }

    [Fact]
    public void AnAbandonedIssue_LeavesNothingOnTheChain()
    {
        var data = Company();
        var issue = EInvoiceIssuer.Begin(data, Coffee(data))!;

        issue.Abandon();

        Assert.Null(data.Verifactu);
    }

    [Fact]
    public void RecordMadeWhileAnotherWasIssued_IsChainedAgainBeforeItJoins()
    {
        var data = Company();
        var late = Coffee(data, "INV-1");
        var lateIssue = EInvoiceIssuer.Begin(data, late)!;
        Issue(data, Coffee(data, "INV-2", customer: Tostada));
        late.Status = InvoiceStatus.Sent;
        data.Invoices.Add(late);

        lateIssue.Complete();

        Assert.Equal(data.Verifactu![0].Huella, data.Verifactu[1].PreviousHuella);
        Assert.Equal(data.Verifactu[1].Huella, late.EInvoice!.Ids.Huella);
        Assert.True(VerifactuChain.IsUnbroken(data));
    }

    [Fact]
    public void ChangingAStoredRecord_ShowsAsABreakInTheChain()
    {
        var data = Company();
        Issue(data, Coffee(data, "INV-1"));
        Issue(data, Coffee(data, "INV-2"));

        data.Verifactu![0].ImporteTotal = 1000m;

        Assert.Same(data.Verifactu[0], VerifactuChain.FirstBreak(data));
    }

    [Fact]
    public void WithoutTheProducersIdNumber_NoRecordIsMade()
    {
        using var _ = new ProducerIdOff();
        var data = Company();

        var issue = EInvoiceIssuer.Begin(data, Coffee(data))!;

        Assert.True(issue.Stopped);
        var problem = Assert.Single(issue.Problems, p => p.Code == "ARGO-ES-PRODUCER");
        Assert.Equal((SpainModule.NotAvailableYet, 0, (Core.EInvoicing.Records.EInvoiceFieldRef?)null), (problem.Meaning, problem.WhatToDo.Count, problem.Field));
    }

    [Fact]
    public void TheInstallationNumber_IsMadeOnceForTheCompanyFile_AndKeptFromThenOn()
    {
        var data = Company();
        var settings = data.Settings.EInvoicing!.Spain!;
        settings.InstallationNumber = null;

        var number = VerifactuInstallation.Number(data);

        Assert.Matches("^AB-[0-9A-F]{12}$", number);
        Assert.Equal((number, number), (settings.InstallationNumber, VerifactuInstallation.Number(data)));
        Issue(data, Coffee(data));
        Assert.Equal(number, Value(RecordOf(data.Verifactu!.Single()), "NumeroInstalacion"));
    }

    [Fact]
    public void ARectificativaWithIrpf_MovesTheWithholding_SoTheCustomerOwesWhatIsLeft()
    {
        var data = Company();
        data.Settings.Company.Spain = new CompanySpain
        {
            IncomeTax = SpainIncomeTax.DirectSimplified, Professional = true, NewProfessional = true, ActivityStart = new DateTime(2026, 1, 1)
        };
        Customer(data, "CUS-ES-20", "Editorial Mar de Fons S.L.", "B46921474", "Carrer de la Pau, 3", "46002", withholds: true);
        var invoice = Draft(data, "INV-IRPF", "CUS-ES-20", IssueDay, Line("Diseño de cubierta", 1m, 1000m, "ES:standard"));
        Issue(data, invoice);
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        Assert.Equal((70m, 1140m), (invoice.Spain!.IrpfAmount, invoice.Balance));
        _scope.Clock.Advance(TimeSpan.FromHours(1));

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After![0].UnitPrice = 900m;
        note.ReasonText = "Descuento acordado.";
        EInvoiceCorrections.Issue(data, invoice, note);

        Assert.Equal((121m, -7m), (note.Total, note.IrpfChange));
        Assert.Equal((63m, 1026m), (invoice.Spain.Withheld, invoice.Balance));
        var form = SpainReturns.Build(data, new SpainPeriod(SpainModel.M130, 2027, 1), new SpainBooks.English());
        Assert.Equal(63m, form.Sections.SelectMany(x => x.Lines).SelectMany(l => l.Boxes).First(b => b?.Number == "06")!.Value);
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
            .RenderCorrectionNote(note, invoice, InvoiceTemplateFactory.TemplateOf(invoice, data), data, "€");
        Assert.Contains("IRPF 7", html);

        data.Payments.Add(new Core.Models.Transactions.Payment
        {
            Id = "PAY-IRPF", InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = IssueDay, Amount = 1026m, OriginalCurrency = "EUR"
        });
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        Assert.True(invoice.IsPaidInFull);
    }

    [Fact]
    public void AFullyPaidInvoiceWithIrpf_RefundsTheCreditLessTheWithholdingItFrees()
    {
        var data = Company();
        data.Settings.Company.Spain = new CompanySpain
        {
            IncomeTax = SpainIncomeTax.DirectSimplified, Professional = true, NewProfessional = true, ActivityStart = new DateTime(2026, 1, 1)
        };
        Customer(data, "CUS-ES-20", "Editorial Mar de Fons S.L.", "B46921474", "Carrer de la Pau, 3", "46002", withholds: true);
        var invoice = Draft(data, "INV-IRPF", "CUS-ES-20", IssueDay, Line("Diseño de cubierta", 1m, 1000m, "ES:standard"));
        Issue(data, invoice);
        data.Payments.Add(new Core.Models.Transactions.Payment
        {
            Id = "PAY-IRPF", InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = IssueDay, Amount = 1140m, OriginalCurrency = "EUR"
        });
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        _scope.Clock.Advance(TimeSpan.FromHours(1));

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After![0].UnitPrice = 900m;
        note.ReasonText = "Descuento acordado.";
        note.Settlement = CorrectionNoteSettlement.RefundNow;
        EInvoiceCorrections.Issue(data, invoice, note);

        var refund = data.Payments.Single(p => p.Id == note.RefundPaymentId);
        var credit = data.Payments.Single(p => p.Id == note.CreditPaymentId);
        Assert.Equal((-114m, -7m), (refund.Amount, credit.Amount));
        Assert.Equal(0m, invoice.Balance);
        Assert.True(invoice.IsPaidInFull);
    }

    [Fact]
    public void WithoutACertificate_TheInvoiceIsStopped_BeforeItGetsANumber()
    {
        var data = Company(certificate: false);
        var invoice = Coffee(data);

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.True(issue.Stopped);
        Assert.Equal(["ARGO-ES-CERTIFICATE"], issue.Problems.Select(p => p.Code));
        Assert.Null(data.Verifactu);
    }

    [Fact]
    public void CustomerWithoutANif_UnderTheLimit_GetsASimplifiedF2WithoutRecipient()
    {
        var data = Company();
        data.Customers.Add(new Core.Models.Entities.Customer { Id = "CUS-WALKIN", Name = "Cliente de mostrador" });

        Issue(data, Coffee(data, kilos: 5m, customer: "CUS-WALKIN"));

        var xml = RecordOf(data.Verifactu!.Single());
        Assert.Equal("F2", Value(xml, "TipoFactura"));
        Assert.Null(Value(xml, "Destinatarios"));
        Assert.Empty(VerifactuSchemas.Validate(xml));
    }

    [Fact]
    public void RectifyingInvoice_IsAnR1ByDifferences_QuotingTheInvoiceItCorrects()
    {
        var data = Company();
        var invoice = Coffee(data);
        Issue(data, invoice);
        _scope.Clock.Advance(TimeSpan.FromHours(1));

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After![0].Quantity = 60m;
        note.ReasonText = "Dos kilos devueltos.";
        var corrected = EInvoiceCorrections.Issue(data, invoice, note);

        Assert.False(corrected.Issue.Stopped, string.Join(", ", corrected.Issue.Problems.Select(p => p.Code)));
        var link = data.Verifactu![1];
        var xml = RecordOf(link);
        Assert.Equal(("R2027-0001", "R1", -44.00m), (note.Number, link.InvoiceType, link.ImporteTotal));
        Assert.Equal("I", Value(xml, "TipoRectificativa"));
        var rectified = xml.Descendants().Single(e => e.Name.LocalName == "IDFacturaRectificada");
        Assert.Equal([Nif, "F2027-0001", "10-03-2027"], rectified.Elements().Select(e => e.Value));
        Assert.Equal(["-40.00", "-4.00"], new[] { Value(xml, "BaseImponibleOimporteNoSujeto")!, Value(xml, "CuotaRepercutida")! });
        Assert.StartsWith("Rectificación de la factura F2027-0001", Value(xml, "DescripcionOperacion"));
        Assert.Equal(data.Verifactu[0].Huella, link.PreviousHuella);
        Assert.Empty(VerifactuSchemas.Validate(xml));
    }

    [Fact]
    public void TheChain_IsSavedAndReadBackWithEveryField()
    {
        var data = Company();
        Issue(data, Coffee(data, "INV-1"));
        Issue(data, Coffee(data, "INV-2"));

        var json = JsonSerializer.Serialize(data.Verifactu, FileService.JsonOptions);
        data.Verifactu = JsonSerializer.Deserialize<List<VerifactuLink>>(json, FileService.JsonOptions);

        Assert.True(VerifactuChain.IsUnbroken(data));
        var link = data.Verifactu![1];
        Assert.Equal((VerifactuLinkKind.Alta, "INV-2", EInvoiceDocumentKind.Invoice, "F1", 1364m, VerifactuLinkStatus.Waiting, EInvoiceEnvironment.Test),
            (link.Kind, link.DocumentId, link.DocumentKind, link.InvoiceType, link.ImporteTotal, link.Status, link.Environment));
        Assert.Equal(IssueDay, link.IssueDate);
    }

    private sealed class ProducerIdOff : IDisposable
    {
        private readonly string? _was = VerifactuDeclaration.ProducerIdNumber;

        public ProducerIdOff() => VerifactuDeclaration.ProducerIdNumber = null;

        public void Dispose() => VerifactuDeclaration.ProducerIdNumber = _was;
    }
}
