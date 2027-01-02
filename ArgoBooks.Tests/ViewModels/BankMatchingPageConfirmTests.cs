using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Tests.ViewModels;

public class BankMatchingPageConfirmTests : ModalViewModelTestBase
{
    // Two lines that both suggest the same expense.
    private (BankMatchingPageViewModel Vm, Expense Expense, BankStatementLine First, BankStatementLine Second, BankLineRow RowA, BankLineRow RowB) TwoLinesSuggestingOneExpense()
    {
        var expense = new Expense { Id = "PUR-2025-00001", Total = 100m, Date = new DateTime(2025, 1, 1), Description = "zzzz" };
        Company.Expenses.Add(expense);
        var first = new BankStatementLine { Id = "A", Date = new DateTime(2025, 1, 4), Description = "qqqq", Amount = -100m };
        var second = new BankStatementLine { Id = "B", Date = new DateTime(2025, 1, 4), Description = "qqqq", Amount = -100m };
        Company.BankImportSessions.Add(new BankImportSession { Id = "S", Lines = [first, second] });

        var vm = new BankMatchingPageViewModel();
        return (vm, expense, first, second, vm.Lines.Single(r => r.Line.Id == "A"), vm.Lines.Single(r => r.Line.Id == "B"));
    }

    // Accepting it on one has to take it off the other, or accepting the leftover suggestion there
    // links one expense to two bank lines.
    [Fact]
    public void AcceptingASuggestion_TakesTheRecordOffEveryOtherLine()
    {
        var (vm, expense, first, second, rowA, rowB) = TwoLinesSuggestingOneExpense();
        Assert.Equal(BankLineMatchStatus.Suggested, second.MatchStatus);

        vm.AcceptSuggestionCommand.Execute(rowA);
        vm.AcceptSuggestionCommand.Execute(rowB);

        Assert.Equal(BankLineMatchStatus.Matched, first.MatchStatus);
        Assert.NotEqual(BankLineMatchStatus.Matched, second.MatchStatus);
        Assert.Equal("A", expense.BankMatchedLineId);
        Assert.Null(rowB.TopCandidate);
    }

    // Undoing the accept frees the expense, so the other line offers it again without a page reload.
    [Fact]
    public void UndoingAnAcceptedSuggestion_GivesTheOtherLineItsSuggestionBack()
    {
        var (vm, expense, _, second, rowA, rowB) = TwoLinesSuggestingOneExpense();
        vm.AcceptSuggestionCommand.Execute(rowA);

        Undo();
        Assert.Equal(BankLineMatchStatus.Suggested, second.MatchStatus);
        Assert.Equal(expense.Id, rowB.TopCandidate?.RecordId);

        Redo();
        Assert.Equal("A", expense.BankMatchedLineId);
        Assert.Null(rowB.TopCandidate);

        Undo();
        vm.AcceptSuggestionCommand.Execute(rowB);
        Assert.Equal("B", expense.BankMatchedLineId);
    }

    // An Indian shop's unpaid rent from an unregistered landlord, paid under reverse charge, and the bank line that pays it.
    private (BankMatchingPageViewModel Vm, Expense Rent, BankLineRow Row) RentPaidFromTheBank()
    {
        var date = new DateTime(2026, 12, 1);
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "IN", AgencyId = DocumentNumbering.GstAgencyId, IsHome = true,
            Number = "27AKXPD4821M1Z6", FilingMethodId = "regular", YearStartMonth = 4, Frequency = SalesTaxFrequency.Monthly
        });
        DocumentNumbering.For(Company)!.SetNextNumber(DocumentKind.PaymentVoucher, date, 10);
        Company.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Suresh Bhosale", Address = new Address { City = "Pune", State = "MH", Country = "India" },
            India = new SupplierIndia { GstStatus = GstStatus.Unregistered, ReverseCharge = ReverseChargeSupply.ShopRent }
        });
        RecordedTaxPart Part(string name) => new()
        {
            AgencyId = DocumentNumbering.GstAgencyId, Name = name, Percent = 9m, Taxable = 45_000m, Amount = 4_050m, ReverseCharge = true
        };
        var rent = new Expense
        {
            Id = "PUR-1", Date = date, DueDate = date.AddDays(5), SupplierId = "SUP-1", Description = "zzzz",
            Amount = 45_000m, Total = 45_000m, TaxParts = [Part("CGST"), Part("SGST/UTGST")]
        };
        Company.Expenses.Add(rent);
        ReverseChargePurchases.Issue(Company, rent);
        var line = new BankStatementLine { Id = "L1", Date = new DateTime(2026, 12, 5), Description = "qqqq", Amount = -45_000m };
        Company.BankImportSessions.Add(new BankImportSession { Id = "S", Lines = [line] });

        var vm = new BankMatchingPageViewModel();
        return (vm, rent, vm.Lines.Single(r => r.Line.Id == "L1"));
    }

    // A payment voucher keeps its number through undo and redo, since the voucher may already have been printed.
    [Fact]
    public void UndoAndRedoOfABankPayment_KeepThePaymentVouchersNumber()
    {
        var (vm, rent, row) = RentPaidFromTheBank();
        if (row.Line.MatchStatus != BankLineMatchStatus.Matched)
            vm.AcceptSuggestionCommand.Execute(row);
        Assert.Equal("PV/26-27/0010", rent.Gst?.PaymentVoucher?.Number);

        vm.UnlinkMatchCommand.Execute(row);
        Assert.Null(rent.Gst?.PaymentVoucher);
        Undo();
        Assert.Equal("PV/26-27/0010", rent.Gst?.PaymentVoucher?.Number);
        Redo();
        Undo();

        Assert.Equal("PV/26-27/0010", rent.Gst?.PaymentVoucher?.Number);
        Assert.Equal("PV/26-27/0011", DocumentNumbering.For(Company)!.Peek(DocumentKind.PaymentVoucher, rent.PaidDate!.Value));
    }
}
