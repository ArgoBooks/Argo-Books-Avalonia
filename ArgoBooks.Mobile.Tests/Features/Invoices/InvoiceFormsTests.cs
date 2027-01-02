using ArgoBooks.Mobile.UI.Features.Invoices;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Invoices;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class InvoiceDetailTests
{
    public InvoiceDetailTests() => InvoiceTestBooks.UseTestApp();

    [Fact]
    public void OpenInvoiceOffersPaymentReminderAndContact()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var ui = new FakeInvoiceUi();
        var model = new InvoiceDetailViewModel("INV-005", hub, ui);

        Assert.Equal(InvoiceDetailMode.Books, model.Mode);
        Assert.Equal("INV-005", model.Title);
        Assert.Equal(1000m, model.HeaderAmount);
        Assert.Equal(1000m, model.Balance);
        Assert.True(model.CanRecordPayment);
        Assert.True(model.CanRemind);
        Assert.Null(model.RemindNote);
        Assert.True(model.CanCall);
        Assert.Equal("Total", model.Totals[^1].Label);

        model.RecordPaymentCommand.Execute(null);
        model.RemindCommand.Execute(null);
        Assert.Equal(["invoice/INV-005/payment", "invoice/INV-005/remind"], ui.Opened);
    }

    [Fact]
    public void AReminderYourComputerCouldntSendSaysWhyAndOffersToSendAgain()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        new SendReminderViewModel("INV-005", hub, new FakeInvoiceUi()).SendCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        const string why = "The reminder for invoice INV-005 wasn't sent: the email service is down.";
        books.Move(Assert.Single(books.Pending).Id, PendingState.Rejected,
            new PhoneOpResult { Status = PhoneOpStatus.Rejected, Code = PhoneOpCodes.SendFailed, Message = why });

        var model = new InvoiceDetailViewModel("INV-005", hub, new FakeInvoiceUi());

        Assert.Equal(why, model.AttentionText);
        Assert.Equal("Send again", model.AttentionActionText);
    }

    [Fact]
    public void AnInvoiceFromThisPhoneThatWasntEmailedForWantOfPaymentsSaysWhatToDo()
    {
        var snapshot = InvoiceTestBooks.Create(canSend: false);
        var invoice = snapshot.Lists.Invoices.First(i => i.Id == "INV-005");
        invoice.PhoneUid = "op-made-here";
        var (books, hub) = InvoiceTestBooks.Fake(snapshot);
        const string why = "Invoice INV-005 is saved but wasn't sent: set up online payments in Argo Books on your computer to email invoices from your phone.";
        books.Put(new PendingItem
        {
            Id = "op-made-here", CompanyUid = books.CompanyUid, Kind = PhoneOpKinds.InvoiceCreate, State = PendingState.Booked,
            CreatedAt = snapshot.GeneratedAt.AddHours(-1), UpdatedAt = snapshot.GeneratedAt,
            Result = new PhoneOpResult { Status = PhoneOpStatus.Booked, Code = PhoneOpCodes.PortalNotSetUp, Message = why, RecordId = "INV-005" }
        });

        var model = new InvoiceDetailViewModel("INV-005", hub, new FakeInvoiceUi());

        Assert.Equal(why, model.AttentionText);
        Assert.Null(model.AttentionActionText);
    }

    [Fact]
    public void WithoutSendingTheReminderIsExplained()
    {
        var (_, hub) = InvoiceTestBooks.Fake(InvoiceTestBooks.Create(canSend: false));
        var model = new InvoiceDetailViewModel("INV-005", hub, new FakeInvoiceUi());

        Assert.False(model.CanRemind);
        Assert.Equal("Set up online payments on your computer to send invoices from your phone.", model.RemindNote);
    }

    [Fact]
    public void PaidInvoiceKeepsOnlyContactAndShowsEachTax()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var model = new InvoiceDetailViewModel("INV-002", hub, new FakeInvoiceUi());

        Assert.False(model.CanRecordPayment);
        Assert.False(model.ShowOpenActions);
        Assert.True(model.ShowContactActions);
        Assert.Contains(model.Totals, t => t.Label == "HST (13%)" && t.Amount == 130m);
        var payment = Assert.Single(model.Payments);
        Assert.Equal("Cash", payment.Title);
    }

    [Fact]
    public void HistoryAfterTheBooksWereMadeShowsAtThatTime()
    {
        var books = InvoiceTestBooks.Create();
        var invoice = books.Lists.Invoices.First(i => i.Id == "INV-005");
        invoice.History = [new SnapHistoryEntry { Action = "Resent", At = books.GeneratedAt.AddHours(5), Details = "Invoice re-sent to kevin@lee.example" }];
        invoice.History.Add(new SnapHistoryEntry { Action = "Sent", At = books.GeneratedAt, Details = "Invoice sent to kevin@lee.example" });
        var (_, hub) = InvoiceTestBooks.Fake(books);

        var model = new InvoiceDetailViewModel("INV-005", hub, new FakeInvoiceUi());

        Assert.Equal(2, model.History.Count);
        Assert.Equal(model.History[0].When, model.History[1].When);
        Assert.Equal("Sent again", model.History[0].Title);
    }

    [Fact]
    public void PhoneInvoiceShowsItsEstimateAndCanBeEdited()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var op = books.CreateOp(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
        {
            CustomerId = "CUS-1",
            IssueDate = InvoiceTestBooks.Today,
            DueDate = InvoiceTestBooks.Today.AddDays(15),
            Lines = [new PhoneLine { Description = "Repairs", Quantity = 2, UnitPrice = 100m }],
            PhoneEstimate = new PhoneEstimate { Subtotal = 200m, Tax = 26m, Total = 226m }
        });
        var item = books.SaveAsync(op, []).GetAwaiter().GetResult();
        var ui = new FakeInvoiceUi();

        var model = new InvoiceDetailViewModel(item.Id, hub, ui);

        Assert.Equal(InvoiceDetailMode.Phone, model.Mode);
        Assert.Equal(226m, model.HeaderAmount);
        Assert.Equal("15 days", model.TermsText);
        Assert.Equal(200m, Assert.Single(model.Lines).Amount);
        Assert.True(model.CanEditPending);
        model.EditPendingCommand.Execute(null);
        Assert.Equal([InvoiceRoutes.Edit(item.Id)], ui.Opened);
    }

    [Fact]
    public void MissingInvoiceSaysSoCalmly()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var model = new InvoiceDetailViewModel("INV-999", hub, new FakeInvoiceUi());

        Assert.Equal(InvoiceDetailMode.Missing, model.Mode);
        Assert.False(model.ShowFooter);
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class RecordPaymentTests
{
    public RecordPaymentTests() => InvoiceTestBooks.UseTestApp();

    [Fact]
    public void StartsWithWhatIsLeftAndTheCustomersMethod()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var model = new RecordPaymentViewModel("INV-003", hub: hub, ui: new FakeInvoiceUi());

        Assert.Equal(2000m, model.Amount);
        Assert.Equal("CreditCard", model.Method);
        Assert.Equal(InvoiceTestBooks.Today, model.Date);
        Assert.Null(model.Message);
    }

    [Fact]
    public void BlocksMoreThanIsLeft()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var model = new RecordPaymentViewModel("INV-004", hub: hub, ui: new FakeInvoiceUi()) { Amount = 600m };

        Assert.Equal("That's more than the $500.00 left to pay. Enter $500.00 or less.", model.Message);
        model.SaveCommand.Execute(null);
        Assert.Empty(books.Pending);
    }

    [Fact]
    public void SavesThePaymentForTheComputer()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var ui = new FakeInvoiceUi();
        var model = new RecordPaymentViewModel("INV-004", hub: hub, ui: ui) { Amount = 200m, Reference = " ACH-1 " };

        model.SaveCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        var item = Assert.Single(books.Pending);
        var data = item.Op!.DataAs<PaymentRecordData>();
        Assert.Equal("INV-004", data.InvoiceId);
        Assert.Equal(200m, data.Amount);
        Assert.Equal("ACH-1", data.Reference);
        Assert.Equal("rev-INV-004", data.InvoiceRevision);
        Assert.Equal(500m, data.InvoiceBalance);
        Assert.Equal(["PAY-INV-004"], data.SeenPaymentIds);
        Assert.Single(ui.ClosedSheets);
        Assert.Single(ui.Toasts);
    }

    [Fact]
    public void PaymentsOnTheirWayCountAgainstTheBalance()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var op = books.CreateOp(PhoneOpKinds.PaymentRecord, new PaymentRecordData { InvoiceId = "INV-004", Amount = 100m, Date = InvoiceTestBooks.Today });
        var first = books.SaveAsync(op, []).GetAwaiter().GetResult();

        var model = new RecordPaymentViewModel("INV-004", hub: hub, ui: new FakeInvoiceUi());
        Assert.Equal(400m, model.LeftToPay);

        var edit = new RecordPaymentViewModel("INV-004", first.Id, hub, new FakeInvoiceUi());
        Assert.Equal(500m, edit.LeftToPay);
        Assert.Equal(100m, edit.Amount);
        edit.Amount = 150m;
        edit.SaveCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        Assert.Equal(first.Id, Assert.Single(books.Pending).Id);
    }

    [Fact]
    public void AnInvoiceInAnotherCurrencyTakesThatCurrencysDecimalsFromTheComputer()
    {
        var snapshot = InvoiceTestBooks.Create();
        snapshot.Capabilities.Currencies = [new SnapCurrency { Code = "HUF", Symbol = "Ft", DecimalPlaces = 0, Name = "Hungarian Forint" }];
        var invoice = snapshot.Lists.Invoices.First(i => i.Id == "INV-004");
        invoice.Currency = "HUF";
        invoice.OriginalBalance = 50000m;
        var (_, hub) = InvoiceTestBooks.Fake(snapshot);

        var model = new RecordPaymentViewModel("INV-004", hub: hub, ui: new FakeInvoiceUi());

        Assert.Equal("HUF", model.Currency.Code);
        Assert.Equal(0, model.Currency.DecimalPlaces);
    }

    [Fact]
    public void AsksForAnAmount()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var model = new RecordPaymentViewModel("INV-004", hub: hub, ui: new FakeInvoiceUi()) { Amount = 0m };

        Assert.Equal("Enter the amount you received.", model.Check());
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class SendReminderTests
{
    public SendReminderTests() => InvoiceTestBooks.UseTestApp();

    [Fact]
    public void SendsToTheTypedAddressWithNoMessage()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var model = new SendReminderViewModel("INV-005", hub, new FakeInvoiceUi());
        Assert.Equal("kevin@lee.example", model.SendTo);

        model.SendTo = "accounts@lee.example";
        model.SendCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        var data = Assert.Single(books.Pending).Op!.DataAs<InvoiceRemindData>();
        Assert.Equal("INV-005", data.InvoiceId);
        Assert.Equal("accounts@lee.example", data.SendTo);
        Assert.Equal("kevin@lee.example", data.ShownTo);
        Assert.Null(data.Message);
    }

    [Fact]
    public void ChecksTheAddress()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var model = new SendReminderViewModel("INV-005", hub, new FakeInvoiceUi()) { SendTo = "kevin@lee" };

        model.SendCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        Assert.StartsWith("Check the email address.", model.Message);
        Assert.Empty(books.Pending);
    }

    [Fact]
    public void CannotSendWithoutOnlinePayments()
    {
        var (_, hub) = InvoiceTestBooks.Fake(InvoiceTestBooks.Create(canSend: false));
        var model = new SendReminderViewModel("INV-005", hub, new FakeInvoiceUi());

        Assert.False(model.CanSave);
        Assert.NotNull(model.BlockedText);
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class NewInvoiceTests
{
    public NewInvoiceTests() => InvoiceTestBooks.UseTestApp();

    [Fact]
    public void EmptyFormSaysWhatToDo()
    {
        var (books, hub) = InvoiceTestBooks.Fake();
        var model = new NewInvoiceViewModel(hub: hub, ui: new FakeInvoiceUi());

        model.SaveCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        Assert.Equal("Choose a customer for this invoice.", model.CustomerMessage);
        Assert.Equal("Add at least one item.", model.LinesMessage);
        Assert.Equal(model.CustomerMessage, model.SaveBlockedText);
        Assert.Null(model.DraftNote);
        Assert.Empty(books.Pending);
    }

    [Fact]
    public void SavesTheInvoiceWithAnEstimateAndSendsIt()
    {
        var snapshot = InvoiceTestBooks.Create();
        var latest = snapshot.Lists.Invoices.First(i => i.Id == "INV-003");
        latest.Subtotal = 2000m;
        latest.Tax = 260m;
        var (books, hub) = InvoiceTestBooks.Fake(snapshot);
        var ui = new FakeInvoiceUi();
        var customer = snapshot.Lists.Customers.First(c => c.Id == "CUS-2");
        ui.Customers.Enqueue(new CustomerChoice(customer, null));
        ui.Products.Enqueue(new ProductChoice(null, 0m));
        ui.LineResults.Enqueue(new LineEditResult(new LineEdit(null, "Consulting", 3, 100m), false));
        var model = new NewInvoiceViewModel(hub: hub, ui: ui);

        model.PickCustomerCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        model.AddLineCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        Assert.Equal(300m, model.Subtotal);
        Assert.Equal(39m, model.EstimatedTax);
        Assert.Equal("About $339.00", model.EstimateText);
        Assert.Equal("Save and send", model.SaveText);
        Assert.Equal("sarah@mitchell.example", model.SendTo);
        Assert.Equal(30, model.TermsDays);

        model.SaveCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        var data = Assert.Single(books.Pending).Op!.DataAs<InvoiceCreateData>();
        Assert.Equal("CUS-2", data.CustomerId);
        Assert.True(data.Send);
        Assert.Equal("sarah@mitchell.example", data.SendTo);
        Assert.Equal("sarah@mitchell.example", data.ShownTo);
        Assert.Null(data.Message);
        Assert.Equal(339m, data.PhoneEstimate?.Total);
        Assert.Equal("Consulting", Assert.Single(data.Lines).Description);
        Assert.Equal(1, ui.ModalsClosed);
    }

    [Fact]
    public void WithoutSendingTheButtonIsJustSave()
    {
        var (_, hub) = InvoiceTestBooks.Fake(InvoiceTestBooks.Create(canSend: false));
        var model = new NewInvoiceViewModel(hub: hub, ui: new FakeInvoiceUi());

        Assert.False(model.WillSend);
        Assert.Equal("Save as draft", model.SaveText);
        Assert.Contains("record payments", model.DraftNote);
        Assert.NotNull(model.SendNote);
        Assert.False(model.BuildData().Send);
        Assert.Null(model.BuildData().ShownTo);
    }

    [Fact]
    public void SavingADraftSaysItIsADraft()
    {
        var (_, hub) = InvoiceTestBooks.Fake(InvoiceTestBooks.Create(canSend: false));
        var ui = new FakeInvoiceUi();
        ui.LineResults.Enqueue(new LineEditResult(new LineEdit(null, "Consulting", 1, 100m), false));
        ui.Products.Enqueue(new ProductChoice(null, 0m));
        var model = new NewInvoiceViewModel("CUS-3", hub: hub, ui: ui);

        model.AddLineCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        model.SaveCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        Assert.StartsWith("Draft saved.", Assert.Single(ui.Toasts));
    }

    [Theory]
    [InlineData(" robert KIM ", "CUS-3")]
    [InlineData("Nadia Rahman", null)]
    public void ANameFromTheCustomersListIsTheCustomerOfThatName_OrSomeoneNew(string name, string? id)
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var model = new NewInvoiceViewModel(hub: hub, ui: new FakeInvoiceUi(), customerName: name);

        Assert.Equal(name.Trim(), model.CustomerTitle, ignoreCase: true);
        Assert.Equal(id, model.BuildData().CustomerId);
        Assert.Equal(id is null, model.BuildData().NewCustomer is not null);
    }

    [Fact]
    public void AnAddressTypedOverTheCustomersIsSentWithTheOneShown()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var model = new NewInvoiceViewModel("CUS-2", hub: hub, ui: new FakeInvoiceUi()) { SendTo = "accounts@mitchell.example" };

        var data = model.BuildData();

        Assert.Equal(("accounts@mitchell.example", "sarah@mitchell.example"), (data.SendTo, data.ShownTo));
    }

    [Fact]
    public void CustomerFromTheRouteBringsTheirTerms()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var model = new NewInvoiceViewModel("CUS-3", hub: hub, ui: new FakeInvoiceUi());

        Assert.Equal("Robert Kim", model.CustomerTitle);
        Assert.Equal(30, model.TermsDays);
        model.Is15Days = true;
        Assert.Equal(InvoiceTestBooks.Today.AddDays(15), model.DueDate);
    }

    [Fact]
    public void ClosingAHalfMadeInvoiceAsksFirst()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var ui = new FakeInvoiceUi { ConfirmAnswer = false };
        var model = new NewInvoiceViewModel(hub: hub, ui: ui) { Notes = "Hello" };

        Assert.True(model.OnBackRequested());
        Assert.Equal(["Discard this invoice?"], ui.Confirms);
        Assert.Equal(0, ui.ModalsClosed);
    }

    [Fact]
    public void ADueDateBeforeTheIssueDateIsCaught()
    {
        var (_, hub) = InvoiceTestBooks.Fake();
        var ui = new FakeInvoiceUi();
        ui.Dates.Enqueue(InvoiceTestBooks.Today.AddDays(-3));
        var model = new NewInvoiceViewModel(hub: hub, ui: ui);

        model.PickDueDateCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        model.Validate();

        Assert.Equal("Pick a due date on or after the issue date.", model.DueMessage);
    }

    [Fact]
    public void LooksPickTheMostSpecificPaymentKind()
    {
        var writeOff = new SnapPayment { Amount = -50m, IsRefund = true, IsCreditNote = true, IsBadDebt = true };
        var credit = new SnapPayment { Amount = -50m, IsRefund = true, IsCreditNote = true };

        Assert.Equal("Written off", InvoiceLook.PaymentTitle(writeOff));
        Assert.Equal("Credit note", InvoiceLook.PaymentTitle(credit));
        Assert.Equal("On receipt", InvoiceLook.Terms(InvoiceTestBooks.Today, InvoiceTestBooks.Today));
        Assert.Equal("30 days", InvoiceLook.Terms(InvoiceTestBooks.Today, InvoiceTestBooks.Today.AddDays(30)));
        Assert.Equal("invoice/new?edit=abc", InvoiceRoutes.Edit("abc"));
        Assert.Equal(Routes.NewInvoice, InvoiceRoutes.New());
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class InvoiceSheetTests
{
    public InvoiceSheetTests() => InvoiceTestBooks.UseTestApp();

    [Fact]
    public void ANewCustomerNamedLikeOneInTheBooksOffersThatCustomerFirst()
    {
        var picked = new List<CustomerChoice>();
        var model = new CustomerPickerViewModel(InvoiceTestBooks.Create(), picked.Add);
        model.StartNewCommand.Execute(null);
        model.NewEmail = "robert@kim.example";

        model.NewName = " robert kim ";

        Assert.True(model.HasNameMatch);
        Assert.Equal("Use the existing Robert Kim", model.UseMatchText);
        Assert.Equal("Add as new", model.UseNewText);
        model.UseMatchCommand.Execute(null);
        model.UseNewCommand.Execute(null);
        Assert.Equal(["CUS-3", null], picked.Select(p => p.Id));
        Assert.Equal("robert kim", picked[1].New?.Name);

        model.NewName = "Robert Kimball";
        Assert.False(model.HasNameMatch);
        Assert.Equal("Use this customer", model.UseNewText);
    }

    [Theory]
    [InlineData("1.5", 1.5, null)]
    [InlineData(" 3 ", 3.0, null)]
    [InlineData("0", null, "Enter a quantity above zero.")]
    [InlineData("1.555", null, "Use up to 2 decimal places.")]
    [InlineData("two", null, "Enter a number, such as 2 or 1.5.")]
    [InlineData("", null, "Enter a quantity.")]
    public void AQuantityIsTypedWithUpToTwoDecimals(string text, double? quantity, string? message) =>
        Assert.Equal(((decimal?)quantity, message), LineEditorViewModel.ReadQuantity(text));

    [Fact]
    public void ATypedQuantityStepsByOneAndAWrongOneIsNotSaved()
    {
        var done = new List<LineEditResult>();
        var model = new LineEditorViewModel(new LineEdit(null, "Labour", 1, 80m), isNew: true, ArgoBooks.Mobile.UI.DisplaySettings.Current.Currency, done.Add);

        model.QuantityInput = "1.5";
        model.IncreaseCommand.Execute(null);
        Assert.Equal((2.5m, "2.5"), (model.Quantity, model.QuantityInput));

        model.QuantityInput = "0";
        model.SaveCommand.Execute(null);
        Assert.Empty(done);

        model.QuantityInput = "0.25";
        model.SaveCommand.Execute(null);
        Assert.Equal(0.25m, Assert.Single(done).Line?.Quantity);
    }
}
