using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The correction window's part for a Mexican CFDI: cancelling it with the SAT under a motive, or relating a credit note to its folio fiscal.</summary>
public partial class EInvoiceCorrectionModalViewModel
{
    public bool IsMexico => _invoice?.EInvoice?.Country == EInvoiceCountry.Mexico;

    /// <summary>Cancelling in full and replacing both cancel the CFDI itself with the SAT, which takes a motive.</summary>
    public bool ShowsSatCancellation => IsMexico && Kind is CorrectionKind.CancelInFull or CorrectionKind.FixDetails;

    // A replacement is always motive 01, which quotes the new CFDI; the others cancel with nothing in its place.
    public IReadOnlyList<EInvoicingChoice<string>> SatMotives =>
        SatCatalogs.CancellationMotives.Where(m => (m.Code == "01") == (Kind == CorrectionKind.FixDetails))
            .Select(m => new EInvoicingChoice<string>(m.Code, $"{m.Code} · {m.Name}")).ToList();

    public bool CanChooseSatMotive => Kind == CorrectionKind.CancelInFull;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SatMotiveHelp))]
    private EInvoicingChoice<string>? _satMotive;

    public string SatMotiveHelp => SatMotive?.Value switch
    {
        "01" => "The CFDI has a mistake and a corrected one replaces it. Argo stamps the replacement first, then cancels this one quoting its folio fiscal.".Translate(),
        "02" => "The CFDI has a mistake and nothing replaces it.".Translate(),
        "03" => "The sale didn't go ahead.".Translate(),
        "04" => "The sale is already in a global invoice to the general public.".Translate(),
        _ => string.Empty
    };

    public bool SatNeedsAcceptance => _invoice != null && SatCatalogs.CancellationNeedsAcceptance(_invoice.Total, _invoice.IssueDate, _today());

    public string SatAcceptanceText => SatNeedsAcceptance
        ? "Your customer has to accept the cancellation in the SAT's portal. They have 3 business days, and saying nothing counts as yes.".Translate()
        : "The SAT cancels it straight away, without asking your customer.".Translate();

    public string SatDeadlineText => _invoice == null
        ? string.Empty
        : "The SAT takes a cancellation of this CFDI until {0}.".TranslateFormat(
            DateFormatService.Format(SatCatalogs.CancelBy(_invoice.IssueDate, SatCatalogs.IsCompanyRfc(CompanyRfc))));

    /// <summary>Why the SAT won't cancel the CFDI yet, or null: an invoice paid later can't be cancelled while its payment complements stand.</summary>
    public string? SatBlockText => ShowsSatCancellation && _data != null && _invoice != null && CfdiCancellation.StandingComplements(_data, _invoice).Any()
        ? CfdiCancellationMessages.ComplementsStanding.Translate()
        : null;

    public bool HasSatBlock => SatBlockText != null;

    private string? CompanyRfc => _data == null ? null : EInvoiceSettingsDraft.HomeRegistration(_data)?.Number;

    partial void OnKindChanged(CorrectionKind value)
    {
        FollowMexicoKind();
        FollowColombiaKind();
        FollowBrazilKind();
        FollowPeruChileKind();
        FollowPakistanKind();
        FollowGulfKind();
    }

    private void FollowMexicoKind()
    {
        if (!IsMexico)
            return;
        OnPropertyChanged(nameof(ShowsSatCancellation));
        OnPropertyChanged(nameof(SatMotives));
        OnPropertyChanged(nameof(CanChooseSatMotive));
        OnPropertyChanged(nameof(SatBlockText));
        OnPropertyChanged(nameof(HasSatBlock));
        SatMotive = SatMotives.FirstOrDefault(m => m.Value == _note?.SatMotive) ?? SatMotives.FirstOrDefault();
        if (_note != null)
            _note.SatMotive = ShowsSatCancellation ? SatMotive?.Value : null;
        IssueButtonText = Kind == CorrectionKind.CancelInFull
            ? "Send the cancellation to the SAT".Translate()
            : "Stamp and send".Translate();
    }

    partial void OnSatMotiveChanged(EInvoicingChoice<string>? value)
    {
        if (_note != null && ShowsSatCancellation)
            _note.SatMotive = value?.Value;
    }

    /// <summary>The window's top lines for a stamped CFDI, which the SAT knows by its folio fiscal.</summary>
    private void ShowMexico(Customer? customer)
    {
        if (!IsMexico)
            return;
        var record = _invoice!.EInvoice!;
        if (record.DecidedAt is { } stamped)
            Subtitle = "{0} · stamped on {1}".TranslateFormat(customer?.Name ?? string.Empty, DateFormatService.Format(stamped));
        LockInfo = "The SAT has this CFDI under folio fiscal {0}, so it stays as it is. Cancel it with the SAT, or issue a credit note that quotes it.".TranslateFormat(record.Ids.Uuid ?? string.Empty);
        DeliveryText = "Stamped through Facturapi, which emails it".Translate();
        OnPropertyChanged(nameof(SatAcceptanceText));
        OnPropertyChanged(nameof(SatNeedsAcceptance));
        OnPropertyChanged(nameof(SatDeadlineText));
        FollowMexicoKind();
    }

    /// <summary>The notice after fixing details, which tells the owner that stamping the replacement is what lets the cancellation go.</summary>
    private string? MexicoReplacementText(Invoice replacement) => IsMexico
        ? "Draft {0} has the right details. Check it and stamp it from Drafts, then Argo asks the SAT to cancel {1}.".TranslateFormat(replacement.InvoiceNumber, _invoice!.InvoiceNumber)
        : null;

    private string MexicoInfo(string number, decimal difference, string currency)
    {
        var invoice = _invoice!.InvoiceNumber;
        var amount = CurrencyInfo.FormatAmount(Math.Abs(difference), currency);
        return Kind switch
        {
            CorrectionKind.CancelInFull => "Argo asks the SAT, through Facturapi, to cancel {0}. Once the SAT cancels it, the customer no longer owes {1}.".TranslateFormat(invoice, amount),
            CorrectionKind.FixDetails => "Argo drafts a replacement with the right details for you to check. When you stamp it, Argo asks the SAT to cancel {0} under motive 01, quoting the replacement.".TranslateFormat(invoice),
            CorrectionKind.ChargeMore => "Argo stamps {0} through Facturapi, related to {1}. The customer then owes {2} more.".TranslateFormat(number, invoice, amount),
            _ => "Argo stamps {0} through Facturapi as a CFDI de egreso that quotes the folio fiscal of {1}. The customer then owes {2} less.".TranslateFormat(number, invoice, amount)
        };
    }
}
