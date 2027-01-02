using System.Globalization;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The window that voids a posted invoice or expense of a company whose books are registered with the BIR, with the reason the BIR asks for.</summary>
public partial class BirVoidModalViewModel : ViewModelBase
{
    private Invoice? _invoice;
    private Expense? _purchase;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _explanation = string.Empty;

    /// <summary>The record being voided: its customer or supplier and what it was for.</summary>
    [ObservableProperty]
    private string _recordName = string.Empty;

    /// <summary>Its number, date and amount.</summary>
    [ObservableProperty]
    private string _recordDetail = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    private string _reason = string.Empty;

    [ObservableProperty]
    private string _voidedByText = string.Empty;

    /// <summary>True when the window opened from Edit, so entering the record again is the main button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VoidsFirst))]
    private bool _entersAgainFirst;

    public bool VoidsFirst => !EntersAgainFirst;

    private static string Money(decimal amount, string currency) =>
        (currency is "PHP" or "" ? "\u20b1" : currency + " ") + amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    private static string LongDate(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    public void Open(Invoice invoice)
    {
        var customer = App.CompanyManager?.CompanyData?.GetCustomer(invoice.CustomerId);
        _invoice = invoice;
        _purchase = null;
        Title = "Void invoice {0}".TranslateFormat(invoice.InvoiceNumber);
        Explanation = "Your books are registered with the BIR, so an issued invoice can't be changed or deleted. Voiding keeps it in your records as cancelled, takes it out of your sales, books and VAT return, and lists it in the void report with your reason.".Translate();
        RecordName = customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? string.Empty;
        RecordDetail = $"{invoice.InvoiceNumber} · {LongDate(invoice.IssueDate)} · {Money(invoice.Total, invoice.OriginalCurrency)}";
        Show(enterAgainFirst: false);
    }

    public void Open(Expense purchase, bool enterAgain)
    {
        var supplier = App.CompanyManager?.CompanyData?.GetSupplier(purchase.SupplierId ?? string.Empty);
        string reference = string.IsNullOrWhiteSpace(purchase.ReferenceNumber) ? purchase.Id : purchase.ReferenceNumber;
        _invoice = null;
        _purchase = purchase;
        Title = "Void expense {0}".TranslateFormat(reference);
        Explanation = "Your books are registered with the BIR, so a posted expense can't be changed or deleted. To correct it, void it and enter it again. Voiding takes it out of your purchases, books and VAT return, and keeps it in the void report with your reason.".Translate();
        RecordName = supplier == null ? purchase.Description : $"{purchase.Description}, {supplier.Name}";
        RecordDetail = $"{reference} · {LongDate(purchase.Date)} · {Money(purchase.Total, purchase.OriginalCurrency)}";
        Show(enterAgain);
    }

    private void Show(bool enterAgainFirst)
    {
        Reason = string.Empty;
        Error = string.Empty;
        EntersAgainFirst = enterAgainFirst;
        VoidedByText = "Voided by {0} on {1}. The audit trail keeps both, with the reason.".TranslateFormat(BirCasModalViewModel.CurrentUser, LongDate(DateTime.Today));
        IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _invoice = null;
        _purchase = null;
    }

    [RelayCommand]
    private Task Void() => VoidAsync(enterAgain: false);

    [RelayCommand]
    private Task VoidAndEnterAgain() => VoidAsync(enterAgain: true);

    private async Task VoidAsync(bool enterAgain)
    {
        string reason = Reason.Trim();
        if (reason.Length == 0)
        {
            Error = "Write why you are voiding it. The BIR asks for a reason with every void.".Translate();
            return;
        }

        var data = App.CompanyManager?.CompanyData;
        try
        {
            if (_invoice is { } invoice && data?.Invoices.Contains(invoice) == true && App.InvoiceModalsViewModel is { } invoices)
            {
                if (data.Payments.Any(p => p.InvoiceId == invoice.Id))
                {
                    Error = "This invoice has collections recorded against it. Delete them first, then void the invoice.".Translate();
                    return;
                }

                Close();
                invoices.VoidInvoice(invoice, reason, BirCasModalViewModel.CurrentUser);
                if (enterAgain)
                    invoices.EnterAgain(invoice);
                if (App.CompanyManager != null)
                {
                    App.SuppressNextSavedFeedback();
                    await App.CompanyManager.SaveCompanyAsync();
                }
            }
            else if (_purchase is { } purchase && data?.Expenses.Contains(purchase) == true && App.ExpenseModalsViewModel is { } expenses)
            {
                Close();
                await expenses.VoidExpenseAsync(purchase, reason, BirCasModalViewModel.CurrentUser, enterAgain);
            }
            else
            {
                Close();
            }
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "BirVoid.Void");
        }
    }
}
