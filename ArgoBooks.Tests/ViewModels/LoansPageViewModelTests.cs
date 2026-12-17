using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class LoansPageViewModelTests : ModalViewModelTestBase
{
    private void AddLoan(string id, string name, string lender, decimal borrowed, decimal paid = 0m)
    {
        var currency = Company.Settings.Localization.Currency;
        Company.Loans.Add(new Loan { Id = id, Name = name, Lender = lender, Currency = currency });
        Company.LoanEntries.Add(new LoanEntry
        {
            Id = "LNE-" + id, LoanId = id, Kind = LoanEntryKind.Borrowed, Amount = borrowed, Date = new DateTime(2025, 1, 1)
        });
        if (paid > 0m)
            Company.LoanEntries.Add(new LoanEntry
            {
                Id = "LNE-P" + id, LoanId = id, Kind = LoanEntryKind.Payment, Amount = paid, Date = new DateTime(2025, 6, 1)
            });
    }

    [Fact]
    public void Page_StatsAndStatus()
    {
        AddLoan("LOAN-00001", "Truck loan", "First Bank", 1500m, paid: 1000m);
        AddLoan("LOAN-00002", "Old loan", "Credit Union", 400m, paid: 400m);

        var page = new LoansPageViewModel(new LoanModalsViewModel());

        Assert.Equal(CurrencyInfo.FormatAmount(500m, CurrencyService.CurrentCurrencyCode), page.OwedText);
        Assert.Equal(["Truck loan", "Old loan"], page.Loans.Select(l => l.Name));
        Assert.Equal("Owing", page.Loans[0].StatusText);
        Assert.Equal("Paid off", page.Loans[1].StatusText);
        Assert.True(page.HasLoans);
        page.Cleanup();
    }

    [Fact]
    public void Page_SearchFindsTheLender()
    {
        AddLoan("LOAN-00001", "Truck loan", "First Bank", 1500m);
        AddLoan("LOAN-00002", "Shop loan", "Credit Union", 400m);
        var page = new LoansPageViewModel(new LoanModalsViewModel());

        page.SearchQuery = "union";
        page.FilterLoans();

        Assert.Equal("LOAN-00002", Assert.Single(page.Loans).Id);
        page.Cleanup();
    }

    [Fact]
    public void Page_StatusFilter_PaidOff_CountsAsAFilter()
    {
        AddLoan("LOAN-00001", "Truck loan", "First Bank", 1500m);
        AddLoan("LOAN-00002", "Old loan", "Credit Union", 400m, paid: 400m);
        var modals = new LoanModalsViewModel();
        var page = new LoansPageViewModel(modals);

        modals.OpenFilterCommand.Execute(null);
        modals.FilterStatus = "Paid off";
        modals.ApplyFiltersCommand.Execute(null);

        Assert.Equal("LOAN-00002", Assert.Single(page.Loans).Id);
        Assert.Equal(1, modals.ActiveFilterCount);
        page.Cleanup();
    }
}
