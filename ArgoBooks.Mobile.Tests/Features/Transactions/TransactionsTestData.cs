using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Core.Services;
using ArgoBooks.Mobile.UI.Features.Transactions;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;

namespace ArgoBooks.Mobile.Tests.Features.Transactions;

/// <summary>A small company with a mix of sales, expenses, a refund and a foreign purchase, dated around 23 Dec 2026.</summary>
internal static class TransactionsTestData
{
    public static readonly DateOnly Today = new(2026, 12, 23);

    public static FixedClock Clock { get; } = new(new DateTimeOffset(2026, 12, 23, 9, 41, 0, TimeSpan.Zero));

    public static PhoneSnapshot Books()
    {
        var books = new PhoneSnapshot
        {
            LineageId = "lineage-test",
            Revision = 7,
            GeneratedAt = new DateTime(2026, 12, 23, 9, 30, 0, DateTimeKind.Utc),
            Today = Today,
            HistoryFrom = new DateOnly(2024, 1, 1),
            Company = new SnapCompany { Uid = "co-test", Name = "Maple Bakery", Currency = new SnapCurrency { Code = "CAD", Symbol = "$", DecimalPlaces = 2 } }
        };
        books.Capabilities.PaymentMethods.AddRange(
        [
            new SnapChoice { Value = "Cash", Label = "Cash" },
            new SnapChoice { Value = "CreditCard", Label = "Credit Card" },
            new SnapChoice { Value = "BankTransfer", Label = "Bank Transfer" }
        ]);
        books.Lists.Suppliers.Add(new SnapSupplier { Id = "SUP-2", Name = "ComputeHub Distributors" });
        books.Lists.Suppliers.Add(new SnapSupplier { Id = "SUP-1", Name = "Apex Computing" });
        books.Lists.Customers.Add(new SnapCustomer { Id = "CUS-1", Name = "Nicole Garcia" });
        books.Lists.Invoices.Add(new SnapInvoice { Id = "INV-1", Number = "#INV-2025-001", CustomerId = "CUS-1", CustomerName = "Nicole Garcia" });
        books.Lists.Transactions.AddRange(
        [
            Expense("PUR-10", new DateOnly(2026, 12, 19), "SUP-2", "ComputeHub Distributors", "Cloud backup", "Software Subscriptions", 149m, "CreditCard"),
            new SnapTransaction
            {
                Id = "PUR-11", Kind = SnapTransactionKind.Expense, Date = new DateOnly(2026, 12, 19), CounterpartyId = "SUP-2",
                CounterpartyName = "ComputeHub Distributors", Description = "Refund for PUR-1", CategoryName = "Inventory Purchases",
                Total = -79.64m, Subtotal = -79.64m, Currency = "CAD", PaymentMethod = "Cash", PhoneUid = "phone-refund",
                Lines = [new SnapLine { Description = "PeripheralPro Bundle", Quantity = 1, UnitPrice = 2437.46m, Amount = 2437.46m }]
            },
            new SnapTransaction
            {
                Id = "SAL-1", Kind = SnapTransactionKind.Revenue, Date = new DateOnly(2026, 12, 18), CounterpartyId = "CUS-1",
                CounterpartyName = "Nicole Garcia", Description = "Network setup", CategoryName = "Services", Total = 470.44m,
                Subtotal = 470.44m, Currency = "CAD", PaymentMethod = "BankTransfer", PaymentStatus = "Paid", InvoiceId = "INV-1"
            },
            new SnapTransaction
            {
                Id = "SAL-2", Kind = SnapTransactionKind.Revenue, Date = new DateOnly(2026, 11, 29), CounterpartyName = "Daniel Martinez",
                Description = "Laptop repair", CategoryName = "Services", Total = 1000m, Subtotal = 1000m, Currency = "CAD",
                PaymentMethod = "Cash", PaymentStatus = "Unpaid", DueDate = new DateOnly(2026, 12, 1)
            },
            new SnapTransaction
            {
                Id = "PUR-3", Kind = SnapTransactionKind.Expense, Date = new DateOnly(2025, 6, 10), CounterpartyId = "SUP-1",
                CounterpartyName = "Apex Computing", Description = "Workshop tools", CategoryName = "Equipment", Currency = "CAD",
                PaymentMethod = "CreditCard", HasReceipt = true, ReceiptFileName = "apex.png",
                Lines =
                [
                    new SnapLine { Description = "Cordless Drill", Quantity = 1, UnitPrice = 129m, Amount = 129m },
                    new SnapLine { Description = "Clamp", Quantity = 2, UnitPrice = 13.99m, Amount = 27.98m }
                ],
                Subtotal = 156.98m, Tax = 18.84m, Total = 175.82m,
                TaxParts = [new SnapTaxPart { Name = "GST", Percent = 5, Amount = 7.85m }, new SnapTaxPart { Name = "PST", Percent = 7, Amount = 10.99m }],
                Notes = "Shelving for the back room."
            },
            new SnapTransaction
            {
                Id = "PUR-4", Kind = SnapTransactionKind.Expense, Date = new DateOnly(2026, 12, 10), CounterpartyName = "Café Lumière",
                Description = "Coffee beans", CategoryName = "Meals", Currency = "EUR", Pending = true, Total = 84.20m, Subtotal = 84.20m,
                PaymentMethod = "CreditCard"
            }
        ]);
        return books;
    }

    public static SnapTransaction Expense(string id, DateOnly date, string? supplierId, string supplier, string description, string category,
        decimal total, string method) => new()
    {
        Id = id, Kind = SnapTransactionKind.Expense, Date = date, CounterpartyId = supplierId, CounterpartyName = supplier,
        Description = description, CategoryName = category, Total = total, Subtotal = total, Currency = "CAD", PaymentMethod = method
    };

    public static TransactionAddData Data(DateOnly date, string name, decimal total, params (string Name, decimal Amount, decimal Percent)[] taxes) => new()
    {
        Date = date,
        CounterpartyName = name,
        Description = "From the phone",
        PaymentMethod = "CreditCard",
        Lines = [new PhoneLine { Description = "Latte", Quantity = 2, UnitPrice = 4.50m }, new PhoneLine { Description = "Muffin", Quantity = 1, UnitPrice = 3.85m }],
        Subtotal = total - taxes.Sum(t => t.Amount),
        TaxLines = taxes.Select(t => new ScannedTaxLine(t.Name, t.Amount, t.Percent)).ToList(),
        Tax = taxes.Sum(t => t.Amount),
        Total = total
    };

    public static PendingItem Item(FakeBooks books, string id, PendingState state, TransactionAddData? data, string kind = PhoneOpKinds.ExpenseAdd,
        string? code = null, string? error = null, PhoneOpResult? result = null, IReadOnlyList<string>? attachments = null, DateTime? created = null)
    {
        var op = data is null ? null : books.CreateOp(kind, data);
        if (op is not null)
            op.OpId = id;
        var at = created ?? new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
        return new PendingItem
        {
            Id = id,
            CompanyUid = books.CompanyUid,
            Kind = kind,
            State = state,
            CreatedAt = at,
            UpdatedAt = at,
            SentAt = state is PendingState.Sent or PendingState.Booked or PendingState.Rejected or PendingState.Held ? at.AddMinutes(1) : null,
            Code = code,
            Error = error,
            Op = op,
            Result = result,
            Title = data?.CounterpartyName ?? PendingDescriber.DraftTitle,
            Amount = data?.Total,
            Date = data?.Date,
            Source = PhoneOpSources.Scan,
            Attachments = attachments ?? []
        };
    }

    public static (FakeBooks Books, FakeBooksHub Hub) Company(PhoneSnapshot? snapshot = null)
    {
        var books = new FakeBooks(snapshot ?? Books());
        return (books, new FakeBooksHub(books));
    }
}

/// <summary>Records what a view model asked the app to do, and answers sheets the way a test wants.</summary>
internal sealed class RecordingHost : TransactionsHost
{
    public List<string> Opened { get; } = [];

    public List<object?> Parameters { get; } = [];

    public List<string> Snackbars { get; } = [];

    public int Backs { get; private set; }

    public bool ConfirmAnswer { get; set; } = true;

    public List<ConfirmRequest> Confirms { get; } = [];

    public string? AddAnswer { get; set; }

    public int AddAsked { get; private set; }

    public TransactionFilter? FiltersAnswer { get; set; }

    public ChoiceOption? ChoiceAnswer { get; set; }

    public ChoiceSheetModel? LastChoice { get; private set; }

    public override void Open(string route, object? parameter = null)
    {
        Opened.Add(route);
        Parameters.Add(parameter);
    }

    public override void Back() => Backs++;

    public override void Snackbar(string text, Geometry? icon = null) => Snackbars.Add(text);

    public override Task<bool> ConfirmAsync(ConfirmRequest model)
    {
        Confirms.Add(model);
        return Task.FromResult(ConfirmAnswer);
    }

    public override Task<string?> ChooseAddAsync()
    {
        AddAsked++;
        return Task.FromResult(AddAnswer);
    }

    public override Task<TransactionFilter?> EditFiltersAsync(FiltersSheetModel model) => Task.FromResult(FiltersAnswer);

    public override Task<ChoiceOption?> ChooseAsync(ChoiceSheetModel model)
    {
        LastChoice = model;
        return Task.FromResult(ChoiceAnswer);
    }
}
