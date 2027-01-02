using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The correction window's part for a Colombian invoice: the DIAN concept of the nota crédito or débito, and the CUFE it cites.</summary>
public partial class EInvoiceCorrectionModalViewModel
{
    public bool IsColombia => _invoice?.EInvoice?.Country == EInvoiceCountry.Colombia;

    public IReadOnlyList<EInvoicingChoice<string>> DianConcepts =>
        (Kind == CorrectionKind.ChargeMore ? DianCodes.DebitConcepts : DianCodes.CreditConcepts)
        .Where(c => Kind switch
        {
            CorrectionKind.CancelInFull or CorrectionKind.FixDetails => c.Key == "2",
            CorrectionKind.CreditPart => c.Key != "2",
            _ => true
        })
        .Select(c => new EInvoicingChoice<string>(c.Key, $"{c.Key} · {c.Value}")).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DianConceptHelp))]
    private EInvoicingChoice<string>? _dianConcept;

    public bool CanChooseDianConcept => Kind is CorrectionKind.CreditPart or CorrectionKind.ChargeMore;

    public string DianNoteName => Kind == CorrectionKind.ChargeMore ? "Nota débito" : "Nota crédito";

    public string DianConceptHelp => (Kind, DianConcept?.Value) switch
    {
        (CorrectionKind.ChargeMore, "1") => "Interest on a late payment.".Translate(),
        (CorrectionKind.ChargeMore, "2") => "Costs you charge on top, such as delivery.".Translate(),
        (CorrectionKind.ChargeMore, "3") => "A price that goes up after the sale.".Translate(),
        (_, "1") => "The customer sent some goods back, or didn't accept part of the service.".Translate(),
        (_, "2") => "The whole invoice is voided. An invoice DIAN validated can only be voided this way.".Translate(),
        (_, "3") => "A discount or rebate given after the sale.".Translate(),
        (_, "4") => "A price that was wrong on the invoice.".Translate(),
        _ => string.Empty
    };

    public string DianCitesText => _invoice?.EInvoice?.Ids.Cufe is { Length: > 0 } cufe
        ? "The note cites invoice {0} by its CUFE {1}…, and DIAN validates it through Dataico like the invoice.".TranslateFormat(
            _invoice.InvoiceNumber, cufe[..16])
        : string.Empty;

    private void ShowColombia()
    {
        OnPropertyChanged(nameof(IsColombia));
        OnPropertyChanged(nameof(DianCitesText));
        if (!IsColombia)
            return;
        LockInfo = "DIAN validated this invoice, so it stays as it is. A Colombian invoice can't be cancelled: the change goes to DIAN as a nota crédito or nota débito that cites it.".Translate();
        FollowColombiaKind();
    }

    private void FollowColombiaKind()
    {
        if (!IsColombia)
            return;
        OnPropertyChanged(nameof(DianConcepts));
        OnPropertyChanged(nameof(CanChooseDianConcept));
        OnPropertyChanged(nameof(DianNoteName));
        DianConcept = DianConcepts.FirstOrDefault(c => c.Value == _note?.DianConcept) ?? DianConcepts.FirstOrDefault();
        IssueButtonText = "Send to DIAN".Translate();
    }

    partial void OnDianConceptChanged(EInvoicingChoice<string>? value)
    {
        if (_note != null && IsColombia)
            _note.DianConcept = value?.Value;
    }
}
