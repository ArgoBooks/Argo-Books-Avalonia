using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A status the owner can set on a supplier's invoice, as a button in the side panel.</summary>
public sealed record FrenchBuyerChoice(int Code, string Text, bool IsDanger);

/// <summary>A reason the owner gives with a refusal, dispute or suspension; the platform sends its code.</summary>
public sealed record FrenchReasonChoice(string Code, string Text)
{
    public override string ToString() => Text;
}

/// <summary>The incoming window's French parts: each supplier invoice's statuses, and the ones the owner sends back as the buyer.</summary>
public partial class IncomingEInvoicesModalViewModel
{
    /// <summary>Hands a buyer status to the company's platform; null once it went, else the words for why not. Tests put a stand-in here.</summary>
    internal Func<CompanyData, IncomingEInvoice, FrenchStatusEvent, Task<string?>> SendFrenchStatus { get; set; } =
        (data, item, status) => FrenchPlatformActions.SendStatusAsync(data, item.France!, status, item.Currency);

    [ObservableProperty]
    private bool _showFrenchStatus;

    [ObservableProperty]
    private string _frenchStatusName = string.Empty;

    [ObservableProperty]
    private string _frenchStatusMeaning = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFrenchOk), nameof(IsFrenchWaiting), nameof(IsFrenchFailed))]
    private EInvoiceChip _frenchChip;

    public bool IsFrenchOk => FrenchChip == EInvoiceChip.Ok;
    public bool IsFrenchWaiting => FrenchChip == EInvoiceChip.Waiting;
    public bool IsFrenchFailed => FrenchChip == EInvoiceChip.Failed;

    public ObservableCollection<EInvoiceHistoryRow> FrenchHistory { get; } = [];

    public ObservableCollection<FrenchBuyerChoice> FrenchChoices { get; } = [];

    [ObservableProperty]
    private bool _hasFrenchChoices;

    [ObservableProperty]
    private string _frenchChoicesHint = string.Empty;

    [ObservableProperty]
    private bool _isFrenchReasonOpen;

    [ObservableProperty]
    private string _frenchReasonHeading = string.Empty;

    [ObservableProperty]
    private string _frenchReasonHint = string.Empty;

    [ObservableProperty]
    private string _frenchReasonButton = string.Empty;

    public ObservableCollection<FrenchReasonChoice> FrenchReasons { get; } = [];

    [ObservableProperty]
    private FrenchReasonChoice? _selectedFrenchReason;

    [ObservableProperty]
    private string _frenchReasonNote = string.Empty;

    /// <summary>True when the invoice being refused is already in the books as an expense, which the reason panel warns about.</summary>
    [ObservableProperty]
    private bool _hasRefusedExpense;

    [ObservableProperty]
    private string _refusedExpenseText = string.Empty;

    /// <summary>True when Argo made the expense from this invoice, so refusing it can take the expense off again.</summary>
    [ObservableProperty]
    private bool _canRemoveRefusedExpense;

    [ObservableProperty]
    private bool _removeRefusedExpense;

    [ObservableProperty]
    private string _removeRefusedExpenseText = string.Empty;

    private int _frenchReasonCode;

    private void FillFrench(CompanyData data, IncomingEInvoice item)
    {
        ShowFrenchStatus = item.Country == EInvoiceCountry.France && item.France != null;
        FrenchHistory.Clear();
        FrenchChoices.Clear();
        IsFrenchReasonOpen = false;
        HasFrenchChoices = false;
        if (!ShowFrenchStatus || item.France is not { } track)
            return;

        var latest = track.Latest;
        FrenchStatusName = latest == null ? string.Empty : FrenchStatuses.Name(latest.Code);
        FrenchStatusMeaning = latest == null ? string.Empty : BuyerMeaning(latest.Code, item.SupplierName);
        FrenchChip = latest?.Code switch
        {
            FrenchStatuses.Refused => EInvoiceChip.Failed,
            FrenchStatuses.Disputed or FrenchStatuses.Suspended => EInvoiceChip.Waiting,
            FrenchStatuses.MadeAvailable => EInvoiceChip.Neutral,
            _ => EInvoiceChip.Ok
        };
        foreach (var status in track.Events.OrderByDescending(e => e.At).ThenByDescending(e => e.Code))
        {
            var text = $"{status.Code} {FrenchStatuses.Name(status.Code)}";
            if (status.Reason is { } reason)
                text += " · " + reason;
            var failed = status.Code is FrenchStatuses.Refused or FrenchStatuses.Disputed;
            FrenchHistory.Add(new EInvoiceHistoryRow(EInvoiceTexts.HistoryTime(status.At),
                status.By == FrenchStatusParty.Buyer ? "{0}, sent by you".TranslateFormat(text) : text,
                failed ? Core.EInvoicing.Records.EInvoiceHistoryState.Failed : Core.EInvoicing.Records.EInvoiceHistoryState.Done));
        }

        if (track.Has(FrenchStatuses.Refused) || track.Has(FrenchStatuses.PaymentSent))
            return;
        void Choice(int code, string text, bool danger = false)
        {
            if (latest?.Code != code && (!track.Has(code) || code is FrenchStatuses.Disputed or FrenchStatuses.Suspended))
                FrenchChoices.Add(new FrenchBuyerChoice(code, text, danger));
        }
        if (!track.Has(FrenchStatuses.Approved))
        {
            Choice(FrenchStatuses.Approved, "Approve".Translate());
            Choice(FrenchStatuses.Disputed, "Dispute".Translate());
            Choice(FrenchStatuses.Suspended, "Ask for a document".Translate());
            Choice(FrenchStatuses.Refused, "Refuse".Translate(), danger: true);
        }
        HasFrenchChoices = FrenchChoices.Count > 0;
        FrenchChoicesHint = item.Status == IncomingEInvoiceStatus.New
            ? "Adding it as an expense tells {0} you have taken it on (Prise en charge). Paying it from Argo sends Paiement transmis.".TranslateFormat(item.SupplierName)
            : "Paying it from Argo tells {0} the payment is on its way (Paiement transmis).".TranslateFormat(item.SupplierName);
    }

    private static string BuyerMeaning(int code, string supplier) => code switch
    {
        FrenchStatuses.MadeAvailable => "It reached you through your platform. {0} sees that it was delivered.".TranslateFormat(supplier),
        FrenchStatuses.TakenOn => "You told {0} you are dealing with it.".TranslateFormat(supplier),
        FrenchStatuses.Approved => "You approved it for payment, and {0} can see that.".TranslateFormat(supplier),
        FrenchStatuses.Disputed => "You disputed it. Sort it out with {0}, then approve or refuse it.".TranslateFormat(supplier),
        FrenchStatuses.Suspended => "You asked {0} for something before you can pay it.".TranslateFormat(supplier),
        FrenchStatuses.Refused => "You refused it, and the tax administration was told. {0} has to issue a new invoice.".TranslateFormat(supplier),
        FrenchStatuses.PaymentSent => "You told {0} the payment is on its way.".TranslateFormat(supplier),
        _ => FrenchStatuses.Find(code)?.Meaning.Translate() ?? string.Empty
    };

    [RelayCommand]
    private async Task SetFrenchStatus(FrenchBuyerChoice? choice)
    {
        if (choice == null)
            return;
        if (choice.Code is FrenchStatuses.Refused or FrenchStatuses.Disputed or FrenchStatuses.Suspended)
        {
            OpenFrenchReason(choice.Code);
            return;
        }
        await SendFrenchAsync(choice.Code, null, null);
    }

    public void OpenFrenchReason(int code)
    {
        var supplier = SelectedRow?.Item.SupplierName ?? string.Empty;
        _frenchReasonCode = code;
        (FrenchReasonHeading, FrenchReasonHint, FrenchReasonButton) = code switch
        {
            FrenchStatuses.Refused => ("Refuse this invoice (Refusée)".Translate(),
                "{0} and the tax administration are told, with your reason. A refusal is final, so {0} issues a new invoice if one is owed.".TranslateFormat(supplier),
                "Refuse".Translate()),
            FrenchStatuses.Disputed => ("Dispute this invoice (En litige)".Translate(),
                "{0} is told what is wrong. Once you agree, approve or refuse it.".TranslateFormat(supplier), "Dispute".Translate()),
            _ => ("Ask for a document (Suspendue)".Translate(),
                "{0} is told what you need, such as a delivery note, before you pay.".TranslateFormat(supplier), "Send".Translate())
        };
        FrenchReasons.Clear();
        foreach (var reason in Core.EInvoicing.French.FrenchReasons.For(code))
            FrenchReasons.Add(new FrenchReasonChoice(reason.Code, reason.Choice.Translate()));
        SelectedFrenchReason = FrenchReasons[0];
        FrenchReasonNote = string.Empty;
        ShowRefusedExpense(code == FrenchStatuses.Refused ? SelectedRow?.Item : null);
        IsFrenchReasonOpen = true;
    }

    private void ShowRefusedExpense(IncomingEInvoice? item)
    {
        var added = item is { Status: IncomingEInvoiceStatus.AddedAsExpense, ExpenseId: { } };
        HasRefusedExpense = item is { ExpenseId: { } } && (added || item.Status == IncomingEInvoiceStatus.MatchedToExpense);
        CanRemoveRefusedExpense = RemoveRefusedExpense = added;
        RefusedExpenseText = !HasRefusedExpense ? string.Empty
            : added ? "This invoice is already in your books as expense {0}. Once you refuse it, you don't owe it.".TranslateFormat(item!.ExpenseId!)
            : "This invoice is matched to expense {0}, which you entered yourself. Refusing it leaves that expense as it is, so change or delete it if you don't owe it.".TranslateFormat(item!.ExpenseId!);
        RemoveRefusedExpenseText = added ? "Also remove expense {0}".TranslateFormat(item!.ExpenseId!) : string.Empty;
    }

    [RelayCommand]
    private void CancelFrenchReason() => IsFrenchReasonOpen = false;

    [RelayCommand]
    private Task SendFrenchReason()
    {
        var note = string.IsNullOrWhiteSpace(FrenchReasonNote) ? null : FrenchReasonNote.Trim();
        if (note == null && Core.EInvoicing.French.FrenchReasons.Find(_frenchReasonCode, SelectedFrenchReason?.Code) is { NeedsNote: true })
        {
            PanelProblem = Core.EInvoicing.French.FrenchReasons.NoteNeeded.Translate();
            return Task.CompletedTask;
        }
        return SendFrenchAsync(_frenchReasonCode, SelectedFrenchReason?.Code, note);
    }

    private bool _sendingFrench;

    // The status keeps the reason's official code and French label, which is what the supplier reads on their side.
    private async Task SendFrenchAsync(int code, string? reasonCode, string? note)
    {
        if (_sendingFrench || SelectedRow?.Item is not { France: { } track } item || _data() is not { } data)
            return;
        var reason = Core.EInvoicing.French.FrenchReasons.Label(reasonCode);
        var status = new FrenchStatusEvent { Code = code, At = Now(), By = FrenchStatusParty.Buyer, Reason = reason, ReasonCode = reasonCode, Note = note };
        PanelProblem = null;
        _sendingFrench = true;
        try
        {
            if (await SendFrenchStatus(data, item, status) is { } problem)
            {
                PanelProblem = problem.Translate();
                return;
            }
        }
        finally
        {
            _sendingFrench = false;
        }
        track.Events.Add(status);
        var removeExpense = code == FrenchStatuses.Refused && CanRemoveRefusedExpense && RemoveRefusedExpense;
        if (code == FrenchStatuses.Refused)
        {
            item.Status = IncomingEInvoiceStatus.Rejected;
            item.RejectedReason = reason;
        }
        else if (code is FrenchStatuses.Disputed or FrenchStatuses.Suspended && item.Status == IncomingEInvoiceStatus.New)
            item.Status = IncomingEInvoiceStatus.NeedsALook;
        MarkChanged(false);
        if (removeExpense && RemoveExpenseOf(data, item))
            AfterChange();
        else
            Refresh();
    }

    // The refusal itself can't be taken back from the platforms, so the undo step holds only the expense coming off the books.
    private bool RemoveExpenseOf(CompanyData data, IncomingEInvoice item)
    {
        if (data.Expenses.FirstOrDefault(e => e.Id == item.ExpenseId) is not { } expense)
            return false;
        var receipt = expense.ReceiptId is { } receiptId ? data.Receipts.FirstOrDefault(r => r.Id == receiptId) : null;
        var expenseId = expense.Id;
        void Remove()
        {
            data.Expenses.RemoveRecord(expense);
            if (receipt != null)
                data.Receipts.RemoveRecord(receipt);
            UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
            item.ExpenseId = null;
            data.MarkAsModified();
        }
        void Restore()
        {
            data.Expenses.RestoreRecord(expense);
            if (receipt != null)
                data.Receipts.RestoreRecord(receipt);
            UsdConversion.Requeue(data, expense);
            item.ExpenseId = expenseId;
            data.MarkAsModified();
        }

        Remove();
        RecordUndo("Remove expense {0} of refused invoice {1}".TranslateFormat(expenseId, item.Number),
            () => { Restore(); AfterChange(); }, () => { Remove(); AfterChange(); });
        MarkChanged(true);
        Message = "Refused invoice {0} and removed expense {1}.".TranslateFormat(item.Number, expenseId);
        return true;
    }

    private static string? FrenchStatusText(IncomingEInvoice item) => item.Country == EInvoiceCountry.France && item.France?.Latest is { } latest
        ? item.Status switch
        {
            IncomingEInvoiceStatus.New => "New".Translate(),
            IncomingEInvoiceStatus.AddedAsExpense or IncomingEInvoiceStatus.MatchedToExpense => "Added, {0}".TranslateFormat(FrenchStatuses.Name(latest.Code)),
            _ => FrenchStatuses.Name(latest.Code)
        }
        : null;
}
