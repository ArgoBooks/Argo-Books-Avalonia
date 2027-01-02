using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>The Record a payment sheet: how much came in, when, how, and a reference; it saves a payment.record op.</summary>
public sealed partial class RecordPaymentViewModel : BooksViewModel, ISheetPage
{
    private readonly IInvoiceUi _ui;
    private readonly string? _editId;
    private SnapInvoice? _invoice;
    private bool _filled;

    public RecordPaymentViewModel(string invoiceId, string? editId = null, IBooksHub? hub = null, IInvoiceUi? ui = null) : base(hub)
    {
        InvoiceId = invoiceId;
        _editId = editId;
        _ui = ui ?? AppInvoiceUi.Instance;
        Date = DateText.Today;
        OnBooksChanged();
    }

    public SheetOptions SheetOptions => new() { Title = IsEdit ? "Change payment".Translate() : "Record a payment".Translate(), IsTask = true, ScrollContent = false };

    public string InvoiceId { get; }

    public bool IsEdit => _editId is not null;

    [ObservableProperty]
    public partial decimal Amount { get; set; }

    [ObservableProperty]
    public partial DateOnly Date { get; set; }

    [ObservableProperty]
    public partial string Method { get; set; } = "BankTransfer";

    [ObservableProperty]
    public partial string Reference { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ContextLine { get; private set; }

    [ObservableProperty]
    public partial decimal LeftToPay { get; private set; }

    [ObservableProperty]
    public partial CurrencyInfo Currency { get; private set; } = DisplaySettings.Current.Currency;

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool CanSave { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveText))]
    public partial bool IsSaving { get; private set; }

    public string SaveText => IsEdit ? "Save payment".Translate() : "Record payment".Translate();

    public static string AmountLabel => "Amount received".Translate() + Capture.Strings.RequiredMark;

    public string DateLabel => DateText.Day(Date);

    public string MethodText => MethodLabel(Method);

    public IReadOnlyList<SnapChoice> Methods =>
        Capture.Logic.PaymentMethods.Shown(Snapshot?.Capabilities.PaymentMethods is { Count: > 0 } methods ? methods : [new SnapChoice { Value = "BankTransfer" }]);

    protected override void OnBooksChanged()
    {
        var books = Snapshot;
        _invoice = books?.Lists.Invoices.FirstOrDefault(i => i.Id == InvoiceId);
        if (books is null || _invoice is not { } invoice)
        {
            ContextLine = null;
            CanSave = false;
            Message = books is null ? "Your books are still on their way to this phone.".Translate() : "This invoice isn't on this phone any more.".Translate();
            return;
        }

        Currency = InvoiceLook.OriginalCurrencyOf(invoice, books);
        var foreign = !string.Equals(invoice.Currency, DisplaySettings.Current.Currency.Code, StringComparison.OrdinalIgnoreCase) && invoice.Currency.Length > 0;
        if (!foreign)
            Currency = DisplaySettings.Current.Currency;
        var balance = foreign ? invoice.OriginalBalance : invoice.Balance;
        var inFlight = Pending
            .Where(p => p.Id != _editId && InvoiceLook.IsUnbookedPaymentFor(p, invoice) && InvoiceLook.IsInFlight(p))
            .Sum(p => InvoiceLook.PaymentAmount(p) ?? 0m);
        LeftToPay = Math.Max(0m, balance - inFlight);
        var number = string.IsNullOrWhiteSpace(invoice.Number) ? "Invoice".Translate() : invoice.Number;
        ContextLine = "{0} \u00B7 {1} \u00B7 {2} left to pay".TranslateFormat(number, invoice.CustomerName, Money.Display(LeftToPay, currency: Currency));
        CanSave = Books?.Supports(PhoneOpKinds.PaymentRecord) == true && (LeftToPay > 0 || IsEdit);

        if (!_filled)
        {
            _filled = true;
            Fill(books, invoice);
        }
        Message = CanSave ? OverMessage() : Books?.Supports(PhoneOpKinds.PaymentRecord) == true
            ? "This invoice has nothing left to pay.".Translate()
            : "Your computer needs a newer version of Argo Books to take payments from your phone.".Translate();
    }

    partial void OnAmountChanged(decimal value)
    {
        if (_filled)
            Message = OverMessage();
    }

    partial void OnDateChanged(DateOnly value) => OnPropertyChanged(nameof(DateLabel));

    partial void OnMethodChanged(string value) => OnPropertyChanged(nameof(MethodText));

    [RelayCommand]
    private async Task PickDateAsync()
    {
        if (await _ui.PickDateAsync("Payment date".Translate(), Date, DateText.Today) is { } picked)
            Date = picked;
    }

    [RelayCommand]
    private async Task PickMethodAsync()
    {
        if (await _ui.PickOptionAsync("Payment method".Translate(), Methods, Method) is { } picked)
            Method = picked;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (Books is not { } books || _invoice is not { } invoice || IsSaving)
            return;
        Message = Check();
        if (Message is not null)
            return;

        IsSaving = true;
        try
        {
            var data = new PaymentRecordData
            {
                InvoiceId = invoice.Id,
                Date = Date,
                Amount = Amount,
                PaymentMethod = Method,
                Reference = string.IsNullOrWhiteSpace(Reference) ? null : Reference.Trim(),
                InvoiceRevision = invoice.Revision,
                InvoiceBalance = invoice.OriginalBalance,
                SeenPaymentIds = invoice.Payments.Select(p => p.Id).ToList()
            };
            var editId = _editId;
            var outcome = await SaveOutcome.RunAsync(async () =>
            {
                var op = await Task.Run(() => books.CreateOp(PhoneOpKinds.PaymentRecord, data));
                if (editId is not null)
                    op.OpId = editId;
                return await books.SaveAsync(op, []);
            });
            if (outcome.Saved)
            {
                _ui.CloseSheet(outcome.Item);
                _ui.Toast("Payment saved. It goes to your computer next.".Translate());
            }
            else
            {
                Message = outcome.Message;
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task RemoveAsync()
    {
        if (Books is not { } books || _editId is not { } id)
            return;
        if (await books.DiscardAsync(id))
        {
            _ui.CloseSheet();
            _ui.Toast("Payment removed.".Translate());
        }
    }

    /// <summary>The words that keep a payment from saving, or null when it is ready.</summary>
    public string? Check()
    {
        if (Amount <= 0)
            return "Enter the amount you received.".Translate();
        if (OverMessage() is { } over)
            return over;
        if (Date > DateText.Today)
            return "Pick today or an earlier day.".Translate();
        return null;
    }

    private string? OverMessage() =>
        _invoice is not null && Amount > LeftToPay
            ? "That's more than the {0} left to pay. Enter {0} or less.".TranslateFormat(Money.Display(LeftToPay, currency: Currency))
            : null;

    private void Fill(PhoneSnapshot books, SnapInvoice invoice)
    {
        if (_editId is not null && Pending.FirstOrDefault(p => p.Id == _editId)?.Op?.DataAs<PaymentRecordData>() is { } saved)
        {
            Amount = saved.Amount;
            Date = saved.Date;
            Method = saved.PaymentMethod;
            Reference = saved.Reference ?? string.Empty;
            return;
        }
        Amount = LeftToPay;
        var methods = Methods;
        var preferred = books.Lists.Customers.FirstOrDefault(c => c.Id == invoice.CustomerId)?.Defaults?.PaymentMethod;
        Method = methods.FirstOrDefault(m => string.Equals(m.Value, preferred, StringComparison.OrdinalIgnoreCase))?.Value
            ?? methods.FirstOrDefault(m => m.Value == "BankTransfer")?.Value
            ?? methods[0].Value;
    }

    private string MethodLabel(string? method)
    {
        var choice = Methods.FirstOrDefault(c => string.Equals(c.Value, method, StringComparison.OrdinalIgnoreCase));
        var label = InvoiceLook.SentenceCase(choice?.Label ?? method);
        return label.Length == 0 ? "Choose a method".Translate() : label;
    }
}
