using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>Wrong phone clocks, a large company, a long queue and two phones at once.</summary>
[Trait("Category", "E2E")]
public sealed class ScaleEndToEndTests(SyncServer server) : IClassFixture<SyncServer>
{
    [SyncE2EFact]
    public async Task APhoneClockHoursAheadOrBehind_ChangesNoDates_AndAgesComeFromTheServer()
    {
        foreach (var offset in new[] { TimeSpan.FromHours(7), TimeSpan.FromHours(-7) })
        {
            await using var desk = await HarnessDesktop.CreateAsync(server);
            await using var phone = await HarnessPhone.StartAsync(server, offset);
            await SyncE2E.PairAsync(desk, phone);

            var date = new DateOnly(2026, 12, 1);
            var item = await SyncE2E.SendAsync(phone, phone.Expense(64m, date: date));
            await desk.RunAsync();
            await phone.RefreshAsync();

            Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
            Assert.Equal(date.ToDateTime(TimeOnly.MinValue), desk.Data.Expenses.Single(e => e.PhoneUid == item.Op!.OpId).Date.Date);
            Assert.Null(phone.Status.Problem);
            Assert.False(phone.Status.Stale);
            Assert.False(phone.Status.IsStaleAt(phone.Time.Now));
            var age = phone.Time.Now - phone.Status.BooksUpdatedAt!.Value;
            Assert.InRange(age, TimeSpan.FromMinutes(-1), TimeSpan.FromMinutes(2));
        }
    }

    [SyncE2EFact]
    public async Task ALargeCompany_FitsUnderTheServerLimit_AndThePhoneLoadsIt()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server, FillLarge);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);

        var upload = Assert.Single(desk.Faults.CallsTo("snapshot/put"), c => c.Status == 200);
        Assert.InRange(upload.RequestLength, 1, 10 * 1024 * 1024);
        var books = phone.Books.Snapshot!;
        Assert.NotEmpty(books.Lists.Transactions);
        Assert.Equal(300, books.Figures.Receivables.OutstandingCount);
        Assert.Null(phone.Status.Problem);

        await phone.RestartAsync();
        Assert.Equal(books.Revision, phone.Books.Snapshot!.Revision);
        Assert.Equal(300, phone.Books.Snapshot.Figures.Receivables.OutstandingCount);
    }

    [SyncE2EFact]
    public async Task OneHundredFiftyQueuedItems_DrainInPages_NoneSkippedOrRepeated()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);

        // Each item carries a photo of about 120 KB, so the server's 8 MB pull budget splits the queue into pages.
        var photo = phone.Photo(240, 240, noisy: true, quality: 95);
        phone.Faults.Offline = true;
        var items = new List<PendingItem>();
        for (var i = 0; i < 150; i++)
            items.Add(await phone.SaveAsync(phone.Expense(100m + i, description: $"Queued {i}"), photo));
        phone.Faults.Offline = false;
        for (var round = 0; round < 30 && phone.Books.Pending.Any(p => p.State == PendingState.Ready); round++)
            await phone.RefreshAsync();
        Assert.All(items, item => Assert.Equal(PendingState.Sent, phone.Item(item.Id).State));

        desk.Faults.ClearCalls();
        var run = await desk.RunAsync();
        Assert.Empty(run.Errors);
        var pulls = desk.Faults.CallsTo("queue/pull");
        Assert.True(pulls.Count > 1, $"The queue came in {pulls.Count} page.");
        var afterIds = pulls.Select(c => JsonDocument.Parse(c.RequestBody!).RootElement.GetProperty("after_id").GetInt64()).ToList();
        Assert.Equal(afterIds.Order(), afterIds);
        Assert.Equal(afterIds.Count, afterIds.Distinct().Count());
        Assert.Equal(150, run.Acknowledged.Count);
        Assert.All(items, item => Assert.Equal(1, desk.CopiesOf(item.Op!.OpId)));
        Assert.All(items, item => Assert.Single(desk.Data.Receipts, r => r.PhoneUid == item.Op!.OpId));

        var next = await desk.RunAsync();
        Assert.Null(next.Batch);
        await phone.RefreshAsync();
        Assert.Equal(0, phone.Status.ServerQueueCount);
        Assert.All(items, item => Assert.Equal(PendingState.Booked, phone.Item(item.Id).State));
    }

    [SyncE2EFact]
    public async Task TwoPhones_EachKeepTheirOwnItems_AndBothSeeEverythingBookedOnce()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var first = await HarnessPhone.StartAsync(server);
        await using var second = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, first, "Owner's phone");
        await SyncE2E.PairAsync(desk, second, "Bookkeeper's phone");
        Assert.Equal(2, (await desk.DevicesAsync()).Count);

        first.Faults.Offline = true;
        second.Faults.Offline = true;
        var mine = new[] { await first.SaveAsync(first.Expense(11m)), await first.SaveAsync(first.Expense(12m)) };
        var theirs = new[] { await second.SaveAsync(second.Expense(21m)), await second.SaveAsync(second.Expense(22m)) };
        first.Faults.Offline = false;
        second.Faults.Offline = false;
        await Task.WhenAll(first.RefreshAsync(), second.RefreshAsync());

        var run = await desk.RunAsync();
        Assert.Equal(4, run.Acknowledged.Count);
        Assert.All(mine.Concat(theirs), item => Assert.Equal(1, desk.CopiesOf(item.Op!.OpId)));

        await first.RefreshAsync();
        await second.RefreshAsync();
        Assert.Equal(mine.Select(i => i.Id).Order(), first.Books.Pending.Select(p => p.Id).Order());
        Assert.Equal(theirs.Select(i => i.Id).Order(), second.Books.Pending.Select(p => p.Id).Order());
        Assert.All(first.Books.Pending.Concat(second.Books.Pending), p => Assert.Equal(PendingState.Booked, p.State));
        foreach (var phone in new[] { first, second })
        {
            var phoneUids = phone.Books.Snapshot!.Lists.Transactions.Select(t => t.PhoneUid).ToHashSet();
            Assert.All(mine.Concat(theirs), item => Assert.Contains(item.Op!.OpId, phoneUids));
        }
    }

    private static void FillLarge(CompanyData data)
    {
        var supplier = new Supplier { Id = "SUP-E2E", Name = "Corner Hardware" };
        var customer = new Customer { Id = "CUS-E2E", Name = "Acme Ltd", Email = "billing@acme.test" };
        data.Suppliers.Add(supplier);
        data.Customers.Add(customer);
        var start = DateTime.Today.AddDays(-700);
        for (var i = 0; i < 5000; i++)
        {
            var date = start.AddDays(i % 700);
            var amount = 10m + i % 400;
            if (i % 2 == 0)
            {
                data.Expenses.Add(new Expense
                {
                    Id = $"EXP-E2E-{i:D5}", Date = date, Description = $"Supplies {i}", SupplierId = supplier.Id, Quantity = 1,
                    UnitPrice = amount, Amount = amount, Total = amount, TotalUSD = amount, UnitPriceUSD = amount, OriginalCurrency = "USD",
                    PaymentMethod = PaymentMethod.Cash
                });
            }
            else
            {
                data.Revenues.Add(new Revenue
                {
                    Id = $"REV-E2E-{i:D5}", Date = date, Description = $"Sale {i}", CustomerId = customer.Id, Quantity = 1,
                    UnitPrice = amount, Amount = amount, Total = amount, TotalUSD = amount, UnitPriceUSD = amount, OriginalCurrency = "USD",
                    PaymentMethod = PaymentMethod.Cash
                });
            }
        }

        for (var i = 0; i < 300; i++)
        {
            var ids = new IdGenerator(data);
            var total = 100m + i;
            var invoice = new Invoice
            {
                Id = ids.NextInvoiceId(),
                CustomerId = customer.Id,
                IssueDate = DateTime.Today.AddDays(-i % 60),
                DueDate = DateTime.Today.AddDays(30 - i % 60),
                LineItems = [new LineItem { Description = $"Job {i}", Quantity = 1, UnitPrice = total }],
                Subtotal = total,
                Total = total,
                TotalUSD = total,
                Balance = total,
                OriginalCurrency = "USD",
                Status = InvoiceStatus.Sent
            };
            invoice.InvoiceNumber = ids.NextInvoiceNumber();
            data.Invoices.Add(invoice);
        }
    }
}
