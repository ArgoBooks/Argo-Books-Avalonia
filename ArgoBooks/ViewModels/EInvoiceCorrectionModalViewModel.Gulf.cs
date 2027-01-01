using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Localization;
using ArgoBooks.Services;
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

    /// <summary>Words the heading the way each authority works: ZATCA clears or takes reports, and in the UAE the provider delivers and reports.</summary>
    private void ShowGulfHeading(EInvoiceRecord record, string customer, string invoice)
    {
        var decided = record.DecidedAt ?? record.SentAt ?? record.IssuedAt;
        var day = decided is { } at ? DateFormatService.Format(at) : string.Empty;
        var accepted = record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered;
        if (record.Zatca is { } zatca)
        {
            var cleared = zatca.Flow == ZatcaFlow.Clearance;
            if (accepted)
                Subtitle = cleared
                    ? "{0} · cleared by ZATCA on {1}".TranslateFormat(customer, day)
                    : "{0} · reported to ZATCA on {1}".TranslateFormat(customer, day);
            LockInfo = cleared
                ? "ZATCA cleared this invoice, so it stays as it is. The change is a credit or debit note that quotes invoice {0}, and ZATCA clears it the same way.".TranslateFormat(invoice)
                : "This invoice was reported to ZATCA, so it stays as it is. The change is a credit or debit note that quotes invoice {0}, reported to ZATCA the same way.".TranslateFormat(invoice);
            DeliveryText = cleared ? "Email, once ZATCA clears it".Translate() : "Email or print, when you issue it".Translate();
            IssueButtonText = cleared ? "Issue and send to ZATCA".Translate() : "Issue and report to ZATCA".Translate();
            return;
        }
        if (record.Uae is not { } uae)
            return;
        var provider = record.Ids.ProviderName ?? UaeFacts.Provider(UaeProvider.ACube).Name;
        var reportedOnly = uae.Delivery == UaeDelivery.ReportedOnly;
        if (accepted)
            Subtitle = reportedOnly
                ? "{0} · reported to the FTA on {1}".TranslateFormat(customer, day)
                : "{0} · delivered on {1}".TranslateFormat(customer, day);
        LockInfo = reportedOnly
            ? "This invoice was reported to the FTA, so it stays as it is. The change goes through {0} as a credit note that quotes invoice {1}.".TranslateFormat(provider, invoice)
            : "{0} delivered this invoice, so it stays as it is. The change goes through {0} as a credit note that quotes invoice {1}.".TranslateFormat(provider, invoice);
        DeliveryText = reportedOnly ? "Email, as it isn't on the network".Translate() : "{0}, over Peppol".TranslateFormat(provider);
        IssueButtonText = "Issue and send through {0}".TranslateFormat(provider);
    }

    private string? GulfInfo(CorrectionDocument document, string number, decimal difference, string currency)
    {
        var record = _invoice!.EInvoice!;
        var invoice = _invoice.InvoiceNumber;
        var amount = CurrencyInfo.FormatAmount(Math.Abs(difference), currency);
        string first;
        if (record.Zatca is { } zatca)
            first = zatca.Flow == ZatcaFlow.Clearance
                ? "Argo signs {0} and sends it to ZATCA to clear.".TranslateFormat(number)
                : "Argo signs {0} and reports it to ZATCA within 24 hours.".TranslateFormat(number);
        else if (record.Uae != null)
            first = "Argo issues {0} and sends it through {1}, which reports it to the FTA.".TranslateFormat(number, record.Ids.ProviderName ?? UaeFacts.Provider(UaeProvider.ACube).Name);
        else
            return null;
        var then = document.FollowedByNewInvoice
            ? "It credits {0} in full, and Argo drafts a new invoice with the right details for you to check and send.".TranslateFormat(invoice)
            : difference < 0
                ? "The customer then owes {0} less, recorded as a credit on {1}.".TranslateFormat(amount, invoice)
                : difference > 0
                    ? "The customer then owes {0} more on {1}.".TranslateFormat(amount, invoice)
                    : "The amounts stay as they are.".Translate();
        return first + " " + then;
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
