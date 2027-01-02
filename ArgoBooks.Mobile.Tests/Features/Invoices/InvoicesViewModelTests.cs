using ArgoBooks.Mobile.UI.Features.Invoices;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Invoices;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class InvoicesViewModelTests
{
    public InvoicesViewModelTests() => InvoiceTestBooks.UseTestApp();

    private static InvoicesViewModel Model(PhoneSnapshot? books = null, string? filter = null, FakeInvoiceUi? ui = null)
    {
        var (_, hub) = InvoiceTestBooks.Fake(books);
        return new InvoicesViewModel(filter, hub, ui ?? new FakeInvoiceUi());
    }

    private static List<string> Headers(InvoicesViewModel model) => model.Items.OfType<InvoiceGroupHeader>().Select(h => h.Title).ToList();

    [Fact]
    public void AllGroupsByMonthNewestFirst()
    {
        var model = Model();

        Assert.Equal(["December 2026", "November 2026", "October 2026"], Headers(model));
        Assert.Equal(["INV-001", "INV-003", "INV-005", "INV-004", "INV-002"], model.Rows.Select(r => r.Id).ToList());
    }

    [Fact]
    public void SummaryShowsTheComputersFigures()
    {
        var model = Model();

        Assert.Equal(3500m, model.OutstandingFigure?.Amount);
        Assert.Equal(1500m, model.OverdueFigure?.Amount);
    }

    [Fact]
    public void OutstandingPutsOverdueFirst()
    {
        var model = Model(filter: "outstanding");

        Assert.Equal(["Overdue", "Not due yet"], Headers(model));
        Assert.Equal(["INV-004", "INV-005", "INV-003"], model.Rows.Select(r => r.Id).ToList());
    }

    [Fact]
    public void OverdueGroupsByAge()
    {
        var model = Model(filter: "overdue");

        Assert.Equal(["1 to 30 days overdue"], Headers(model));
        Assert.All(model.Rows, r => Assert.Equal("Overdue", r.Pill.Text));
    }

    [Fact]
    public void PaidAndDraftFiltersKeepTheirOwn()
    {
        Assert.Equal(["INV-002"], Model(filter: "paid").Rows.Select(r => r.Id).ToList());
        Assert.Equal(["INV-001"], Model(filter: "drafts").Rows.Select(r => r.Id).ToList());
    }

    [Fact]
    public void RowsSayWhenAndHowMuch()
    {
        var rows = Model().Rows.ToDictionary(r => r.Id);

        Assert.Equal("8 days overdue", rows["INV-005"].Subtitle);
        Assert.Equal(1000m, rows["INV-005"].Amount);
        Assert.Equal("INV-004 \u00B7 $300.00 paid", rows["INV-004"].Detail);
        Assert.Equal(500m, rows["INV-004"].Amount);
        Assert.Equal("Sent", rows["INV-003"].Pill.Text);
        Assert.Equal("Not sent yet", rows["INV-001"].Subtitle);
        Assert.Equal("Draft", rows["INV-001"].Pill.Text);
        Assert.Equal(1130m, rows["INV-002"].Amount);
    }

    [Fact]
    public void SearchFindsCustomersNumbersAndItems()
    {
        var model = Model();

        model.SearchText = "laptop";
        Assert.Equal(["INV-003"], model.Rows.Select(r => r.Id).ToList());

        model.SearchText = "inv-004";
        Assert.Equal(["INV-004"], model.Rows.Select(r => r.Id).ToList());

        model.SearchText = "zebra";
        Assert.True(model.ShowEmpty);
        Assert.Contains("zebra", model.EmptyTitle);
    }

    [Fact]
    public void NavigatingWithAFilterAppliesIt_ButTheSameRequestAgainDoesNot()
    {
        var model = Model();
        var request = RouteRequest.Parse("invoices?filter=overdue");

        model.OnNavigatedTo(request);
        Assert.Equal(InvoiceFilter.Overdue, model.Filter);

        model.IsPaid = true;
        model.OnNavigatedTo(request);
        Assert.Equal(InvoiceFilter.Paid, model.Filter);
    }

    [Fact]
    public void TappingTheActiveChipGoesBackToAll()
    {
        var model = Model(filter: "overdue");

        model.IsOverdue = false;

        Assert.Equal(InvoiceFilter.All, model.Filter);
        Assert.True(model.IsAll);
    }

    [Fact]
    public void PhoneInvoicesShowUntilTheBooksHaveThem()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var model = new InvoicesViewModel(null, hub, new FakeInvoiceUi());
        var op = books.CreateOp(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
        {
            CustomerId = "CUS-3",
            IssueDate = InvoiceTestBooks.Today,
            DueDate = InvoiceTestBooks.Today.AddDays(30),
            Lines = [new PhoneLine { Description = "Repairs", Quantity = 1, UnitPrice = 250m }],
            PhoneEstimate = new PhoneEstimate { Subtotal = 250m, Total = 250m }
        });
        books.SaveAsync(op, []).GetAwaiter().GetResult();

        var row = Assert.Single(model.Rows, r => r.IsFromPhone);
        Assert.Equal("Waiting for your computer", row.Subtitle);
        Assert.Contains("From this phone", Headers(model));

        var arrived = InvoiceTestBooks.Create();
        var booked = InvoiceTestBooks.Open("INV-006", "CUS-3", "Robert Kim", InvoiceTestBooks.Today, InvoiceTestBooks.Today.AddDays(30), 250m, 0m, false);
        booked.PhoneUid = op.OpId;
        arrived.Lists.Invoices.Insert(0, booked);
        books.SetSnapshot(arrived);

        Assert.DoesNotContain(model.Rows, r => r.IsFromPhone);
        Assert.Contains(model.Rows, r => r.Id == "INV-006");
    }

    [Fact]
    public void NoBooksYetSaysTheyAreOnTheirWay()
    {
        var books = new FakeBooks(null);
        var model = new InvoicesViewModel(null, new FakeBooksHub(books), new FakeInvoiceUi());

        Assert.True(model.ShowEmpty);
        Assert.False(model.CanCreate);
    }

    [Fact]
    public void NewInvoiceOpensTheForm()
    {
        var ui = new FakeInvoiceUi();
        var model = Model(ui: ui);

        model.NewInvoiceCommand.Execute(null);

        Assert.Equal([Routes.NewInvoice], ui.Opened);
    }
}
