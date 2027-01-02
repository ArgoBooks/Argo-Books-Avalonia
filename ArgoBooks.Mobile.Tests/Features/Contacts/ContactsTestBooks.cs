using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.Tests.Features.Contacts;

/// <summary>A small hand-made company for the contacts tests, so they never depend on the renderer's fixture.</summary>
internal static class ContactsTestBooks
{
    public static readonly DateOnly Today = new(2026, 12, 23);

    public static void UseTestThreadAndClock()
    {
        UiThread.Post = action => action();
        ArgoBooks.Mobile.Tests.UI.HeadlessAvalonia.Ensure();
        MobileApp.Clock = new FixedClock(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
    }

    public static PhoneSnapshot Build()
    {
        var books = new PhoneSnapshot
        {
            LineageId = "lineage-test",
            Revision = 7,
            GeneratedAt = new DateTime(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc),
            Today = Today,
            HistoryFrom = new DateOnly(2025, 1, 1),
            Company = new SnapCompany { Uid = "co-test", Name = "Maple Repairs", Currency = new SnapCurrency { Code = "CAD", Symbol = "$", DecimalPlaces = 2 } }
        };
        books.Lists.Customers =
        [
            new SnapCustomer { Id = "CUS-1", Name = "Zoe Park", CompanyName = "Park Dental", Email = "zoe@parkdental.ca", Phone = "416-555-0101", Status = "Active", LastActivity = new DateOnly(2026, 12, 1) },
            new SnapCustomer { Id = "CUS-2", Name = "Adam Brooks", CompanyName = "Brooks Bakery", Email = "adam@brooks.ca", Status = "Active", Balance = 500m, LastActivity = new DateOnly(2026, 11, 2) },
            new SnapCustomer
            {
                Id = "CUS-3", Name = "Mia Chen", Email = "mia@chenlaw.ca", Phone = "905-555-0199", Status = "Active", Balance = 1200m, Overdue = 1200m, OpenInvoiceCount = 1,
                LastActivity = new DateOnly(2026, 12, 20), LifetimeSales = 1500m,
                Address = new SnapAddress { Street = "12 King St", City = "Toronto", State = "ON", PostalCode = "M5H 1A1", Country = "Canada" }
            }
        ];
        books.Lists.Suppliers =
        [
            new SnapSupplier { Id = "SUP-1", Name = "Acme Parts", Email = "orders@acme.ca", Website = "acme.ca", TotalSpent = 900m, LastActivity = new DateOnly(2026, 12, 10) },
            new SnapSupplier { Id = "SUP-2", Name = "Bolt Freight", IsContractor = true, TotalSpent = 300m, LastActivity = new DateOnly(2026, 6, 1) }
        ];
        books.Lists.Products =
        [
            new SnapProduct { Id = "PRD-1", Name = "Brake pads", ItemType = "Product", Type = "Revenue", UnitPrice = 120m, CostPrice = 80m, TrackInventory = true, InStock = 2, ReorderPoint = 5, StockStatus = "LowStock", Status = "Active", SupplierId = "SUP-1", CategoryName = "Parts" },
            new SnapProduct { Id = "PRD-2", Name = "Brake pads", ItemType = "Product", Type = "Expense", CostPrice = 80m, TrackInventory = true, InStock = 0, StockStatus = "OutOfStock", Status = "Active" },
            new SnapProduct { Id = "PRD-3", Name = "Oil change", ItemType = "Service", Type = "Revenue", UnitPrice = 90m, Status = "Active" }
        ];
        books.Lists.Invoices =
        [
            new SnapInvoice
            {
                Id = "INV-1", Number = "#INV-001", CustomerId = "CUS-3", CustomerName = "Mia Chen", Status = "Overdue", StatusLabel = "Overdue", IsOpen = true, IsOverdue = true,
                IssueDate = new DateOnly(2026, 10, 1), DueDate = new DateOnly(2026, 10, 31), Total = 1500m, Balance = 1200m,
                Payments =
                [
                    new SnapPayment { Id = "PAY-1", Date = new DateOnly(2026, 10, 15), Amount = 400m, PaymentMethodLabel = "Cash" },
                    new SnapPayment { Id = "PAY-2", Date = new DateOnly(2026, 10, 20), Amount = -100m, IsRefund = true, PaymentMethodLabel = "Cash" },
                    new SnapPayment { Id = "PAY-3", Date = new DateOnly(2026, 11, 1), Amount = -50m, IsRefund = true, IsCreditNote = true, PaymentMethodLabel = "Credit note" },
                    new SnapPayment { Id = "PAY-4", Date = new DateOnly(2026, 11, 2), Amount = -30m, IsRefund = true, IsCreditNote = true, IsBadDebt = true, PaymentMethodLabel = "Write-off" }
                ]
            }
        ];
        books.Lists.Transactions =
        [
            new SnapTransaction
            {
                Id = "REV-1", Kind = SnapTransactionKind.Revenue, Date = new DateOnly(2026, 10, 1), CounterpartyId = "CUS-3", CounterpartyName = "Mia Chen", Description = "Brake job",
                Total = 1500m, InvoiceId = "INV-1", Lines = [new SnapLine { ProductId = "PRD-1", ProductName = "Brake pads", Description = "Brake pads", Quantity = 2, UnitPrice = 120m, Amount = 240m }]
            },
            new SnapTransaction { Id = "REV-2", Kind = SnapTransactionKind.Revenue, Date = new DateOnly(2026, 12, 1), CounterpartyId = "CUS-1", Description = "Oil change", Total = 90m, IsPaid = true },
            new SnapTransaction { Id = "EXP-1", Kind = SnapTransactionKind.Expense, Date = new DateOnly(2026, 12, 10), CounterpartyId = "SUP-1", Description = "Pads restock", Total = 600m },
            new SnapTransaction { Id = "EXP-2", Kind = SnapTransactionKind.Expense, Date = new DateOnly(2025, 12, 10), CounterpartyId = "SUP-1", Description = "Pads restock", Total = 300m },
            new SnapTransaction { Id = "EXP-3", Kind = SnapTransactionKind.Expense, Date = new DateOnly(2026, 6, 1), CounterpartyId = "SUP-2", Description = "Freight", Total = 300m }
        ];
        books.Lists.Quotes =
        [
            Quote("QUO-1", "Draft", new DateOnly(2026, 12, 20), new DateOnly(2027, 1, 20)),
            Quote("QUO-2", "Sent", new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), expired: true),
            Quote("QUO-3", "Converted", new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1)),
            Quote("QUO-4", "Declined", new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1))
        ];
        return books;
    }

    private static SnapQuote Quote(string id, string status, DateOnly issued, DateOnly validUntil, bool expired = false) => new()
    {
        Id = id,
        Number = "#" + id,
        CustomerId = "CUS-3",
        CustomerName = "Mia Chen",
        Status = status,
        StatusLabel = expired ? "Expired" : status,
        IsExpired = expired,
        IssueDate = issued,
        ValidUntil = validUntil,
        Currency = "CAD",
        Subtotal = 100m,
        Tax = 13m,
        TaxParts = [new SnapTaxPart { Name = "HST", Percent = 13m, Amount = 13m }],
        Total = 113m,
        Lines = [new SnapLine { ProductName = "Oil change", Description = "Oil change", Quantity = 1, UnitPrice = 100m, Amount = 100m }],
        ConvertedInvoiceId = status == "Converted" ? "INV-1" : null,
        History =
        [
            new SnapHistoryEntry { Action = "Created", At = issued.ToDateTime(new TimeOnly(15, 0), DateTimeKind.Utc) },
            new SnapHistoryEntry { Action = "Sent", At = new DateTime(2027, 1, 5, 0, 0, 0, DateTimeKind.Utc) }
        ]
    };

    public static (FakeBooks Books, FakeBooksHub Hub) Company(PhoneSnapshot? snapshot = null)
    {
        var books = new FakeBooks(snapshot ?? Build(), "co-test");
        return (books, new FakeBooksHub(books));
    }

    /// <summary>An expense or a sale from the phone that names a supplier or customer by typing, waiting to send.</summary>
    public static PendingItem NamedTransaction(FakeBooks books, string kind, string name)
    {
        var op = books.CreateOp(kind, new TransactionAddData { Date = Today, CounterpartyName = name, Description = "Supplies", Total = 50m });
        var now = new DateTime(2026, 12, 23, 11, 0, 0, DateTimeKind.Utc);
        return new PendingItem
        {
            Id = op.OpId,
            CompanyUid = books.CompanyUid,
            Kind = kind,
            State = PendingState.Ready,
            CreatedAt = now,
            UpdatedAt = now,
            Op = op,
            Title = name,
            Amount = 50m,
            Date = Today
        };
    }

    /// <summary>A phone invoice for someone new, as the new invoice form would leave it waiting to send.</summary>
    public static PendingItem NewCustomerInvoice(FakeBooks books, string name)
    {
        var op = books.CreateOp(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
        {
            NewCustomer = new PhoneNewCustomer { Name = name, Email = "new@example.ca" },
            IssueDate = Today,
            DueDate = Today.AddDays(30),
            Lines = [new PhoneLine { Description = "Tune-up", Quantity = 1, UnitPrice = 200m }],
            PhoneEstimate = new PhoneEstimate { Subtotal = 200m, Tax = 26m, Total = 226m }
        });
        var now = new DateTime(2026, 12, 23, 11, 0, 0, DateTimeKind.Utc);
        return new PendingItem
        {
            Id = op.OpId,
            CompanyUid = books.CompanyUid,
            Kind = PhoneOpKinds.InvoiceCreate,
            State = PendingState.Ready,
            CreatedAt = now,
            UpdatedAt = now,
            Op = op,
            Title = name,
            Amount = 226m,
            Date = Today
        };
    }
}
