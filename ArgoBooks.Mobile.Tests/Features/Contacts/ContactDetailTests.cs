using ArgoBooks.Mobile.UI.Features.Contacts;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Contacts;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class ContactDetailTests
{
    public ContactDetailTests()
    {
        ContactsTestBooks.UseTestThreadAndClock();
    }

    [Fact]
    public void CustomerShowsWhatTheyOweWithTheOverduePill()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new CustomerViewModel("CUS-3", hub, new FakeLauncher());

        Assert.Equal(DetailState.Found, model.State);
        var content = model.Content!;
        Assert.Equal(1200m, content.HeroAmount);
        Assert.Equal(ContactsText.ChipOverdue, content.PillText);
        Assert.Contains(content.Sections, s => s.Title == ContactsText.SectionInvoices && s.Rows.Any(r => r.Route == Routes.Invoice("INV-1")));
    }

    [Fact]
    public void NewInvoiceOpensTheFormWithTheCustomerPicked()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new CustomerViewModel("CUS-3", hub, new FakeLauncher());
        var opened = new List<string>();
        model.Navigate = opened.Add;

        model.RunActionCommand.Execute(null);

        Assert.Equal(["invoice/new?customerId=CUS-3"], opened);
    }

    [Fact]
    public void ContactLinesCallTextEmailAndMap()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var launcher = new FakeLauncher();
        var model = new CustomerViewModel("CUS-3", hub, launcher);
        var lines = model.Content!.ContactLines;

        lines[0].Command!.Execute(null);
        lines[0].SecondCommand!.Execute(null);
        lines[1].Command!.Execute(null);
        lines[2].Command!.Execute(null);

        Assert.Equal(["tel:905-555-0199", "sms:905-555-0199", "mailto:mia@chenlaw.ca", "geo:12 King St Toronto, ON, M5H 1A1, Canada"], launcher.Opened);
        Assert.False(lines[0].ShowDivider);
        Assert.True(lines[1].ShowDivider);
    }

    [Fact]
    public void PaymentsNameRefundsCreditNotesAndWriteOffs()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new CustomerViewModel("CUS-3", hub, new FakeLauncher());

        var payments = model.Content!.Sections.Single(s => s.Title == ContactsText.SectionPayments).Rows;

        Assert.Equal(["Written off", "Credit note", "Refund", "Cash"], payments.Select(r => r.Title));
    }

    [Fact]
    public void AnIdNotInTheBooksShowsTheMissingState()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new CustomerViewModel("CUS-404", hub, new FakeLauncher());

        Assert.Equal(DetailState.Missing, model.State);
        Assert.Null(model.Content);
        Assert.Equal(ContactsText.MissingCustomerTitle, model.MissingTitle);
    }

    [Fact]
    public void SupplierShowsThisYearAgainstLastAndItsExpensesOpenTheTransaction()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var launcher = new FakeLauncher();
        var model = new SupplierViewModel("SUP-1", hub, launcher);
        var content = model.Content!;

        Assert.Equal(600m, content.HeroAmount);
        Assert.Contains("last year", content.HeroNote);
        var expenses = content.Sections.Single(s => s.Title == ContactsText.SectionExpenses).Rows;
        Assert.Equal([Routes.Transaction("EXP-1"), Routes.Transaction("EXP-2")], expenses.Select(r => r.Route));

        content.ContactLines.Single(l => l.Label == ContactsText.Website).Command!.Execute(null);
        Assert.Equal(["url:https://acme.ca"], launcher.Opened);
    }

    [Fact]
    public void ProductShowsMarginStockAndWhatSoldThisYear()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new ProductViewModel("PRD-1", hub, new FakeLauncher());
        var content = model.Content!;

        Assert.Equal(120m, content.HeroAmount);
        Assert.Equal("Low stock", content.PillText);
        Assert.Contains(content.Facts, f => f.Label == "Margin");
        Assert.Contains(content.Facts, f => f.Label == ContactsText.SoldThisYear && f.Value.StartsWith("2 for", StringComparison.Ordinal));
        Assert.Contains(content.Sections, s => s.Rows.Any(r => r.Route == Routes.Supplier("SUP-1")));
    }

    [Fact]
    public void ServiceTitleFollowsTheItemType()
    {
        var (_, hub) = ContactsTestBooks.Company();

        Assert.Equal(ContactsText.Service, new ProductViewModel("PRD-3", hub, new FakeLauncher()).Title);
        Assert.Equal(ContactsText.Product, new ProductViewModel("PRD-1", hub, new FakeLauncher()).Title);
    }

    [Fact]
    public void MarginIsPriceLessCostAsAShareOfPrice()
    {
        Assert.EndsWith("(25%)", ProductViewModel.MarginText(100m, 75m));
    }

    [Fact]
    public void QuoteShowsTheComputersTotalsAndLinksTheInvoice()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new QuoteViewModel("QUO-3", hub, new FakeLauncher());
        var content = model.Content!;

        Assert.Equal(113m, content.HeroAmount);
        Assert.Equal(["Subtotal", "HST 13%", "Total"], content.Totals.Select(t => t.Label));
        Assert.Contains(content.Sections, s => s.Rows.Any(r => r.Route == Routes.Invoice("INV-1")));
        Assert.Contains(content.Sections, s => s.Rows.Any(r => r.Route == Routes.Customer("CUS-3")));
    }

    [Fact]
    public void QuoteHistoryLaterThanTheBooksShowsAsWhenTheyWereMade()
    {
        var books = ContactsTestBooks.Build();
        var quote = books.Lists.Quotes[0];

        var rows = QuoteViewModel.HistoryRows(quote, books.GeneratedAt, ContactsTestBooks.Today);

        Assert.Equal(["Created", "Sent"], rows.Select(r => r.Title));
        Assert.DoesNotContain("2027", rows[1].Subtitle);
    }
}
