using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Incoming;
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
    /// <summary>Hands a buyer status to the company's platform; until its client is built the status is kept on the invoice.</summary>
    internal Func<CompanyData, IncomingEInvoice, FrenchStatusEvent, Task<bool>> SendFrenchStatus { get; set; } = (_, _, _) => Task.FromResult(true);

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

    private int _frenchReasonCode;

    // The reasons in the owner's words; the platform client maps each to the reason code of the DGFiP external specifications.
    private static readonly IReadOnlyList<FrenchReasonChoice> RefusalReasons =
    [
        new("duplicate", "You already received this invoice"),
        new("wrong-recipient", "It isn't addressed to your business"),
        new("no-order", "No order of yours matches it"),
        new("wrong-amount", "Prices or amounts are wrong"),
        new("not-delivered", "What it bills wasn't delivered"),
        new("other", "Another reason")
    ];

    private static readonly IReadOnlyList<FrenchReasonChoice> DisputeReasons =
    [
        new("wrong-amount", "Prices or amounts are wrong"),
        new("wrong-quantity", "Quantities don't match what arrived"),
        new("not-delivered", "What it bills wasn't delivered"),
        new("other", "Another reason")
    ];

    private static readonly IReadOnlyList<FrenchReasonChoice> SuspensionReasons =
    [
        new("missing-proof", "A delivery note or proof of the work is missing"),
        new("missing-order", "Your order number is missing"),
        new("other", "Something else is missing")
    ];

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
        foreach (var reason in code switch { FrenchStatuses.Refused => RefusalReasons, FrenchStatuses.Disputed => DisputeReasons, _ => SuspensionReasons })
            FrenchReasons.Add(reason with { Text = reason.Text.Translate() });
        SelectedFrenchReason = FrenchReasons[0];
        FrenchReasonNote = string.Empty;
        IsFrenchReasonOpen = true;
    }

    [RelayCommand]
    private void CancelFrenchReason() => IsFrenchReasonOpen = false;

    [RelayCommand]
    private Task SendFrenchReason() => SendFrenchAsync(_frenchReasonCode, SelectedFrenchReason?.Text, string.IsNullOrWhiteSpace(FrenchReasonNote) ? null : FrenchReasonNote.Trim());

    private async Task SendFrenchAsync(int code, string? reason, string? note)
    {
        if (SelectedRow?.Item is not { France: { } track } item || _data() is not { } data)
            return;
        var status = new FrenchStatusEvent { Code = code, At = Now(), By = FrenchStatusParty.Buyer, Reason = reason, Note = note };
        if (!await SendFrenchStatus(data, item, status))
        {
            PanelProblem = "Couldn't reach your platform. Try again in a moment.".Translate();
            return;
        }
        track.Events.Add(status);
        if (code == FrenchStatuses.Refused)
        {
            item.Status = IncomingEInvoiceStatus.Rejected;
            item.RejectedReason = reason;
        }
        else if (code is FrenchStatuses.Disputed or FrenchStatuses.Suspended && item.Status == IncomingEInvoiceStatus.New)
            item.Status = IncomingEInvoiceStatus.NeedsALook;
        MarkChanged(false);
        Refresh();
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
