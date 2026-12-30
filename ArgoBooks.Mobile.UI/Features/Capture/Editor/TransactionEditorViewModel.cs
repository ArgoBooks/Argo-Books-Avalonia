using System.Collections.ObjectModel;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Sheets;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Editor;

public enum EditorMode { Manual, Review, EditPending }

/// <summary>The one form behind receipt review and Add expense or Add revenue: it fills from a read, checks what it can, and saves an expense.add or revenue.add.</summary>
public sealed partial class TransactionEditorViewModel : BooksViewModel
{
    private const string LastMethodKey = "capture.last_method.";
    private static readonly TimeSpan PersistDelay = TimeSpan.FromMilliseconds(500);

    private readonly ICaptureSheets _sheets;
    private readonly ICaptureNav _nav;
    private readonly CaptureStore? _store;
    private readonly HashSet<CaptureField> _touched = [];
    private List<ReadTaxLine> _taxLines = [];
    private CancellationTokenSource? _persist;
    private bool _loading;
    private bool _categoryFromDefaults;
    private bool _paymentFromDefaults;
    private bool _taxFromDefaults;

    public TransactionEditorViewModel(IBooksHub? hub = null, ICaptureSheets? sheets = null, ICaptureNav? nav = null, CaptureStore? store = null)
        : base(hub)
    {
        _sheets = sheets ?? CaptureSheets.Instance;
        _nav = nav ?? AppCaptureNav.Instance;
        _store = store;
        Date = DateText.Today;
        PaymentMethod = DefaultMethod(expense: true);
        Lines.CollectionChanged += (_, _) => Changed(CaptureField.Items);
        Recompute();
    }

    /// <summary>Raised after the item is saved for sending, or attached to a transaction instead.</summary>
    public event EventHandler<PendingItem>? Saved;

    /// <summary>Raised after the user discarded the receipt.</summary>
    public event EventHandler? Discarded;

    /// <summary>Raised when the summary line is tapped, with the first field that needs a look.</summary>
    public event EventHandler<CaptureField>? JumpRequested;

    public EditorMode Mode { get; private set; }

    /// <summary>The draft or waiting item this saves over, or null for a new one.</summary>
    public string? ItemId { get; private set; }

    public CaptureRecord? Record { get; private set; }

    public ReceiptRead? Read => Record?.Read;

    public string Source { get; private set; } = PhoneOpSources.Manual;

    /// <summary>The receipt's pages, or a single PDF, saved with the item.</summary>
    public ObservableCollection<string> Photos { get; } = [];

    public ObservableCollection<EditorLine> Lines { get; } = [];

    public IReadOnlyList<string> KindNames { get; } = [Strings.Expense, Strings.Revenue];

    public FieldState CounterpartyState { get; } = new();

    public FieldState DateState { get; } = new();

    public FieldState TotalState { get; } = new();

    public FieldState TaxState { get; } = new();

    public FieldState ItemsState { get; } = new();

    public IReadOnlyList<FieldNote> Notes { get; private set; } = [];

    [ObservableProperty]
    public partial int KindIndex { get; set; }

    [ObservableProperty]
    public partial decimal Total { get; set; }

    [ObservableProperty]
    public partial DateOnly Date { get; set; }

    [ObservableProperty]
    public partial Counterparty? Counterparty { get; set; }

    [ObservableProperty]
    public partial CategoryChoice? Category { get; set; }

    [ObservableProperty]
    public partial string? PaymentMethod { get; set; }

    [ObservableProperty]
    public partial decimal Tax { get; set; }

    [ObservableProperty]
    public partial TaxOption? TaxOption { get; set; }

    [ObservableProperty]
    public partial string? NoteText { get; set; }

    [ObservableProperty]
    public partial string? Currency { get; set; }

    [ObservableProperty]
    public partial bool LinesExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    public partial DuplicateHit? Duplicate { get; set; }

    [ObservableProperty]
    public partial SnapTransaction? AttachTarget { get; set; }

    /// <summary>"7 free reads left this month" on the free plan, set by the flow that read it.</summary>
    [ObservableProperty]
    public partial string? ReadsLeftText { get; set; }

    /// <summary>"Receipt 2 of 5" while working through several receipts.</summary>
    [ObservableProperty]
    public partial string? QueueText { get; set; }

    public string? ReceiptNumber { get; set; }

    public string? SupplierTaxNumber { get; set; }

    public IReadOnlyList<ReadTaxLine> TaxLines => _taxLines;

    public bool IsExpense => KindIndex == 0;

    public bool IsReview => Mode == EditorMode.Review;

    public bool IsManual => Mode != EditorMode.Review;

    public bool HasPhotos => Photos.Count > 0;

    public string Title => Mode switch
    {
        EditorMode.Review => QueueText ?? Strings.ReviewReceipt,
        EditorMode.EditPending => IsExpense ? Strings.EditExpense : Strings.EditRevenue,
        _ => IsExpense ? Strings.AddExpense : Strings.AddRevenue
    };

    public string SaveText => Mode == EditorMode.EditPending ? Strings.SaveChanges : Strings.AddToBooks;

    public CurrencyInfo CompanyCurrency => Snapshot is { } books ? CurrencyInfo.From(books.Company.Currency) : DisplaySettings.Current.Currency;

    /// <summary>The currency amounts are typed in: the receipt's own when it is foreign, else the company's.</summary>
    public CurrencyInfo EntryCurrency => IsForeign ? CurrencyChoices.Foreign(Snapshot, Currency!) : CompanyCurrency;

    public string CurrencyText => CurrencyChoices.Label(Snapshot, IsForeign ? Currency! : CompanyCurrency.Code);

    /// <summary>True when the date is inside a sales tax return the computer has filed, which it refuses to add to.</summary>
    public bool DateInFiledReturn => FiledReturns.Covers(Snapshot, Date);

    public bool IsForeign => Currency is { Length: > 0 } code && !string.Equals(code, CompanyCurrency.Code, StringComparison.OrdinalIgnoreCase);

    public string CounterpartyLabel => IsExpense ? Strings.Supplier : Strings.Customer;

    public string CounterpartyPlaceholder => IsExpense ? Strings.AddSupplier : Strings.AddCustomer;

    public string? CounterpartyText => Counterparty?.Name;

    public bool CounterpartyIsNew => Counterparty is { IsNew: true };

    public string? CounterpartyHelper => CounterpartyIsNew ? (IsExpense ? "New supplier. Your computer adds it.".Translate() : "New customer. Your computer adds it.".Translate()) : MemoryText;

    public Avalonia.Media.Geometry CounterpartyIcon => IsExpense ? Icons.Store : Icons.Person;

    /// <summary>One line naming the fields filled in from this counterparty's last transaction.</summary>
    public string? MemoryText
    {
        get
        {
            if (Counterparty is not { } c)
                return null;
            var fields = new List<string>();
            if (_categoryFromDefaults)
                fields.Add("category".Translate());
            if (_taxFromDefaults)
                fields.Add("tax".Translate());
            if (_paymentFromDefaults)
                fields.Add(IsExpense ? "payment".Translate() : "how it was paid".Translate());
            return fields.Count == 0 ? null : Strings.FromLast(fields, c.Name, IsExpense);
        }
    }

    public string TotalText => Total > 0 ? Money.Format(Total, currency: EntryCurrency) : Money.Format(0, currency: EntryCurrency);

    public bool HasTotal => Total > 0;

    public string DateDisplay => DateText.Day(Date);

    public string? CategoryText => Category?.Display;

    public string? CategoryHelper => Category is null ? Strings.CategoryHelper : Category.IsAdded ? Strings.NewCategoryHelper : null;

    public string PaymentLabel => IsExpense ? Strings.PaymentMethod : Strings.ReceivedBy;

    public string PaymentText => PaymentMethods.LabelFor(Snapshot, PaymentMethod);

    public string? PaymentHelper => Read?.CardLast4 is { Length: > 0 } last4 && PaymentMethod is "CreditCard" or "DebitCard" ? "Card ending {0}".TranslateFormat(last4) : null;

    public string TaxText => TaxOption?.Kind switch
    {
        TaxOptionKind.None => Strings.NoTax,
        TaxOptionKind.Rates => $"{TaxOption.Label} \u00b7 {Money.Format(Tax, currency: EntryCurrency)}",
        TaxOptionKind.Read => _taxLines.Count == 1
            ? $"{TaxLineLabel(_taxLines[0])} \u00b7 {Money.Format(Tax, currency: EntryCurrency)}"
            : $"{string.Join(" + ", _taxLines.Select(l => l.Name))} \u00b7 {Money.Format(Tax, currency: EntryCurrency)}",
        _ => Tax > 0 ? Money.Format(Tax, currency: EntryCurrency) : Strings.NoTax
    };

    public string? TaxHelper => null;

    public bool HasLines => Lines.Count > 0;

    public string ItemsHeader => StringExtensions.Plural(Lines.Count, "1 item".Translate(), "{0} items".Translate());

    public string ItemsSumText => Money.Format(Lines.Sum(l => l.Total), currency: EntryCurrency);

    public int UnsureItems => IsReview ? Lines.Count(l => l.IsUnsure) : 0;

    public int CheckCount => Notes.Count;

    public bool SummaryIsReady => CheckCount == 0;

    public string SummaryText => CheckCount == 0 ? Strings.Ready : Strings.ThingsToCheck(CheckCount);

    public string? DuplicateText => Duplicate is { } d
        ? Strings.PossibleDuplicate(d.Label, Money.Format(d.Amount, currency: CurrencyFor(d.Currency)), DateText.Short(d.Date))
        : null;

    public bool ShowDuplicate => Duplicate is not null;

    /// <summary>The duplicate or attach notice takes the summary's place, so the top of the form asks one thing at a time.</summary>
    public bool ShowSummary => IsReview && !ShowDuplicate && !ShowAttach;

    public string? AttachText => AttachTarget is { } t
        ? Strings.LooksLike(Money.Format(t.Total, currency: CompanyCurrency), t.CounterpartyName, DateText.Short(t.Date))
        : null;

    public bool ShowAttach => AttachTarget is not null && !ShowDuplicate;

    public bool ShowGstNote => IsReview && IsExpense && Read is { HasExtras: true } && string.IsNullOrWhiteSpace(SupplierTaxNumber) && !IsForeign
                               && Total >= 100 && Snapshot is { } books && GstRegistered(books);

    public string? ForeignText => IsForeign ? Strings.ForeignCurrency(Currency!, CompanyCurrency.Code, DateText.Short(Date)) : null;

    public bool ShowSmallScan => IsReview && Record?.SmallScan == true;

    /// <summary>The fields the form can't be added without, each marked with a * by its label.</summary>
    public static IReadOnlyList<CaptureField> RequiredFields { get; } = [CaptureField.Total];

    /// <summary>The required fields still empty, in the order the form shows them.</summary>
    public IReadOnlyList<CaptureField> MissingFields => RequiredFields.Where(IsEmpty).ToList();

    public bool CanSave => !IsSaving && SaveBlocker() is null;

    /// <summary>Why the add button is off, in a line beside it, or null when it is on or busy saving.</summary>
    public string? SaveBlockedText => IsSaving ? null : SaveBlocker();

    public bool IsTotalRequired => RequiredFields.Contains(CaptureField.Total);

    public string TotalCaption => Strings.TotalCaption + (IsTotalRequired ? Strings.RequiredMark : string.Empty);

    public CaptureField? FirstMarkedField => Notes.Count == 0 ? null : Notes.OrderBy(n => n.Field).First().Field;

    /// <summary>Starts an empty Add expense or Add revenue.</summary>
    /// <param name="counterpartyName">A name typed before the form opened, such as a search on the Suppliers list; the one in the books it matches, else a new one.</param>
    public void StartManual(bool expense, string? counterpartyId = null, string? counterpartyName = null)
    {
        _loading = true;
        Mode = EditorMode.Manual;
        Source = PhoneOpSources.Manual;
        KindIndex = expense ? 0 : 1;
        PaymentMethod = DefaultMethod(expense);
        TaxOption = Logic.TaxOption.None;
        if (counterpartyId is not null && CounterpartyMatcher.All(Snapshot, expense).FirstOrDefault(c => c.Id == counterpartyId) is { } picked)
        {
            Counterparty = picked;
            ApplyDefaults(picked);
        }
        else if (!string.IsNullOrWhiteSpace(counterpartyName))
        {
            var named = CounterpartyMatcher.Match(Snapshot, expense, counterpartyName) ?? new Counterparty(null, counterpartyName.Trim(), null);
            Counterparty = named;
            ApplyDefaults(named);
        }
        _loading = false;
        Recompute();
    }

    /// <summary>Opens a saved receipt for review: its edits if the user began, otherwise what was read, otherwise an empty form with the photo.</summary>
    public void StartReview(PendingItem draft, CaptureRecord record)
    {
        _loading = true;
        Mode = EditorMode.Review;
        ItemId = draft.Id;
        Record = record;
        Source = draft.Source ?? PhoneOpSources.Scan;
        Photos.Clear();
        foreach (var file in draft.Attachments)
            Photos.Add(file);
        KindIndex = draft.Kind == PhoneOpKinds.RevenueAdd ? 1 : 0;
        if (record.Edits is { } edits)
            Restore(edits);
        else if (record.Read is { } read)
            Fill(read);
        else
        {
            PaymentMethod = DefaultMethod(IsExpense);
            TaxOption = Logic.TaxOption.None;
        }
        _loading = false;
        Recompute();
    }

    /// <summary>Opens an item waiting to send, or one the computer sent back, to change it before it goes.</summary>
    public void StartPending(PendingItem item)
    {
        _loading = true;
        Mode = EditorMode.EditPending;
        ItemId = item.Id;
        Source = item.Source ?? PhoneOpSources.Manual;
        Photos.Clear();
        foreach (var file in item.Attachments)
            Photos.Add(file);
        KindIndex = item.Kind == PhoneOpKinds.RevenueAdd ? 1 : 0;
        if (item.Op is { } op)
        {
            try
            {
                Restore(ToEdits(op.DataAs<TransactionAddData>(), item.Kind));
            }
            catch (System.Text.Json.JsonException)
            {
                PaymentMethod = DefaultMethod(IsExpense);
            }
        }
        _loading = false;
        Recompute();
        _opened = Fingerprint();
    }

    private string? _opened;

    /// <summary>True when an item waiting to send was changed since it opened, since nothing keeps those changes until Save.</summary>
    public bool HasUnsavedChanges => Mode == EditorMode.EditPending && _opened != Fingerprint();

    private string Fingerprint() =>
        $"{IsExpense}|{string.Join('|', Photos)}|{System.Text.Encoding.UTF8.GetString(ArgoBooks.Shared.Sync.SyncJson.Serialize(BuildData()))}";

    /// <summary>Asks before back drops changes to an item waiting to send; true when the page can close now.</summary>
    public async Task<bool> LeavePendingAsync()
    {
        if (!HasUnsavedChanges)
            return true;
        switch (await _sheets.AskSaveChangesAsync())
        {
            case LeaveChoice.Discard:
                return true;
            case LeaveChoice.Save:
                await SaveCommand.ExecuteAsync(null);
                return false;
            default:
                return false;
        }
    }

    public EditorState CaptureState() => new()
    {
        Kind = IsExpense ? "expense" : "revenue",
        Total = Total,
        Date = Date,
        CounterpartyId = Counterparty?.Id,
        CounterpartyName = Counterparty?.Name,
        ProductId = Category?.ProductId,
        NewCategoryName = Category is { IsNew: true } added ? added.CategoryName : null,
        PaymentMethod = PaymentMethod,
        Tax = Tax,
        TaxLines = _taxLines.Select(l => new ReadTaxLine { Name = l.Name, Amount = l.Amount, Percent = l.Percent }).ToList(),
        TaxChoice = TaxOption?.Key,
        Lines = Lines.Select(l => l.ToRead()).ToList(),
        Notes = NoteText,
        Currency = Currency,
        ReceiptNumber = ReceiptNumber,
        SupplierTaxNumber = SupplierTaxNumber,
        Touched = _touched.Select(f => f.ToString()).ToList(),
        DuplicateDismissed = Record?.Edits?.DuplicateDismissed ?? false,
        AttachDismissed = Record?.Edits?.AttachDismissed ?? false
    };

    /// <summary>The payload this form saves, exactly as the computer reads it.</summary>
    public TransactionAddData BuildData() => new()
    {
        Date = Date,
        CounterpartyId = Counterparty?.Id,
        CounterpartyName = Counterparty?.Name,
        ProductId = Category?.ProductId,
        NewCategoryName = Category is { IsNew: true } added ? added.CategoryName : null,
        Lines = Lines.Select(l => new PhoneLine { Description = l.Description.Trim(), Quantity = l.Quantity, UnitPrice = l.UnitPrice }).ToList(),
        Subtotal = Read?.Subtotal is { } subtotal && Untouched(CaptureField.Total) ? subtotal : Total - Tax,
        Tax = Tax,
        Total = Total,
        TaxLines = TaxOption?.Kind is TaxOptionKind.Read or TaxOptionKind.Rates ? _taxLines.Select(l => l.ToScanned()).ToList() : [],
        Currency = IsForeign ? Currency!.ToUpperInvariant() : null,
        PaymentMethod = PaymentMethod ?? "Cash",
        Notes = string.IsNullOrWhiteSpace(NoteText) ? null : NoteText.Trim(),
        ReceiptNumber = string.IsNullOrWhiteSpace(ReceiptNumber) ? null : ReceiptNumber.Trim(),
        SupplierTaxNumber = IsExpense && !string.IsNullOrWhiteSpace(SupplierTaxNumber) ? SupplierTaxNumber.Trim() : null,
        Source = Source
    };

    /// <summary>Ties a form being typed to a draft that holds its photo, so the photo and the typing are kept together.</summary>
    public void AdoptDraft(PendingItem draft, CaptureRecord record)
    {
        ItemId = draft.Id;
        Record = record;
        SetPhotos(draft.Attachments);
        Recompute();
        SchedulePersist();
    }

    /// <summary>True once the user has typed anything worth asking about before leaving.</summary>
    public bool HasInput => Total > 0 || Counterparty is not null || Lines.Count > 0 || !string.IsNullOrWhiteSpace(NoteText) || Photos.Count > 0;

    public void SetPhotos(IEnumerable<string> files)
    {
        Photos.Clear();
        foreach (var file in files)
            Photos.Add(file);
        OnPropertyChanged(nameof(HasPhotos));
    }

    [RelayCommand]
    private async Task PickCounterpartyAsync()
    {
        var picked = await _sheets.PickCounterpartyAsync(Snapshot, IsExpense, Counterparty, Read?.Supplier);
        if (picked is null)
            return;
        Counterparty = picked;
        Touch(CaptureField.Counterparty);
        ApplyDefaults(picked);
        Recompute();
    }

    [RelayCommand]
    private async Task PickDateAsync()
    {
        if (await _sheets.PickDateAsync(Date, DateText.Today) is { } picked)
        {
            Date = picked;
            Touch(CaptureField.Date);
        }
    }

    [RelayCommand]
    private async Task EditTotalAsync()
    {
        if (await _sheets.EnterAmountAsync(Strings.Total, Strings.TotalCaption, Total, EntryCurrency) is { } amount)
        {
            Touch(CaptureField.Total);
            Total = amount;
        }
    }

    [RelayCommand]
    private async Task PickCategoryAsync()
    {
        var suggested = Counterparty?.Defaults?.ProductId is { } id ? CategoryChoices.Find(Snapshot, id) : null;
        var note = suggested is null || Counterparty is null ? null : (IsExpense ? "Your last {0} receipt".TranslateFormat(Counterparty.Name) : "Your last sale to {0}".TranslateFormat(Counterparty.Name));
        if (await _sheets.PickCategoryAsync(Snapshot, IsExpense, Category, suggested, note) is { } picked)
        {
            Category = picked;
            _categoryFromDefaults = false;
            Touch(CaptureField.Category);
            Recompute();
        }
    }

    [RelayCommand]
    private async Task PickPaymentMethodAsync()
    {
        if (await _sheets.PickPaymentMethodAsync(PaymentMethods.Choices(Snapshot), PaymentMethod, PaymentLabel) is { } picked)
        {
            PaymentMethod = picked;
            _paymentFromDefaults = false;
            Touch(CaptureField.PaymentMethod);
            if (MobileApp.HasPlatform)
                MobileApp.Preferences.SetString(LastMethodKey + (IsExpense ? "expense" : "revenue"), picked);
            Recompute();
        }
    }

    [RelayCommand]
    private async Task PickTaxAsync()
    {
        var options = TaxChoices.For(Snapshot, IsExpense, Read);
        if (await _sheets.PickTaxAsync(options, TaxOption, Total, Read, EntryCurrency) is { } pick)
        {
            Touch(CaptureField.Tax);
            _taxFromDefaults = false;
            ApplyTax(pick.Option, pick.Amount);
        }
    }

    [RelayCommand]
    private async Task PickCurrencyAsync()
    {
        var current = IsForeign ? Currency!.ToUpperInvariant() : CompanyCurrency.Code;
        if (await _sheets.PickCurrencyAsync(Snapshot, current, Read?.Currency) is { } picked)
            Currency = picked;
    }

    [RelayCommand]
    private async Task EditNotesAsync()
    {
        if (await _sheets.EditNotesAsync(NoteText) is { } text)
            NoteText = text;
    }

    [RelayCommand]
    private async Task EditLineAsync(EditorLine? line)
    {
        if (await _sheets.EditLineAsync(line, EntryCurrency) is not { } edit)
            return;
        Touch(CaptureField.Items);
        if (line is null)
        {
            if (!edit.Remove && (edit.Description.Length > 0 || edit.UnitPrice > 0))
                Lines.Add(new EditorLine(edit.Description, edit.Quantity, edit.UnitPrice, 1, EntryCurrency));
        }
        else if (edit.Remove)
            Lines.Remove(line);
        else
        {
            line.Description = edit.Description;
            line.Quantity = edit.Quantity;
            line.UnitPrice = edit.UnitPrice;
            line.Confidence = 1;
            Changed(CaptureField.Items);
        }
        LinesExpanded = true;
    }

    [RelayCommand]
    private void ToggleLines() => LinesExpanded = !LinesExpanded;

    [RelayCommand]
    private void JumpToFirstCheck()
    {
        if (FirstMarkedField is { } field)
            JumpRequested?.Invoke(this, field);
    }

    [RelayCommand]
    private void DismissDuplicate()
    {
        Remember(e => e.DuplicateDismissed = true);
        Recompute();
    }

    [RelayCommand]
    private void DismissAttach()
    {
        Remember(e => e.AttachDismissed = true);
        Recompute();
    }

    [RelayCommand]
    private async Task DiscardAsync()
    {
        if (ItemId is null || Books is not { } books || !await _sheets.ConfirmDiscardAsync())
            return;
        await books.DiscardAsync(ItemId);
        if (_store is not null && Record is { } record)
            await _store.DeleteAsync(record.CompanyUid, record.DraftId);
        LetGoOfRecord();
        _nav.Haptic(HapticKind.Confirm);
        Discarded?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task AttachInsteadAsync()
    {
        if (AttachTarget is not { } target || Books is not { } books || Photos.Count == 0)
            return;
        IsSaving = true;
        var outcome = await SaveOutcome.RunAsync(() =>
        {
            var op = books.CreateOp(PhoneOpKinds.ReceiptAttach, new ReceiptAttachData { TransactionId = target.Id, TransactionKind = "expense" });
            if (ItemId is not null)
                op.OpId = ItemId;
            return books.SaveAsync(op, Photos.ToList());
        });
        IsSaving = false;
        await FinishSaveAsync(outcome, Strings.Attached);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Recompute();
        if (!CanSave || Books is not { } books)
        {
            _nav.Haptic(HapticKind.Reject);
            JumpToFirstCheck();
            return;
        }
        IsSaving = true;
        var data = BuildData();
        var kind = IsExpense ? PhoneOpKinds.ExpenseAdd : PhoneOpKinds.RevenueAdd;
        var files = Photos.ToList();
        var outcome = await SaveOutcome.RunAsync(() =>
        {
            var op = books.CreateOp(kind, data);
            if (ItemId is not null)
                op.OpId = ItemId;
            return books.SaveAsync(op, files);
        });
        IsSaving = false;
        await FinishSaveAsync(outcome, Strings.Saved(IsExpense));
    }

    /// <summary>Saves the edits beside the draft now, without waiting for the user to pause.</summary>
    public async Task PersistNowAsync()
    {
        _persist?.Cancel();
        if (_store is null || Record is not { } record)
            return;
        record.Edits = CaptureState();
        await _store.SaveAsync(record);
    }

    /// <summary>Stops keeping this form's edits beside a record that was deleted or moved to another draft.</summary>
    public void LetGoOfRecord()
    {
        _persist?.Cancel();
        Record = null;
    }

    protected override void OnBooksChanged() => Recompute();

    partial void OnKindIndexChanged(int value)
    {
        if (_loading)
            return;
        if (Counterparty is { } current)
        {
            var other = CounterpartyMatcher.Match(Snapshot, IsExpense, current.Name);
            Counterparty = other ?? new Counterparty(null, current.Name, null);
        }
        if (Category is { IsNew: true } added)
            Category = CategoryChoices.FromName(Snapshot, IsExpense, added.CategoryName);
        else if (Category is { } category && CategoryChoices.All(Snapshot, IsExpense).All(c => c.ProductId != category.ProductId))
        {
            Category = null;
            _categoryFromDefaults = false;
        }
        if (Counterparty is { } now)
            ApplyDefaults(now);
        TaxOption ??= Logic.TaxOption.None;
        Changed(null);
    }

    partial void OnTotalChanged(decimal value)
    {
        if (!_loading && TaxOption is { Kind: TaxOptionKind.Rates } option)
            (Tax, _taxLines) = TaxMath.FromTotal(value, option.Rates, EntryCurrency.DecimalPlaces);
        Changed(CaptureField.Total);
    }

    partial void OnDateChanged(DateOnly value) => Changed(null);

    partial void OnCurrencyChanged(string? value)
    {
        var currency = EntryCurrency;
        foreach (var line in Lines)
            line.Currency = currency;
        Changed(null);
    }

    partial void OnCounterpartyChanged(Counterparty? value) => Changed(null);

    partial void OnCategoryChanged(CategoryChoice? value) => Changed(null);

    partial void OnPaymentMethodChanged(string? value) => Changed(null);

    partial void OnTaxChanged(decimal value) => Changed(null);

    partial void OnTaxOptionChanged(TaxOption? value) => Changed(null);

    partial void OnNoteTextChanged(string? value) => Changed(null);

    partial void OnIsSavingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(SaveBlockedText));
    }

    partial void OnDuplicateChanged(DuplicateHit? value)
    {
        OnPropertyChanged(nameof(DuplicateText));
        OnPropertyChanged(nameof(ShowDuplicate));
        OnPropertyChanged(nameof(ShowAttach));
        OnPropertyChanged(nameof(ShowSummary));
    }

    partial void OnAttachTargetChanged(SnapTransaction? value)
    {
        OnPropertyChanged(nameof(AttachText));
        OnPropertyChanged(nameof(ShowAttach));
        OnPropertyChanged(nameof(ShowSummary));
    }

    partial void OnQueueTextChanged(string? value) => OnPropertyChanged(nameof(Title));

    private void Changed(CaptureField? field)
    {
        if (_loading)
            return;
        Recompute();
        SchedulePersist();
    }

    private void Touch(CaptureField field) => _touched.Add(field);

    private bool Untouched(CaptureField field) => !_touched.Contains(field);

    private void Fill(ReceiptRead read)
    {
        var expense = IsExpense;
        Counterparty = read.Supplier is { } name ? CounterpartyMatcher.Match(Snapshot, expense, name) ?? new Counterparty(null, name, null) : null;
        Date = read.Date ?? DateText.Today;
        Currency = read.Currency;
        Total = read.Total ?? 0;
        if (read.TaxLines.Count > 0)
        {
            _taxLines = read.TaxLines.Select(l => new ReadTaxLine { Name = l.Name, Amount = l.Amount, Percent = l.Percent }).ToList();
            Tax = read.Tax ?? _taxLines.Sum(l => l.Amount);
            TaxOption = Logic.TaxOption.Read;
        }
        else if (read.Tax is > 0)
        {
            _taxLines = [];
            Tax = read.Tax.Value;
            TaxOption = Logic.TaxOption.Other;
        }
        else
        {
            _taxLines = [];
            Tax = 0;
            TaxOption = Logic.TaxOption.None;
        }
        PaymentMethod = PaymentMethods.ValueFor(Snapshot, read.PaymentMethod);
        _paymentFromDefaults = false;
        Lines.Clear();
        foreach (var line in read.Lines)
            Lines.Add(EditorLine.From(line, EntryCurrency));
        LinesExpanded = Lines.Count is > 0 and <= 4;
        ReceiptNumber = read.ReceiptNumber;
        SupplierTaxNumber = read.SupplierTaxNumber;
        if (Counterparty is { } matched)
            ApplyDefaults(matched);
        PaymentMethod ??= DefaultMethod(expense);
    }

    private void Restore(EditorState edits)
    {
        KindIndex = edits.Kind == "revenue" ? 1 : 0;
        var all = CounterpartyMatcher.All(Snapshot, IsExpense);
        Counterparty = edits.CounterpartyId is { } id && all.FirstOrDefault(c => c.Id == id) is { } known
            ? known
            : edits.CounterpartyName is { Length: > 0 } name ? CounterpartyMatcher.Match(Snapshot, IsExpense, name) ?? new Counterparty(null, name, null) : null;
        Date = edits.Date ?? DateText.Today;
        Currency = edits.Currency;
        Total = edits.Total;
        Category = CategoryChoices.Find(Snapshot, edits.ProductId) ?? CategoryChoices.FromName(Snapshot, IsExpense, edits.NewCategoryName);
        PaymentMethod = PaymentMethods.ValueFor(Snapshot, edits.PaymentMethod) ?? DefaultMethod(IsExpense);
        _taxLines = edits.TaxLines.ToList();
        Tax = edits.Tax;
        var options = TaxChoices.For(Snapshot, IsExpense, Read);
        TaxOption = options.FirstOrDefault(o => o.Key == edits.TaxChoice)
                    ?? TaxChoices.Matching(options, _taxLines, Tax)
                    ?? (Tax > 0 ? Logic.TaxOption.Other : Logic.TaxOption.None);
        Lines.Clear();
        foreach (var line in edits.Lines)
            Lines.Add(EditorLine.From(line, EntryCurrency));
        NoteText = edits.Notes;
        ReceiptNumber = edits.ReceiptNumber;
        SupplierTaxNumber = edits.SupplierTaxNumber;
        _touched.Clear();
        foreach (var touched in edits.Touched)
        {
            if (Enum.TryParse<CaptureField>(touched, out var field))
                _touched.Add(field);
        }
        var defaults = Counterparty?.Defaults;
        _categoryFromDefaults = Untouched(CaptureField.Category) && Category is { IsNew: false } && Category.ProductId == defaults?.ProductId;
        _paymentFromDefaults = Untouched(CaptureField.PaymentMethod) && PaymentMethod is not null
                               && PaymentMethod == PaymentMethods.ValueFor(Snapshot, defaults?.PaymentMethod) && PaymentMethods.ValueFor(Snapshot, Read?.PaymentMethod) is null;
    }

    private static EditorState ToEdits(TransactionAddData data, string kind) => new()
    {
        Kind = kind == PhoneOpKinds.RevenueAdd ? "revenue" : "expense",
        Total = data.Total,
        Date = data.Date == default ? null : data.Date,
        CounterpartyId = data.CounterpartyId,
        CounterpartyName = data.CounterpartyName,
        ProductId = data.ProductId,
        NewCategoryName = data.NewCategoryName,
        PaymentMethod = data.PaymentMethod,
        Tax = data.Tax,
        TaxLines = data.TaxLines.Select(l => new ReadTaxLine { Name = l.Name, Amount = l.Amount, Percent = l.Percent }).ToList(),
        Lines = data.Lines.Select(l => new ReadLine { Description = l.Description, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Total = l.Quantity * l.UnitPrice, Confidence = 1 }).ToList(),
        Notes = data.Notes,
        Currency = data.Currency,
        ReceiptNumber = data.ReceiptNumber,
        SupplierTaxNumber = data.SupplierTaxNumber,
        Touched = Enum.GetNames<CaptureField>().ToList()
    };

    /// <summary>Fills what the counterparty usually has, never over a value the user set or the receipt showed.</summary>
    private void ApplyDefaults(Counterparty counterparty)
    {
        if (counterparty.Defaults is not { } defaults)
            return;
        if (Untouched(CaptureField.Category) && defaults.ProductId is { } productId
            && CategoryChoices.All(Snapshot, IsExpense).FirstOrDefault(c => c.ProductId == productId) is { } choice)
        {
            Category = choice;
            _categoryFromDefaults = true;
        }
        var readMethod = PaymentMethods.ValueFor(Snapshot, Read?.PaymentMethod);
        if (Untouched(CaptureField.PaymentMethod) && readMethod is null && PaymentMethods.ValueFor(Snapshot, defaults.PaymentMethod) is { } method)
        {
            PaymentMethod = method;
            _paymentFromDefaults = true;
        }
        // Tax comes from the last record only when nothing was read, since a receipt's printed tax always wins.
        if (Read is null && Untouched(CaptureField.Tax) && defaults.TransactionId is { } lastId
            && Snapshot?.Lists.Transactions.FirstOrDefault(t => t.Id == lastId) is { } last)
        {
            if (last.TaxParts.Count > 0 && last.TaxParts.All(p => p.Percent > 0))
            {
                ApplyTax(Logic.TaxOption.FromRates(last.TaxParts.Select(p => new TaxRate(p.Name, p.Percent)).ToList()), null);
                _taxFromDefaults = true;
            }
            else if (last.Tax == 0)
            {
                ApplyTax(Logic.TaxOption.None, null);
                _taxFromDefaults = true;
            }
        }
    }

    private void ApplyTax(TaxOption option, decimal? amount)
    {
        switch (option.Kind)
        {
            case TaxOptionKind.Read when Read is { } read:
                _taxLines = read.TaxLines.Select(l => new ReadTaxLine { Name = l.Name, Amount = l.Amount, Percent = l.Percent }).ToList();
                Tax = read.Tax ?? _taxLines.Sum(l => l.Amount);
                break;
            case TaxOptionKind.Rates:
                (Tax, _taxLines) = TaxMath.FromTotal(Total, option.Rates, EntryCurrency.DecimalPlaces);
                break;
            case TaxOptionKind.Other:
                _taxLines = [];
                Tax = amount ?? Tax;
                break;
            default:
                _taxLines = [];
                Tax = 0;
                break;
        }
        TaxOption = option;
        Changed(CaptureField.Tax);
    }

    private string DefaultMethod(bool expense)
    {
        var choices = PaymentMethods.Choices(Snapshot);
        var last = MobileApp.HasPlatform ? MobileApp.Preferences.GetString(LastMethodKey + (expense ? "expense" : "revenue")) : null;
        return PaymentMethods.ValueFor(Snapshot, last)
               ?? choices.FirstOrDefault(c => c.Value == "Cash")?.Value
               ?? choices[0].Value;
    }

    private void Remember(Action<EditorState> change)
    {
        if (Record is null)
            return;
        Record.Edits ??= CaptureState();
        change(Record.Edits);
        SchedulePersist();
    }

    private void Recompute()
    {
        var read = IsReview ? Read : null;
        Notes = ReceiptChecks.Run(new CheckInput
        {
            Total = Total,
            Tax = Tax,
            Date = Date,
            Today = DateText.Today,
            DateInFiledReturn = DateInFiledReturn,
            Read = read,
            Touched = _touched,
            ItemCount = Lines.Count,
            ItemsSum = Lines.Sum(l => l.Total)
        }, amount => Money.Format(amount, currency: EntryCurrency));
        CounterpartyState.Set(Notes.FirstOrDefault(n => n.Field == CaptureField.Counterparty));
        DateState.Set(Notes.FirstOrDefault(n => n.Field == CaptureField.Date));
        TotalState.Set(Notes.FirstOrDefault(n => n.Field == CaptureField.Total));
        TaxState.Set(Notes.FirstOrDefault(n => n.Field == CaptureField.Tax));
        ItemsState.Set(Notes.FirstOrDefault(n => n.Field == CaptureField.Items));

        var dismissedDuplicate = Record?.Edits?.DuplicateDismissed == true;
        var dismissedAttach = Record?.Edits?.AttachDismissed == true;
        var candidate = new CaptureCandidate(IsExpense, Total, Date, Counterparty?.Id, Counterparty?.Name, IsForeign ? Currency : null, ReceiptNumber);
        Duplicate = dismissedDuplicate || Mode == EditorMode.EditPending ? null : DuplicateFinder.Find(Snapshot, Pending, candidate, ItemId);
        AttachTarget = IsReview && !dismissedAttach && Photos.Count > 0 && Books?.Supports(PhoneOpKinds.ReceiptAttach) != false
            ? DuplicateFinder.FindAttachTarget(Snapshot, Pending, candidate)
            : null;
        // A booked expense still waiting for its receipt is the place for this one, not a duplicate of it.
        if (AttachTarget is { } target && Duplicate?.TransactionId == target.Id)
            Duplicate = null;

        foreach (var name in DerivedNames)
            OnPropertyChanged(name);
    }

    private static readonly string[] DerivedNames =
    [
        nameof(IsExpense), nameof(IsReview), nameof(IsManual), nameof(HasPhotos), nameof(Title), nameof(SaveText), nameof(EntryCurrency), nameof(IsForeign),
        nameof(CurrencyText), nameof(DateInFiledReturn),
        nameof(CounterpartyLabel), nameof(CounterpartyPlaceholder), nameof(CounterpartyText), nameof(CounterpartyIsNew), nameof(CounterpartyHelper), nameof(TotalText), nameof(HasTotal),
        nameof(DateDisplay), nameof(CategoryText), nameof(CategoryHelper), nameof(PaymentLabel), nameof(PaymentText), nameof(PaymentHelper), nameof(TaxText), nameof(TaxHelper),
        nameof(MemoryText), nameof(CounterpartyIcon), nameof(HasLines), nameof(ItemsHeader), nameof(ItemsSumText), nameof(UnsureItems), nameof(Notes), nameof(CheckCount), nameof(SummaryIsReady),
        nameof(SummaryText), nameof(DuplicateText), nameof(ShowDuplicate), nameof(AttachText), nameof(ShowAttach), nameof(ShowGstNote), nameof(ForeignText),
        nameof(ShowSmallScan), nameof(CanSave), nameof(SaveBlockedText), nameof(MissingFields), nameof(FirstMarkedField)
    ];

    private void SchedulePersist()
    {
        if (_store is null || Record is null)
            return;
        _persist?.Cancel();
        var cts = _persist = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(PersistDelay, cts.Token).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                return;
            }
            UiThread.Post(() =>
            {
                if (!cts.IsCancellationRequested)
                    _ = PersistNowAsync();
            });
        });
    }

    private async Task FinishSaveAsync(SaveOutcome outcome, string message)
    {
        if (outcome.Saved)
        {
            _persist?.Cancel();
            if (_store is not null && Record is { } record)
            {
                await _store.DeleteAsync(record.CompanyUid, record.DraftId);
                if (record.FileHashes.Count > 0)
                    await _store.RememberAsync(record.CompanyUid, outcome.Item!.Id, record.FileHashes, DateTime.UtcNow);
            }
            LetGoOfRecord();
            _nav.Haptic(HapticKind.Confirm);
            LastSavedMessage = message;
            Saved?.Invoke(this, outcome.Item!);
        }
        else if (outcome.Message is { } problem)
            _nav.Toast(problem);
    }

    /// <summary>The words for the snackbar after the last save.</summary>
    public string? LastSavedMessage { get; private set; }

    // The one rule behind both the add button and the line that says why it is off.
    private string? SaveBlocker()
    {
        if (Books is null)
            return Strings.PairToAdd;
        if (MissingFields is [var missing, ..])
            return Strings.EnterToAdd(FieldName(missing), IsExpense);
        if (DateInFiledReturn)
            return Strings.DateInFiledReturn;
        return Tax >= Total ? Strings.TaxOverTotal : null;
    }

    private bool IsEmpty(CaptureField field) => field switch
    {
        CaptureField.Total => Total <= 0,
        _ => false
    };

    private static string FieldName(CaptureField field) => field switch
    {
        CaptureField.Total => Strings.Total,
        _ => field.ToString()
    };

    private CurrencyInfo CurrencyFor(string code) =>
        string.Equals(code, CompanyCurrency.Code, StringComparison.OrdinalIgnoreCase) ? CompanyCurrency : new CurrencyInfo(code, code + " ", 2);

    private static string TaxLineLabel(ReadTaxLine line) => line.Percent is { } p ? $"{line.Name} {TaxMath.Percent(p)}" : line.Name;

    private static bool GstRegistered(PhoneSnapshot books) =>
        string.Equals(books.Company.Country, "CA", StringComparison.OrdinalIgnoreCase)
        && books.Company.TaxRegistrations.Any(r => string.Equals(r.Country, "CA", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(r.Region));
}
