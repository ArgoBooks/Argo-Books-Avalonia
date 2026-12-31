using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The Invoices page in an e-invoicing country: the tax system's column and its banners, and the
/// Correct button that takes the place of Delete on a row the tax system holds. A Canadian or US
/// company sees none of it.
/// </summary>
public sealed class InvoicesPageEInvoicingTests : ModalViewModelTestBase, IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly List<Invoice> _corrected = [];
    private readonly Action<Invoice>? _priorCorrection = App.OpenEInvoiceCorrection;
    private InvoicesPageViewModel? _page;

    public InvoicesPageEInvoicingTests()
    {
        App.OpenEInvoiceCorrection = _corrected.Add;
    }

    public new void Dispose()
    {
        _page?.Cleanup();
        App.OpenEInvoiceCorrection = _priorCorrection;
        _scope.Dispose();
        base.Dispose();
    }

    private InvoicesPageViewModel Page()
    {
        _page?.Cleanup();
        _page = new InvoicesPageViewModel();
        return _page;
    }

    private void InPoland()
    {
        _scope.Use(EInvoiceCountry.Poland);
        Company.Settings.Company.Country = "Poland";
        (Company.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Poland).Enabled = true;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Kowalski Sp. z o.o.", Email = "faktury@kowalski.test", TaxNumber = "5260250274" });
    }

    private Invoice Issued(EInvoiceStatus status, string id = "INV-2027-00001")
    {
        var invoice = EInvoicingKit.Invoice(Company, id: id);
        EInvoicingKit.Issue(Company, invoice);
        invoice.EInvoice!.Status = status;
        if (status == EInvoiceStatus.Accepted)
            invoice.EInvoice.Ids.KsefNumber = "5260250274-20270310-0100A0B1C2D3-E4";
        return invoice;
    }

    private Invoice Plain(string country)
    {
        Company.Settings.Company.Country = country;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Maple Leaf Supplies", Email = "billing@maple.test" });
        var invoice = EInvoicingKit.Invoice(Company);
        invoice.Status = InvoiceStatus.Sent;
        Company.Invoices.Add(invoice);
        return invoice;
    }

    [Fact]
    public void APolishCompany_SeesTheKsefColumn_WithEachInvoicesStatusAndNumber()
    {
        InPoland();
        var invoice = Issued(EInvoiceStatus.Accepted);

        var page = Page();

        Assert.True(page.ShowsEInvoiceColumn);
        Assert.Equal("KSeF", page.EInvoiceColumnTitle);
        var cell = Assert.Single(page.Invoices).EInvoice!;
        Assert.Equal(("Accepted", true), (cell.StatusText, cell.IsOk));
        Assert.Equal(invoice.EInvoice!.Ids.KsefNumber, cell.Line);
    }

    [Fact]
    public void ARejectedInvoice_ShowsItsCodeAndMeaning_AndTheBanner()
    {
        InPoland();
        var invoice = Issued(EInvoiceStatus.Rejected);
        invoice.EInvoice!.Problems =
        [
            new EInvoiceProblem { Source = EInvoiceProblemSource.TaxSystem, Code = "Status 450", Meaning = "VAT rate missing on a line" }
        ];

        var page = Page();

        var cell = Assert.Single(page.Invoices).EInvoice!;
        Assert.Equal(("Rejected", true), (cell.StatusText, cell.IsFailed));
        Assert.Equal("Status 450, VAT rate missing on a line", cell.Line);
        Assert.True(page.HasEInvoiceRejectionBanner);
        Assert.Equal("1 invoice was rejected by KSeF", page.EInvoiceRejectionTitle);
    }

    [Fact]
    public void AnInvoiceNearItsDeadline_ShowsTheDeadlineBanner()
    {
        InPoland();
        var invoice = Issued(EInvoiceStatus.WaitingToSend);
        invoice.EInvoice!.Deadline = new DateTime(2027, 3, 11, 0, 0, 0, DateTimeKind.Utc);
        var page = Page();

        page.EInvoiceNow = () => new DateTime(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        page.RefreshInvoicesCommand.Execute(null);

        Assert.True(page.HasEInvoiceDeadlineBanner);
        Assert.StartsWith("Invoice FV/2027/0001 has to reach KSeF by", page.EInvoiceDeadlineTitle);
    }

    [Theory]
    [InlineData(EInvoiceStatus.Sending)]
    [InlineData(EInvoiceStatus.Accepted)]
    [InlineData(EInvoiceStatus.AcceptedNotDelivered)]
    [InlineData(EInvoiceStatus.RejectedByCustomer)]
    public void ALockedRow_OffersCorrect_InPlaceOfDelete(EInvoiceStatus status)
    {
        InPoland();
        Issued(status);

        var row = Assert.Single(Page().Invoices);

        Assert.True(row.IsEInvoiceLocked);
    }

    [Theory]
    [InlineData(EInvoiceStatus.WaitingToSend)]
    [InlineData(EInvoiceStatus.Rejected)]
    [InlineData(EInvoiceStatus.Exported)]
    public void ARowTheTaxSystemDoesNotHold_KeepsDelete(EInvoiceStatus status)
    {
        InPoland();
        Issued(status);

        var row = Assert.Single(Page().Invoices);

        Assert.False(row.IsEInvoiceLocked);
    }

    [Fact]
    public async Task Correct_OpensTheCorrectiveWindow_ForThatInvoice()
    {
        InPoland();
        var invoice = Issued(EInvoiceStatus.Accepted);
        var page = Page();

        await page.CorrectInvoiceCommand.ExecuteAsync(Assert.Single(page.Invoices));

        Assert.Same(invoice, Assert.Single(_corrected));
    }

    [Fact]
    public void APolishCompany_HasTheCreditNotesTab()
    {
        InPoland();
        Issued(EInvoiceStatus.Accepted);

        Assert.True(Page().ShowsCreditNotesTab);
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void ElsewhereNothingChanges_NoColumnBannerTabOrCorrect_AndDeleteOnEveryRow(string country)
    {
        Plain(country);

        var page = Page();

        Assert.False(page.ShowsEInvoiceColumn);
        Assert.False(page.HasEInvoiceRejectionBanner);
        Assert.False(page.HasEInvoiceDeadlineBanner);
        Assert.False(page.ShowsCreditNotesTab);
        var row = Assert.Single(page.Invoices);
        Assert.Null(row.EInvoice);
        Assert.False(row.IsEInvoiceLocked);
    }
}
