using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>Routes inside the invoice screens that the shared Routes class has no helper for.</summary>
public static class InvoiceRoutes
{
    public static string Payment(string invoiceId, string? editId = null) =>
        "invoice/" + Uri.EscapeDataString(invoiceId) + "/payment" + (editId is null ? string.Empty : "?edit=" + Uri.EscapeDataString(editId));

    public static string Reminder(string invoiceId) => "invoice/" + Uri.EscapeDataString(invoiceId) + "/remind";

    public static string New(string? customerId = null) =>
        customerId is null ? Routes.NewInvoice : Routes.NewInvoice + "?customerId=" + Uri.EscapeDataString(customerId);

    public static string Edit(string pendingId) => Routes.NewInvoice + "?edit=" + Uri.EscapeDataString(pendingId);
}

public enum InvoiceDetailMode { Loading, Missing, Books, Phone }

/// <summary>One line of the invoice: what was sold, "2 × $150.00", and its amount.</summary>
public sealed record InvoiceLineItem(string Title, string? Detail, decimal Amount, CurrencyInfo Currency);

/// <summary>One row under the lines: subtotal, discount, each tax, total.</summary>
public sealed record InvoiceTotalItem(string Label, decimal Amount, CurrencyInfo Currency, bool IsTotal = false, bool IsMinus = false)
{
    public MoneyStyle Style => IsMinus ? MoneyStyle.Signed : MoneyStyle.Exact;

    public MoneyDirection Direction => IsMinus ? MoneyDirection.Out : MoneyDirection.None;
}

/// <summary>A payment on the invoice: one from the books, or one from this phone still on its way.</summary>
public sealed record InvoicePaymentItem(string Title, string Subtitle, decimal Amount, CurrencyInfo Currency, MoneyDirection Direction,
    PillLook? Pill = null, string? Note = null, ICommand? Command = null)
{
    public bool IsTappable => Command is not null;

    public bool IsLast { get; set; }
}

/// <summary>A moment in the invoice's story, newest first.</summary>
public sealed record InvoiceHistoryItem(string Title, string? Detail, string When, PillLook? Pill = null)
{
    public bool IsLast { get; set; }
}

/// <summary>One invoice: what was billed, what was paid, what happened, and what can be done from the phone.</summary>
public sealed partial class InvoiceDetailViewModel : BooksViewModel
{
    private readonly IInvoiceUi _ui;
    private SnapInvoice? _invoice;
    private PendingItem? _phoneItem;
    private PendingItem? _attentionItem;

    public InvoiceDetailViewModel(string id, IBooksHub? hub = null, IInvoiceUi? ui = null) : base(hub)
    {
        Id = id;
        _ui = ui ?? AppInvoiceUi.Instance;
        OnBooksChanged();
    }

    public string Id { get; }

    [ObservableProperty]
    public partial InvoiceDetailMode Mode { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "Invoice".Translate();

    [ObservableProperty]
    public partial string CustomerName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? HeaderLine { get; private set; }

    [ObservableProperty]
    public partial string? AmountCaption { get; private set; }

    [ObservableProperty]
    public partial decimal? HeaderAmount { get; private set; }

    [ObservableProperty]
    public partial CurrencyInfo Currency { get; private set; } = DisplaySettings.Current.Currency;

    [ObservableProperty]
    public partial PillLook? Pill { get; private set; }

    [ObservableProperty]
    public partial string? IssuedText { get; private set; }

    [ObservableProperty]
    public partial string? DueText { get; private set; }

    [ObservableProperty]
    public partial string? TermsText { get; private set; }

    [ObservableProperty]
    public partial string? SentText { get; private set; }

    [ObservableProperty]
    public partial string? SendToText { get; private set; }

    [ObservableProperty]
    public partial string? BilledInText { get; private set; }

    [ObservableProperty]
    public partial decimal? PaidSoFar { get; private set; }

    [ObservableProperty]
    public partial decimal? Balance { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<InvoiceLineItem> Lines { get; private set; } = [];

    [ObservableProperty]
    public partial string? LinesNote { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<InvoiceTotalItem> Totals { get; private set; } = [];

    [ObservableProperty]
    public partial string? TotalsNote { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<InvoicePaymentItem> Payments { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<InvoiceHistoryItem> History { get; private set; } = [];

    [ObservableProperty]
    public partial string? Notes { get; private set; }

    [ObservableProperty]
    public partial string? AttentionText { get; private set; }

    [ObservableProperty]
    public partial string? AttentionActionText { get; private set; }

    [ObservableProperty]
    public partial PillKind AttentionKind { get; private set; } = PillKind.Warning;

    [ObservableProperty]
    public partial string? ClosingNote { get; private set; }

    [ObservableProperty]
    public partial string? EmptyTitle { get; private set; }

    [ObservableProperty]
    public partial string? EmptyMessage { get; private set; }

    [ObservableProperty]
    public partial bool CanRecordPayment { get; private set; }

    [ObservableProperty]
    public partial bool CanRemind { get; private set; }

    [ObservableProperty]
    public partial string? RemindNote { get; private set; }

    [ObservableProperty]
    public partial string? CustomerPhone { get; private set; }

    [ObservableProperty]
    public partial string? CustomerEmail { get; private set; }

    [ObservableProperty]
    public partial bool CanEditPending { get; private set; }

    [ObservableProperty]
    public partial bool CanRetryPending { get; private set; }

    [ObservableProperty]
    public partial bool CanRemovePending { get; private set; }

    public bool IsBooks => Mode == InvoiceDetailMode.Books;

    public bool IsPhone => Mode == InvoiceDetailMode.Phone;

    public bool HasContent => Mode is InvoiceDetailMode.Books or InvoiceDetailMode.Phone;

    public bool ShowEmpty => !HasContent;

    public bool HasPayments => Payments.Count > 0;

    public bool HasHistory => History.Count > 0;

    public bool HasAttention => AttentionText is not null;

    public bool CanCall => !string.IsNullOrWhiteSpace(CustomerPhone);

    public bool CanEmail => !string.IsNullOrWhiteSpace(CustomerEmail);

    /// <summary>The big action row: record a payment, then the reminder or the reason it is not offered.</summary>
    public bool ShowOpenActions => IsBooks && (CanRecordPayment || CanRemind || RemindNote is not null);

    /// <summary>Paid and draft invoices keep only the ways to reach the customer.</summary>
    public bool ShowContactActions => IsBooks && !ShowOpenActions && (CanCall || CanEmail);

    public bool ShowContactIcons => ShowOpenActions && (CanCall || CanEmail);

    public bool ShowPendingActions => IsPhone && (CanEditPending || CanRetryPending || CanRemovePending);

    public bool ShowFooter => ShowOpenActions || ShowContactActions || ShowPendingActions;

    /// <summary>The book invoice the page shows, for tests.</summary>
    public SnapInvoice? Invoice => _invoice;

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void RecordPayment()
    {
        if (_invoice is { } invoice)
            _ui.Open(InvoiceRoutes.Payment(invoice.Id));
    }

    [RelayCommand]
    private void Remind()
    {
        if (_invoice is { } invoice)
            _ui.Open(InvoiceRoutes.Reminder(invoice.Id));
    }

    [RelayCommand]
    private Task CallAsync() => CustomerPhone is { } phone ? _ui.DialAsync(phone) : Task.CompletedTask;

    [RelayCommand]
    private Task EmailAsync()
    {
        if (CustomerEmail is not { } email)
            return Task.CompletedTask;
        var subject = _invoice is { Number.Length: > 0 } invoice ? "Invoice {0}".TranslateFormat(invoice.Number) : null;
        return _ui.EmailAsync(email, subject);
    }

    [RelayCommand]
    private void OpenCustomer()
    {
        var id = _invoice?.CustomerId ?? _phoneItem?.Op?.DataAs<InvoiceCreateData>().CustomerId;
        if (!string.IsNullOrEmpty(id))
            _ui.Open(Routes.Customer(id));
    }

    [RelayCommand]
    private void EditPending()
    {
        if (_phoneItem is { CanEdit: true } item)
            _ui.Open(InvoiceRoutes.Edit(item.Id));
    }

    [RelayCommand]
    private async Task RetryPendingAsync()
    {
        if (Books is { } books && _phoneItem is { } item)
            await books.RetryAsync(item.Id);
    }

    [RelayCommand]
    private async Task RemovePendingAsync()
    {
        if (Books is not { } books || _phoneItem is not { } item)
            return;
        if (!await _ui.ConfirmAsync("Remove this invoice?".Translate(), ArgoBooks.Mobile.UI.Features.More.ActivityViewModel.DiscardWords, "Remove".Translate(), destructive: true))
            return;
        if (await books.DiscardAsync(item.Id))
        {
            _ui.Toast("Invoice removed.".Translate());
            _ui.CloseModal();
        }
    }

    [RelayCommand]
    private void AttentionAction()
    {
        if (_attentionItem is not { } item)
            return;
        if (item.Kind == PhoneOpKinds.PaymentRecord && _invoice is { } invoice)
            _ui.Open(InvoiceRoutes.Payment(invoice.Id, item.Id));
        else if (item.Kind is PhoneOpKinds.InvoiceCreate or PhoneOpKinds.InvoiceRemind && _invoice is not null)
            Remind();
        else if (item.Kind == PhoneOpKinds.InvoiceCreate && item.CanEdit)
            _ui.Open(InvoiceRoutes.Edit(item.Id));
    }

    private void Rebuild()
    {
        var books = Snapshot;
        _invoice = null;
        _phoneItem = null;
        _attentionItem = null;
        ResetActions();
        if (books is null)
        {
            ShowNothing(InvoiceDetailMode.Loading, "Your books are on their way".Translate(), "This invoice shows up once your computer sends your books.".Translate());
            return;
        }

        var invoice = books.Lists.Invoices.FirstOrDefault(i => i.Id == Id);
        var created = Pending.FirstOrDefault(p => p.Id == Id && p.Kind == PhoneOpKinds.InvoiceCreate);
        if (invoice is null && created is not null && InvoiceLook.HasArrived(created, books))
            invoice = books.Lists.Invoices.First(i => i.PhoneUid == created.Id || i.Id == created.Result?.RecordId);
        created ??= invoice is null ? null : Pending.FirstOrDefault(p => p.Kind == PhoneOpKinds.InvoiceCreate
            && (p.Id == invoice.PhoneUid || (p.Result?.RecordId is { Length: > 0 } recordId && recordId == invoice.Id)));

        if (invoice is not null)
            ShowBooks(books, invoice, created);
        else if (created is not null)
            ShowPhone(books, created);
        else
            ShowNothing(InvoiceDetailMode.Missing, "This invoice isn't on this phone".Translate(), "It may have been removed on your computer. Pull down on the list to get the newest copy.".Translate());
        RaiseShapeChanged();
    }

    private void ShowNothing(InvoiceDetailMode mode, string title, string message)
    {
        Mode = mode;
        Title = "Invoice".Translate();
        EmptyTitle = title;
        EmptyMessage = message;
        Lines = [];
        Totals = [];
        Payments = [];
        History = [];
        AttentionText = null;
        RaiseShapeChanged();
    }

    private void ShowBooks(PhoneSnapshot books, SnapInvoice invoice, PendingItem? created)
    {
        _invoice = invoice;
        var today = DateText.Today;
        var currency = InvoiceLook.CurrencyOf(invoice, books);
        var original = InvoiceLook.OriginalCurrencyOf(invoice, books);
        var customer = books.Lists.Customers.FirstOrDefault(c => c.Id == invoice.CustomerId);
        Mode = InvoiceDetailMode.Books;
        Title = string.IsNullOrWhiteSpace(invoice.Number) ? "Invoice".Translate() : invoice.Number;
        CustomerName = string.IsNullOrWhiteSpace(invoice.CustomerName) ? "Customer".Translate() : invoice.CustomerName;
        HeaderLine = InvoiceLook.DueText(invoice, today);
        AmountCaption = "Total".Translate();
        HeaderAmount = invoice.Total;
        Currency = currency;
        Pill = InvoiceLook.Pill(invoice, today);

        IssuedText = DateText.Day(invoice.IssueDate, today);
        DueText = DateText.Day(invoice.DueDate, today);
        TermsText = InvoiceLook.Terms(invoice.IssueDate, invoice.DueDate);
        SentText = InvoiceLook.SentAt(invoice) is { } sent ? DateText.Day(DateOnly.FromDateTime(Clamp(sent, books).ToLocalTime()), today) : null;
        SendToText = null;
        BilledInText = !invoice.Pending && IsForeign(invoice) && invoice.OriginalTotal != 0
            ? Money.Display(invoice.OriginalTotal, currency: original)
            : null;
        PaidSoFar = invoice.AmountPaid != 0 ? invoice.AmountPaid : null;
        Balance = invoice.IsDraft ? null : invoice.Balance;

        Lines = invoice.Lines.Select(l => new InvoiceLineItem(LineTitle(l), InvoiceLook.QuantityText(l.Quantity, l.Unit, l.UnitPrice, currency), l.Amount, currency)).ToList();
        LinesNote = invoice.Lines.Count == 0 ? "The items on this invoice show on your computer.".Translate() : null;
        Totals = TotalsOf(invoice, currency);
        TotalsNote = invoice.Pending ? "In {0}. Your computer converts it once the exchange rate is in.".TranslateFormat(invoice.Currency) : null;
        Notes = string.IsNullOrWhiteSpace(invoice.Notes) ? null : invoice.Notes.Trim();

        var phonePayments = Pending.Where(p => InvoiceLook.IsUnbookedPaymentFor(p, invoice)).ToList();
        Payments = PaymentsOf(invoice, currency, original, phonePayments, today);
        History = HistoryOf(books, invoice, today);
        ClosingNote = invoice.IsDraft ? "This is a draft. Once it's sent from your computer, you can record payments on it here.".Translate() : "Edit this on your computer.".Translate();

        var inFlight = phonePayments.Where(InvoiceLook.IsInFlight).Sum(p => InvoiceLook.PaymentAmount(p) ?? 0m);
        var left = (IsForeign(invoice) ? invoice.OriginalBalance : invoice.Balance) - inFlight;
        var supports = Books?.Supports(PhoneOpKinds.PaymentRecord) == true;
        CanRecordPayment = invoice.IsOpen && left > 0 && supports;
        var canSend = books.Capabilities.InvoiceSend && Books?.Supports(PhoneOpKinds.InvoiceRemind) == true;
        CanRemind = invoice.IsOpen && canSend;
        RemindNote = invoice.IsOpen && !canSend ? "Set up online payments on your computer to send invoices from your phone.".Translate() : null;
        CustomerPhone = Clean(customer?.Phone);
        CustomerEmail = Clean(customer?.Email);

        var needsLook = phonePayments.FirstOrDefault(p => p.State is PendingState.Rejected or PendingState.Held);
        if (needsLook is not null)
        {
            _attentionItem = needsLook;
            AttentionKind = PillKind.Warning;
            AttentionText = needsLook.Error ?? needsLook.Result?.Message ?? "A payment from this phone needs a look before your computer can add it.".Translate();
            AttentionActionText = needsLook.CanEdit ? "Fix payment".Translate() : null;
        }
        else if (Pending.FirstOrDefault(p => p.Kind == PhoneOpKinds.InvoiceRemind && p.State == PendingState.Rejected
                     && InvoiceLook.TargetInvoiceId(p) == invoice.Id) is { } failedReminder && invoice.IsOpen)
        {
            _attentionItem = failedReminder;
            AttentionKind = PillKind.Info;
            AttentionText = failedReminder.Error ?? failedReminder.Result?.Message ?? "Your computer couldn't email this reminder. Send it again from your phone.".Translate();
            AttentionActionText = CanRemind ? "Send again".Translate() : null;
        }
        else if (created?.Result?.Code is PhoneOpCodes.SendFailed or PhoneOpCodes.PortalNotSetUp && invoice.IsOpen && SentText is null)
        {
            _attentionItem = created;
            AttentionKind = PillKind.Info;
            AttentionText = created.Result.Message ?? "Your computer added the invoice but couldn't email it. Send it again from your phone.".Translate();
            AttentionActionText = CanRemind ? "Send again".Translate() : null;
        }
        else
        {
            AttentionText = null;
            AttentionActionText = null;
        }
    }

    private void ShowPhone(PhoneSnapshot books, PendingItem item)
    {
        _phoneItem = item;
        var data = item.Op?.DataAs<InvoiceCreateData>() ?? new InvoiceCreateData();
        var currency = DisplaySettings.Current.Currency;
        var today = DateText.Today;
        var customer = data.CustomerId is null ? null : books.Lists.Customers.FirstOrDefault(c => c.Id == data.CustomerId);
        Mode = InvoiceDetailMode.Phone;
        Title = item.State == PendingState.Booked && item.Result?.RecordLabel is { Length: > 0 } number ? number : "New invoice".Translate();
        CustomerName = customer?.Name ?? data.NewCustomer?.Name ?? item.Title ?? "Customer".Translate();
        HeaderLine = item.State switch
        {
            PendingState.Booked => "Added to your books".Translate(),
            PendingState.Draft => "Made on this phone, not sent to your computer yet".Translate(),
            _ => "Made on this phone".Translate()
        };
        var estimate = data.PhoneEstimate;
        AmountCaption = "About".Translate();
        HeaderAmount = estimate?.Total ?? item.Amount;
        Currency = currency;
        Pill = PillLook.For(item);

        IssuedText = DateText.Day(data.IssueDate, today);
        DueText = DateText.Day(data.DueDate, today);
        TermsText = InvoiceLook.Terms(data.IssueDate, data.DueDate);
        SentText = null;
        SendToText = data.Send ? Clean(data.SendTo) ?? Clean(customer?.Email) ?? Clean(data.NewCustomer?.Email) : null;
        BilledInText = null;
        PaidSoFar = null;
        Balance = null;

        var productNames = books.Lists.Products.ToDictionary(p => p.Id, p => p.Name, StringComparer.Ordinal);
        Lines = data.Lines.Select(l => new InvoiceLineItem(
            !string.IsNullOrWhiteSpace(l.Description) ? l.Description.Trim()
                : l.ProductId is not null && productNames.TryGetValue(l.ProductId, out var name) ? name : "Item".Translate(),
            InvoiceLook.QuantityText(l.Quantity, null, l.UnitPrice, currency),
            Math.Round(l.Quantity * l.UnitPrice, currency.DecimalPlaces, MidpointRounding.AwayFromZero),
            currency)).ToList();
        LinesNote = null;
        var totals = new List<InvoiceTotalItem>();
        if (estimate is not null)
        {
            totals.Add(new InvoiceTotalItem("Subtotal".Translate(), estimate.Subtotal, currency));
            totals.Add(new InvoiceTotalItem("Tax, estimated".Translate(), estimate.Tax, currency));
            totals.Add(new InvoiceTotalItem("About".Translate(), estimate.Total, currency, IsTotal: true));
        }
        Totals = totals;
        TotalsNote = "Your computer works out the final tax.".Translate();
        Notes = Clean(data.Notes);
        Payments = [];
        History = [new InvoiceHistoryItem(item.State == PendingState.Booked ? "Added to your books".Translate() : "Made on this phone".Translate(), null,
            WhenText(item.CreatedAt, books, today))];
        ClosingNote = !item.CanEdit ? null
            : data.Send ? "Your computer adds it the next time it syncs.".Translate()
            : "Your computer adds it as a draft the next time it syncs. Once it's sent from there, you can record payments on it.".Translate();
        CustomerPhone = Clean(customer?.Phone) ?? Clean(data.NewCustomer?.Phone);
        CustomerEmail = Clean(customer?.Email) ?? Clean(data.NewCustomer?.Email);

        CanEditPending = item.State is PendingState.Draft or PendingState.Ready or PendingState.Rejected;
        CanRetryPending = item.State == PendingState.Held;
        CanRemovePending = item.CanDiscard && item.State != PendingState.Booked;
        if (item.State is PendingState.Rejected or PendingState.Held)
        {
            _attentionItem = item;
            AttentionKind = PillKind.Warning;
            AttentionText = item.Error ?? item.Result?.Message ?? "Your computer couldn't add this invoice as it is.".Translate();
            AttentionActionText = null;
        }
        else
        {
            AttentionText = null;
            AttentionActionText = null;
        }
    }

    private void ResetActions()
    {
        CanRecordPayment = false;
        CanRemind = false;
        RemindNote = null;
        CanEditPending = false;
        CanRetryPending = false;
        CanRemovePending = false;
        CustomerPhone = null;
        CustomerEmail = null;
    }

    private void RaiseShapeChanged()
    {
        OnPropertyChanged(nameof(IsBooks));
        OnPropertyChanged(nameof(IsPhone));
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(HasPayments));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HasAttention));
        OnPropertyChanged(nameof(CanCall));
        OnPropertyChanged(nameof(CanEmail));
        OnPropertyChanged(nameof(ShowOpenActions));
        OnPropertyChanged(nameof(ShowContactActions));
        OnPropertyChanged(nameof(ShowContactIcons));
        OnPropertyChanged(nameof(ShowPendingActions));
        OnPropertyChanged(nameof(ShowFooter));
    }

    private static List<InvoiceTotalItem> TotalsOf(SnapInvoice invoice, CurrencyInfo currency)
    {
        var rows = new List<InvoiceTotalItem> { new("Subtotal".Translate(), invoice.Subtotal, currency) };
        if (invoice.Discount != 0)
            rows.Add(new InvoiceTotalItem("Discount".Translate(), Math.Abs(invoice.Discount), currency, IsMinus: true));
        if (invoice.Fee != 0)
            rows.Add(new InvoiceTotalItem(string.IsNullOrWhiteSpace(invoice.FeeLabel) ? "Fee".Translate() : InvoiceLook.SentenceCase(invoice.FeeLabel), invoice.Fee, currency));
        if (invoice.Shipping != 0)
            rows.Add(new InvoiceTotalItem("Shipping".Translate(), invoice.Shipping, currency));
        if (invoice.TaxParts.Count > 0)
            rows.AddRange(invoice.TaxParts.Select(t => new InvoiceTotalItem(InvoiceLook.TaxLabel(t), t.Amount, currency)));
        else if (invoice.Tax != 0)
            rows.Add(new InvoiceTotalItem("Tax".Translate(), invoice.Tax, currency));
        if (invoice.Deposit != 0)
            rows.Add(new InvoiceTotalItem("Security deposit".Translate(), invoice.Deposit, currency));
        rows.Add(new InvoiceTotalItem("Total".Translate(), invoice.Total, currency, IsTotal: true));
        return rows;
    }

    private List<InvoicePaymentItem> PaymentsOf(SnapInvoice invoice, CurrencyInfo currency, CurrencyInfo original,
        List<PendingItem> phonePayments, DateOnly today)
    {
        var rows = invoice.Payments
            .OrderByDescending(p => p.Date)
            .Select(p => new InvoicePaymentItem(InvoiceLook.PaymentTitle(p), InvoiceLook.PaymentSubtitle(p, today), p.Amount, currency,
                p.Amount >= 0 ? MoneyDirection.In : MoneyDirection.None))
            .ToList();
        foreach (var item in phonePayments.OrderByDescending(p => p.CreatedAt))
        {
            var data = item.Op?.DataAs<PaymentRecordData>();
            var title = data is null ? "Payment".Translate() : MethodLabel(data.PaymentMethod);
            var parts = new List<string>();
            if (data is not null)
                parts.Add(DateText.Short(data.Date, today));
            if (!string.IsNullOrWhiteSpace(data?.Reference))
                parts.Add(data.Reference.Trim());
            parts.Add("From this phone".Translate());
            var command = item.CanEdit ? new RelayCommand(() => _ui.Open(InvoiceRoutes.Payment(invoice.Id, item.Id))) : null;
            rows.Insert(0, new InvoicePaymentItem(title, string.Join(" \u00B7 ", parts), InvoiceLook.PaymentAmount(item) ?? 0m, original,
                MoneyDirection.None, PillLook.ForRow(item), item.State is PendingState.Rejected or PendingState.Held ? item.Error ?? item.Result?.Message : null, command));
        }
        if (rows.Count > 0)
            rows[^1].IsLast = true;
        return rows;
    }

    private string MethodLabel(string? method)
    {
        var choice = Snapshot?.Capabilities.PaymentMethods.FirstOrDefault(c => string.Equals(c.Value, method, StringComparison.OrdinalIgnoreCase));
        var english = choice?.Label ?? method;
        var shown = Capture.Logic.PaymentMethods.MethodLabel(method, english);
        var label = shown == english ? InvoiceLook.SentenceCase(english) : shown;
        return string.IsNullOrEmpty(label) ? "Payment".Translate() : label;
    }

    private List<InvoiceHistoryItem> HistoryOf(PhoneSnapshot books, SnapInvoice invoice, DateOnly today)
    {
        var entries = invoice.History
            .Select(h => (At: Clamp(h.At, books), Item: new InvoiceHistoryItem(InvoiceLook.HistoryTitle(h.Action), InvoiceLook.HistoryDetail(h), string.Empty)))
            .ToList();
        foreach (var reminder in Pending.Where(p => p.Kind == PhoneOpKinds.InvoiceRemind && InvoiceLook.TargetInvoiceId(p) == invoice.Id))
        {
            // A booked reminder already shows as the computer's own "Sent again" entry once it is in the books.
            if (reminder.State == PendingState.Booked && invoice.History.Any(h => h.At >= reminder.CreatedAt.AddMinutes(-5) && InvoiceLook.Key(h.Action) == "resent"))
                continue;
            var to = Clean(reminder.Op?.DataAs<InvoiceRemindData>().SendTo);
            entries.Add((reminder.CreatedAt, new InvoiceHistoryItem("Reminder from this phone".Translate(), to is null ? null : "To {0}".TranslateFormat(to), string.Empty,
                reminder.State == PendingState.Booked ? null : PillLook.ForRow(reminder))));
        }
        var items = entries
            .OrderByDescending(e => e.At)
            .Select(e => e.Item with { When = WhenText(e.At, books, today) })
            .ToList();
        if (items.Count > 0)
            items[^1].IsLast = true;
        return items;
    }

    private static DateTime Clamp(DateTime at, PhoneSnapshot books)
    {
        var utc = at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);
        return books.GeneratedAt != default && utc > books.GeneratedAt ? books.GeneratedAt : utc;
    }

    private static string WhenText(DateTime at, PhoneSnapshot books, DateOnly today)
    {
        var local = new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)).ToLocalTime();
        return DateText.Day(DateOnly.FromDateTime(local.DateTime), today) + ", " + DateText.Time(local);
    }

    private static bool IsForeign(SnapInvoice invoice) =>
        !string.IsNullOrEmpty(invoice.Currency)
        && !string.Equals(invoice.Currency, DisplaySettings.Current.Currency.Code, StringComparison.OrdinalIgnoreCase);

    private static string LineTitle(SnapLine line)
    {
        if (!string.IsNullOrWhiteSpace(line.Description))
            return line.Description.Trim();
        return string.IsNullOrWhiteSpace(line.ProductName) ? "Item".Translate() : line.ProductName.Trim();
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
