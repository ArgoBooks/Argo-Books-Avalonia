using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Philippines;

/// <summary>Annex B item 8: a posted record is voided, never changed, and a void stays on record with its reason, who made it and when.</summary>
[Collection(BirVoidsReleaseCollection.Name)]
public class BirVoidsTests
{
    private static readonly DateTime Voided = new(2026, 12, 21, 1, 31, 0, DateTimeKind.Utc);

    [Fact]
    public void IssuedInvoicesAndEnteredExpensesAreLocked_DraftsAreNot()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var issued = BirVoidsStudio.Invoice(data, "SI-000147", "CUS-002", new DateTime(2026, 12, 21), 92000m);
        var draft = BirVoidsStudio.Invoice(data, "SI-000148", "CUS-002", new DateTime(2026, 12, 22), 10000m);
        draft.Status = InvoiceStatus.Draft;
        var bill = BirVoidsStudio.Purchase(data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19950m);

        Assert.True(BirVoids.Locks(data, issued));
        Assert.False(BirVoids.Locks(data, draft));
        Assert.True(BirVoids.Locks(data, bill));
        issued.Status = InvoiceStatus.Cancelled;
        Assert.False(BirVoids.Locks(data, issued));
    }

    [Fact]
    public void SwitchOff_HidesEveryEntryPoint()
    {
        using var _ = new BirVoidsReleaseScope(false);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000147", "CUS-002", new DateTime(2026, 12, 21), 92000m);
        var bill = BirVoidsStudio.Purchase(data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19950m);
        var professional = InvoiceTemplateFactory.CreateProfessionalTemplate();

        Assert.False(BirVoids.Locks(data, invoice));
        Assert.False(BirVoids.Locks(data, bill));
        Assert.Empty(BirVoids.Fingerprints(data));
        Assert.DoesNotContain("data-bir-seller", Render(data, invoice, professional));

        SgPhRelease.Ready = true;
        Assert.True(BirVoids.Locks(data, invoice));
        Assert.NotEmpty(BirVoids.Fingerprints(data));
        Assert.Contains("data-bir-seller", Render(data, invoice, professional));
    }

    [Fact]
    public void OnlyAVoidLetsAPostedRecordLeave()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000146", "CUS-003", new DateTime(2026, 12, 21), 92000m);
        var bill = BirVoidsStudio.Purchase(data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
        var keys = BirVoids.Fingerprints(data).Keys.ToList();
        Assert.Equal(["I:SI-000146", "E:EXP-1"], keys);
        Assert.All(keys, key => Assert.False(BirVoids.MayLeave(data, key)));

        var ph = data.Settings.Company.Philippines!;
        ph.Voids.Add(BirVoids.For(data, invoice, "Typed for the wrong client.", "Maria Santos", Voided));
        ph.Voids.Add(BirVoids.For(data, bill, "Keyed from the meter estimate.", "Maria Santos", Voided));
        Assert.All(keys, key => Assert.True(BirVoids.MayLeave(data, key)));

        invoice.Status = InvoiceStatus.Cancelled;
        Assert.Equal("X:SI-000146", Assert.Single(BirVoids.Fingerprints(data).Keys, k => k.StartsWith("X:")));
        Assert.False(BirVoids.MayLeave(data, "X:SI-000146"));
    }

    [Fact]
    public void AnEditToAPostedRecordChangesItsFingerprint_ACollectionDoesNot()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000147", "CUS-002", new DateTime(2026, 12, 21), 92000m);
        var before = BirVoids.Fingerprints(data)["I:SI-000147"];

        invoice.Status = InvoiceStatus.Paid;
        invoice.Balance = 0m;
        Assert.Equal(before, BirVoids.Fingerprints(data)["I:SI-000147"]);

        invoice.LineItems[0].UnitPrice = 95000m;
        Assert.NotEqual(before, BirVoids.Fingerprints(data)["I:SI-000147"]);
    }

    [Fact]
    public void VoidReport_ListsTheYearsVoidsOldestFirst_WithReasonAndWho()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000146", "CUS-003", new DateTime(2026, 12, 21), 92000m);
        var bill = BirVoidsStudio.Purchase(data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
        var ph = data.Settings.Company.Philippines!;
        ph.Voids.Add(BirVoids.For(data, invoice, "  Typed for the wrong client. Reissued to Pasig River Foods, Inc. as SI-000147. ", "Maria Santos", Voided));
        ph.Voids.Add(BirVoids.For(data, bill, "Keyed from the meter estimate. Entered again from the bill.", "Maria Santos", Voided.AddDays(-5)));

        var sheet = BirVoids.Report(data, 2026);

        Assert.Equal("Void Report", sheet.Title);
        Assert.Equal(2, sheet.Rows.Count);
        Assert.Equal("Purchase MPD-202612", sheet.Rows[0].Cells[1]);
        Assert.Equal("Makati Power Distribution Co.", sheet.Rows[0].Cells[3]);
        Assert.Equal("21,336.00", sheet.Rows[0].Cells[4]);
        Assert.Equal("Service invoice SI-000146", sheet.Rows[1].Cells[1]);
        Assert.Equal("Luzon Digital Bank, Inc.", sheet.Rows[1].Cells[3]);
        Assert.Equal("103,040.00", sheet.Rows[1].Cells[4]);
        Assert.Equal("Maria Santos", sheet.Rows[1].Cells[5]);
        Assert.Equal("Typed for the wrong client. Reissued to Pasig River Foods, Inc. as SI-000147.", sheet.Rows[1].Cells[6]);
        Assert.Empty(BirVoids.Report(data, 2025).Rows);
    }

    [Fact]
    public void AVoidedInvoiceLeavesTheSalesJournal()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var voided = BirVoidsStudio.Invoice(data, "SI-000146", "CUS-003", new DateTime(2026, 12, 21), 92000m);
        BirVoidsStudio.Invoice(data, "SI-000147", "CUS-002", new DateTime(2026, 12, 21), 92000m);
        voided.Status = InvoiceStatus.Cancelled;

        var books = new BirBooks(data, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));

        Assert.Equal("SI-000147", Assert.Single(books.Sales).Reference);
        Assert.DoesNotContain(books.Entries, e => e.Reference == "SI-000146");
    }

    [Fact]
    public void SellerDetails_PrintAtTheTopOfProfessionalAndModern_Once()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000147", "CUS-002", new DateTime(2026, 12, 21), 92000m);

        foreach (var template in new[] { InvoiceTemplateFactory.CreateProfessionalTemplate(), InvoiceTemplateFactory.CreateModernTemplate() })
        {
            var html = Render(data, invoice, template);
            int seller = html.IndexOf("data-bir-seller", StringComparison.Ordinal);
            Assert.True(seller > 0, template.BaseTemplate.ToString());
            Assert.Contains("Unit 1204, 117 Dela Rosa Street, Legaspi Village<br>Makati City 1229<br>VAT REG TIN: " + BirVoidsStudio.Tin, html);
            Assert.Equal(2, html.Split("VAT REG TIN: " + BirVoidsStudio.Tin).Length);
        }

        Assert.DoesNotContain("data-bir-seller", Render(data, invoice, InvoiceTemplateFactory.CreateClassicTemplate()));
    }

    private static string Render(Core.Data.CompanyData data, Core.Models.Transactions.Invoice invoice, Core.Models.Invoices.InvoiceTemplate template) =>
        new InvoiceHtmlRenderer(SalesTaxRulesService.Shared).RenderInvoice(invoice, template, data, "\u20b1");
}
