using ArgoBooks.Mobile.UI.Features.Transactions;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Transactions.TransactionsTestData;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Transactions;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class TransactionDetailViewModelTests
{
    public TransactionDetailViewModelTests()
    {
        UiThread.Post = action => action();
        ArgoBooks.Mobile.Tests.UI.HeadlessAvalonia.Ensure();
    }

    private static (TransactionDetailViewModel Model, RecordingHost Host, FakeBooks Books) Open(string id, bool pending = false,
        Action<FakeBooks>? setUp = null)
    {
        var (books, hub) = Company();
        setUp?.Invoke(books);
        var host = new RecordingHost();
        return (new TransactionDetailViewModel(id, pending, hub, host, Clock), host, books);
    }

    [Fact]
    public void ABookedExpenseShowsItsFactsLinesAndTaxes()
    {
        var (model, _, _) = Open("PUR-3");

        Assert.Equal(TransactionDetailState.Record, model.State);
        Assert.Equal("Expense", model.PageTitle);
        Assert.Equal("Apex Computing", model.Title);
        Assert.Equal(175.82m, model.Amount);
        Assert.Equal(MoneyDirection.Out, model.Direction);
        var supplier = model.Facts.Single(f => f.Label == "Supplier");
        Assert.Equal(Routes.Supplier("SUP-1"), supplier.Route);
        Assert.Equal("Credit Card", model.Facts.Single(f => f.Label == "Payment method").Value);
        Assert.Equal("PUR-3", model.Facts.Single(f => f.Label == "Reference").Value);
        Assert.Equal("On your computer", model.Facts.Single(f => f.Label == "Created").Value);
        Assert.Equal(["Cordless Drill", "Clamp"], model.Lines.Select(l => l.Title));
        Assert.Equal("2 \u00D7 $13.99", model.Lines[1].Detail);
        Assert.Equal(["Subtotal", "GST 5%", "PST 7%", "Total"], model.Sums.Select(s => s.Label));
        Assert.Equal("Shelving for the back room.", model.Notes);
        Assert.Equal("Edit this on your computer.", model.QuietNote);
        Assert.False(model.ShowFooter);
    }

    [Fact]
    public void AReceiptKeptOnTheComputerSaysSo()
    {
        var (model, _, _) = Open("PUR-3");

        Assert.Equal(ReceiptState.OnComputer, model.Receipt);
        Assert.Equal("Receipt is on your computer", model.ReceiptTitle);
        Assert.Equal("apex.png", model.ReceiptMessage);
        Assert.False(model.CanAttach);
    }

    [Fact]
    public void NoReceiptOffersToAttachOne()
    {
        var (model, host, _) = Open("PUR-10");

        Assert.Equal(ReceiptState.None, model.Receipt);
        Assert.True(model.CanAttach);
        model.AttachCommand.Execute(null);
        Assert.Equal("capture/scan?attachTo=PUR-10&kind=expense", Assert.Single(host.Opened));
    }

    [Fact]
    public void ASaleLinksItsCustomerAndInvoice()
    {
        var (model, host, _) = Open("SAL-1");

        Assert.Equal("Revenue", model.PageTitle);
        Assert.Equal("Paid", model.PillText);
        var invoice = model.Facts.Single(f => f.Label == "Invoice");
        Assert.Equal("INV-2025-001", invoice.Value);
        model.OpenRouteCommand.Execute(invoice.Route);
        model.OpenRouteCommand.Execute(model.Facts.Single(f => f.Label == "Customer").Route);
        Assert.Equal([Routes.Invoice("INV-1"), Routes.Customer("CUS-1")], host.Opened);
    }

    [Fact]
    public void ARefundShowsWhatCameBackWithoutTheOldPrices()
    {
        var (model, _, _) = Open("PUR-11");

        Assert.Equal("Refund", model.PageTitle);
        Assert.Equal("Returned", model.ItemsTitle);
        Assert.Null(Assert.Single(model.Lines).Amount);
        var sum = Assert.Single(model.Sums);
        Assert.Equal(("Refunded", -79.64m), (sum.Label, sum.Amount));
        Assert.Equal("On a phone", model.Facts.Single(f => f.Label == "Created").Value);
    }

    [Fact]
    public void AForeignAmountWaitsForItsRate()
    {
        var (model, _, _) = Open("PUR-4");

        Assert.Equal("84.20\u00A0EUR", model.AmountText);
        Assert.Equal("Rate pending", model.PillText);
        Assert.True(model.ShowAmountText);
        Assert.False(model.ShowAmount);
    }

    [Fact]
    public void APhoneItemInAnotherCurrencyShowsItsOwnCurrency()
    {
        var data = Data(Today, "Cafe de Flore", 84.20m, ("TVA", 14.03m, 20m));
        data.Currency = "EUR";
        var (model, _, _) = Open("phone-eur", pending: true, setUp: books => books.SetPending([Item(books, "phone-eur", PendingState.Sent, data)]));

        Assert.Equal("84.20\u00A0EUR", model.AmountText);
        Assert.True(model.ShowAmountText);
        Assert.All(model.Sums, s => Assert.Equal("EUR", s.Currency?.Code));
    }

    [Fact]
    public void ASingleItemAtTheTotalNeedsNoItemsCard()
    {
        var (model, _, _) = Open("PUR-10");

        Assert.False(model.ShowItems);
    }

    [Fact]
    public void AMissingTransactionSaysItIsNotInTheBooks()
    {
        var (model, _, _) = Open("PUR-999");

        Assert.Equal(TransactionDetailState.Missing, model.State);
        Assert.Equal("This transaction isn't in your books", model.MissingTitle);
    }

    [Fact]
    public void BeforeTheFirstCopyItWaits()
    {
        var books = new FakeBooks(null);
        var model = new TransactionDetailViewModel("PUR-3", false, new FakeBooksHub(books), new RecordingHost(), Clock);

        Assert.Equal(TransactionDetailState.Loading, model.State);
    }

    [Fact]
    public void PhotosThisPhoneTookShowOnTheBookedRecord()
    {
        var (model, host, _) = Open("PUR-11", setUp: books => books.SetPending(
        [
            Item(books, "phone-refund", PendingState.Booked, Data(new DateOnly(2026, 12, 19), "ComputeHub Distributors", -79.64m),
                attachments: ["C:/phone/refund-1.jpg", "C:/phone/refund-2.jpg"])
        ]));

        Assert.Equal(ReceiptState.OnPhone, model.Receipt);
        Assert.Equal(2, model.Photos.Count);
        Assert.Equal("Scanned on this phone", model.Facts.Single(f => f.Label == "Created").Value);
        model.OpenPhotoCommand.Execute(model.Photos[1]);
        Assert.Equal("viewer?start=1", Assert.Single(host.Opened));
        Assert.Equal(["C:/phone/refund-1.jpg", "C:/phone/refund-2.jpg"], Assert.IsAssignableFrom<IReadOnlyList<string>>(host.Parameters[0]));
    }

    [Fact]
    public void AnItemTheComputerSentBackShowsItsWordsAndOffersAnEdit()
    {
        var (model, host, _) = Open("phone-1", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "phone-1", PendingState.Rejected, Data(new DateOnly(2025, 9, 3), "Lakeside Roasters", 23.63m, ("GST", 1.13m, 5m)),
                code: PhoneOpCodes.Conflict, error: "That date is in a sales tax return that's already filed.")
        ]));

        Assert.Equal("This needs a look", model.AttentionTitle);
        Assert.Equal("That date is in a sales tax return that's already filed.", model.AttentionMessage);
        Assert.Equal("Needs a look", model.PillText);
        Assert.Equal(StepState.Attention, model.Steps[^1].State);
        Assert.Equal(["Subtotal", "GST 5%", "Total"], model.Sums.Select(s => s.Label));
        Assert.Equal("Edit and send again", model.PrimaryText);
        Assert.True(model.CanDiscard);
        model.PrimaryCommand.Execute(null);
        Assert.Equal("transaction/new?kind=expense&edit=phone-1", Assert.Single(host.Opened));
    }

    [Fact]
    public void ABookedPaymentShowsItsInvoiceAndOpensIt()
    {
        var (model, host, _) = Open("pay-1", pending: true, setUp: books =>
        {
            var op = books.CreateOp(PhoneOpKinds.PaymentRecord, new PaymentRecordData { InvoiceId = "INV-1", Date = new DateOnly(2026, 12, 20), Amount = 50m, Reference = "E-transfer 88" });
            op.OpId = "pay-1";
            var at = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
            books.SetPending([new PendingItem
            {
                Id = "pay-1", CompanyUid = books.CompanyUid, Kind = PhoneOpKinds.PaymentRecord, State = PendingState.Booked,
                CreatedAt = at, UpdatedAt = at, SentAt = at, Op = op, Title = "Payment on #INV-2025-001", Amount = 50m,
                Result = new PhoneOpResult { RecordId = "PAY-9", RecordKind = "payment" }
            }]);
        });

        var invoice = model.Facts.Single(f => f.Label == "Invoice");
        Assert.Equal("#INV-2025-001 \u00b7 Nicole Garcia", invoice.Value);
        Assert.Equal(Routes.Invoice("INV-1"), invoice.Route);
        Assert.Equal("E-transfer 88", model.Facts.Single(f => f.Label == "Reference").Value);
        Assert.Equal("Open in your books", model.PrimaryText);
        model.PrimaryCommand.Execute(null);
        Assert.Equal(Routes.Invoice("INV-1"), Assert.Single(host.Opened));
    }

    [Fact]
    public async Task AHeldItemCanBeTriedAgain()
    {
        var (model, host, books) = Open("phone-1", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "phone-1", PendingState.Held, Data(Today, "Lakeside Roasters", 23.63m), code: PhoneOpCodes.UnsupportedKind)
        ]));

        Assert.Equal("Try again", model.PrimaryText);
        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(["phone-1"], books.Retried);
        Assert.Single(host.Snackbars);
    }

    [Fact]
    public async Task DiscardAsksFirstThenGoesBack()
    {
        var (model, host, books) = Open("phone-1", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "phone-1", PendingState.Ready, Data(Today, "Lakeside Roasters", 23.63m))
        ]));

        await model.DiscardCommand.ExecuteAsync(null);

        Assert.Equal("Discard this expense?", Assert.Single(host.Confirms).Title);
        Assert.Empty(books.Pending);
        Assert.Equal(1, host.Backs);
    }

    [Fact]
    public async Task DiscardDoesNothingWhenTheUserCancels()
    {
        var (model, host, books) = Open("phone-1", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "phone-1", PendingState.Ready, Data(Today, "Lakeside Roasters", 23.63m))
        ]));
        host.ConfirmAnswer = false;

        await model.DiscardCommand.ExecuteAsync(null);

        Assert.Single(books.Pending);
        Assert.Equal(0, host.Backs);
    }

    [Fact]
    public void ASentItemWaitsForTheComputer()
    {
        var (model, _, _) = Open("phone-1", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "phone-1", PendingState.Sent, Data(Today, "Lakeside Roasters", 23.63m))
        ]));

        Assert.Equal([StepState.Done, StepState.Done, StepState.Current], model.Steps.Select(s => s.State));
        Assert.Null(model.PrimaryText);
        Assert.False(model.CanDiscard);
        Assert.False(model.ShowFooter);
    }

    [Fact]
    public void ADraftOffersToFinishIt()
    {
        var (model, host, _) = Open("draft-1", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "draft-1", PendingState.Draft, null, attachments: ["C:/phone/a.jpg"])
        ]));

        Assert.Equal("Receipt to review", model.PageTitle);
        Assert.Equal("Finish this receipt", model.PrimaryText);
        Assert.Equal(StepState.Current, model.Steps[1].State);
        model.PrimaryCommand.Execute(null);
        Assert.Equal("transaction/new?kind=expense&prefill=draft-1", Assert.Single(host.Opened));
    }

    [Fact]
    public void OnceBookedThePhoneItemShowsTheRecordFromTheBooks()
    {
        var (model, _, _) = Open("phone-refund", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "phone-refund", PendingState.Booked, Data(new DateOnly(2026, 12, 19), "ComputeHub Distributors", -79.64m))
        ]));

        Assert.Equal("Refund", model.PageTitle);
        Assert.Equal("Edit this on your computer.", model.QuietNote);
    }

    [Fact]
    public void ADiscardedItemSaysItIsGone()
    {
        var (model, _, _) = Open("phone-gone", pending: true);

        Assert.Equal(TransactionDetailState.Missing, model.State);
        Assert.Equal("This isn't on this phone anymore", model.MissingTitle);
    }

    [Fact]
    public void TheBooksArrivingUpdateTheOpenPage()
    {
        var (model, _, books) = Open("phone-1", pending: true, setUp: books => books.SetPending(
        [
            Item(books, "phone-1", PendingState.Sent, Data(Today, "Lakeside Roasters", 23.63m))
        ]));
        var snapshot = Books();
        snapshot.Lists.Transactions.Add(Expense("PUR-50", Today, null, "Lakeside Roasters", "From the phone", "Meals", 23.63m, "CreditCard"));
        snapshot.Lists.Transactions[^1].PhoneUid = "phone-1";

        books.SetSnapshot(snapshot);

        Assert.Equal("PUR-50", model.Facts.Single(f => f.Label == "Reference").Value);
    }
}
