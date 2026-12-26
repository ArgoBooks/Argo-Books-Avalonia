using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>Payments and invoices made on the phone: booked once, refused in plain words, emailed once.</summary>
[Trait("Category", "E2E")]
public sealed class PaymentInvoiceEndToEndTests(SyncServer server) : IClassFixture<SyncServer>
{
    [SyncE2EFact]
    public async Task APayment_IsRecordedOnce_AndOverpaymentsAndPaidInvoicesAreRefusedInPlainWords()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        var invoice = desk.AddInvoice(500m);
        await desk.SaveAsync();
        await SyncE2E.PairAsync(desk, phone);
        Assert.Equal(500m, phone.Books.Snapshot!.Lists.Invoices.Single(i => i.Id == invoice.Id).Balance);

        phone.Faults.Add(Fault.LoseReply("queue/push"));
        var first = await phone.SaveAsync(phone.Payment(invoice.Id, 200m));
        await phone.RefreshAsync();
        Assert.Equal(PendingState.Sent, phone.Item(first.Id).State);
        await desk.RunAsync();
        Assert.Single(desk.Data.Payments, p => p.InvoiceId == invoice.Id);
        Assert.Equal(300m, desk.Data.GetInvoice(invoice.Id)!.Balance);

        await phone.RefreshAsync();
        Assert.Equal(PendingState.Booked, phone.Item(first.Id).State);
        Assert.Equal(300m, phone.Books.Snapshot!.Lists.Invoices.Single(i => i.Id == invoice.Id).Balance);

        var tooMuch = await SyncE2E.SendAsync(phone, phone.Payment(invoice.Id, 400m));
        await desk.RunAsync();
        await phone.RefreshAsync();
        var refused = phone.Item(tooMuch.Id);
        Assert.Equal((PendingState.Rejected, PhoneOpCodes.Overpayment), (refused.State, refused.Code));
        Assert.Equal("That's more than the invoice owes ($300.00).", refused.Error);

        // Two payments made against the same balance before the computer saw either: the second finds the invoice paid.
        var rest = await SyncE2E.SendAsync(phone, phone.Payment(invoice.Id, 300m));
        var late = await SyncE2E.SendAsync(phone, phone.Payment(invoice.Id, 50m));
        await desk.RunAsync();
        await phone.RefreshAsync();
        Assert.Equal(PendingState.Booked, phone.Item(rest.Id).State);
        var paid = phone.Item(late.Id);
        Assert.Equal((PendingState.Rejected, PhoneOpCodes.AlreadyPaid), (paid.State, paid.Code));
        Assert.Equal("That invoice is already paid.", paid.Error);

        Assert.Equal(2, desk.Data.Payments.Count(p => p.InvoiceId == invoice.Id));
        Assert.Equal(0m, desk.Data.GetInvoice(invoice.Id)!.Balance);
    }

    [SyncE2EFact]
    public async Task AnInvoiceSentWithoutAPortal_IsKeptInTheBooks_AndGoesOutOnceThePortalIsSetUp()
    {
        var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        try
        {
            var customer = new Customer { Id = new IdGenerator(desk.Data).NextCustomerId(), Name = "Acme Ltd", Email = "billing@acme.test" };
            desk.Data.Customers.Add(customer);
            desk.Data.MarkAsModified();
            await desk.SaveAsync();
            await SyncE2E.PairAsync(desk, phone);
            Assert.False(phone.Books.Snapshot!.Capabilities.InvoiceSend);

            var item = await SyncE2E.SendAsync(phone, NewInvoice(phone, customer.Id, send: true));
            var opId = item.Op!.OpId;
            await desk.RunAsync();
            var invoice = Assert.Single(desk.Data.Invoices, i => i.PhoneUid == opId);
            Assert.Empty(desk.Portal.Published);

            await phone.RefreshAsync();
            var booked = phone.Item(item.Id);
            Assert.Equal((PendingState.Booked, PhoneOpCodes.PortalNotSetUp), (booked.State, booked.Result?.Code));
            Assert.Contains("set up online payments", booked.Result?.Message);

            desk = await desk.ReopenAsync();
            Assert.Single(desk.Data.Invoices, i => i.PhoneUid == opId);
            desk.Portal.IsConfigured = true;
            Assert.True((await desk.RunAsync()).Uploaded);
            await phone.RefreshAsync();
            Assert.True(phone.Books.Snapshot!.Capabilities.InvoiceSend);

            var remind = await SyncE2E.SendAsync(phone, phone.Books.CreateOp(PhoneOpKinds.InvoiceRemind, new InvoiceRemindData { InvoiceId = invoice.Id }));
            await desk.RunAsync();
            var publish = Assert.Single(desk.Portal.Published);
            Assert.Equal(("billing@acme.test", invoice.Id), (publish.Recipient, publish.InvoiceId));
            Assert.Single(desk.Data.GetInvoice(invoice.Id)!.History, h => h.Action == "Sent");

            await phone.RefreshAsync();
            Assert.Equal(PendingState.Booked, phone.Item(remind.Id).State);
        }
        finally
        {
            await desk.DisposeAsync();
        }
    }

    [SyncE2EFact]
    public async Task AnInvoiceFromThePhone_TakesTheComputersNumberAndTax_AndIsEmailedOnceThroughLostReplies()
    {
        var desk = await HarnessDesktop.CreateAsync(server, FillOntario, currency: "CAD", rules: SalesTaxTestRules.Service("CA"));
        await using var phone = await HarnessPhone.StartAsync(server);
        try
        {
            desk.Portal.IsConfigured = true;
            await SyncE2E.PairAsync(desk, phone);
            Assert.True(phone.Books.Snapshot!.Capabilities.InvoiceSend);
            var expectedNumber = new IdGenerator(desk.Data).PeekNextInvoice().Number;

            phone.Faults.Add(Fault.LoseReply("queue/push"));
            var op = phone.Books.CreateOp(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
            {
                CustomerId = "CUS-1",
                IssueDate = DateOnly.FromDateTime(DateTime.Today),
                DueDate = DateOnly.FromDateTime(DateTime.Today.AddDays(30)),
                Lines = [new PhoneLine { ProductId = "PRD-1", Description = "Widget", Quantity = 2, UnitPrice = 50m }],
                Send = true,
                PhoneEstimate = new PhoneEstimate { Subtotal = 100m, Tax = 0m, Total = 100m }
            });
            var item = await phone.SaveAsync(op);
            await phone.RefreshAsync();
            Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);

            // The ack never arrives, so the next run sees the same item again after the computer restarts.
            desk.Faults.Add(Fault.Offline("queue/ack", times: 2));
            await desk.RunAsync();
            var invoice = Assert.Single(desk.Data.Invoices, i => i.PhoneUid == op.OpId);
            Assert.Equal(expectedNumber, invoice.InvoiceNumber);
            Assert.Equal(13m, invoice.TaxAmount);
            Assert.Equal(113m, invoice.Total);
            Assert.Single(desk.Portal.Published);
            Assert.Single(invoice.History, h => h.Action == "Sent");

            desk = await desk.ReopenAsync();
            var again = await desk.RunAsync();
            Assert.Empty(again.Errors);
            Assert.NotEmpty(again.Acknowledged);
            Assert.Single(desk.Portal.Published);
            var reopened = Assert.Single(desk.Data.Invoices, i => i.PhoneUid == op.OpId);
            Assert.Single(reopened.History, h => h.Action == "Sent");

            await phone.RefreshAsync();
            var booked = phone.Item(item.Id);
            Assert.Equal(PendingState.Booked, booked.State);
            Assert.Null(booked.Code);
            Assert.Equal(expectedNumber, booked.Result?.RecordLabel);
            var shown = phone.Books.Snapshot!.Lists.Invoices.Single(i => i.PhoneUid == op.OpId);
            Assert.Equal((expectedNumber, 113m), (shown.Number, shown.Total));
        }
        finally
        {
            await desk.DisposeAsync();
        }
    }

    private static PhoneOp NewInvoice(HarnessPhone phone, string customerId, bool send) =>
        phone.Books.CreateOp(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
        {
            CustomerId = customerId,
            IssueDate = DateOnly.FromDateTime(DateTime.Today),
            DueDate = DateOnly.FromDateTime(DateTime.Today.AddDays(30)),
            Lines = [new PhoneLine { Description = "Consulting", Quantity = 2, UnitPrice = 150m }],
            Send = send,
            PhoneEstimate = new PhoneEstimate { Subtotal = 300m, Total = 300m }
        });

    private static void FillOntario(CompanyData data)
    {
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "Ontario";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Acme", Email = "billing@acme.test",
            Address = new Address { Country = "Canada", State = "Ontario" }
        });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Widget", Type = CategoryType.Revenue, UnitPrice = 50m });
    }
}
