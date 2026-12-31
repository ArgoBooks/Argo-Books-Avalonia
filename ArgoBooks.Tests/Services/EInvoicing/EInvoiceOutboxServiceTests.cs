using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Services;
using Xunit;
using static ArgoBooks.Tests.Services.EInvoicing.EInvoicingKit;

namespace ArgoBooks.Tests.Services.EInvoicing;

/// <summary>The outbox sends what waits, tries again with backoff, polls for answers, fetches supplier invoices and warns of limits.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class EInvoiceOutboxServiceTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakeModule _module;
    private readonly Core.Data.CompanyData _data = Company("Poland", EInvoiceCountry.Poland);
    private readonly EInvoiceOutboxService _outbox;

    public EInvoiceOutboxServiceTests()
    {
        _module = _scope.Use(EInvoiceCountry.Poland);
        _outbox = new EInvoiceOutboxService(_scope.Clock);
        _data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Poland).FetchIncoming = false;
    }

    public void Dispose() => _scope.Dispose();

    private Core.Models.Transactions.Invoice Issued(string id = "INV-2027-00001")
    {
        var invoice = Invoice(_data, id: id);
        Issue(_data, invoice);
        return invoice;
    }

    [Fact]
    public void Backoff_IsOneFiveFifteenSixtyMinutes_ThenHourly()
    {
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(60)],
            Enumerable.Range(0, 7).Select(EInvoiceOutboxService.BackoffAfter));
    }

    [Fact]
    public async Task AnAcceptedInvoice_TakesItsIds_AndLeavesTheOutbox()
    {
        var invoice = Issued();

        var pass = await _outbox.RunAsync(_data);

        Assert.Equal((1, 1, true), (pass.Sent, pass.Accepted, pass.Changed));
        Assert.Equal((EInvoiceStatus.Accepted, "KSEF-1"), (invoice.EInvoice!.Status, invoice.EInvoice.Ids.KsefNumber));
        Assert.NotNull(invoice.EInvoice.SentAt);
        Assert.NotNull(invoice.EInvoice.DecidedAt);
        Assert.Empty(_data.EInvoiceOutbox!);
        Assert.Equal(_scope.Clock.Now.UtcDateTime, _data.Settings.EInvoicing!.Poland!.LastAcceptedAt);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        Assert.True(_data.ChangesMade);
    }

    [Fact]
    public async Task AFailedSend_IsTriedAgainAfterTheBackoff()
    {
        var invoice = Issued();
        _module.Route.OnSend = (_, _) => Task.FromResult(EInvoiceRouteResult.Retry("KSeF did not answer"));

        var first = await _outbox.RunAsync(_data);
        var item = Assert.Single(_data.EInvoiceOutbox!);

        Assert.Equal(1, first.TriedAgainLater);
        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice!.Status);
        Assert.Equal((1, "KSeF did not answer"), (item.Attempts, item.LastError));
        Assert.Equal(_scope.Clock.Now.UtcDateTime.AddMinutes(1), item.NextAttemptAt);

        await _outbox.RunAsync(_data);
        Assert.Single(_module.Route.Sent);

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await _outbox.RunAsync(_data);
        Assert.Equal(2, _module.Route.Sent.Count);
        Assert.Equal(_scope.Clock.Now.UtcDateTime.AddMinutes(5), item.NextAttemptAt);
    }

    [Fact]
    public async Task ARouteThatThrows_IsTriedAgain()
    {
        Issued();
        _module.Route.OnSend = (_, _) => throw new HttpRequestException("connection reset");

        var pass = await _outbox.RunAsync(_data);

        Assert.Equal(1, pass.TriedAgainLater);
        Assert.Equal("connection reset", Assert.Single(_data.EInvoiceOutbox!).LastError);
    }

    [Fact]
    public async Task ARejection_IsNeverSentAgainByItself()
    {
        var invoice = Issued();
        _module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected,
            Problems = [new EInvoiceProblem { Source = EInvoiceProblemSource.TaxSystem, Code = "450", Meaning = "The buyer's NIP is not valid." }]
        });

        var pass = await _outbox.RunAsync(_data);
        _scope.Clock.Advance(TimeSpan.FromDays(1));
        await _outbox.RunAsync(_data);

        var rejection = Assert.Single(pass.Rejections);
        Assert.Equal((invoice.Id, "FV/2027/0001", EInvoiceStatus.Rejected), (rejection.DocumentId, rejection.Number, rejection.Status));
        Assert.Equal("450", Assert.Single(invoice.EInvoice!.Problems).Code);
        Assert.Single(_module.Route.Sent);
        Assert.Empty(_data.EInvoiceOutbox!);
        Assert.True(EInvoiceLock.ReopensForEditing(invoice));
    }

    [Fact]
    public async Task ADocumentStillBeingProcessed_IsPolledUntilItsAnswerComes()
    {
        var invoice = Issued();
        _module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromMinutes(2) });
        _module.Route.OnPoll = _ => new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, Ids = new EInvoiceIdentifiers { KsefNumber = "KSEF-7" } };

        await _outbox.RunAsync(_data);

        var item = Assert.Single(_data.EInvoiceOutbox!);
        Assert.Equal((EInvoiceOutboxAction.Poll, EInvoiceStatus.Sending), (item.Action, invoice.EInvoice!.Status));
        Assert.True(EInvoiceLock.IsLocked(invoice));

        _scope.Clock.Advance(TimeSpan.FromMinutes(2));
        await _outbox.RunAsync(_data);

        Assert.Single(_module.Route.Polled);
        Assert.Equal((EInvoiceStatus.Accepted, "KSEF-7"), (invoice.EInvoice.Status, invoice.EInvoice.Ids.KsefNumber));
        Assert.Empty(_data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task FollowUps_AreQueuedAfterAcceptance_AndRunOnce()
    {
        var invoice = Issued();
        _module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, FollowUps = ["classify-income"] });

        await _outbox.RunAsync(_data);
        Assert.Equal(EInvoiceOutboxAction.FollowUp, Assert.Single(_data.EInvoiceOutbox!).Action);

        await _outbox.RunAsync(_data);

        Assert.Equal("classify-income", Assert.Single(_module.Route.FollowUps));
        Assert.Empty(_data.EInvoiceOutbox!);
        Assert.Contains(invoice.EInvoice!.History, h => h.Text == "Income classified");
        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice.Status);
    }

    [Fact]
    public async Task AnItemWhoseInvoiceIsGone_IsDropped()
    {
        var invoice = Issued();
        _data.Invoices.Remove(invoice);

        await _outbox.RunAsync(_data);

        Assert.Empty(_data.EInvoiceOutbox!);
        Assert.Empty(_module.Route.Sent);
    }

    [Fact]
    public async Task AWithdrawnInvoice_IsNotSent()
    {
        var invoice = Issued();
        EInvoiceLock.Withdraw(_data, invoice, DateTime.UtcNow);

        await _outbox.RunAsync(_data);

        Assert.Empty(_module.Route.Sent);
    }

    [Fact]
    public async Task SupplierInvoices_AreFetchedHourly_WithoutDuplicates()
    {
        _data.Settings.EInvoicing!.Poland!.FetchIncoming = true;
        _module.Route.Incoming.Add(new IncomingEInvoice { SystemId = "KSEF-IN-1", Number = "FV/77", SupplierName = "Hurtownia" });

        var first = await _outbox.RunAsync(_data);
        _module.Route.Incoming.Add(new IncomingEInvoice { SystemId = "KSEF-IN-2", Number = "FV/78", SupplierName = "Hurtownia" });
        var soon = await _outbox.RunAsync(_data);
        _scope.Clock.Advance(EInvoiceOutboxService.FetchEvery);
        var later = await _outbox.RunAsync(_data);
        var now = await _outbox.RunAsync(_data, fetchNow: true);

        Assert.Equal((1, 0, 1, 0), (first.IncomingAdded, soon.IncomingAdded, later.IncomingAdded, now.IncomingAdded));
        Assert.Equal(3, _module.Route.FetchedSince.Count);
        Assert.Equal(["KSEF-IN-1", "KSEF-IN-2"], _data.IncomingEInvoices!.Select(i => i.SystemId));
        Assert.All(_data.IncomingEInvoices!, i => Assert.Equal(EInvoiceCountry.Poland, i.Country));
    }

    [Fact]
    public async Task ALimitADayAway_IsWarnedOfOnce()
    {
        var invoice = Issued();
        _data.EInvoiceOutbox!.Clear();
        invoice.EInvoice!.Deadline = _scope.Clock.Now.UtcDateTime.AddHours(20);

        var first = await _outbox.RunAsync(_data);
        var second = await _outbox.RunAsync(_data);

        var warning = Assert.Single(first.Warnings);
        Assert.Equal((invoice.Id, "FV/2027/0001", invoice.EInvoice.Deadline), (warning.DocumentId, warning.Number, (DateTime?)warning.Deadline));
        Assert.Empty(second.Warnings);
    }

    [Fact]
    public async Task ARejectionInHungary_GivesThreeWorkingDaysToSendAgain()
    {
        var module = _scope.Use(EInvoiceCountry.Hungary);
        var data = Company("Hungary", EInvoiceCountry.Hungary);
        data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Hungary).FetchIncoming = false;
        var invoice = Invoice(data);
        Issue(data, invoice);
        module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected });

        await _outbox.RunAsync(data);

        Assert.Equal(new DateTime(2027, 3, 15).AddDays(1).AddTicks(-1), invoice.EInvoice!.Deadline);
    }

    [Fact]
    public async Task WhatWasLeftWhenTheFileClosed_IsSentWhenItOpensAgain()
    {
        var invoice = Issued();
        var folder = Path.Combine(Path.GetTempPath(), "argo-einvoice-outbox-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var files = new FileService(new CompressionService(), new FooterService());
            await files.SaveCompanyDataAsync(folder, _data);
            var opened = await files.LoadCompanyDataAsync(folder);

            var reopened = opened.GetInvoice(invoice.Id)!;
            Assert.Equal(EInvoiceStatus.WaitingToSend, reopened.EInvoice!.Status);
            Assert.Single(opened.EInvoiceOutbox!);

            await _outbox.RunAsync(opened);

            Assert.Equal(EInvoiceStatus.Accepted, reopened.EInvoice.Status);
            Assert.Equal("FV/2027/0001", Assert.Single(_module.Route.Sent).Document.Number);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void HasWork_OnlyForAnEInvoicingCompany()
    {
        Assert.True(EInvoiceOutboxService.HasWork(_data));
        Assert.False(EInvoiceOutboxService.HasWork(Plain("Canada")));
        Assert.False(EInvoiceOutboxService.HasWork(Plain("United States")));
    }
}
