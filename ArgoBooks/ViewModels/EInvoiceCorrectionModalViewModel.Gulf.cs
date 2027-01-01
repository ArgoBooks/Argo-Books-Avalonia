using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The correction window's part for Saudi Arabia and the UAE, where a credit or debit note names a reason from the tax authority's list.</summary>
public partial class EInvoiceCorrectionModalViewModel
{
    private bool IsSaudiNote => Country == EInvoiceCountry.SaudiArabia;

    private bool IsUaeNote => Country == EInvoiceCountry.UnitedArabEmirates;

    /// <summary>A UAE charge for more is a new tax invoice of its own, which takes no reason.</summary>
    public bool ShowsReasonChoice => (IsSaudiNote || IsUaeNote) && CorrectionDocuments.For(Country, Kind).CitesOriginal;

    public IReadOnlyList<EInvoicingChoice<string>> GulfReasons => Country switch
    {
        EInvoiceCountry.SaudiArabia => ZatcaFacts.Reasons.Select(r => new EInvoicingChoice<string>(r.Key, r.English.Translate())).ToList(),
        EInvoiceCountry.UnitedArabEmirates => UaeFacts.CreditReasons.Select(r => new EInvoicingChoice<string>(r.Code, r.Name.Translate())).ToList(),
        _ => []
    };

    public string ReasonChoiceLabel => IsSaudiNote ? "ZATCA's reason".Translate() : "Reason code".Translate();

    public string ReasonTextLabel => ShowsReasonChoice ? "More detail, for your records (optional)".Translate() : "Reason, printed on the document".Translate();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReasonChoiceHelp))]
    private EInvoicingChoice<string>? _gulfReason;

    public string ReasonChoiceHelp => GulfReason?.Value is not { } code
        ? string.Empty
        : IsSaudiNote
            ? "Printed in Arabic and English: {0}".TranslateFormat(ZatcaFacts.Reason(code)?.Arabic ?? string.Empty)
            : "Sent to the FTA as {0}.".TranslateFormat(code);

    partial void OnGulfReasonChanged(EInvoicingChoice<string>? value)
    {
        if (_note != null && ShowsReasonChoice)
            _note.ReasonCode = value?.Value;
    }

    private void ShowGulf()
    {
        OnPropertyChanged(nameof(GulfReasons));
        OnPropertyChanged(nameof(ReasonChoiceLabel));
        FollowGulfKind();
    }

    private void FollowGulfKind()
    {
        OnPropertyChanged(nameof(ShowsReasonChoice));
        OnPropertyChanged(nameof(ReasonTextLabel));
        if (!ShowsReasonChoice)
        {
            GulfReason = null;
            return;
        }
        GulfReason = GulfReasons.FirstOrDefault(r => r.Value == _note?.ReasonCode)
            ?? GulfReasons.FirstOrDefault(r => r.Value == DefaultReason(Kind))
            ?? GulfReasons.FirstOrDefault();
    }

    private string DefaultReason(CorrectionKind kind) => (IsSaudiNote, kind) switch
    {
        (true, CorrectionKind.CancelInFull) => "cancelled",
        (true, CorrectionKind.ChargeMore) => "amended",
        (true, CorrectionKind.FixDetails) => "details",
        (true, _) => "returned",
        (false, CorrectionKind.CancelInFull) => "DL8.61.1.A",
        (false, CorrectionKind.FixDetails) => "DL8.61.1.E",
        _ => "DL8.61.1.D"
    };
}
