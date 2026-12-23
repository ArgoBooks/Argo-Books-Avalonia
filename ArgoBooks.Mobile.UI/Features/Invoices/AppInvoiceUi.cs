using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.Input;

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
        var sheet = new DatePickerSheet { DataContext = new DatePickerViewModel(selected, latest, DateText.Today, d => MobileApp.Sheets.Close(d)) };
        return await MobileApp.Sheets.ShowAsync(sheet, new SheetOptions { Title = title }) is DateOnly picked ? picked : null;
    }

    public async Task<string?> PickOptionAsync(string title, IReadOnlyList<SnapChoice> options, string? selected)
    {
        var rows = options
            .Select(o => new OptionRow(InvoiceLook.SentenceCase(o.Label.Length > 0 ? o.Label : o.Value),
                string.Equals(o.Value, selected, StringComparison.OrdinalIgnoreCase),
                new RelayCommand(() => MobileApp.Sheets.Close(o.Value))))
            .ToList();
        return await MobileApp.Sheets.ShowAsync(new OptionSheet { ItemsSource = rows }, new SheetOptions { Title = title }) as string;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive)
    {
        var model = new ConfirmModel(message, confirmText, destructive,
            new RelayCommand(() => MobileApp.Sheets.Close(true)), new RelayCommand(() => MobileApp.Sheets.Close(false)));
        return await MobileApp.Sheets.ShowAsync(new ConfirmSheet { DataContext = model }, new SheetOptions { Title = title, IsTask = true }) is true;
    }

    public Task DialAsync(string number) => MobileApp.Launcher.DialAsync(number);

    public Task EmailAsync(string address, string? subject) => MobileApp.Launcher.EmailAsync(address, subject);

    public Task OpenUrlAsync(string url) => MobileApp.Launcher.OpenUrlAsync(url);

    public static SheetOptions CustomerSheetOptions => new() { Title = "Customer", FullHeight = true, ScrollContent = false };

    public static SheetOptions ProductSheetOptions => new() { Title = "Add an item", FullHeight = true, ScrollContent = false };

    public static SheetOptions LineSheetOptions(bool isNew) => new() { Title = isNew ? "Add an item" : "Change item", IsTask = true };
}
