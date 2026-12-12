using System.Collections.Specialized;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The customers filter modal's payment status, country and outstanding amount.
///
/// The page copied only the customer status and last rental dates from the modal, so these three
/// could be set, applied and shown as active while changing nothing in the list.
/// </summary>
public class CustomersPageFilterTests : ModalViewModelTestBase
{
    private void Seed()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Paid Up", Address = new Address { Country = "US" } });
        Company.Customers.Add(new Customer { Id = "CUS-2", Name = "Recently Late", Address = new Address { Country = "Canada" } });
        Company.Customers.Add(new Customer { Id = "CUS-3", Name = "Long Late", Address = new Address { Country = "United States" } });

        // A paid invoice and a never-sent draft are not owed, however late their due dates.
        Company.Invoices.Add(NewInvoice("CUS-1", InvoiceStatus.Paid, balance: 0m, dueDaysAgo: 200));
        Company.Invoices.Add(NewInvoice("CUS-1", InvoiceStatus.Draft, balance: 900m, dueDaysAgo: 200));
        Company.Invoices.Add(NewInvoice("CUS-1", InvoiceStatus.Sent, balance: 50m, dueDaysAgo: -10));
        Company.Invoices.Add(NewInvoice("CUS-2", InvoiceStatus.Sent, balance: 300m, dueDaysAgo: 20));
        Company.Invoices.Add(NewInvoice("CUS-3", InvoiceStatus.Partial, balance: 1200m, dueDaysAgo: 120));
    }

    private static Invoice NewInvoice(string customerId, InvoiceStatus status, decimal balance, int dueDaysAgo) => new()
    {
        CustomerId = customerId,
        Status = status,
        Total = balance,
        Balance = balance,
        IssueDate = DateTime.Today.AddDays(-dueDaysAgo - 30),
        DueDate = DateTime.Today.AddDays(-dueDaysAgo),
    };

    private (CustomersPageViewModel Page, CustomerModalsViewModel Modals) Wired()
    {
        Seed();
        var page = new CustomersPageViewModel();
        var modals = new CustomerModalsViewModel();

        // The page subscribes through the app shell, which tests don't build.
        modals.FiltersApplied += page.OnFiltersApplied;
        modals.FiltersCleared += page.OnFiltersCleared;
        return (page, modals);
    }

    private static List<string> Names(CustomersPageViewModel page) => [.. page.Customers.Select(c => c.Name).Order()];

    [Theory]
    [InlineData("Current", "Paid Up")]
    [InlineData("Overdue", "Recently Late")]
    [InlineData("Delinquent", "Long Late")]
    public void PaymentStatus_GroupsCustomersByHowLateTheirOldestUnpaidInvoiceIs(string status, string expected)
    {
        var (page, modals) = Wired();
        modals.OpenFilterModal();

        modals.FilterPaymentStatus = status;
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal([expected], Names(page));
    }

    [Fact]
    public void Country_MatchesHoweverTheAddressSpellsIt()
    {
        var (page, modals) = Wired();
        modals.OpenFilterModal();

        Assert.Equal(["All", "Canada", "United States"], modals.CountryOptions);

        modals.FilterCountry = "United States";
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal(["Long Late", "Paid Up"], Names(page));
    }

    [Fact]
    public void ReopeningTheFilterWindow_KeepsTheAppliedCountry()
    {
        var (page, modals) = Wired();
        // The window's dropdown empties its choice whenever its list is refilled.
        modals.CountryOptions.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
                modals.FilterCountry = null!;
        };
        modals.OpenFilterModal();
        modals.FilterCountry = "Canada";
        modals.ApplyFiltersCommand.Execute(null);

        modals.OpenFilterModal();
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal("Canada", modals.FilterCountry);
        Assert.Equal(["Recently Late"], Names(page));
    }

    [Fact]
    public void OutstandingRange_CountsOnlyWhatIsStillOwed()
    {
        // Paid Up owes 50: its draft's 900 was never billed.
        var (page, modals) = Wired();
        modals.OpenFilterModal();

        modals.FilterOutstandingMin = "100";
        modals.FilterOutstandingMax = "1000";
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal(["Recently Late"], Names(page));
    }

    [Fact]
    public void LastRentalDate_UsesEachCustomersLatestRentalThatWasNotCancelled()
    {
        var (page, modals) = Wired();
        Company.Rentals.Add(new RentalRecord { Id = "R1", CustomerId = "CUS-1", StartDate = new DateTime(2026, 1, 5), Status = RentalStatus.Returned });
        Company.Rentals.Add(new RentalRecord { Id = "R2", CustomerId = "CUS-1", StartDate = new DateTime(2026, 3, 10, 15, 0, 0), Status = RentalStatus.Active });
        Company.Rentals.Add(new RentalRecord { Id = "R3", CustomerId = "CUS-2", StartDate = new DateTime(2026, 3, 12), Status = RentalStatus.Cancelled });
        Company.Rentals.Add(new RentalRecord { Id = "R4", CustomerId = "CUS-2", StartDate = new DateTime(2026, 2, 1), Status = RentalStatus.Returned });
        modals.OpenFilterModal();

        modals.FilterLastRentalFrom = new DateTime(2026, 3, 1);
        modals.FilterLastRentalTo = new DateTime(2026, 3, 10);
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal(["Paid Up"], Names(page));
    }

    [Fact]
    public void Standings_ConvertEachBalanceAtItsIssueDate()
    {
        var early = NewInvoice("CUS-1", InvoiceStatus.Sent, balance: 100m, dueDaysAgo: 5);
        var late = NewInvoice("CUS-1", InvoiceStatus.Sent, balance: 50m, dueDaysAgo: -5);

        var standings = CustomersPageViewModel.PaymentStandings([early, late], DateTime.Today,
            (usd, date) => date == early.IssueDate ? usd * 2 : usd * 3);

        Assert.Equal(350m, standings["CUS-1"].Outstanding);
    }

    [Fact]
    public void History_EveryRowsTypeAndStatusIsAFilterOption_AndARefundIsItsOwnRow()
    {
        var (_, modals) = Wired();
        Company.Payments.Add(new Payment { Id = "PAY-1", CustomerId = "CUS-1", Amount = 40m, Date = DateTime.Today });
        Company.Payments.Add(new Payment { Id = "PAY-2", CustomerId = "CUS-1", Amount = -15m, IsRefund = true, Date = DateTime.Today });
        Company.Rentals.Add(new RentalRecord { Id = "R1", CustomerId = "CUS-1", StartDate = DateTime.Today, Status = RentalStatus.Reserved });

        modals.OpenHistoryModal(new CustomerDisplayItem { Id = "CUS-1", Name = "Paid Up" });

        Assert.All(modals.CustomerHistory, h =>
        {
            Assert.Contains(h.Type, modals.HistoryTypeOptions);
            Assert.Contains(h.Status, modals.HistoryStatusOptions);
        });
        var refund = Assert.Single(modals.CustomerHistory, h => h.Type == "Refund");
        Assert.Equal(-15m, refund.Amount);

        modals.HistoryFilterType = "Refund";
        modals.ApplyHistoryFiltersCommand.Execute(null);

        Assert.Equal("Refund", Assert.Single(modals.CustomerHistory).Type);
    }

    [Fact]
    public void History_ShowsAnInvoiceStatusInWords_AndFiltersByIt()
    {
        var (_, modals) = Wired();
        var invoice = NewInvoice("CUS-1", InvoiceStatus.PartiallyRefunded, balance: 0m, dueDaysAgo: -10);
        invoice.Id = "INV-PR";
        Company.Invoices.Add(invoice);

        modals.OpenHistoryModal(new CustomerDisplayItem { Id = "CUS-1", Name = "Paid Up" });
        modals.HistoryFilterStatus = "Partially Refunded";
        modals.ApplyHistoryFiltersCommand.Execute(null);

        Assert.Contains("Partially Refunded", modals.HistoryStatusOptions);
        Assert.Equal("Partially Refunded", Assert.Single(modals.CustomerHistory).Status);
    }

    [Fact]
    public void History_ShowsARecordInAnotherCurrencyInTheDisplayCurrency()
    {
        var (_, modals) = Wired();
        Company.Invoices.Add(new Invoice
        {
            Id = "INV-EUR", CustomerId = "CUS-2", Status = InvoiceStatus.Sent, OriginalCurrency = "EUR",
            Total = 100m, TotalUSD = 110m, IssueDate = DateTime.Today, DueDate = DateTime.Today.AddDays(30)
        });
        Company.Payments.Add(new Payment
        {
            Id = "PAY-EUR", CustomerId = "CUS-2", OriginalCurrency = "EUR", Amount = 50m, AmountUSD = 55m, Date = DateTime.Today
        });

        modals.OpenHistoryModal(new CustomerDisplayItem { Id = "CUS-2", Name = "Recently Late" });

        Assert.Equal(110m, Assert.Single(modals.CustomerHistory, h => h.Type == "Invoice" && h.Date == DateTime.Today).Amount);
        Assert.Equal(-55m, Assert.Single(modals.CustomerHistory, h => h.Type == "Payment").Amount);
    }

    [Fact]
    public void ClearingFilters_ShowsEveryCustomerAgain()
    {
        var (page, modals) = Wired();
        modals.OpenFilterModal();
        modals.FilterPaymentStatus = "Delinquent";
        modals.ApplyFiltersCommand.Execute(null);
        Assert.Equal(["Long Late"], Names(page));

        modals.OpenFilterModal();
        modals.ClearFiltersCommand.Execute(null);

        Assert.Equal(["Long Late", "Paid Up", "Recently Late"], Names(page));
    }
}
