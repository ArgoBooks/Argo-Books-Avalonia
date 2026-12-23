using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>A customer picked for a new invoice: one from the books, or a new one the computer adds when it books the invoice.</summary>
public sealed record CustomerChoice(SnapCustomer? Existing, PhoneNewCustomer? New)
{
    public string Name => Existing?.Name ?? New?.Name ?? string.Empty;

    public string? Email => Existing?.Email ?? New?.Email;

    public string? Phone => Existing?.Phone ?? New?.Phone;

    public string? Id => Existing?.Id;

    public bool IsNew => Existing is null;
}

/// <summary>A product picked for a line with the price to start from; no product means a custom line.</summary>
public sealed record ProductChoice(SnapProduct? Product, decimal Price, string? PriceHint = null);

/// <summary>One invoice line as the line sheet edits it.</summary>
public sealed record LineEdit(string? ProductId, string Description, decimal Quantity, decimal UnitPrice, string? PriceHint = null);

/// <summary>What the line sheet gave back: the changed line, or a request to remove it.</summary>
public sealed record LineEditResult(LineEdit? Line, bool Removed);

/// <summary>What the invoice screens ask of the app (pages, sheets, snackbars, the phone's dialer and mail), so tests can stand in for it.</summary>
public interface IInvoiceUi
{
    void Open(string route);

    void CloseModal();

    void CloseSheet(object? result = null);

    void Toast(string message);

    Task<CustomerChoice?> PickCustomerAsync(PhoneSnapshot books);

    Task<ProductChoice?> PickProductAsync(PhoneSnapshot books);

    Task<LineEditResult?> EditLineAsync(LineEdit line, bool isNew, CurrencyInfo currency);

    Task<DateOnly?> PickDateAsync(string title, DateOnly selected, DateOnly? latest = null);

    Task<string?> PickOptionAsync(string title, IReadOnlyList<SnapChoice> options, string? selected);

    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive);

    Task DialAsync(string number);

    Task EmailAsync(string address, string? subject);

    Task OpenUrlAsync(string url);
}
