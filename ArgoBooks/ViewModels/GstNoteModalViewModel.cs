using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A reason in the note editor's list.</summary>
public sealed record GstNoteReasonOption(GstNoteReason Reason, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The credit and debit note editor (S9): the invoice paper in note mode beside the original invoice, the reason, the date and what the note does to what the customer owes.</summary>
public partial class GstNoteModalViewModel : ViewModelBase, IPaperDocumentEditor, ICompanyWindow
{
    private readonly SalesTaxRulesService? _rules;
    private CompanyData? _data;
    private Invoice? _invoice;
    private CorrectionNote? _note;
    private CorrectionNote? _stored;
    private List<CorrectionNoteSource> _sources = [];

    public GstNoteModalViewModel() : this(null)
    {
    }

    public GstNoteModalViewModel(SalesTaxRulesService? rules)
    {
        _rules = rules;
    }

    /// <summary>Raised after a note is saved, issued or changed, so the Invoices page can list it.</summary>
    public event EventHandler? NoteSaved;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isViewOnly;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _previewHtml = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPutBackInStock))]
    private bool _isDebitNote;

    [ObservableProperty]
    private string _noteOriginalNumber = string.Empty;

    [ObservableProperty]
    private string _noteOriginalDate = string.Empty;

    [ObservableProperty]
    private string _noteOriginalParty = string.Empty;

    public ObservableCollection<GstNoteReasonOption> NoteReasons { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOtherReason), nameof(CanPutBackInStock))]
    private GstNoteReasonOption? _noteReason;

    public bool IsOtherReason => NoteReason?.Reason == GstNoteReason.Other;

    [ObservableProperty]
    private string _otherReason = string.Empty;

    [ObservableProperty]
    private bool _putBackInStock;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPutBackInStock))]
    private bool _hasStockLines;

    /// <summary>Goods returned go back in stock only for lines of products whose stock is tracked.</summary>
    public bool CanPutBackInStock => !IsDebitNote && HasStockLines && NoteReason?.Reason == GstNoteReason.GoodsReturned;

    [ObservableProperty]
    private DateTimeOffset? _noteDate;

    [ObservableProperty]
    private string _noteEffect = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGstNotice))]
    private string _gstNotice = string.Empty;

    public bool HasGstNotice => GstNotice.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string _validationMessage = string.Empty;

    public bool HasValidationMessage => ValidationMessage.Length > 0;

    [ObservableProperty]
    private bool _isPaidChoiceOpen;

    [ObservableProperty]
    private string _paidChoiceText = string.Empty;

    [ObservableProperty]
    private string _keepAsCreditText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RefundNow))]
    private bool _keepAsCredit = true;

    public bool RefundNow
    {
        get => !KeepAsCredit;
        set => KeepAsCredit = !value;
    }

    [ObservableProperty]
    private bool _isSending;

    /// <summary>True while the note is a draft or new, so its paper can be typed on.</summary>
    public bool IsEditing => !IsViewOnly;

    /// <summary>Set by the Credit notes tab's Download, so the PDF is saved as soon as the note is shown.</summary>
    public bool DownloadWhenShown { get; set; }

    public string PdfFileName => (_note?.Number is { Length: > 0 } number ? number : Title).Replace('/', '-');

    /// <summary>The note being edited or shown, for tests.</summary>
    public CorrectionNote? Note => _note;

    partial void OnIsViewOnlyChanged(bool value) => OnPropertyChanged(nameof(IsEditing));

    /// <summary>Opens a new credit or debit note against a sent invoice. Returns false when the invoice can't have one.</summary>
    public bool OpenNew(string invoiceId, DocumentKind kind)
    {
        if (App.CompanyManager?.CompanyData is not { } data || data.GetInvoice(invoiceId) is not { } invoice || !CorrectionNotes.CanCorrect(data, invoice))
            return false;
        _data = data;
        _invoice = invoice;
        _stored = null;
        _note = CorrectionNotes.Start(data, invoice, kind, DateTime.Today);
        Show(viewOnly: false);
        return true;
    }

    /// <summary>Opens a saved note: a draft to carry on editing, anything else to look at.</summary>
    public bool OpenExisting(string noteId)
    {
        if (App.CompanyManager?.CompanyData is not { } data || CorrectionNotes.All(data).FirstOrDefault(n => n.Id == noteId) is not { } note
            || data.GetInvoice(note.InvoiceId) is not { } invoice)
            return false;
        _data = data;
        _invoice = invoice;
        _stored = note;
        _note = note.Clone();
        Show(viewOnly: note.Status != CorrectionNoteStatus.Draft);
        return true;
    }

    private void Show(bool viewOnly)
    {
        var note = _note!;
        IsViewOnly = viewOnly;
        IsDebitNote = note.Kind == DocumentKind.DebitNote;
        Title = note.Status == CorrectionNoteStatus.Draft && _stored == null
            ? IsDebitNote ? "New Debit Note".Translate() : "New Credit Note".Translate()
            : (IsDebitNote ? "Debit note {0}" : "Credit note {0}").TranslateFormat(note.Number);
        _sources = CorrectionNotes.Lines(_data!, _invoice!, note.Id);
        NoteOriginalNumber = _invoice!.InvoiceNumber;
        NoteOriginalDate = DateFormatService.Format(_invoice.IssueDate);
        NoteOriginalParty = $"{_data!.GetCustomer(_invoice.CustomerId)?.Name} · {Money(_invoice.Total)}";

        NoteReasons.Clear();
        foreach (var reason in IsDebitNote
                     ? new[] { GstNoteReason.PriceIncreased, GstNoteReason.Mistake, GstNoteReason.Other }
                     : [GstNoteReason.GoodsReturned, GstNoteReason.PriceReduced, GstNoteReason.Mistake, GstNoteReason.ServiceNotGiven, GstNoteReason.Other])
            NoteReasons.Add(new GstNoteReasonOption(reason, CorrectionNotes.ReasonText(new CorrectionNote { Reason = reason }).Translate()));
        _loading = true;
        NoteReason = NoteReasons.FirstOrDefault(r => r.Reason == note.Reason) ?? NoteReasons[0];
        OtherReason = note.OtherReason ?? string.Empty;
        PutBackInStock = note.PutBackInStock;
        NoteDate = new DateTimeOffset(note.Date);
        _loading = false;
        HasStockLines = _invoice.LineItems.Any(l => InventoryStockService.TracksStock(_data, l));
        ValidationMessage = string.Empty;
        IsPaidChoiceOpen = false;
        Refigure();
        Render();
        IsOpen = true;
    }

    private bool _loading;

    partial void OnNoteReasonChanged(GstNoteReasonOption? value)
    {
        if (_loading || _note == null || value == null) return;
        _note.Reason = value.Reason;
        Render();
    }

    partial void OnOtherReasonChanged(string value)
    {
        if (_loading || _note == null) return;
        _note.OtherReason = value;
    }

    partial void OnPutBackInStockChanged(bool value)
    {
        if (_loading || _note == null) return;
        _note.PutBackInStock = value;
    }

    partial void OnNoteDateChanged(DateTimeOffset? value)
    {
        if (_loading || _note == null || value == null) return;
        _note.Date = value.Value.Date;
        Refigure();
        Render();
    }

    /// <summary>Takes in a quantity or amount typed on the paper.</summary>
    public void ApplyPaperEdit(string field, int? index, string value)
    {
        if (_note == null || IsViewOnly || index is not { } i || i < 0 || i >= _note.Lines.Count) return;
        var number = decimal.TryParse(value.Replace(",", "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? Math.Max(0m, parsed) : 0m;
        var line = _note.Lines[i];
        var source = line.LineIndex < _sources.Count ? _sources[line.LineIndex] : null;
        switch (field)
        {
            case "quantity":
                line.Quantity = number;
                line.Taxable = source == null ? 0m
                    : !IsDebitNote && number == source.QuantityLeft ? source.TaxableLeft
                    : Math.Round(number * source.UnitTaxable, 2, MidpointRounding.AwayFromZero);
                break;
            case "amount":
                line.Taxable = Math.Round(number, 2, MidpointRounding.AwayFromZero);
                break;
            default:
                return;
        }
        Refigure();
    }

    private void Refigure()
    {
        if (_note == null || _data == null || _invoice == null) return;
        _note.WithoutGst = !CorrectionNotes.ReducesGst(_data, _invoice, _note.Kind, _note.Date);
        CorrectionNotes.Figure(_data, _invoice, _note, Template().RoundToWholeRupees, _rules);
        GstNotice = _note.WithoutGst
            ? "GST can no longer be reduced for invoices from {0}. This note will reduce what they owe, but not your GST.".TranslateFormat(CorrectionNotes.YearLabel(_invoice))
            : string.Empty;
        var effect = CorrectionNotes.Effect(_data, _invoice, _note);
        var party = _data.GetCustomer(_invoice.CustomerId)?.Name ?? string.Empty;
        NoteEffect = (IsDebitNote ? "This raises what {0} owes from {1} to {2}." : "This reduces what {0} owes from {1} to {2}.")
            .TranslateFormat(party, Money(effect.OwedBefore), Money(effect.OwedAfter));
        if (HasValidationMessage)
            ValidationMessage = Problem() ?? string.Empty;
    }

    /// <summary>Draws the paper again from the note, as when it opens.</summary>
    public void RedrawPaper() => Render();

    private void Render()
    {
        if (_note == null || _data == null || _invoice == null) return;
        var shown = _note;
        if (_note.Series == null)
        {
            shown = _note.Clone();
            shown.Number = shown.Id = CorrectionNotes.PeekNumber(_data, _note.Kind, _note.Date);
        }
        if (CorrectionNotes.Document(_data, shown, editing: !IsViewOnly, _rules) is not { } document)
            return;
        var html = new InvoiceHtmlRenderer(_rules).RenderInvoice(document.Invoice, Template(), _data,
            CurrencyInfo.GetSymbol(document.Invoice.OriginalCurrency), editable: !IsViewOnly, india: document.India);
        if (!IsViewOnly)
        {
            var script = CorrectionNotes.EditorScript(_data, _invoice, _note, Template().RoundToWholeRupees);
            var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            html = end < 0 ? html + script : html.Insert(end, script);
        }
        PreviewHtml = html;
    }

    private InvoiceTemplate Template() => InvoiceTemplateFactory.TemplateOf(_invoice!, _data!);

    private string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, string.IsNullOrEmpty(_invoice?.OriginalCurrency) ? "INR" : _invoice.OriginalCurrency);

    /// <summary>What stops the note being saved, or null.</summary>
    private string? Problem()
    {
        if (_note == null) return null;
        if (!_note.Lines.Any(l => l.Taxable > 0))
            return IsDebitNote ? "Type how many or how much to add on at least one line.".Translate()
                : "Type how many or how much to credit on at least one line.".Translate();
        if (!IsDebitNote)
        {
            foreach (var (line, row) in _note.Lines.Select((l, row) => (l, row + 1)))
            {
                if (line.LineIndex >= _sources.Count) continue;
                var source = _sources[line.LineIndex];
                if (line.Quantity > source.QuantityLeft)
                    return "Line {0} has only {1} left to credit.".TranslateFormat(row, source.QuantityLeft.ToString("0.###", CultureInfo.InvariantCulture));
                if (line.Taxable > source.TaxableLeft)
                    return "Line {0} has only {1} left to credit.".TranslateFormat(row, Money(source.TaxableLeft));
            }
        }
        if (_note.Reason == GstNoteReason.Other && string.IsNullOrWhiteSpace(_note.OtherReason))
            return "Type the reason to print on the note.".Translate();
        return FiledPeriodText.FormError(_data, NoteDate);
    }

    private bool Check()
    {
        ValidationMessage = Problem() ?? string.Empty;
        return !HasValidationMessage;
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        IsPaidChoiceOpen = false;
        DownloadWhenShown = false;
        PreviewHtml = string.Empty;
    }

    /// <summary>Closes the window without saving the note, and lets go of the company and invoice it was opened on.</summary>
    public void CloseForCompanyChange()
    {
        Close();
        _data = null;
        _invoice = null;
        _note = null;
        _stored = null;
        _sources = [];
    }

    /// <summary>Saves the note as a draft under its number, changing nothing in the books.</summary>
    [RelayCommand]
    private async Task SaveAsDraft()
    {
        if (_note == null || _data == null || IsViewOnly || !Check()) return;
        var data = _data;
        if (_stored == null)
        {
            var note = _note;
            CorrectionNotes.AddDraft(data, note);
            App.UndoRedoManager.RecordAction(new GuardedDelegateAction(
                $"Add note '{note.Number}'",
                () =>
                {
                    if (note.Status != CorrectionNoteStatus.Draft) return Refuse(undoing: true);
                    data.CorrectionNotes?.Remove(note);
                    new DocumentNumbering(data).Release(note.Series!);
                    return Changed(data);
                },
                () =>
                {
                    if (CorrectionNotes.All(data).Any(n => n.Number == note.Number)) return Refuse(undoing: false);
                    (data.CorrectionNotes ??= []).Add(note);
                    return Changed(data);
                }));
        }
        else
        {
            var stored = _stored;
            var before = stored.Clone();
            stored.Take(_note);
            var after = stored.Clone();
            HistoryFields.CorrectionNote.Note(before, after);
            App.UndoRedoManager.RecordAction(new GuardedDelegateAction(
                $"Edit note '{stored.Number}'",
                () =>
                {
                    if (stored.Status != CorrectionNoteStatus.Draft) return Refuse(undoing: true);
                    stored.Take(before);
                    return Changed(data);
                },
                () =>
                {
                    if (stored.Status != CorrectionNoteStatus.Draft) return Refuse(undoing: false);
                    stored.Take(after);
                    return Changed(data);
                }));
        }
        Changed(data);
        Close();
        await SaveCompanyAsync();
    }

    /// <summary>Issues the note and emails it to the customer. A credit note on an invoice already paid first asks what happens to the money.</summary>
    [RelayCommand]
    private async Task CreateAndSend()
    {
        if (_note == null || _data == null || _invoice == null || IsViewOnly || !Check()) return;
        if (!IsDebitNote && !IsPaidChoiceOpen && CorrectionNotes.Effect(_data, _invoice, _note).AlreadyPaid is > 0 and var paid)
        {
            var party = _data.GetCustomer(_invoice.CustomerId)?.Name ?? string.Empty;
            PaidChoiceText = "{0} has already paid this invoice.".TranslateFormat(party);
            KeepAsCreditText = "Keep {0} as credit for their next invoice".TranslateFormat(Money(paid));
            KeepAsCredit = true;
            IsPaidChoiceOpen = true;
            return;
        }
        IsPaidChoiceOpen = false;
        _note.Settlement = KeepAsCredit ? CorrectionNoteSettlement.KeepAsCredit : CorrectionNoteSettlement.RefundNow;

        var data = _data;
        var invoice = _invoice;
        // A portal payment is paid back through its provider, so the refund window opens once the note is issued.
        var refundOnline = _note.Settlement == CorrectionNoteSettlement.RefundNow && CorrectionNotes.Effect(data, invoice, _note).AlreadyPaid > 0
                           && CorrectionNotes.PaidOnline(data, invoice);
        var target = _stored ?? _note;
        var before = _stored?.Clone();
        var history = HistoryFields.CorrectionNote.Capture(before ?? target);
        if (_stored != null)
            _stored.Take(_note);
        var issue = CorrectionNotes.Issue(data, invoice, target);
        var after = target.Clone();
        HistoryFields.CorrectionNote.Note(history, after);
        App.UndoRedoManager.RecordAction(new GuardedDelegateAction(
            $"Issue note '{target.Number}'",
            () =>
            {
                if (CorrectionNotes.CannotCancel(data, target) is { } why)
                {
                    App.AddNotification("Cannot undo".Translate(), why.Translate(), NotificationType.Warning);
                    return false;
                }
                issue.Undo();
                if (before != null) target.Take(before);
                return Changed(data);
            },
            () =>
            {
                if (!issue.Redo()) return Refuse(undoing: false);
                target.Take(after);
                return Changed(data);
            }));
        Changed(data);

        Close();
        await SaveCompanyAsync();
        await SendAsync(data, target);
        if (refundOnline && App.RefundModalsViewModel is { } refunds)
            await refunds.OpenForInvoiceAsync(data, invoice, onClosed: () => NoteSaved?.Invoke(this, EventArgs.Empty),
                reason: "Credit note {0}".TranslateFormat(target.Number));
    }

    [RelayCommand]
    private void CancelPaidChoice() => IsPaidChoiceOpen = false;

    [RelayCommand]
    private Task ConfirmPaidChoice() => CreateAndSend();

    /// <summary>Emails an issued note to the customer, saying why when it can't.</summary>
    public async Task<bool> SendAsync(CompanyData data, CorrectionNote note)
    {
        var invoice = data.GetInvoice(note.InvoiceId);
        var customer = invoice == null ? null : data.GetCustomer(invoice.CustomerId);
        if (invoice == null || string.IsNullOrWhiteSpace(customer?.Email))
        {
            App.AddNotification((note.Kind == DocumentKind.DebitNote ? "Debit note saved" : "Credit note saved").Translate(),
                "{0} has no email address, so the note was not sent.".TranslateFormat(customer?.Name ?? string.Empty), NotificationType.Warning);
            return false;
        }
        if (CorrectionNotes.Document(data, note, editing: false, _rules) is not { } document)
            return false;

        string failure;
        try
        {
            using var email = new InvoiceEmailService();
            var subject = (note.Kind == DocumentKind.DebitNote ? "Debit note {0} from {1}" : "Credit note {0} from {1}")
                .TranslateFormat(note.Number, data.Settings.Company.Name);
            var response = await email.SendInvoiceAsync(document.Invoice, InvoiceTemplateFactory.TemplateOf(invoice, data), data,
                data.Settings.InvoiceEmail, CurrencyInfo.GetSymbol(document.Invoice.OriginalCurrency), india: document.India, subject: subject);
            failure = response.Success ? string.Empty : response.Message;
        }
        catch (Exception ex)
        {
            failure = ErrorText.For(ex);
        }

        if (failure.Length > 0)
        {
            App.AddNotification("Note not sent".Translate(), failure.Translate(), NotificationType.Warning);
            return false;
        }
        note.SentAt = DateTime.UtcNow;
        App.CompanyManager?.MarkChangedWithoutUndo();
        App.AddNotification((note.Kind == DocumentKind.DebitNote ? "Debit note sent" : "Credit note sent").Translate(),
            "{0} was sent to {1}.".TranslateFormat(note.Number, customer!.Email!));
        return true;
    }

    private bool Changed(CompanyData data)
    {
        data.MarkAsModified();
        NoteSaved?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private static bool Refuse(bool undoing)
    {
        App.AddNotification((undoing ? "Cannot undo" : "Cannot redo").Translate(),
            "This note has changed since, so this step can no longer be undone.".Translate(), NotificationType.Warning);
        return false;
    }

    private static async Task SaveCompanyAsync()
    {
        if (App.CompanyManager == null) return;
        App.SuppressNextSavedFeedback();
        try { await App.CompanyManager.SaveCompanyAsync(); }
        catch (Exception ex) { App.ReportInvoiceSaveFailure(ex); }
    }

    // The note's paper only takes quantities and amounts; everything else comes from the invoice.
    public void ToggleTotalsMode(string which) { }
    public void SelectProductForLine(int index, string productId) { }
    public void CreateProductForLine(int index) { }
    public void AddLineFromPaper() { }
    public void RemoveLineFromPaper(int index) { }
    public void SelectCustomerFromPaper(string customerId) { }
    public void CreateCustomerFromPaper() { }
    public void SetDateFromPaper(string field, string iso) { }
    public void SetLogoFromPaper(string base64) { }
    public void DeleteLogoFromPaper() { }
    public void SelectTaxCodeForLine(int index, string codeId) { }
    public void CreateTaxCodeForLine(int index) { }
}
