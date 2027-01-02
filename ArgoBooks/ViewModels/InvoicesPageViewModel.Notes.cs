using System.Collections.ObjectModel;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Invoices page's credit and debit notes: the row actions that start one, and the Credit notes tab that lists them.</summary>
public partial class InvoicesPageViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsInvoiceTable))]
    private bool _isCreditNotesTab;

    [ObservableProperty]
    private bool _showsCreditNotesTab;

    [ObservableProperty]
    private string _notesEmptyMessage = string.Empty;

    /// <summary>The invoice table shows on every tab but Recurring and Credit notes.</summary>
    public bool ShowsInvoiceTable => !IsRecurringTab && !IsCreditNotesTab;

    partial void OnIsRecurringTabChanged(bool value) => OnPropertyChanged(nameof(ShowsInvoiceTable));

    public ObservableCollection<GstNoteDisplayItem> Notes { get; } = [];

    public GstNotesTableColumnWidths NotesColumnWidths { get; } = new();

    private void LoadNotes()
    {
        var data = App.CompanyManager?.CompanyData;
        var india = data != null && IndiaCompany.Is(data) && IndiaCompany.GstRegistration(data) != null;
        ShowsCreditNotesTab = india || EInvoiceAttention.Shows(data);
        ColumnWidths.ShowNoteButtons(india);
        NotesEmptyMessage = india
            ? "Make one from a sent invoice with the Credit note or Debit note button.".Translate()
            : "Make one from an invoice the tax system holds with the Correct button.".Translate();
        var rows = data == null ? [] : CorrectionNotes.All(data)
            .OrderByDescending(n => n.Date).ThenByDescending(n => n.Number)
            .Select(n => new GstNoteDisplayItem
            {
                Id = n.Id,
                Number = n.Number,
                KindText = (n.Kind == DocumentKind.DebitNote ? "Debit note" : "Credit note").Translate(),
                CustomerName = data.GetCustomer(n.CustomerId)?.Name ?? "Unknown Customer".Translate(),
                AgainstInvoice = data.GetInvoice(n.InvoiceId)?.InvoiceNumber ?? n.InvoiceId,
                DateFormatted = DateFormatService.Format(n.Date),
                AmountFormatted = CurrencyInfo.FormatAmount(n.Total, data.GetInvoice(n.InvoiceId)?.OriginalCurrency ?? "INR"),
                Status = n.Status,
                IsEInvoice = n.Correction != null || n.EInvoice != null,
                HasFile = EInvoiceDetailsModalViewModel.DownloadOf(n.EInvoice) != null,
                StatusDisplay = n.Status switch
                {
                    CorrectionNoteStatus.Draft => "Draft".Translate(),
                    CorrectionNoteStatus.Cancelled => "Cancelled".Translate(),
                    _ when n.EInvoice is { } record => EInvoiceTexts.ListStatus(record, data.GetCustomer(n.CustomerId)),
                    _ => n.SentAt != null ? "Sent".Translate() : "Issued".Translate()
                }
            });
        Notes.Clear();
        foreach (var row in rows)
            Notes.Add(row);
    }

    private void OnNoteSaved(object? sender, EventArgs e) => LoadInvoices();

    [RelayCommand]
    private void NewCreditNote(InvoiceDisplayItem? item)
    {
        if (item != null && !IsSampleCompany)
            App.GstNoteModalViewModel?.OpenNew(item.Id, DocumentKind.CreditNote);
    }

    [RelayCommand]
    private void NewDebitNote(InvoiceDisplayItem? item)
    {
        if (item != null && !IsSampleCompany)
            App.GstNoteModalViewModel?.OpenNew(item.Id, DocumentKind.DebitNote);
    }

    [RelayCommand]
    private void ViewNote(GstNoteDisplayItem? item)
    {
        if (item == null) return;
        if (item.IsEInvoice && App.CompanyManager?.CompanyData is { } data && CorrectionNotes.All(data).FirstOrDefault(n => n.Id == item.Id) is { } note)
        {
            if (note.Status == CorrectionNoteStatus.Draft || note.EInvoice == null)
                App.EInvoiceCorrectionModalViewModel?.OpenNote(note);
            else
                App.EInvoiceDetailsModalViewModel?.Open(note);
            return;
        }
        App.GstNoteModalViewModel?.OpenExisting(item.Id);
    }

    [RelayCommand]
    private async Task DownloadNote(GstNoteDisplayItem? item)
    {
        if (item == null) return;
        if (item.IsEInvoice)
        {
            if (App.CompanyManager?.CompanyData is { } data && CorrectionNotes.All(data).FirstOrDefault(n => n.Id == item.Id) is { EInvoice: { } record }
                && App.EInvoiceDetailsModalViewModel is { } details)
                await details.SaveFileAsync(record);
            return;
        }
        if (App.GstNoteModalViewModel is not { } notes) return;
        notes.DownloadWhenShown = true;
        if (!notes.OpenExisting(item.Id))
            notes.DownloadWhenShown = false;
    }

    /// <summary>Emails the note to the customer again.</summary>
    [RelayCommand]
    private async Task ShareNote(GstNoteDisplayItem? item)
    {
        if (item == null || IsSampleCompany || App.CompanyManager?.CompanyData is not { } data
            || CorrectionNotes.All(data).FirstOrDefault(n => n.Id == item.Id) is not { Status: CorrectionNoteStatus.Issued } note
            || App.GstNoteModalViewModel is not { } notes)
            return;
        var email = data.GetCustomer(note.CustomerId)?.Email;
        if (!string.IsNullOrWhiteSpace(email)
            && !await App.ConfirmDialogAsync("Send note".Translate(), "Send {0} to {1}?".TranslateFormat(note.Number, email), "Send".Translate(), "Cancel".Translate()))
            return;
        if (await notes.SendAsync(data, note))
            LoadNotes();
    }

    /// <summary>Cancels an issued note, which keeps its number, or takes out a draft.</summary>
    [RelayCommand]
    private async Task DeleteNote(GstNoteDisplayItem? item)
    {
        if (item == null || IsSampleCompany || App.CompanyManager?.CompanyData is not { } data
            || CorrectionNotes.All(data).FirstOrDefault(n => n.Id == item.Id) is not { } note || note.Status == CorrectionNoteStatus.Cancelled)
            return;
        if (note.EInvoice != null && note.Status == CorrectionNoteStatus.Issued)
        {
            await App.ShowWarningDialogAsync("Cannot cancel".Translate(),
                "{0} has {1}, so it stays as it is. Change it with another corrective invoice.".TranslateFormat(EInvoiceCountries.SystemName(note.EInvoice.Country), note.Number));
            return;
        }
        if (CorrectionNotes.CannotCancel(data, note) is { } why)
        {
            await App.ShowErrorDialogAsync("Cannot cancel".Translate(), why.Translate());
            return;
        }
        var draft = note.Status == CorrectionNoteStatus.Draft;
        if (!await App.ConfirmDialogAsync(
                (draft ? "Delete draft" : "Cancel note").Translate(),
                (draft ? "Delete the draft {0}?" : "Cancel {0}? It keeps its number, and what it changed comes off your books.").TranslateFormat(note.Number),
                (draft ? "Delete" : "Cancel note").Translate(), "Keep".Translate()))
            return;

        var status = note.Status;
        var history = HistoryFields.CorrectionNote.Capture(note);
        var undo = draft ? CorrectionNotes.DeleteDraft(data, note) : CorrectionNotes.Cancel(data, note);
        if (draft)
            HistoryFields.Note(HistoryFields.OneChange("Status", HistoryFields.Words(status), "Deleted"));
        else
            HistoryFields.CorrectionNote.Note(history, note);
        App.UndoRedoManager.RecordAction(new GuardedDelegateAction(
            $"Cancel note '{note.Number}'",
            () =>
            {
                undo();
                data.MarkAsModified();
                LoadInvoices();
                return true;
            },
            () =>
            {
                if (note.Status != status)
                    return false;
                undo = draft ? CorrectionNotes.DeleteDraft(data, note) : CorrectionNotes.Cancel(data, note);
                data.MarkAsModified();
                LoadInvoices();
                return true;
            }));
        data.MarkAsModified();
        LoadInvoices();
    }
}

/// <summary>A row of the Credit notes tab.</summary>
public class GstNoteDisplayItem
{
    public string Id { get; init; } = string.Empty;
    public string Number { get; init; } = string.Empty;
    public string KindText { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public string AgainstInvoice { get; init; } = string.Empty;
    public string DateFormatted { get; init; } = string.Empty;
    public string AmountFormatted { get; init; } = string.Empty;
    public CorrectionNoteStatus Status { get; init; }
    public string StatusDisplay { get; init; } = string.Empty;
    public bool IsIssued => Status == CorrectionNoteStatus.Issued;
    public bool IsCancelled => Status == CorrectionNoteStatus.Cancelled;

    /// <summary>A corrective document that goes through e-invoicing rather than an Indian GST note.</summary>
    public bool IsEInvoice { get; init; }

    public bool HasFile { get; init; }
    public bool CanShare => IsIssued && !IsEInvoice;
    public bool CanDownload => !IsEInvoice || HasFile;

    /// <summary>An issued corrective document stays with the tax system, so only a draft can be thrown away.</summary>
    public bool CanDelete => IsEInvoice ? Status == CorrectionNoteStatus.Draft : !IsCancelled;
    public string DeleteTip => Status == CorrectionNoteStatus.Draft ? "Delete".Translate() : "Cancel note".Translate();
}
