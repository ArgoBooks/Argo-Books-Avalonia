using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The correction window's part for Peru and Chile: SUNAT's reason code for a nota de crédito or débito, and the SII's CodRef.</summary>
public partial class EInvoiceCorrectionModalViewModel
{
    public bool IsPeru => _invoice?.EInvoice?.Country == EInvoiceCountry.Peru;
    public bool IsChile => _invoice?.EInvoice?.Country == EInvoiceCountry.Chile;
    public bool ShowsNoteReason => IsPeru || IsChile;

    // Chile's peso has no cents, while every other country keeps the two places its prices always showed.
    private int PricePlaces => IsChile ? CurrencyInfo.GetByCode(_invoice!.OriginalCurrency).DecimalPlaces : 2;

    public string NoteReasonLabel => IsPeru
        ? Kind == CorrectionKind.ChargeMore ? "Type of nota de débito (SUNAT catálogo 10)".Translate() : "Type of nota de crédito (SUNAT catálogo 09)".Translate()
        : "What the note does (CodRef)".Translate();

    // Chile's CodRef follows from the kind of change, so the owner sees it but doesn't choose it.
    public IReadOnlyList<EInvoicingChoice<string>> NoteReasons => IsPeru
        ? (Kind == CorrectionKind.ChargeMore ? PeruDocuments.DebitReasons : PeruDocuments.CreditReasons)
            .Select(r => new EInvoicingChoice<string>(r.SunatCode, $"{r.SunatCode} · {r.Name}")).ToList()
        : ChileBuyerActions.ReferenceCodes.Where(c => c.Code == ChileCode(Kind)).Select(c => new EInvoicingChoice<string>(c.Code, $"{c.Code} · {c.Name}")).ToList();

    public bool CanChooseNoteReason => IsPeru;

    [ObservableProperty]
    private EInvoicingChoice<string>? _noteReason;

    public string NoteReasonHelp
    {
        get
        {
            if (IsChile)
                return Kind == CorrectionKind.CancelInFull
                    ? "Cancels the factura in full. It settles a claim the buyer made in the SII's registry.".Translate()
                    : "The note cites the factura's folio, so the SII and the buyer see which document it changes.".Translate();
            var original = _invoice?.EInvoice?.Peru;
            return original == null
                ? string.Empty
                : "Modifies {0} {1}. SUNAT takes one note per comprobante, in a series starting with {2}.".TranslateFormat(
                    PeruDocuments.Name(original.Type).ToLowerInvariant(), original.Number, PeruDocuments.SeriesLetter(original.Type));
        }
    }

    private static string ChileCode(CorrectionKind kind) => kind switch
    {
        CorrectionKind.CancelInFull => "1",
        CorrectionKind.FixDetails => "2",
        _ => "3"
    };

    partial void OnNoteReasonChanged(EInvoicingChoice<string>? value)
    {
        if (_note != null && ShowsNoteReason)
            _note.NoteReasonCode = value?.Value;
    }

    private void FollowPeruChileKind()
    {
        if (!ShowsNoteReason)
            return;
        OnPropertyChanged(nameof(NoteReasonLabel));
        OnPropertyChanged(nameof(NoteReasons));
        OnPropertyChanged(nameof(NoteReasonHelp));
        var usual = IsPeru
            ? Kind switch
            {
                CorrectionKind.CancelInFull => "01",
                CorrectionKind.FixDetails => "03",
                CorrectionKind.ChargeMore => "02",
                _ => "09"
            }
            : ChileCode(Kind);
        NoteReason = NoteReasons.FirstOrDefault(r => r.Value == _note?.NoteReasonCode) ?? NoteReasons.FirstOrDefault(r => r.Value == usual) ?? NoteReasons.FirstOrDefault();
    }

    /// <summary>The window's top lines for a comprobante SUNAT or a DTE the SII accepted.</summary>
    private void ShowPeruChile(Customer? customer)
    {
        if (!ShowsNoteReason)
            return;
        var record = _invoice!.EInvoice!;
        if (record.Peru is { } peru)
        {
            LockInfo = "SUNAT accepted {0}, so it stays as it is. The change goes to SUNAT through Nubefact as a nota de crédito or débito that modifies it.".TranslateFormat(peru.Number);
            DeliveryText = "Nubefact, to SUNAT".Translate();
            IssueButtonText = "Issue and send to SUNAT".Translate();
        }
        else if (record.Chile is { } chile)
        {
            LockInfo = "The SII has {0} N° {1}, so it stays as it is. The change goes to the SII as a nota de crédito or débito that cites its folio.".TranslateFormat(
                DteTypes.Name(chile.DteType), chile.Folio);
            DeliveryText = "SimpleAPI, to the SII".Translate();
            IssueButtonText = "Issue and send to the SII".Translate();
        }
        FollowPeruChileKind();
    }
}
