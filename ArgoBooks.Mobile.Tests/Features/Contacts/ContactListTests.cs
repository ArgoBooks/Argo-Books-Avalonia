using ArgoBooks.Mobile.UI.Features.Contacts;
using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Contacts;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class ContactListTests
{
    public ContactListTests()
    {
        ContactsTestBooks.UseTestThreadAndClock();
    }

    private static CustomersViewModel Customers(FakeBooksHub hub) => new(hub, new FakeLauncher());

    [Fact]
    public void CustomersSortByNameFirst()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = Customers(hub);

        Assert.Equal(ContactListState.Rows, model.State);
        Assert.Equal(["Adam Brooks", "Mia Chen", "Zoe Park"], model.Rows.Select(r => r.Title));
        Assert.StartsWith("3 customers", model.Summary);
    }

    [Fact]
    public void AnArchivedCustomerSaysSoInThePhonesLanguage()
    {
        var snapshot = ContactsTestBooks.Build();
        snapshot.Lists.Customers.Single(c => c.Id == "CUS-1").Status = "Archived";
        var (_, hub) = ContactsTestBooks.Company(snapshot);
        try
        {
            PhoneLanguage.Use("fr");
            var model = Customers(hub);

            Assert.Contains("Archiv\u00e9", model.Rows.Single(r => r.Title == "Zoe Park").Subtitle);
        }
        finally
        {
            PhoneLanguage.Use("en");
        }
    }

    [Fact]
    public void CustomersSortByBalanceAndRecent()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = Customers(hub);

        model.SortIndex = CustomersViewModel.SortByBalance;
        Assert.Equal(["Mia Chen", "Adam Brooks", "Zoe Park"], model.Rows.Select(r => r.Title));

        model.SortIndex = CustomersViewModel.SortByRecent;
        Assert.Equal(["Mia Chen", "Zoe Park", "Adam Brooks"], model.Rows.Select(r => r.Title));
    }

    [Fact]
    public void SearchMatchesEveryWordAcrossNameCompanyAndEmail()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = Customers(hub);

        model.Search = "park dental";
        Assert.Equal(["Zoe Park"], model.Rows.Select(r => r.Title));

        model.Search = "chenlaw";
        Assert.Equal(["Mia Chen"], model.Rows.Select(r => r.Title));
    }

    [Fact]
    public void SearchWithNoMatchShowsTheFilteredStateNamingTheSearch()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = Customers(hub);

        model.Search = "zebra";

        Assert.Equal(ContactListState.Filtered, model.State);
        Assert.Contains("zebra", model.FilteredText);
        Assert.Equal(ContactsText.ClearSearch, model.ClearText);
    }

    [Fact]
    public void OverdueChipKeepsOnlyCustomersWithOverdueInvoicesAndMarksThem()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = Customers(hub);

        model.Chips.Single(c => c.Key == CustomersViewModel.OverdueChip).IsChecked = true;

        var row = Assert.Single(model.Rows);
        Assert.Equal("Mia Chen", row.Title);
        Assert.Equal(ContactsText.ChipOverdue, row.PillText);
        Assert.Equal(1200m, row.Amount);
    }

    [Fact]
    public void ChipsInTheSameGroupWidenTheList()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = Customers(hub);

        model.Chips.Single(c => c.Key == CustomersViewModel.OverdueChip).IsChecked = true;
        model.Chips.Single(c => c.Key == CustomersViewModel.OwingChip).IsChecked = true;

        Assert.Equal(["Adam Brooks", "Mia Chen"], model.Rows.Select(r => r.Title));
    }

    [Fact]
    public void RouteArgumentsPickTheSortAndChip()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = Customers(hub);

        model.OnNavigatedTo(RouteRequest.Parse("customers?filter=owing&sort=balance"));

        Assert.Equal(CustomersViewModel.SortByBalance, model.SortIndex);
        Assert.Equal(["Mia Chen", "Adam Brooks"], model.Rows.Select(r => r.Title));
    }

    [Fact]
    public void SomeoneNewOnAPhoneInvoiceShowsFirstWithTheirPill()
    {
        var (books, hub) = ContactsTestBooks.Company();
        books.Put(ContactsTestBooks.NewCustomerInvoice(books, "Nadia Rahman"));
        var model = Customers(hub);

        var first = model.Rows[0];
        Assert.Equal("Nadia Rahman", first.Title);
        Assert.NotNull(first.Pending);
        Assert.NotNull(first.PillText);
        Assert.StartsWith(Routes.Pending(string.Empty), first.Route);
    }

    [Fact]
    public void SomeoneNewOnAPhoneSaleShowsOnce_AndSomeoneAlreadyInTheBooksDoesNot()
    {
        var (books, hub) = ContactsTestBooks.Company();
        books.Put(ContactsTestBooks.NamedTransaction(books, PhoneOpKinds.RevenueAdd, "Nadia Rahman"));
        books.Put(ContactsTestBooks.NewCustomerInvoice(books, " nadia rahman "));
        books.Put(ContactsTestBooks.NamedTransaction(books, PhoneOpKinds.RevenueAdd, "zoe park"));
        var model = Customers(hub);

        var titles = model.Rows.Select(r => r.Title.ToLowerInvariant()).ToList();
        Assert.Equal(["nadia rahman", "adam brooks", "mia chen", "zoe park"], titles);
        Assert.NotNull(model.Rows[0].Pending);
    }

    [Fact]
    public void SomeoneNewOnAPhoneExpenseShowsAsAWaitingSupplier()
    {
        var (books, hub) = ContactsTestBooks.Company();
        books.Put(ContactsTestBooks.NamedTransaction(books, PhoneOpKinds.ExpenseAdd, "Corner Hardware"));
        books.Put(ContactsTestBooks.NamedTransaction(books, PhoneOpKinds.ExpenseAdd, "ACME PARTS"));
        books.Put(ContactsTestBooks.NamedTransaction(books, PhoneOpKinds.RevenueAdd, "Lena Ortiz"));
        var model = new SuppliersViewModel(hub, new FakeLauncher());

        var first = model.Rows[0];
        Assert.Equal(["Corner Hardware", "Acme Parts", "Bolt Freight"], model.Rows.Select(r => r.Title));
        Assert.NotNull(first.PillText);
        Assert.StartsWith(Routes.Pending(string.Empty), first.Route);

        model.Chips.Single(c => c.Key == SuppliersViewModel.ContractorsChip).IsChecked = true;
        Assert.Equal(["Bolt Freight"], model.Rows.Select(r => r.Title));
    }

    [Fact]
    public void NewCustomerStartsAnInvoiceForTheNameSearched_AndNewSupplierAnExpense()
    {
        var snapshot = ContactsTestBooks.Build();
        snapshot.Capabilities.OpKinds = [PhoneOpKinds.InvoiceCreate, PhoneOpKinds.ExpenseAdd];
        var (_, hub) = ContactsTestBooks.Company(snapshot);
        var opened = new List<string>();
        var customers = Customers(hub);
        var suppliers = new SuppliersViewModel(hub, new FakeLauncher());
        customers.Navigate = opened.Add;
        suppliers.Navigate = opened.Add;

        customers.Search = "Nadia Rahman";
        customers.AddCommand.Execute(null);
        suppliers.AddCommand.Execute(null);
        suppliers.Search = "Corner Hardware";
        suppliers.AddCommand.Execute(null);

        Assert.True(customers.ShowAdd);
        Assert.True(suppliers.ShowAdd);
        Assert.Equal([Routes.NewInvoice + "?customerName=Nadia%20Rahman", Routes.NewExpense, Routes.NewExpense + "&counterpartyName=Corner%20Hardware"], opened);
    }

    [Fact]
    public void NoWayToAddWhileTheComputerCantTakeIt()
    {
        var (_, hub) = ContactsTestBooks.Company();

        Assert.False(Customers(hub).ShowAdd);
        Assert.False(new ProductsViewModel(hub, new FakeLauncher()).ShowAdd);
    }

    [Fact]
    public void NoCustomersShowsTheEmptyStateAndNoBooksShowsTheFirstSync()
    {
        var empty = ContactsTestBooks.Build();
        empty.Lists.Customers.Clear();
        var (_, hub) = ContactsTestBooks.Company(empty);
        Assert.Equal(ContactListState.Empty, Customers(hub).State);

        var waiting = new FakeBooks(null, "co-test");
        Assert.Equal(ContactListState.Waiting, Customers(new FakeBooksHub(waiting)).State);
    }

    [Fact]
    public void EmptyCustomersOffersANewInvoice()
    {
        var empty = ContactsTestBooks.Build();
        empty.Lists.Customers.Clear();
        var (_, hub) = ContactsTestBooks.Company(empty);
        var model = Customers(hub);
        var opened = new List<string>();
        model.Navigate = opened.Add;

        model.RunEmptyActionCommand.Execute(null);

        Assert.Equal([Routes.NewInvoice], opened);
    }

    [Fact]
    public void SuppliersShowThisYearsSpendingAndSortByIt()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new SuppliersViewModel(hub, new FakeLauncher());

        Assert.Equal(600m, model.Rows.Single(r => r.Title == "Acme Parts").Amount);

        model.Chips.Single(c => c.Key == SuppliersViewModel.ContractorsChip).IsChecked = true;
        Assert.Equal(["Bolt Freight"], model.Rows.Select(r => r.Title));
    }

    [Fact]
    public void LowStockOnlyCountsItemsYouSell()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new ProductsViewModel(hub, new FakeLauncher());

        model.Chips.Single(c => c.Key == ProductsViewModel.LowStockChip).IsChecked = true;

        var row = Assert.Single(model.Rows);
        Assert.Equal(ContactsTestBooks.Build().Lists.Products[0].Id, row.Key);
        Assert.Equal("Low stock", row.PillText);
    }

    [Fact]
    public void ServicesChipKeepsServices()
    {
        var (_, hub) = ContactsTestBooks.Company();
        var model = new ProductsViewModel(hub, new FakeLauncher());

        model.OnNavigatedTo(RouteRequest.Parse("products?filter=services"));

        Assert.Equal(["Oil change"], model.Rows.Select(r => r.Title));
    }

    [Fact]
    public void QuotesFileConvertedUnderAcceptedAndExpiredOnItsOwn()
    {
        var books = ContactsTestBooks.Build();
        Assert.Equal(QuotesViewModel.AcceptedChip, QuotesViewModel.ChipFor(books.Lists.Quotes.Single(q => q.Id == "QUO-3")));
        Assert.Equal(QuotesViewModel.ExpiredChip, QuotesViewModel.ChipFor(books.Lists.Quotes.Single(q => q.Id == "QUO-2")));

        var (_, hub) = ContactsTestBooks.Company(books);
        var model = new QuotesViewModel(hub, new FakeLauncher());
        Assert.Equal(["QUO-1", "QUO-2", "QUO-3", "QUO-4"], model.Rows.Select(r => r.Key));

        model.OnNavigatedTo(RouteRequest.Parse("quotes?status=expired"));
        Assert.Equal(["QUO-2"], model.Rows.Select(r => r.Key));
    }

    [Fact]
    public void QuoteRowsSayHowLongTheyStayOpen()
    {
        var books = ContactsTestBooks.Build();

        var draft = QuotesViewModel.WhenText(books.Lists.Quotes[0], ContactsTestBooks.Today);
        Assert.StartsWith("Valid until ", draft);
        Assert.Contains("2027", draft);
        Assert.Equal("Valid until tomorrow", QuotesViewModel.WhenText(books.Lists.Quotes[0], new DateOnly(2027, 1, 19)));
        Assert.StartsWith("Issued", QuotesViewModel.WhenText(books.Lists.Quotes[3], ContactsTestBooks.Today));
    }
}
