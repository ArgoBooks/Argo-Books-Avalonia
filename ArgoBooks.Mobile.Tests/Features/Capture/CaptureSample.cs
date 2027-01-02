using ArgoBooks.Mobile.UI.Features.Capture;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

/// <summary>A small Ontario company with a restaurant, an IT supplier billed monthly, and an expense waiting for its receipt.</summary>
internal static class CaptureSample
{
    public static readonly DateOnly Today = new(2026, 12, 23);

    private const string Json = """
        {
          "schema": 2,
          "lineageId": "lineage-1",
          "revision": 4,
          "generatedAt": "2026-12-23T09:00:00Z",
          "today": "2026-12-23",
          "capabilities": {
            "opKinds": ["expense.add", "revenue.add", "receipt.attach"],
            "paymentMethods": [
              { "value": "Cash", "label": "Cash" },
              { "value": "CreditCard", "label": "Credit Card" },
              { "value": "DebitCard", "label": "Debit Card" },
              { "value": "Check", "label": "Check" }
            ]
          },
          "company": {
            "uid": "co-1",
            "name": "Maple Consulting",
            "country": "Canada",
            "region": "ON",
            "currency": { "code": "CAD", "symbol": "$", "decimalPlaces": 2 },
            "plan": "premium",
            "taxRegistrations": [ { "id": "r1", "agency": "Canada Revenue Agency", "country": "CA" } ]
          },
          "lists": {
            "suppliers": [
              { "id": "SUP-1", "name": "Harbourfront Bistro",
                "defaults": { "productId": "PRD-1", "productName": "Client Lunch", "categoryName": "Meals and Entertainment", "paymentMethod": "CreditCard", "currency": "CAD" } },
              { "id": "SUP-2", "name": "Northline IT Services Inc." },
              { "id": "SUP-3", "name": "ComputeHub Distributors" }
            ],
            "customers": [
              { "id": "CUS-1", "name": "Amanda Foster",
                "defaults": { "productId": "PRD-3", "productName": "Consulting hours", "categoryName": "Consulting", "paymentMethod": "Cash", "currency": "CAD" } }
            ],
            "products": [
              { "id": "PRD-1", "name": "Client Lunch", "categoryName": "Meals and Entertainment", "type": "Expense", "status": "Active" },
              { "id": "PRD-2", "name": "Printer paper", "categoryName": "Office Supplies", "type": "Expense", "status": "Active" },
              { "id": "PRD-3", "name": "Consulting hours", "categoryName": "Consulting", "type": "Revenue", "status": "Active" }
            ],
            "transactions": [
              { "id": "PUR-1", "kind": "Expense", "date": "2026-11-18", "description": "Monthly IT support", "counterpartyId": "SUP-2",
                "counterpartyName": "Northline IT Services Inc.", "subtotal": 300, "tax": 39, "total": 339, "currency": "CAD", "originalTotal": 339,
                "taxParts": [ { "name": "HST", "percent": 13, "amount": 39 } ], "paymentMethod": "CreditCard", "hasReceipt": true,
                "lines": [ { "description": "Monthly IT support", "quantity": 1, "unitPrice": 300, "amount": 300 } ] },
              { "id": "PUR-2", "kind": "Expense", "date": "2026-12-18", "description": "USB-C dock", "counterpartyId": "SUP-3",
                "counterpartyName": "ComputeHub Distributors", "subtotal": 131.86, "tax": 17.14, "total": 149, "currency": "CAD", "originalTotal": 149,
                "paymentMethod": "CreditCard", "hasReceipt": false,
                "lines": [ { "description": "USB-C dock", "quantity": 1, "unitPrice": 131.86, "amount": 131.86 } ] },
              { "id": "PUR-3", "kind": "Expense", "date": "2026-11-09", "description": "Client lunch", "counterpartyId": "SUP-1",
                "counterpartyName": "Harbourfront Bistro", "subtotal": 180, "tax": 23.4, "total": 203.4, "currency": "CAD", "originalTotal": 203.4,
                "taxParts": [ { "name": "HST", "percent": 13, "amount": 23.4 } ], "paymentMethod": "CreditCard", "hasReceipt": false,
                "lines": [ { "description": "Client lunch", "productId": "PRD-1", "quantity": 1, "unitPrice": 180, "amount": 180 } ] }
            ]
          }
        }
        """;

    public static PhoneSnapshot Snapshot() => SyncJson.Deserialize<PhoneSnapshot>(System.Text.Encoding.UTF8.GetBytes(Json));

    public static FakeBooks Books() => new(Snapshot());

    public static CaptureStore Store() => new(Path.Combine(Path.GetTempPath(), "argo-capture-tests", Guid.NewGuid().ToString("N")));

    /// <summary>A real file on disk, as the engine needs one for a draft.</summary>
    public static string Photo(string name = "receipt.jpg")
    {
        var folder = Path.Combine(Path.GetTempPath(), "argo-capture-tests", "photos", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, (byte)name.Length]);
        return path;
    }

    public static ReceiptRead BistroRead() => new()
    {
        Supplier = "Harbourfront Bistro",
        Date = new DateOnly(2026, 12, 21),
        Subtotal = 44.90m,
        Tax = 5.84m,
        TaxLines = [new ReadTaxLine { Name = "HST", Amount = 5.84m, Percent = 13 }],
        Total = 50.74m,
        Currency = "CAD",
        PaymentMethod = "Credit Card",
        CardLast4 = "4421",
        Lines =
        [
            new ReadLine { Description = "Lunch special", Quantity = 2, UnitPrice = 18.50m, Total = 37.00m, Confidence = 0.95 },
            new ReadLine { Description = "Sparkling water", Quantity = 2, UnitPrice = 3.95m, Total = 7.90m, Confidence = 0.95 }
        ],
        Confidence = 0.95,
        SupplierConfidence = 0.95,
        DateConfidence = 0.95,
        TotalConfidence = 0.95,
        TaxConfidence = 0.95,
        HasExtras = true
    };

    public static void UseTestThread() => UiThread.Post = action => action();
}

/// <summary>Answers each sheet with what the test set, and records what was asked.</summary>
internal sealed class FakeSheets : ICaptureSheets
{
    public Counterparty? Counterparty { get; set; }
    public DateOnly? Date { get; set; }
    public CategoryChoice? Category { get; set; }
    public string? PaymentMethod { get; set; }
    public string? Currency { get; set; }
    public TaxPick? Tax { get; set; }
    public decimal? Amount { get; set; }
    public LineEdit? Line { get; set; }
    public string? Notes { get; set; }
    public bool Discard { get; set; } = true;
    public LeaveChoice Leave { get; set; } = LeaveChoice.Keep;
    public SeveralChoice Several { get; set; } = SeveralChoice.One;
    public int TipsShown { get; private set; }
    public int SeveralAsked { get; private set; }
    public int DiscardAsked { get; private set; }

    public Task<Counterparty?> PickCounterpartyAsync(PhoneSnapshot? books, bool expense, Counterparty? current, string? readName) => Task.FromResult(Counterparty);
    public Task<DateOnly?> PickDateAsync(DateOnly current, DateOnly today) => Task.FromResult(Date);
    public Task<CategoryChoice?> PickCategoryAsync(PhoneSnapshot? books, bool expense, CategoryChoice? current, CategoryChoice? suggested, string? suggestedNote) => Task.FromResult(Category);
    public Task<string?> PickPaymentMethodAsync(IReadOnlyList<SnapChoice> choices, string? current, string title) => Task.FromResult(PaymentMethod);
    public Task<string?> PickCurrencyAsync(PhoneSnapshot? books, string current, string? readCode) => Task.FromResult(Currency);
    public Task<TaxPick?> PickTaxAsync(IReadOnlyList<TaxOption> options, TaxOption? current, decimal total, ReceiptRead? read, CurrencyInfo currency) => Task.FromResult(Tax);
    public Task<decimal?> EnterAmountAsync(string title, string caption, decimal current, CurrencyInfo currency) => Task.FromResult(Amount);
    public Task<LineEdit?> EditLineAsync(EditorLine? line, CurrencyInfo currency) => Task.FromResult(Line);
    public Task<string?> EditNotesAsync(string? current) => Task.FromResult(Notes);

    public Task<bool> ConfirmDiscardAsync()
    {
        DiscardAsked++;
        return Task.FromResult(Discard);
    }

    public Task<LeaveChoice> AskLeaveAsync(bool canKeep) => Task.FromResult(Leave);

    public LeaveChoice SaveChanges { get; set; } = LeaveChoice.Save;
    public int SaveChangesAsked { get; private set; }

    public Task<LeaveChoice> AskSaveChangesAsync()
    {
        SaveChangesAsked++;
        return Task.FromResult(SaveChanges);
    }

    public Task<SeveralChoice> AskSeveralAsync(int pages, int? readsLeft)
    {
        SeveralAsked++;
        return Task.FromResult(Several);
    }

    public Task ShowTipsAsync()
    {
        TipsShown++;
        return Task.CompletedTask;
    }
}

internal sealed class FakeNav : ICaptureNav
{
    public int Closed { get; private set; }
    public List<string> Opened { get; } = [];
    public List<(string Message, string? Action)> Toasts { get; } = [];
    public List<HapticKind> Haptics { get; } = [];
    public Action? LastToastAction { get; private set; }

    public void Close() => Closed++;
    public void Open(string route) => Opened.Add(route);

    public void Toast(string message, string? actionText = null, Action? action = null)
    {
        Toasts.Add((message, actionText));
        LastToastAction = action;
    }

    public void Haptic(HapticKind kind) => Haptics.Add(kind);
}

/// <summary>Gives back a queued answer for each read, in order.</summary>
internal sealed class FakeReader : IReceiptReader
{
    public Queue<ReadOutcome> Next { get; } = new();
    public int Reads { get; private set; }

    public Task<ReadOutcome> ReadAsync(IReadOnlyList<string> files, bool fromScanner, CancellationToken ct = default)
    {
        Reads++;
        return Task.FromResult(Next.Count > 0 ? Next.Dequeue() : new ReadOutcome(ReadResult.TryAgain));
    }
}

internal sealed class FakeAllowance(int? left = null) : IReadAllowance
{
    public int? Left { get; set; } = left;
    public int Used { get; private set; }

    public Task<int?> RemainingAsync(PhoneSnapshot? books) => Task.FromResult(Left);

    public Task UsedOneAsync()
    {
        Used++;
        if (Left is { } n)
            Left = n - 1;
        return Task.CompletedTask;
    }
}
