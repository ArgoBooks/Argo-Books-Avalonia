using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.SampleBooks;

/// <summary>Reads every receipt as one from a supplier in the sample books, on the phone, so scanning can be tried without the AI or the internet.</summary>
public sealed class SampleReceiptReader(TimeSpan? delay = null) : IReceiptReader
{
    private static int _reads;

    public async Task<ReadOutcome> ReadAsync(IReadOnlyList<string> files, bool fromScanner, CancellationToken ct = default)
    {
        await Task.Delay(delay ?? TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(MobileApp.Clock.Now.LocalDateTime);
        var read = Interlocked.Increment(ref _reads) % 2 == 1 ? Bistro(today) : OfficeSupplies(today);
        return new ReadOutcome(ReadResult.Read, read);
    }

    private static ReceiptRead Bistro(DateOnly today) => new()
    {
        Supplier = "Harbourfront Bistro",
        Date = today,
        Subtotal = 44.90m,
        Tax = 5.84m,
        TaxLines = [new ReadTaxLine { Name = "HST", Amount = 5.84m, Percent = 13 }],
        Total = 50.74m,
        Currency = "CAD",
        PaymentMethod = "Credit Card",
        CardLast4 = "4421",
        ReceiptNumber = "4471",
        Lines =
        [
            new ReadLine { Description = "Lunch special", Quantity = 2, UnitPrice = 18.50m, Total = 37.00m, Confidence = 0.96 },
            new ReadLine { Description = "Sparkling water", Quantity = 2, UnitPrice = 3.95m, Total = 7.90m, Confidence = 0.94 }
        ],
        Confidence = 0.95,
        SupplierConfidence = 0.97,
        DateConfidence = 0.95,
        TotalConfidence = 0.98,
        TaxConfidence = 0.95,
        HasExtras = true
    };

    private static ReceiptRead OfficeSupplies(DateOnly today) => new()
    {
        Supplier = "SupplyMart Business",
        Date = today,
        Subtotal = 87.40m,
        Tax = 11.36m,
        TaxLines = [new ReadTaxLine { Name = "HST", Amount = 11.36m, Percent = 13 }],
        Total = 98.76m,
        Currency = "CAD",
        PaymentMethod = "Debit Card",
        CardLast4 = "0187",
        ReceiptNumber = "SM-30418",
        Lines =
        [
            new ReadLine { Description = "Printer paper, 5 reams", Quantity = 1, UnitPrice = 42.95m, Total = 42.95m, Confidence = 0.95 },
            new ReadLine { Description = "Toner cartridge", Quantity = 1, UnitPrice = 36.50m, Total = 36.50m, Confidence = 0.93 },
            new ReadLine { Description = "Sticky notes", Quantity = 3, UnitPrice = 2.65m, Total = 7.95m, Confidence = 0.9 }
        ],
        Confidence = 0.94,
        SupplierConfidence = 0.96,
        DateConfidence = 0.95,
        TotalConfidence = 0.97,
        TaxConfidence = 0.94,
        HasExtras = true
    };
}

/// <summary>The sample books have no monthly limit on reads, and reading them uses none of this phone's free reads.</summary>
public sealed class SampleReadAllowance : IReadAllowance
{
    public Task<int?> RemainingAsync(PhoneSnapshot? books) => Task.FromResult<int?>(null);

    public Task UsedOneAsync() => Task.CompletedTask;
}

/// <summary>The sample books read receipts on the phone itself, so to the scanner the phone always counts as online.</summary>
public sealed class SampleConnectivity : IConnectivity
{
    public bool IsOnline => true;

    public ConnectionKind Kind => ConnectionKind.Wifi;

    public bool IsMetered => false;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }
}
