using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.Invoices;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.Invoices;

/// <summary>The invoice tests change the app's clock and UI thread, so they run one at a time.</summary>
[CollectionDefinition("Invoices", DisableParallelization = true)]
public sealed class InvoicesCollection;

/// <summary>A small company on 23 Dec 2026: one overdue, one part paid, one due later, one paid, one draft.</summary>
public static class InvoiceTestBooks
{
    public static readonly DateOnly Today = new(2026, 12, 23);

    public static void UseTestApp()
    {
        StubRenderPlatform.Ensure();
        UiThread.Post = action => action();
        MobileApp.Clock = new FixedClock(new DateTimeOffset(2026, 12, 23, 9, 41, 0, TimeSpan.Zero));
    }

    public static PhoneSnapshot Create(bool canSend = true)
    {
        var books = new PhoneSnapshot
        {
            LineageId = "lineage-1",
            Revision = 7,
            GeneratedAt = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc),
            Today = Today,
            Company = new SnapCompany { Uid = "co-1", Name = "Maple Bakery" },
            Capabilities = new SnapCapabilities
            {
                OpKinds = [.. PhoneOpKinds.All],
                InvoiceSend = canSend,
                PaymentMethods =
                [
                    new SnapChoice { Value = "Cash", Label = "Cash" },
                    new SnapChoice { Value = "CreditCard", Label = "Credit Card" },
                    new SnapChoice { Value = "BankTransfer", Label = "Bank Transfer" }
                ]
            }
        };
        books.Figures.Receivables = new SnapReceivables { Outstanding = 3500m, OutstandingCount = 3, Overdue = 1500m, OverdueCount = 2 };
        books.Lists.Customers.AddRange(
        [
            new SnapCustomer { Id = "CUS-1", Name = "Kevin Lee", Email = "kevin@lee.example", Phone = "555-0101", Status = "Active" },
            new SnapCustomer { Id = "CUS-2", Name = "Sarah Mitchell", Email = "sarah@mitchell.example", Status = "Active",
                Defaults = new SnapDefaults { PaymentMethod = "CreditCard" } },
            new SnapCustomer { Id = "CUS-3", Name = "Robert Kim", Status = "Active" }
        ]);
        books.Lists.Products.AddRange(
        [
            new SnapProduct { Id = "PRD-1", Name = "Website design", Type = "Revenue", UnitPrice = 1200m, Status = "Active" },
            new SnapProduct { Id = "PRD-2", Name = "Laptop", Type = "Revenue", UnitPrice = 0m, Status = "Active" },
            new SnapProduct { Id = "PRD-3", Name = "Paper", Type = "Expense", UnitPrice = 5m, Status = "Active" }
        ]);
        books.Lists.Invoices.AddRange(
        [
            Open("INV-005", "CUS-1", "Kevin Lee", new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 15), total: 1000m, paid: 0m, overdue: true,
                lines: [Line("PRD-1", "Website design", 1, 1000m)]),
            Open("INV-004", "CUS-3", "Robert Kim", new DateOnly(2026, 11, 5), new DateOnly(2026, 12, 5), total: 800m, paid: 300m, overdue: true, status: "Partial"),
            Open("INV-003", "CUS-2", "Sarah Mitchell", new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), total: 2000m, paid: 0m, overdue: false,
                lines: [Line("PRD-2", "Laptop", 2, 1000m)]),
            new SnapInvoice
            {
                Id = "INV-002", Number = "INV-002", CustomerId = "CUS-2", CustomerName = "Sarah Mitchell", Status = "Paid", StatusLabel = "Paid",
                IssueDate = new DateOnly(2026, 10, 1), DueDate = new DateOnly(2026, 10, 31), Subtotal = 1000m, Tax = 130m,
                TaxParts = [new SnapTaxPart { Name = "HST", Percent = 13m, Amount = 130m }], Total = 1130m, AmountPaid = 1130m, Balance = 0m,
                Currency = "USD", OriginalTotal = 1130m, Revision = "r2",
                Payments = [new SnapPayment { Id = "PAY-1", Date = new DateOnly(2026, 10, 20), Amount = 1130m, PaymentMethod = "Cash", PaymentMethodLabel = "Cash" }]
            },
            new SnapInvoice
            {
                Id = "INV-001", Number = "INV-001", CustomerId = "CUS-1", CustomerName = "Kevin Lee", Status = "Draft", StatusLabel = "Draft", IsDraft = true,
                IssueDate = new DateOnly(2026, 12, 20), DueDate = new DateOnly(2026, 12, 20), Subtotal = 400m, Total = 400m, Balance = 400m,
                Currency = "USD", OriginalTotal = 400m, OriginalBalance = 400m, Revision = "r1"
            }
        ]);
        return books;
    }

    public static SnapInvoice Open(string id, string customerId, string customer, DateOnly issued, DateOnly due, decimal total, decimal paid, bool overdue,
        string status = "Sent", List<SnapLine>? lines = null) => new()
    {
        Id = id,
        Number = id,
        CustomerId = customerId,
        CustomerName = customer,
        Status = status,
        StatusLabel = status,
        IsOpen = true,
        IsOverdue = overdue,
        IssueDate = issued,
        DueDate = due,
        Lines = lines ?? [],
        Subtotal = total,
        Total = total,
        AmountPaid = paid,
        Balance = total - paid,
        Currency = "USD",
        OriginalTotal = total,
        OriginalBalance = total - paid,
        Revision = "rev-" + id,
        Payments = paid > 0 ? [new SnapPayment { Id = "PAY-" + id, Date = issued.AddDays(10), Amount = paid, PaymentMethod = "Cash", PaymentMethodLabel = "Cash" }] : []
    };

    public static SnapLine Line(string productId, string name, decimal quantity, decimal price) => new()
    {
        ProductId = productId,
        ProductName = name,
        Description = name,
        Quantity = quantity,
        UnitPrice = price,
        Amount = quantity * price
    };

    public static (FakeBooks Books, FakeBooksHub Hub) Fake(PhoneSnapshot? snapshot = null)
    {
        var books = new FakeBooks(snapshot ?? Create());
        return (books, new FakeBooksHub(books));
    }
}

/// <summary>Stands in for the app: records what the screens opened and answers the pickers with queued choices.</summary>
public sealed class FakeInvoiceUi : IInvoiceUi
{
    public List<string> Opened { get; } = [];

    public List<string> Toasts { get; } = [];

    public List<object?> ClosedSheets { get; } = [];

    public int ModalsClosed { get; private set; }

    public Queue<CustomerChoice?> Customers { get; } = new();

    public Queue<ProductChoice?> Products { get; } = new();

    public Queue<LineEditResult?> LineResults { get; } = new();

    public Queue<DateOnly?> Dates { get; } = new();

    public Queue<string?> Options { get; } = new();

    public bool ConfirmAnswer { get; set; } = true;

    public List<string> Confirms { get; } = [];

    public List<string> Dialled { get; } = [];

    public List<string> Emailed { get; } = [];

    public void Open(string route) => Opened.Add(route);

    public void CloseModal() => ModalsClosed++;

    public void CloseSheet(object? result = null) => ClosedSheets.Add(result);

    public void Toast(string message) => Toasts.Add(message);

    public Task<CustomerChoice?> PickCustomerAsync(PhoneSnapshot books) => Task.FromResult(Customers.Count > 0 ? Customers.Dequeue() : null);

    public Task<ProductChoice?> PickProductAsync(PhoneSnapshot books) => Task.FromResult(Products.Count > 0 ? Products.Dequeue() : null);

    public Task<LineEditResult?> EditLineAsync(LineEdit line, bool isNew, CurrencyInfo currency) =>
        Task.FromResult(LineResults.Count > 0 ? LineResults.Dequeue() : new LineEditResult(line, false));

    public Task<DateOnly?> PickDateAsync(string title, DateOnly selected, DateOnly? latest = null) => Task.FromResult(Dates.Count > 0 ? Dates.Dequeue() : null);

    public Task<string?> PickOptionAsync(string title, IReadOnlyList<SnapChoice> options, string? selected) =>
        Task.FromResult(Options.Count > 0 ? Options.Dequeue() : null);

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive)
    {
        Confirms.Add(title);
        return Task.FromResult(ConfirmAnswer);
    }

    public Task DialAsync(string number)
    {
        Dialled.Add(number);
        return Task.CompletedTask;
    }

    public Task EmailAsync(string address, string? subject)
    {
        Emailed.Add(address);
        return Task.CompletedTask;
    }

    public Task OpenUrlAsync(string url)
    {
        Opened.Add(url);
        return Task.CompletedTask;
    }
}
