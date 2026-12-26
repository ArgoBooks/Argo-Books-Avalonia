using System.Collections.ObjectModel;
using System.Windows.Input;
using ArgoBooks.Mobile.UI.Features.Capture;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>One line on the new invoice as the form lists it.</summary>
public sealed class NewInvoiceLine
{
    public required LineEdit Edit { get; init; }

    public required CurrencyInfo Currency { get; init; }

    public required ICommand Command { get; init; }

    public string Title => Edit.Description.Length > 0 ? Edit.Description : "Item".Translate();

    public string Detail => InvoiceLook.QuantityText(Edit.Quantity, null, Edit.UnitPrice, Currency);

    public decimal Amount => Math.Round(Edit.Quantity * Edit.UnitPrice, Currency.DecimalPlaces, MidpointRounding.AwayFromZero);

    public bool IsLast { get; set; }
}

/// <summary>The New invoice form: customer, items, dates, notes and whether the computer emails it; it saves an invoice.create op.</summary>
public sealed partial class NewInvoiceViewModel : BooksViewModel, IBackAware
{
    public static readonly int[] TermChoices = [0, 15, 30, 60];

    private readonly IInvoiceUi _ui;
    private readonly string? _customerId;
    private readonly string? _editId;
    private readonly string? _customerName;
    private bool _filled;
    private bool _termsTouched;
    private bool _sendTouched;
    private bool _dirty;
    private bool _leaving;
    private string? _shownTo;

    /// <param name="customerName">Someone to bill named before the form opened, such as a search on the Customers list; the customer of that name when there is one, else a new customer.</param>
    public NewInvoiceViewModel(string? customerId = null, string? editId = null, IBooksHub? hub = null, IInvoiceUi? ui = null, string? customerName = null) : base(hub)
    {
        _customerId = customerId;
        _editId = editId;
        _customerName = string.IsNullOrWhiteSpace(customerName) ? null : customerName.Trim();
        _ui = ui ?? AppInvoiceUi.Instance;
        IssueDate = DateText.Today;
        DueDate = IssueDate.AddDays(30);
        Lines.CollectionChanged += (_, _) => OnLinesChanged();
        OnBooksChanged();
        _dirty = false;
    }

    public string Title => _editId is null ? "New invoice".Translate() : "Edit invoice".Translate();

    public ObservableCollection<NewInvoiceLine> Lines { get; } = [];

    [ObservableProperty]
    public partial CustomerChoice? Customer { get; private set; }

    [ObservableProperty]
    public partial DateOnly IssueDate { get; private set; }

    [ObservableProperty]
    public partial DateOnly DueDate { get; private set; }

    [ObservableProperty]
    public partial string Notes { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool SendByEmail { get; set; }

    [ObservableProperty]
    public partial string SendTo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanSend { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText), nameof(DraftNote))]
    public partial string? CustomerMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText), nameof(DraftNote))]
    public partial string? LinesMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText), nameof(DraftNote))]
    public partial string? DueMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText), nameof(DraftNote))]
    public partial string? EmailMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText), nameof(DraftNote))]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    public partial decimal Subtotal { get; private set; }

    [ObservableProperty]
    public partial decimal EstimatedTax { get; private set; }

    [ObservableProperty]
    public partial decimal EstimatedTotal { get; private set; }

    public CurrencyInfo Currency => DisplaySettings.Current.Currency;

    public bool HasCustomer => Customer is not null;

    public string CustomerTitle => Customer?.Name ?? string.Empty;

    public string CustomerDetail
    {
        get
        {
            if (Customer is not { } customer)
                return string.Empty;
            var contact = customer.Email ?? customer.Phone;
            if (customer.IsNew)
                return contact is null ? "New customer".Translate() : "New customer \u00B7 {0}".TranslateFormat(contact);
            return contact ?? customer.Existing?.CompanyName ?? string.Empty;
        }
    }

    public bool HasLines => Lines.Count > 0;

    public string IssueText => DateText.Field(IssueDate);

    public string DueText => DateText.Field(DueDate);

    public int TermsDays => DueDate.DayNumber - IssueDate.DayNumber;

    public bool IsOnReceipt { get => TermsDays == 0; set => SetTerms(0, value); }

    public bool Is15Days { get => TermsDays == 15; set => SetTerms(15, value); }

    public bool Is30Days { get => TermsDays == 30; set => SetTerms(30, value); }

    public bool Is60Days { get => TermsDays == 60; set => SetTerms(60, value); }

    public string? SendNote => CanSend ? null : "Set up online payments on your computer to send invoices from your phone.".Translate();

    public bool ShowAddress => CanSend && SendByEmail;

    public bool WillSend => CanSend && SendByEmail;

    public string SaveText => WillSend ? "Save and send".Translate() : "Save as draft".Translate();

    public static string CustomerLabel => "Customer".Translate() + Strings.RequiredMark;

    public static string ItemsLabel => "Items".Translate() + Strings.RequiredMark;

    /// <summary>Why the last press of Save didn't save, beside the button, from the same checks as the messages under each part.</summary>
    public string? SaveBlockedText => CustomerMessage ?? LinesMessage ?? DueMessage ?? EmailMessage ?? Message;

    /// <summary>What saving without sending means, since the computer takes payments only on an invoice that has gone out.</summary>
    public string? DraftNote => WillSend || SaveBlockedText is not null ? null : "It's saved as a draft. Once it's sent from your computer, you can record payments on it.".Translate();

    public string EstimateText => HasLines ? "About {0}".TranslateFormat(Money.Display(EstimatedTotal, currency: Currency)) : "No items yet".Translate();

    public string EstimateNote => HasLines ? "Your computer works out the final tax.".Translate() : "Add items to see the total.".Translate();

    public bool CanCreate => Books?.Supports(PhoneOpKinds.InvoiceCreate) == true;

    public bool IsDirty => _dirty;

    protected override void OnBooksChanged()
    {
        var books = Snapshot;
        CanSend = books?.Capabilities.InvoiceSend == true;
        if (books is null || _filled)
        {
            RaiseSendChanged();
            return;
        }
        _filled = true;
        if (_editId is not null && Pending.FirstOrDefault(p => p.Id == _editId)?.Op?.DataAs<InvoiceCreateData>() is { } saved)
            Fill(books, saved);
        else if (_customerId is not null && books.Lists.Customers.FirstOrDefault(c => c.Id == _customerId) is { } customer)
            UseCustomer(new CustomerChoice(customer, null));
        else if (_customerName is not null)
            UseCustomer(books.Lists.Customers.FirstOrDefault(c => string.Equals(c.Name.Trim(), _customerName, StringComparison.OrdinalIgnoreCase)) is { } named
                ? new CustomerChoice(named, null)
                : new CustomerChoice(null, new PhoneNewCustomer { Name = _customerName }));
        if (!_sendTouched)
            SendByEmail = CanSend;
        RaiseSendChanged();
        _dirty = false;
    }

    partial void OnCustomerChanged(CustomerChoice? value)
    {
        OnPropertyChanged(nameof(HasCustomer));
        OnPropertyChanged(nameof(CustomerTitle));
        OnPropertyChanged(nameof(CustomerDetail));
        CustomerMessage = null;
        _dirty = true;
        Estimate();
    }

    partial void OnIssueDateChanged(DateOnly value) => RaiseDatesChanged();

    partial void OnDueDateChanged(DateOnly value) => RaiseDatesChanged();

    partial void OnNotesChanged(string value) => _dirty = true;

    partial void OnSendByEmailChanged(bool value)
    {
        _sendTouched = true;
        _dirty = true;
        EmailMessage = null;
        RaiseSendChanged();
    }

    partial void OnSendToChanged(string value)
    {
        EmailMessage = null;
        _dirty = true;
    }

    partial void OnCanSendChanged(bool value) => RaiseSendChanged();

    [RelayCommand]
    private async Task PickCustomerAsync()
    {
        if (Snapshot is not { } books)
            return;
        if (await _ui.PickCustomerAsync(books) is { } picked)
            UseCustomer(picked);
    }

    [RelayCommand]
    private async Task AddLineAsync()
    {
        if (Snapshot is not { } books)
            return;
        if (await _ui.PickProductAsync(books) is not { } product)
            return;
        var line = new LineEdit(product.Product?.Id, product.Product?.Name ?? string.Empty, 1, product.Price, product.PriceHint);
        if (await _ui.EditLineAsync(line, isNew: true, Currency) is { Line: { } added })
            Lines.Add(Wrap(added));
    }

    private async Task EditLineAsync(NewInvoiceLine line)
    {
        var result = await _ui.EditLineAsync(line.Edit, isNew: false, Currency);
        var index = Lines.IndexOf(line);
        if (result is null || index < 0)
            return;
        if (result.Removed)
            Lines.RemoveAt(index);
        else if (result.Line is { } changed)
            Lines[index] = Wrap(changed);
    }

    [RelayCommand]
    private async Task PickIssueDateAsync()
    {
        if (await _ui.PickDateAsync("Issue date".Translate(), IssueDate) is not { } picked)
            return;
        var terms = TermsDays;
        IssueDate = picked;
        DueDate = picked.AddDays(Math.Max(0, terms));
    }

    [RelayCommand]
    private async Task PickDueDateAsync()
    {
        if (await _ui.PickDateAsync("Due date".Translate(), DueDate) is { } picked)
        {
            _termsTouched = true;
            DueDate = picked;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (Books is not { } books || IsSaving)
            return;
        if (!Validate())
            return;

        IsSaving = true;
        Message = null;
        try
        {
            var data = BuildData();
            var editId = _editId;
            var outcome = await SaveOutcome.RunAsync(async () =>
            {
                var op = await Task.Run(() => books.CreateOp(PhoneOpKinds.InvoiceCreate, data));
                if (editId is not null)
                    op.OpId = editId;
                return await books.SaveAsync(op, []);
            });
            if (outcome.Saved)
            {
                _leaving = true;
                _ui.CloseModal();
                _ui.Toast(data.Send ? "Invoice saved. Your computer adds it and emails it next.".Translate() : "Draft saved. You can record payments once it's sent from your computer.".Translate());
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

    /// <summary>Close asks first when there is something to lose.</summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        if (_dirty && !_leaving
            && !await _ui.ConfirmAsync("Discard this invoice?".Translate(), "What you've added so far won't be kept.".Translate(), "Discard".Translate(), destructive: true))
            return;
        _leaving = true;
        _ui.CloseModal();
    }

    public bool OnBackRequested()
    {
        if (!_dirty || _leaving)
            return false;
        _ = CloseAsync();
        return true;
    }

    /// <summary>Checks the form, sets the message under each part that needs something, and says whether it can be saved.</summary>
    public bool Validate()
    {
        CustomerMessage = Customer is null ? "Choose a customer for this invoice.".Translate() : null;
        LinesMessage = Lines.Count == 0 ? "Add at least one item.".Translate()
            : Lines.All(l => l.Amount <= 0) ? "Add a price to at least one item.".Translate()
            : null;
        DueMessage = DueDate < IssueDate ? "Pick a due date on or after the issue date.".Translate() : null;
        EmailMessage = !WillSend ? null
            : string.IsNullOrWhiteSpace(SendTo) ? "Add an email address to send it to.".Translate()
            : !InvoiceLook.LooksLikeEmail(SendTo) ? "Check the email address. It needs an @ and a domain, like name@example.com.".Translate()
            : null;
        Message = !CanCreate && Books is not null ? "Your computer needs a newer version of Argo Books to add invoices from your phone.".Translate() : null;
        return CustomerMessage is null && LinesMessage is null && DueMessage is null && EmailMessage is null && Message is null;
    }

    /// <summary>What the computer gets: the lines as typed and the phone's rough estimate, never a final figure.</summary>
    public InvoiceCreateData BuildData()
    {
        var send = WillSend;
        return new InvoiceCreateData
        {
            CustomerId = Customer?.Id,
            NewCustomer = Customer?.New,
            IssueDate = IssueDate,
            DueDate = DueDate,
            Lines = Lines.Select(l => new PhoneLine
            {
                ProductId = l.Edit.ProductId,
                Description = l.Edit.Description.Trim(),
                Quantity = l.Edit.Quantity,
                UnitPrice = l.Edit.UnitPrice
            }).ToList(),
            Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(),
            Send = send,
            SendTo = send ? SendTo.Trim() : null,
            ShownTo = send ? _shownTo : null,
            Message = null,
            PhoneEstimate = new PhoneEstimate { Subtotal = Subtotal, Tax = EstimatedTax, Total = EstimatedTotal }
        };
    }

    private void SetTerms(int days, bool on)
    {
        if (on)
        {
            _termsTouched = true;
            DueDate = IssueDate.AddDays(days);
        }
        else
        {
            // A tap on the chip that is already on would turn it off, so the chips are told to show the terms again.
            UiThread.Post(RaiseDatesChanged);
        }
    }

    private void UseCustomer(CustomerChoice customer)
    {
        var previousEmail = Customer?.Email;
        Customer = customer;
        _shownTo = customer.Email?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(SendTo) || string.Equals(SendTo.Trim(), previousEmail, StringComparison.OrdinalIgnoreCase))
            SendTo = customer.Email ?? string.Empty;
        if (!_termsTouched && customer.Id is { } id && Snapshot is { } books
            && books.Lists.Invoices.Where(i => i.CustomerId == id && !i.Pending).OrderByDescending(i => i.IssueDate).FirstOrDefault() is { } last)
        {
            var days = last.DueDate.DayNumber - last.IssueDate.DayNumber;
            if (days is >= 0 and <= 120)
                DueDate = IssueDate.AddDays(days);
        }
    }

    private void Fill(PhoneSnapshot books, InvoiceCreateData saved)
    {
        if (saved.CustomerId is not null && books.Lists.Customers.FirstOrDefault(c => c.Id == saved.CustomerId) is { } customer)
            Customer = new CustomerChoice(customer, null);
        else if (saved.NewCustomer is { } added)
            Customer = new CustomerChoice(null, added);
        foreach (var line in saved.Lines)
            Lines.Add(Wrap(new LineEdit(line.ProductId, line.Description, line.Quantity, line.UnitPrice)));
        IssueDate = saved.IssueDate == default ? DateText.Today : saved.IssueDate;
        DueDate = saved.DueDate < IssueDate ? IssueDate : saved.DueDate;
        _termsTouched = true;
        Notes = saved.Notes ?? string.Empty;
        SendByEmail = saved.Send;
        SendTo = saved.SendTo ?? Customer?.Email ?? string.Empty;
        // An edit compares against the address shown when the invoice was first made, so a newer copy of the books doesn't turn it into a typed one.
        _shownTo = saved.ShownTo ?? (saved.SendTo is null ? Customer?.Email?.Trim() ?? string.Empty : null);
        _sendTouched = true;
    }

    private NewInvoiceLine Wrap(LineEdit edit)
    {
        NewInvoiceLine? line = null;
        line = new NewInvoiceLine { Edit = edit, Currency = Currency, Command = new AsyncRelayCommand(() => EditLineAsync(line!)) };
        return line;
    }

    private void OnLinesChanged()
    {
        for (var i = 0; i < Lines.Count; i++)
            Lines[i].IsLast = i == Lines.Count - 1;
        _dirty = true;
        if (Lines.Count > 0)
            LinesMessage = null;
        OnPropertyChanged(nameof(HasLines));
        Estimate();
    }

    private void Estimate()
    {
        var places = Currency.DecimalPlaces;
        Subtotal = Lines.Sum(l => l.Amount);
        var rate = Snapshot is { } books ? InvoiceLook.EstimatedTaxRate(books, Customer?.Id) : 0m;
        EstimatedTax = Math.Round(Subtotal * rate, places, MidpointRounding.AwayFromZero);
        EstimatedTotal = Subtotal + EstimatedTax;
        OnPropertyChanged(nameof(EstimateText));
        OnPropertyChanged(nameof(EstimateNote));
    }

    private void RaiseDatesChanged()
    {
        _dirty = true;
        DueMessage = null;
        OnPropertyChanged(nameof(IssueText));
        OnPropertyChanged(nameof(DueText));
        OnPropertyChanged(nameof(TermsDays));
        OnPropertyChanged(nameof(IsOnReceipt));
        OnPropertyChanged(nameof(Is15Days));
        OnPropertyChanged(nameof(Is30Days));
        OnPropertyChanged(nameof(Is60Days));
    }

    private void RaiseSendChanged()
    {
        OnPropertyChanged(nameof(SendNote));
        OnPropertyChanged(nameof(ShowAddress));
        OnPropertyChanged(nameof(WillSend));
        OnPropertyChanged(nameof(SaveText));
        OnPropertyChanged(nameof(DraftNote));
    }
}
