using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>Books and sends invoices made on the phone in an in-memory company, through a fake portal, so nothing reaches the network.</summary>
public class PhoneInvoiceHandlerTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service();

    private readonly CompanyData _data = new();
    private readonly FakeInvoicePortal _portal = new();
    private readonly PhoneInvoiceHandler _handler;

    public PhoneInvoiceHandlerTests()
    {
        _data.Customers.Add(new Customer { Id = "CUS-001", Name = "Acme Ltd", Email = "billing@acme.test" });
        _data.Products.Add(new Product { Id = "PRD-1", Name = "Widget", Type = CategoryType.Revenue, UnitPrice = 50m });
        _handler = Handler(_portal, freePlanSends: null);
    }

    private static PhoneInvoiceHandler Handler(IInvoicePortal? portal, IUsageLimitService? freePlanSends) =>
        new(() => new InvoiceSendService(portal, freePlanSends), Rules);

    private static InvoiceCreateData Payload(bool send, params PhoneLine[] lines) => new()
    {
        CustomerId = "CUS-001",
        IssueDate = new DateOnly(2026, 3, 10),
        DueDate = new DateOnly(2026, 4, 9),
        Lines = lines.Length > 0 ? [.. lines] : [new PhoneLine { ProductId = "PRD-1", Quantity = 2, UnitPrice = 50m }],
        Send = send
    };

    private static Task<PhoneOpResult> Send(PhoneInvoiceHandler handler, CompanyData data, PhoneOpResult created,
        bool reminder = false, string? sendTo = null, string? message = null) =>
        handler.SendAsync(data, created.RecordId!, sendTo, message, reminder, CancellationToken.None);

    [Fact]
    public void Create_NumbersEachInvoice_AndNamesTheNumberInTheResult()
    {
        var draft = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: false));
        var toSend = _handler.Create(_data, PhoneInvoiceOps.Create("op-2"), Payload(send: true));

        Assert.Equal((PhoneOpStatus.Booked, (string?)null, "op-1"), (draft.Status, draft.Code, draft.OpId));
        Assert.Equal(PhoneRecordKinds.Invoice, draft.RecordKind);
        Assert.Equal(IdGenerator.FormatInvoiceNumber(1), draft.RecordLabel);
        Assert.Equal(IdGenerator.FormatInvoiceNumber(2), toSend.RecordLabel);

        var first = Assert.Single(_data.Invoices, i => i.Id == draft.RecordId);
        var second = Assert.Single(_data.Invoices, i => i.Id == toSend.RecordId);
        Assert.Equal((draft.RecordLabel, InvoiceStatus.Draft, "op-1"), (first.InvoiceNumber, first.Status, first.PhoneUid));
        Assert.Equal((toSend.RecordLabel, InvoiceStatus.Pending, "op-2"), (second.InvoiceNumber, second.Status, second.PhoneUid));

        // Booking only adds; the loop that applies the phone's changes sends and saves.
        Assert.Empty(_portal.Published);
        Assert.False(_data.ChangesMade);
    }

    [Fact]
    public void Create_TheSameOpTwice_BooksOneInvoice()
    {
        var op = PhoneInvoiceOps.Create("op-1");

        var first = _handler.Create(_data, op, Payload(send: true));
        var again = _handler.Create(_data, op, Payload(send: true));

        Assert.Single(_data.Invoices);
        Assert.Equal(PhoneOpStatus.Booked, again.Status);
        Assert.Equal(first.RecordId, again.RecordId);
        Assert.Equal(1, _data.IdCounters.Invoice);
    }

    [Fact]
    public void Create_TakesEachLinesPrice_AndKeepsTheProduct()
    {
        var payload = Payload(send: false,
            new PhoneLine { ProductId = "PRD-1", Quantity = 2, UnitPrice = 45m },
            new PhoneLine { Description = " Delivery ", Quantity = 1, UnitPrice = 10m });
        payload.Notes = "  Thanks for your business.  ";

        var result = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), payload);

        var invoice = _data.GetInvoice(result.RecordId!)!;
        Assert.Equal("CUS-001", invoice.CustomerId);
        Assert.Collection(invoice.LineItems,
            l => Assert.Equal(("PRD-1", "Widget", 2m, 45m), (l.ProductId, l.Description, l.Quantity, l.UnitPrice)),
            l => Assert.Equal(((string?)null, "Delivery", 1m, 10m), (l.ProductId, l.Description, l.Quantity, l.UnitPrice)));
        Assert.Equal((100m, 100m, 100m), (invoice.Subtotal, invoice.Total, invoice.Balance));
        Assert.Equal("Thanks for your business.", invoice.Notes);
        Assert.Equal((new DateTime(2026, 3, 10), new DateTime(2026, 4, 9)), (invoice.IssueDate, invoice.DueDate));
    }

    [Fact]
    public void Create_AQuantityWithDecimals_IsKeptAndTotalled()
    {
        var payload = Payload(send: false,
            new PhoneLine { Description = "Labour", Quantity = 1.5m, UnitPrice = 80m },
            new PhoneLine { Description = "Cable", Quantity = 2.25m, UnitPrice = 3.33m });

        var result = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), payload);

        var invoice = _data.GetInvoice(result.RecordId!)!;
        Assert.Equal([1.5m, 2.25m], invoice.LineItems.Select(l => l.Quantity));
        Assert.Equal((127.49m, 127.49m), (invoice.Subtotal, invoice.Total));
    }

    [Fact]
    public void Create_NewCustomerWithTheSameNameAndEmail_IsThatCustomer()
    {
        var payload = Payload(send: false);
        payload.CustomerId = null;
        payload.NewCustomer = new PhoneNewCustomer { Name = " acme ltd ", Email = " BILLING@acme.test ", Phone = "555-0100" };

        var result = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), payload);

        var customer = Assert.Single(_data.Customers);
        Assert.Equal(customer.Id, _data.GetInvoice(result.RecordId!)!.CustomerId);
        Assert.Equal(("Acme Ltd", "billing@acme.test", "555-0100"), (customer.Name, customer.Email, customer.Phone));
    }

    [Theory]
    [InlineData("Acme", "billing@acme.test")]
    [InlineData("Acme Ltd", null)]
    public void Create_NewCustomerMatchingOnlyTheNameOrOnlyTheEmail_IsANewCustomer(string name, string? email)
    {
        var payload = Payload(send: false);
        payload.CustomerId = null;
        payload.NewCustomer = new PhoneNewCustomer { Name = name, Email = email };

        var result = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), payload);

        Assert.Equal(2, _data.Customers.Count);
        Assert.Equal("CUS-002", _data.GetInvoice(result.RecordId!)!.CustomerId);
        Assert.Equal("billing@acme.test", _data.GetCustomer("CUS-001")!.Email);
    }

    [Fact]
    public async Task Send_ToACustomerWithAnEmail_GoesToTheEmailInTheBooks_NotTheOneThePhoneSent()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        _data.GetCustomer("CUS-001")!.Email = "new-billing@acme.test";

        var result = await Send(_handler, _data, created, sendTo: "billing@acme.test");

        Assert.Null(result.Code);
        Assert.Equal("new-billing@acme.test", Assert.Single(_portal.Published).Recipient);
    }

    [Fact]
    public async Task Send_TheAddressThePhoneShowedUnchanged_GoesToTheEmailInTheBooks()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        _data.GetCustomer("CUS-001")!.Email = "new-billing@acme.test";

        await _handler.SendAsync(_data, created.RecordId!, " Billing@acme.test ", null, reminder: false, CancellationToken.None, shownTo: "billing@acme.test");

        Assert.Equal("new-billing@acme.test", Assert.Single(_portal.Published).Recipient);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_AnAddressTypedOverTheOneShown_GoesThere_AndLeavesTheCustomersAddress(bool reminder)
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        if (reminder)
            await Send(_handler, _data, created);

        await _handler.SendAsync(_data, created.RecordId!, "accounts@acme.test", null, reminder, CancellationToken.None, shownTo: "billing@acme.test");

        Assert.Equal("accounts@acme.test", _portal.Published[^1].Recipient);
        Assert.Equal("billing@acme.test", _data.GetCustomer("CUS-001")!.Email);
    }

    [Fact]
    public async Task Send_TheSameKeyTwice_EmailsOnce()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: false));

        await _handler.SendAsync(_data, created.RecordId!, null, null, reminder: true, CancellationToken.None, sendKey: "op-remind-1");
        var again = await _handler.SendAsync(_data, created.RecordId!, null, null, reminder: true, CancellationToken.None, sendKey: "op-remind-1");

        Assert.Equal(PhoneOpStatus.Booked, again.Status);
        Assert.Equal(1, _portal.Emails);
        Assert.All(_portal.Published, p => Assert.Equal("op-remind-1", p.EmailKey));
    }

    [Fact]
    public async Task Send_WhileTheWebsiteIsStillSendingTheSameKey_IsHeldForTheNextSync()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        _portal.Replies.Enqueue(new PortalPublishResponse { Success = false, ErrorCode = InvoiceSendService.EmailInProgress, Message = "Still sending." });

        var result = await _handler.SendAsync(_data, created.RecordId!, null, null, reminder: false, CancellationToken.None, sendKey: "op-1");

        Assert.Equal((PhoneOpStatus.Held, PhoneOpCodes.SendPending), (result.Status, result.Code));
        Assert.Equal(InvoiceStatus.Pending, Assert.Single(_data.Invoices).Status);
    }

    [Fact]
    public async Task Send_WhoseAnswerNeverCame_IsHeld_AndTheRetryWithTheSameKeyEmailsOnce()
    {
        var sends = new FakeSendLimit(allowed: true);
        var handler = Handler(_portal, sends);
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        _portal.Replies.Enqueue(new PortalPublishResponse { Success = false, ErrorCode = "TIMEOUT", Message = "Request timed out.", MayHavePublished = true });

        var lost = await handler.SendAsync(_data, created.RecordId!, null, null, reminder: false, CancellationToken.None, sendKey: "op-1");
        // The website did send it; only the answer was lost.
        _portal.AlreadyEmailed("op-1");
        var retried = await handler.SendAsync(_data, created.RecordId!, null, null, reminder: false, CancellationToken.None, sendKey: "op-1");

        Assert.Equal((PhoneOpStatus.Held, PhoneOpCodes.SendPending), (lost.Status, lost.Code));
        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (retried.Status, retried.Code));
        Assert.Equal(InvoiceStatus.Sent, Assert.Single(_data.Invoices).Status);
        Assert.Equal(0, _portal.Emails);
        Assert.Equal(0, sends.Counted);
    }

    [Fact]
    public async Task Send_OutOfFreeSends_ThatTheWebsiteAlreadyEmailed_IsBookedAsSent_WithoutCounting()
    {
        var sends = new FakeSendLimit(allowed: false);
        var handler = Handler(_portal, sends);
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        _portal.AlreadyEmailed("op-1");

        var result = await handler.SendAsync(_data, created.RecordId!, null, null, reminder: false, CancellationToken.None, sendKey: "op-1");

        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (result.Status, result.Code));
        Assert.Equal(InvoiceStatus.Sent, Assert.Single(_data.Invoices).Status);
        Assert.Equal(0, sends.Counted);
        Assert.Equal(0, _portal.Emails);
    }

    [Fact]
    public async Task Send_OutOfFreeSends_NotYetEmailed_IsRefused_AndNothingIsPublished()
    {
        var handler = Handler(_portal, new FakeSendLimit(allowed: false));
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));

        var result = await handler.SendAsync(_data, created.RecordId!, null, null, reminder: false, CancellationToken.None, sendKey: "op-1");

        Assert.Equal(PhoneOpCodes.SendFailed, result.Code);
        Assert.All(_portal.Published, p => Assert.True(p.RepeatOnly));
        Assert.Equal(InvoiceStatus.Pending, Assert.Single(_data.Invoices).Status);
    }

    [Fact]
    public async Task Reminder_WhoseAnswerNeverCame_IsHeldForTheRetry()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        await _handler.SendAsync(_data, created.RecordId!, null, null, reminder: false, CancellationToken.None, sendKey: "op-1");
        _portal.Replies.Enqueue(new PortalPublishResponse { Success = false, ErrorCode = "TIMEOUT", Message = "Request timed out.", MayHavePublished = true });

        var result = await _handler.SendAsync(_data, created.RecordId!, null, null, reminder: true, CancellationToken.None, sendKey: "op-remind-1");

        Assert.Equal((PhoneOpStatus.Held, PhoneOpCodes.SendPending), (result.Status, result.Code));
        Assert.Contains("Try again", result.Message);
    }

    [Fact]
    public async Task Send_TwoInARow_ReadsTheFreeCountAgain_SoTheLastSendLeftIsUsedOnce()
    {
        var sends = new OneSendLeft();
        var handler = Handler(_portal, sends);
        var first = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        var second = handler.Create(_data, PhoneInvoiceOps.Create("op-2"), Payload(send: true));

        var sent = await Send(handler, _data, first);
        var refused = await Send(handler, _data, second);

        Assert.Null(sent.Code);
        Assert.Equal(PhoneOpCodes.SendFailed, refused.Code);
        Assert.Single(_portal.Published);
    }

    /// <summary>A free plan with one send left that keeps its answer until told to read the count again, as the real service caches it.</summary>
    private sealed class OneSendLeft : IUsageLimitService
    {
        private int _used = 24;
        private UsageCheckResult? _cached;

        public Task<UsageCheckResult> CheckUsageAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_cached ??= new UsageCheckResult { Allowed = _used < 25, MonthlyLimit = 25, Used = _used });

        public Task<UsageIncrementResult> IncrementUsageAsync(CancellationToken cancellationToken = default)
        {
            _used++;
            return Task.FromResult(new UsageIncrementResult { Success = true });
        }

        public void InvalidateCache() => _cached = null;

        public void Dispose()
        {
        }
    }

    [Fact]
    public void Create_SameNameWithAnotherEmail_IsANewCustomer()
    {
        var payload = Payload(send: false);
        payload.CustomerId = null;
        payload.NewCustomer = new PhoneNewCustomer
        {
            Name = "Acme Ltd", Email = "accounts@other.test", Phone = "555-0199", Address = "1 Main St, Halifax"
        };

        var result = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), payload);

        Assert.Equal(2, _data.Customers.Count);
        var added = _data.GetCustomer(_data.GetInvoice(result.RecordId!)!.CustomerId)!;
        Assert.Equal("CUS-002", added.Id);
        Assert.Equal(("Acme Ltd", "accounts@other.test", "555-0199", "1 Main St, Halifax"),
            (added.Name, added.Email, added.Phone, added.Address.Street));
    }

    [Fact]
    public void Create_TwoInvoicesForTheSameNewCustomer_AddTheCustomerOnce()
    {
        InvoiceCreateData ForBistro()
        {
            var payload = Payload(send: false);
            payload.CustomerId = null;
            payload.NewCustomer = new PhoneNewCustomer { Name = "Bistro", Email = "chef@bistro.test" };
            return payload;
        }

        var first = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), ForBistro());
        var second = _handler.Create(_data, PhoneInvoiceOps.Create("op-2"), ForBistro());

        Assert.Equal(2, _data.Customers.Count);
        Assert.Equal(_data.GetInvoice(first.RecordId!)!.CustomerId, _data.GetInvoice(second.RecordId!)!.CustomerId);
    }

    [Fact]
    public void Create_ProductNoLongerInTheBooks_IsNotFound()
    {
        var result = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"),
            Payload(send: false, new PhoneLine { ProductId = "PRD-GONE", Quantity = 1, UnitPrice = 5m }));

        Assert.Equal((PhoneOpStatus.Rejected, PhoneOpCodes.NotFound), (result.Status, result.Code));
        Assert.Empty(_data.Invoices);
        Assert.Equal(0, _data.IdCounters.Invoice);
    }

    [Fact]
    public void Create_WithoutLines_IsInvalid()
    {
        var payload = Payload(send: false);
        payload.Lines = [];

        var result = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), payload);

        Assert.Equal((PhoneOpStatus.Rejected, PhoneOpCodes.Invalid), (result.Status, result.Code));
        Assert.Empty(_data.Invoices);
    }

    [Fact]
    public async Task Send_PortalTurnsItDown_LeavesTheInvoiceInTheBooksUnsent()
    {
        var sends = new FakeSendLimit(allowed: true);
        var handler = Handler(_portal, sends);
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        _portal.Replies.Enqueue(new PortalPublishResponse { Success = false, Message = "Missing required fields: customerName" });

        var failed = await Send(handler, _data, created);

        var invoice = Assert.Single(_data.Invoices);
        Assert.Equal((PhoneOpStatus.Booked, PhoneOpCodes.SendFailed), (failed.Status, failed.Code));
        Assert.Equal($"Invoice {invoice.InvoiceNumber} is saved but wasn't sent: Missing required fields: customerName", failed.Message);
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
        Assert.Empty(invoice.History);
        Assert.Empty(_data.Revenues);
        Assert.Equal(0, sends.Counted);

        var retried = await Send(handler, _data, created);

        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (retried.Status, retried.Code));
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(new[] { "Published to Portal", "Sent" }, invoice.History.Select(h => h.Action));
        Assert.Single(_data.Revenues, r => r.InvoiceId == invoice.Id);
        Assert.Equal(1, sends.Counted);
        Assert.Equal(2, _portal.Published.Count);
        Assert.All(_portal.Published, p => Assert.Equal((invoice.Id, InvoiceStatus.Sent), (p.InvoiceId, p.Status)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Send_WithoutOnlinePayments_IsPortalNotSetUp(bool appHasAPortal)
    {
        var portal = new FakeInvoicePortal { IsConfigured = false };
        var handler = Handler(appHasAPortal ? portal : null, freePlanSends: null);
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));

        var result = await Send(handler, _data, created);

        Assert.Equal((PhoneOpStatus.Booked, PhoneOpCodes.PortalNotSetUp), (result.Status, result.Code));
        Assert.Equal(created.RecordId, result.RecordId);
        Assert.Equal(InvoiceStatus.Pending, Assert.Single(_data.Invoices).Status);
        Assert.Empty(portal.Published);
        Assert.Empty(_data.Revenues);
    }

    [Fact]
    public async Task Remind_OnAnInvoiceNeverSent_SendsItForTheFirstTime()
    {
        var sends = new FakeSendLimit(allowed: true);
        var handler = Handler(_portal, sends);
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: false));

        var result = await Send(handler, _data, created, reminder: true);

        var invoice = Assert.Single(_data.Invoices);
        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (result.Status, result.Code));
        Assert.Equal($"Invoice {invoice.InvoiceNumber} was sent to billing@acme.test.", result.Message);
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(new[] { "Published to Portal", "Sent" }, invoice.History.Select(h => h.Action));
        Assert.Single(_data.Revenues, r => r.InvoiceId == invoice.Id);
        Assert.Equal(1, sends.Counted);
    }

    [Fact]
    public async Task Remind_OnASentInvoice_SendsItAgainWithoutCountingIt()
    {
        var sends = new FakeSendLimit(allowed: true);
        var handler = Handler(_portal, sends);
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        await Send(handler, _data, created);

        var result = await Send(handler, _data, created, reminder: true, message: "Just a friendly reminder.");

        var invoice = Assert.Single(_data.Invoices);
        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (result.Status, result.Code));
        Assert.StartsWith($"Invoice {invoice.InvoiceNumber} was sent to billing@acme.test again.", result.Message);
        Assert.Contains("personal note", result.Message);
        Assert.Equal(new[] { "Published to Portal", "Sent", "Resent" }, invoice.History.Select(h => h.Action));
        Assert.Single(_data.Revenues);
        Assert.Equal(1, sends.Counted);
        Assert.Equal(2, _portal.Published.Count);
    }

    [Fact]
    public async Task Remind_AfterTheInvoicesPageResentAnInvoiceNeverSent_GivesItItsFirstSend()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        var invoice = Assert.Single(_data.Invoices);
        var pageResend = await new InvoiceSendService(_portal, null).RepublishAsync(invoice, _data, InvoiceTemplateFactory.TemplateOf(invoice, _data));
        InvoiceSendService.RecordResent(invoice, "billing@acme.test");

        var result = await Send(_handler, _data, created, reminder: true);

        Assert.Null(pageResend.Failure);
        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (result.Status, result.Code));
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(new[] { "Published to Portal", "Resent", "Sent" }, invoice.History.Select(h => h.Action));
        Assert.Single(_data.Revenues, r => r.InvoiceId == invoice.Id);
    }

    [Fact]
    public async Task Send_AnInvoiceAlreadySent_DoesNotSendItAgain()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        await Send(_handler, _data, created);

        var again = await Send(_handler, _data, created);

        Assert.Equal((PhoneOpStatus.Booked, (string?)null), (again.Status, again.Code));
        Assert.Single(_portal.Published);
        Assert.Single(_data.Revenues);
    }

    [Fact]
    public async Task Send_FreePlanSendsUsedUp_LeavesItUnsent()
    {
        var handler = Handler(_portal, new FakeSendLimit(allowed: false));
        var created = handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));

        var result = await Send(handler, _data, created);

        Assert.Equal((PhoneOpStatus.Booked, PhoneOpCodes.SendFailed), (result.Status, result.Code));
        Assert.Contains("free plan sends up to 25 invoices a month", result.Message);
        Assert.Empty(_portal.Published);
        Assert.Equal(InvoiceStatus.Pending, Assert.Single(_data.Invoices).Status);
    }

    [Fact]
    public async Task Send_ToAnAddressTypedOnThePhone_GoesThere_AndIsKeptForACustomerWithoutOne()
    {
        var payload = Payload(send: true);
        payload.CustomerId = null;
        payload.NewCustomer = new PhoneNewCustomer { Name = "Bistro" };
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), payload);

        var noAddress = await Send(_handler, _data, created);
        var sent = await Send(_handler, _data, created, sendTo: " chef@bistro.test ");

        Assert.Equal((PhoneOpStatus.Booked, PhoneOpCodes.SendFailed), (noAddress.Status, noAddress.Code));
        Assert.Contains("Bistro has no email address", noAddress.Message);
        Assert.Null(sent.Code);
        Assert.Equal("chef@bistro.test", Assert.Single(_portal.Published).Recipient);
        Assert.Equal("chef@bistro.test", _data.Customers.Single(c => c.Name == "Bistro").Email);
    }

    [Fact]
    public async Task Send_PortalPublishesButTheEmailFails_IsSentAndSaysSo()
    {
        var created = _handler.Create(_data, PhoneInvoiceOps.Create("op-1"), Payload(send: true));
        _portal.Replies.Enqueue(new PortalPublishResponse { Success = true, EmailSent = false });

        var result = await Send(_handler, _data, created);

        var invoice = Assert.Single(_data.Invoices);
        Assert.Equal((PhoneOpStatus.Booked, PhoneOpCodes.SendFailed), (result.Status, result.Code));
        Assert.Contains("could not be sent", result.Message);
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Single(_data.Revenues);
    }
}
