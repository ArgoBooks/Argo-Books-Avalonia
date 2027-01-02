using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Pakistani;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Pakistan.PakistanTestKit;

namespace ArgoBooks.Tests.EInvoicing.Pakistan;

/// <summary>What stops an invoice before it reaches FBR, how debit notes are numbered and posted, and what Annex-C and Annex-I list.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class PakistanModuleTests : IDisposable
{
    private readonly PakistanScope _scope = new();
    private readonly FakePral _pral = new();

    public void Dispose() => _scope.Dispose();

    private static List<string> Stopped(Core.Data.CompanyData data, Invoice invoice)
    {
        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        Assert.True(issue.Stopped);
        return [.. issue.Problems.Select(p => p.Code)];
    }

    [Fact]
    public void AnInvoiceFbrWouldTake_GoesThroughTheChecks_WithoutBeingSaved()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 4000));

        var issue = EInvoiceIssuer.Begin(data, invoice)!;

        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        Assert.Equal(("STI-2027-0001.json", EInvoiceFormat.FbrDigitalInvoice), (issue.File!.FileName, issue.File.Format));
        Assert.DoesNotContain(invoice, data.Invoices);
    }

    [Fact]
    public void ARegisteredBuyerWithoutAProperNtn_IsStopped()
    {
        var data = Company();
        data.GetCustomer(Seaview)!.TaxNumber = "51724";

        Assert.Contains("ARGO-PK-BUYER-NTN", Stopped(data, Draft(data, Seaview, IssueDay, Line(data, Drill, 100))));
    }

    [Fact]
    public void ALineWithoutAnHsCode_IsStopped_PointingAtItsProduct()
    {
        var data = Company();
        var line = Line(data, Drill, 100);
        line.HsnCode = null;

        var problem = EInvoiceIssuer.Begin(data, Draft(data, Seaview, IssueDay, Line(data, Lawn, 10), line))!.Problems.Single(p => p.Code == "ARGO-PK-HS");

        Assert.Equal((EInvoiceFieldTarget.Product, (int?)1), (problem.Field!.Target, problem.Field.LineIndex));
    }

    [Fact]
    public void AUnitFbrDoesNotTakeForTheHsCode_IsStopped()
    {
        var data = Company();
        data.Settings.EInvoicing!.Pakistan!.HsUnits["5209.3200"] = ["KG"];

        Assert.Contains("ARGO-PK-UNIT-HS", Stopped(data, Draft(data, Seaview, IssueDay, Line(data, Drill, 100))));
    }

    [Fact]
    public void ADiscountOnTheWholeInvoice_IsStopped_BecauseFbrTakesThemOnlyOnLines()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        invoice.DiscountAmount = 500m;

        Assert.Contains("ARGO-PK-EXTRAS", Stopped(data, invoice));
    }

    [Fact]
    public void TaxThatDiffersFromWhatFbrWillBeTold_IsStopped()
    {
        var data = Company();
        var line = Line(data, Lawn, 300);
        line.TaxCodeId = "PK:standard";

        Assert.Contains("ARGO-PK-TAX", Stopped(data, Draft(data, Bilal, IssueDay, line)));
    }

    [Fact]
    public void AReducedRate_NeedsTheRateAndTheSchedule()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        invoice.Pakistan!.SaleType = FbrDigitalInvoicing.ReducedSaleType;

        var codes = Stopped(data, invoice);

        Assert.Contains("ARGO-PK-RATE", codes);
        Assert.Contains("ARGO-PK-SRO", codes);
    }

    [Fact]
    public void ThirdScheduleGoods_NeedTheRetailPrice()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        invoice.Pakistan!.SaleType = FbrDigitalInvoicing.ThirdScheduleSaleType;

        Assert.Contains("ARGO-PK-RETAIL", Stopped(data, invoice));
    }

    [Fact]
    public void WithoutTheTokenForTheEnvironment_NothingIsPosted()
    {
        var data = Company();
        data.Settings.EInvoicing!.Credentials.FbrProductionToken = null;

        Assert.Contains("ARGO-PK-TOKEN", Stopped(data, Draft(data, Seaview, IssueDay, Line(data, Drill, 100))));
    }

    [Fact]
    public void AnInvoiceDatedAfterTodayInLahore_IsStopped()
    {
        var data = Company();

        Assert.Contains("ARGO-PK-DATE", Stopped(data, Draft(data, Seaview, IssueDay.AddDays(1), Line(data, Drill, 100))));
    }

    [Fact]
    public void ADebitNote_MustCiteAPostedInvoice_AndComeWithin180Days()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, new DateTime(2026, 7, 1), Line(data, Drill, 100));
        var note = new CorrectionNote
        {
            Kind = DocumentKind.CreditNote, Date = IssueDay, Before = [invoice.LineItems[0].Clone()], After = [Line(data, Drill, 90)]
        };

        var codes = PakistanModule.Check(data, invoice, note).Select(p => p.Code).ToList();

        Assert.Contains("ARGO-PK-REFERENCE", codes);
        Assert.Contains("ARGO-PK-180", codes);
        Assert.Contains("ARGO-PK-REMARKS", codes);
    }

    [Fact]
    public async Task ADebitNote_TakesItsOwnSeries_AndIsPostedCitingTheInvoicesFbrNumber()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 1000));
        await IssueAsync(data, invoice, _pral);
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After!.Single().Quantity = 850;
        note.FbrReason = "Goods returned";

        var issued = EInvoiceCorrections.Issue(data, invoice, note, SalesTaxRulesService.Shared);
        await new EInvoiceOutboxService(_scope.Clock, new HttpClient(_pral)).RunAsync(data);

        Assert.False(issued.Issue.Stopped, string.Join(", ", issued.Issue.Problems.Select(p => p.Code)));
        Assert.Equal("DN-2027-0001", note.Number);
        var post = _pral.Posts.Last().Body;
        Assert.Contains("\"invoiceType\": \"Debit Note\"", post);
        Assert.Contains($"\"invoiceRefNo\": \"{FakePral.Number}\"", post);
        Assert.Contains("\"quantity\": 150", post);
        Assert.Equal(EInvoiceStatus.Accepted, note.EInvoice!.Status);
    }

    [Fact]
    public async Task ChargingMore_GoesAsTheNextSalesTaxInvoice()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 1000));
        await IssueAsync(data, invoice, _pral);
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.ChargeMore, IssueDay);
        note.After!.Single().Quantity = 1100;

        EInvoiceCorrections.Issue(data, invoice, note, SalesTaxRulesService.Shared);

        Assert.Equal("STI-2027-0002", note.Number);
        var body = System.Text.Encoding.UTF8.GetString(note.EInvoice!.File!);
        Assert.Contains("\"invoiceType\": \"Sale Invoice\"", body);
        Assert.Contains("\"quantity\": 100", body);
    }

    [Fact]
    public async Task AnnexC_ListsThePostedLines_LeavesOutOnesCancelledInIris_AndCountsTheUnposted()
    {
        var data = Company();
        var kept = Draft(data, Seaview, IssueDay, Line(data, Drill, 4000));
        var cancelled = Draft(data, Bilal, IssueDay, Line(data, Lawn, 300));
        var refused = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 100));
        await IssueAsync(data, kept, _pral);
        await IssueAsync(data, cancelled, _pral);
        _pral.Overrides.Enqueue(() => FakePral.Json(FakePral.HeaderRefused("0106", "The Buyer is not registered for sales tax.")));
        await IssueAsync(data, refused, _pral);
        cancelled.EInvoice!.Ids.FbrCancelledInIrisAt = new DateTime(2027, 2, 7);

        var annex = FbrAnnexC.For(data, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28));

        var row = Assert.Single(annex.Rows);
        Assert.Equal((FakePral.Number, 1_384_000m, 249_120m), (row.InvoiceNumber, row.Value, row.SalesTax));
        Assert.Equal(1, annex.NotPosted);
    }

    [Fact]
    public async Task AnnexI_ListsTheMonthsDebitNotes()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 1000));
        await IssueAsync(data, invoice, _pral);
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After!.Single().Quantity = 850;
        note.FbrReason = "Goods returned";
        EInvoiceCorrections.Issue(data, invoice, note, SalesTaxRulesService.Shared);
        await new EInvoiceOutboxService(_scope.Clock, new HttpClient(_pral)).RunAsync(data);

        var annex = FbrAnnexI.For(data, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28));

        var row = Assert.Single(annex.Rows);
        Assert.Equal(("DN-2027-0001", FakePral.Number, 42_750m, 7_695m), (row.NoteNumber, row.OriginalFbrNumber, row.Value, row.SalesTax));
        Assert.Empty(FbrAnnexI.For(data, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31)).Rows);
    }

    [Fact]
    public async Task ANoteWhoseTaxDiffersFromWhatFbrWillBeTold_IsStopped()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 1000));
        await IssueAsync(data, invoice, _pral);
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After!.Single().Quantity = 850;
        note.FbrReason = "Goods returned";
        CorrectionNotes.FigureCorrection(data, invoice, note, SalesTaxRulesService.Shared);

        Assert.DoesNotContain("ARGO-PK-TAX", PakistanModule.Check(data, invoice, note).Select(p => p.Code));

        note.Tax -= 100m;
        Assert.Contains("ARGO-PK-TAX", PakistanModule.Check(data, invoice, note).Select(p => p.Code));
    }

    [Fact]
    public async Task ASandboxPost_PrintsAsNotPosted_AndCountsAsNotPostedInAnnexC()
    {
        var data = Company(production: false);
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        await IssueAsync(data, invoice, _pral);

        var page = FbrInvoiceHtml.Render(data, invoice);
        var annex = FbrAnnexC.For(data, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28));

        Assert.Equal((EInvoiceStatus.Accepted, EInvoiceEnvironment.Test), (invoice.EInvoice!.Status, invoice.EInvoice.Environment));
        Assert.Contains("FBR SANDBOX TEST", page);
        Assert.DoesNotContain(FakePral.Number, page);
        Assert.DoesNotContain("Posted to FBR Digital Invoicing", page);
        Assert.Empty(annex.Rows);
        Assert.Equal(1, annex.NotPosted);
    }

    [Fact]
    public async Task AnnexC_ListsAChargeOnTop_AndDoesNotCountAWithdrawnInvoice()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 1000));
        await IssueAsync(data, invoice, _pral);
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.ChargeMore, IssueDay);
        note.After!.Single().Quantity = 1100;
        EInvoiceCorrections.Issue(data, invoice, note, SalesTaxRulesService.Shared);
        await new EInvoiceOutboxService(_scope.Clock, new HttpClient(_pral)).RunAsync(data);
        var withdrawn = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        withdrawn.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Pakistan, Status = EInvoiceStatus.NotNeeded };
        data.Invoices.Add(withdrawn);

        var annex = FbrAnnexC.For(data, new DateTime(2027, 2, 1), new DateTime(2027, 2, 28));

        Assert.Equal(EInvoiceStatus.Accepted, note.EInvoice!.Status);
        Assert.Equal([(285_000m, 51_300m), (28_500m, 5_130m)], annex.Rows.Select(r => (r.Value, r.SalesTax)));
        Assert.Equal((FbrDigitalInvoicing.SaleInvoiceType, 100m), (annex.Rows[1].InvoiceType, annex.Rows[1].Quantity));
        Assert.Equal(0, annex.NotPosted);
    }

    [Fact]
    public async Task Str7Row16_IsWhatBuyersWithheld_OnPostedInvoicesThatStand()
    {
        var data = Company();
        var posted = Draft(data, Seaview, IssueDay, Line(data, Drill, 1000));
        posted.Pakistan!.Withheld = 1m;
        await IssueAsync(data, posted, _pral);
        var cancelled = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 100));
        cancelled.Pakistan!.Withheld = 1m;
        await IssueAsync(data, cancelled, _pral);
        cancelled.EInvoice!.Ids.FbrCancelledInIrisAt = new DateTime(2027, 2, 7);
        var draft = Draft(data, Seaview, IssueDay, Line(data, Drill, 500));
        draft.Pakistan!.Withheld = 31_140m;
        data.Invoices.Add(draft);

        var form = SalesTaxForms.For(data, data.Settings.Company.SalesTaxRegistrations[0],
            new SalesTaxPeriods.Period(new DateTime(2027, 2, 1), new DateTime(2027, 2, 28), null), SalesTaxRulesService.Shared)!;

        Assert.Equal(62_280m, form.Sections.SelectMany(s => s.Lines).Single(l => l.Number == "16").Amount);
    }

    [Fact]
    public void TheFbrLayout_IsForACompanyThatPosts_OrAnInvoiceThatWentToFbr_AndNeverForTheEditor()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        var renderer = new InvoiceHtmlRenderer();
        string Print() => renderer.RenderInvoice(invoice, data.InvoiceTemplates[0], data, "Rs");

        Assert.Contains("DIGITAL INVOICING", Print());
        var editor = renderer.RenderInvoice(invoice, data.InvoiceTemplates[0], data, "Rs", editable: true);
        Assert.DoesNotContain("DIGITAL INVOICING", editor);
        Assert.Contains("data-field=\"customer\"", editor);

        data.Settings.EInvoicing!.Pakistan!.StartDate = IssueDay.AddDays(1);
        Assert.DoesNotContain("DIGITAL INVOICING", Print());
        data.Settings.EInvoicing.Pakistan.StartDate = null;
        data.Settings.EInvoicing.Pakistan.Enabled = false;
        Assert.DoesNotContain("DIGITAL INVOICING", Print());

        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Pakistan, Status = EInvoiceStatus.Accepted, Ids = { FbrInvoiceNumber = FakePral.Number } };
        Assert.Contains(FakePral.Number, Print());
    }

    [Fact]
    public async Task APakistaniNote_PrintsInFbrsLayout_AsADebitNoteOrAsTheInvoiceThatChargesMore()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Sheeting, 1000));
        await IssueAsync(data, invoice, _pral);
        var less = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        less.After!.Single().Quantity = 850;
        less.FbrReason = "Goods returned";
        EInvoiceCorrections.Issue(data, invoice, less, SalesTaxRulesService.Shared);
        var more = EInvoiceCorrections.Start(data, invoice, CorrectionKind.ChargeMore, IssueDay);
        more.After!.Single().Quantity = 1100;
        EInvoiceCorrections.Issue(data, invoice, more, SalesTaxRulesService.Shared);
        var renderer = new InvoiceHtmlRenderer();
        string Print(CorrectionNote note) => renderer.RenderCorrectionNote(note, invoice, data.InvoiceTemplates[0], data, "Rs");

        var debit = Print(less);
        var charge = Print(more);

        Assert.Contains("DEBIT NOTE", debit);
        Assert.Contains("DIGITAL INVOICING", debit);
        Assert.Contains(FakePral.Number, debit);
        Assert.Contains("SALES TAX INVOICE", charge);
        Assert.Contains("Charged on top of sales tax invoice", charge);
    }
}
