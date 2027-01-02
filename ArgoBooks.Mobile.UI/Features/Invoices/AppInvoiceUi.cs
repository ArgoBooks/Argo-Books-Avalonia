using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>The invoice screens' link to the running app: the Navigator, sheets, snackbars and the phone's dialer and mail.</summary>
public sealed class AppInvoiceUi : IInvoiceUi
{
    public static AppInvoiceUi Instance { get; } = new();

    public void Open(string route) => MobileApp.Navigator.Open(route);

    public void CloseModal() => MobileApp.Navigator.CloseModal();

    public void CloseSheet(object? result = null) => MobileApp.Sheets.Close(result);

    public void Toast(string message) => MobileApp.Snackbars.Show(message);

    public async Task<CustomerChoice?> PickCustomerAsync(PhoneSnapshot books)
    {
        var sheet = new CustomerPickerSheet { DataContext = new CustomerPickerViewModel(books, c => MobileApp.Sheets.Close(c)) };
        return await MobileApp.Sheets.ShowAsync(sheet, CustomerSheetOptions) as CustomerChoice;
    }

    public async Task<ProductChoice?> PickProductAsync(PhoneSnapshot books)
    {
        var sheet = new ProductPickerSheet { DataContext = new ProductPickerViewModel(books, p => MobileApp.Sheets.Close(p)) };
        return await MobileApp.Sheets.ShowAsync(sheet, ProductSheetOptions) as ProductChoice;
    }

    public async Task<LineEditResult?> EditLineAsync(LineEdit line, bool isNew, CurrencyInfo currency)
    {
        var sheet = new LineEditorSheet { DataContext = new LineEditorViewModel(line, isNew, currency, r => MobileApp.Sheets.Close(r)) };
        return await MobileApp.Sheets.ShowAsync(sheet, LineSheetOptions(isNew)) as LineEditResult;
    }

    public async Task<DateOnly?> PickDateAsync(string title, DateOnly selected, DateOnly? latest = null)
    {
        return await DateSheet.PickAsync(title, selected, DateText.Today, latest);
    }

    public Task<string?> PickOptionAsync(string title, IReadOnlyList<SnapChoice> options, string? selected)
    {
        var choices = options.Select(o => new Choice(o.Value, InvoiceLook.SentenceCase(o.Label.Length > 0 ? o.Label : o.Value))).ToList();
        var current = options.FirstOrDefault(o => string.Equals(o.Value, selected, StringComparison.OrdinalIgnoreCase))?.Value ?? selected;
        return ChoiceSheet.PickAsync(title, choices, current);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive)
    {
        return await ConfirmSheet.AskAsync(new ConfirmRequest(title, message, confirmText, destructive));
    }

    public Task DialAsync(string number) => MobileApp.Launcher.DialAsync(number);

    public Task EmailAsync(string address, string? subject) => MobileApp.Launcher.EmailAsync(address, subject);

    public Task OpenUrlAsync(string url) => MobileApp.Launcher.OpenUrlAsync(url);

    public static SheetOptions CustomerSheetOptions => new() { Title = "Customer".Translate(), FullHeight = true, ScrollContent = false };

    public static SheetOptions ProductSheetOptions => new() { Title = "Add an item".Translate(), FullHeight = true, ScrollContent = false };

    public static SheetOptions LineSheetOptions(bool isNew) => new() { Title = isNew ? "Add an item".Translate() : "Change item".Translate(), IsTask = true };
}
