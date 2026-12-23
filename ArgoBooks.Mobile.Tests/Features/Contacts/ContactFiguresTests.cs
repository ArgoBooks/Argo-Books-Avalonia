using ArgoBooks.Mobile.UI.Features.Contacts;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Contacts;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class ContactFiguresTests
{
    [Fact]
    public void AWriteOffCarriesEveryFlagSoItIsCheckedFirst()
    {
        Assert.Equal(ContactFigures.PaymentKind.WriteOff, ContactFigures.KindOf(new SnapPayment { IsRefund = true, IsCreditNote = true, IsBadDebt = true }));
        Assert.Equal(ContactFigures.PaymentKind.CreditNote, ContactFigures.KindOf(new SnapPayment { IsRefund = true, IsCreditNote = true }));
        Assert.Equal(ContactFigures.PaymentKind.Refund, ContactFigures.KindOf(new SnapPayment { IsRefund = true }));
        Assert.Equal(ContactFigures.PaymentKind.Payment, ContactFigures.KindOf(new SnapPayment()));
    }

    [Fact]
    public void PaidThisYearCountsPaymentsLessRefundsPlusSalesPaidOnTheSpot()
    {
        var books = ContactsTestBooks.Build();

        Assert.Equal(300m, ContactFigures.PaidBy(books, "CUS-3", 2026));
        Assert.Equal(90m, ContactFigures.PaidBy(books, "CUS-1", 2026));
    }

    [Fact]
    public void BilledAndSpentAddUpTheYearsRowsAndSkipRowsWaitingForARate()
    {
        var books = ContactsTestBooks.Build();
        books.Lists.Transactions.Add(new SnapTransaction { Id = "EXP-9", Kind = SnapTransactionKind.Expense, Date = new DateOnly(2026, 12, 1), CounterpartyId = "SUP-1", Total = 0m, OriginalTotal = 50m, Currency = "USD", Pending = true });

        Assert.Equal(1500m, ContactFigures.BilledTo(books, "CUS-3", 2026));
        Assert.Equal(600m, ContactFigures.SpentWith(books, "SUP-1", 2026));
        Assert.Equal(300m, ContactFigures.SpentWith(books, "SUP-1", 2025));
        Assert.Equal(600m, ContactFigures.SpendingIn(books, 2026)["SUP-1"]);
    }

    [Fact]
    public void ProductLinesCountUnitsAndAmountsForTheYear()
    {
        var books = ContactsTestBooks.Build();

        Assert.Equal((2m, 240m, 1), ContactFigures.LinesFor(books, "PRD-1", SnapTransactionKind.Revenue, 2026));
        Assert.Equal((0m, 0m, 0), ContactFigures.LinesFor(books, "PRD-1", SnapTransactionKind.Expense, 2026));
    }

    [Fact]
    public void FirstSeenIsTheEarliestSaleOrSentInvoice()
    {
        var books = ContactsTestBooks.Build();

        Assert.Equal(new DateOnly(2026, 10, 1), ContactFigures.FirstSeen(books, "CUS-3"));
        Assert.Null(ContactFigures.FirstSeen(books, "CUS-2"));
    }
}
