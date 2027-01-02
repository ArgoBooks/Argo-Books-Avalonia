using System.Text.Json;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's CFDI choices for a Mexican company: what the customer uses it for, and how and when it is paid.</summary>
public partial class InvoiceModalsViewModel
{
    [ObservableProperty]
    private bool _isMexico;

    private Customer? MexicoCustomer => SelectedCustomer?.Id is { Length: > 0 } id ? App.CompanyManager?.CompanyData?.GetCustomer(id) : null;

    /// <summary>The receiver the CFDI names: the customer's RFC, régimen and postal code, or the general public.</summary>
    public string MexicoReceiverLine => MexicoCustomer is not { } customer
        ? string.Empty
        : string.IsNullOrWhiteSpace(customer.TaxNumber) || customer.EInvoicing?.IsConsumer == true
            ? "General public, RFC {0}".TranslateFormat(SatCatalogs.GeneralPublicRfc)
            : "RFC {0} · régimen {1} · CP {2}".TranslateFormat(customer.TaxNumber,
                customer.EInvoicing?.MexicoRegimenFiscal ?? "?", customer.EInvoicing?.MexicoPostalCode ?? "?");

    /// <summary>The uses the SAT allows under the customer's régimen.</summary>
    public IReadOnlyList<EInvoicingChoice<string>> MexicoUses =>
        SatCatalogs.UsesFor(MexicoRegimen).Select(u => new EInvoicingChoice<string>(u.Code, $"{u.Code} · {u.Name}")).ToList();

    private string? MexicoRegimen => MexicoCustomer is { } customer && !string.IsNullOrWhiteSpace(customer.TaxNumber) && customer.EInvoicing?.IsConsumer != true
        ? customer.EInvoicing?.MexicoRegimenFiscal
        : "616";

    [ObservableProperty]
    private EInvoicingChoice<string>? _mexicoUse;

    public IReadOnlyList<EInvoicingChoice<string>> MexicoPaymentMethods { get; } =
        SatCatalogs.PaymentMethods.Select(m => new EInvoicingChoice<string>(m.Code, $"{m.Code} · {m.Name}")).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMexicoPaidLater), nameof(MexicoPaymentHint), nameof(MexicoPaymentForms))]
    private EInvoicingChoice<string>? _mexicoPaymentMethod;

    public bool IsMexicoPaidLater => MexicoPaymentMethod?.Value == SatCatalogs.PaidLater;

    // The SAT asks for 99 on an invoice paid later, and for the real form on one paid in full.
    public IReadOnlyList<EInvoicingChoice<string>> MexicoPaymentForms =>
        SatCatalogs.PaymentForms.Where(f => (f.Code == SatCatalogs.NotYetKnown) == IsMexicoPaidLater)
            .Select(f => new EInvoicingChoice<string>(f.Code, $"{f.Code} · {f.Name}")).ToList();

    [ObservableProperty]
    private EInvoicingChoice<string>? _mexicoPaymentForm;

    public string MexicoPaymentHint => IsMexicoPaidLater
        ? "Paid later or in parts. Each payment then needs a payment complement by the 5th of the next month.".Translate()
        : "Paid in full by the time you issue it. Choose how it was paid.".Translate();

    partial void OnMexicoPaymentMethodChanged(EInvoicingChoice<string>? value)
    {
        if (MexicoPaymentForm == null || !MexicoPaymentForms.Contains(MexicoPaymentForm))
            MexicoPaymentForm = MexicoPaymentForms.FirstOrDefault(f => f.Value == "03") ?? MexicoPaymentForms.FirstOrDefault();
    }

    /// <summary>Sets the CFDI choices up for a new invoice: the customer's usual use, paid in full by transfer.</summary>
    private void ResetMexico()
    {
        IsMexico = EInvoiceCountries.For(App.CompanyManager?.CompanyData) == EInvoiceCountry.Mexico;
        MexicoPaymentMethod = MexicoPaymentMethods.First(m => m.Value == SatCatalogs.PaidInOne);
        MexicoPaymentForm = MexicoPaymentForms.FirstOrDefault(f => f.Value == "03");
        FollowMexicoCustomer();
    }

    /// <summary>Picks the customer's usual use when the customer changes, keeping the one chosen when the SAT still allows it.</summary>
    private void FollowMexicoCustomer()
    {
        if (!IsMexico)
            return;
        OnPropertyChanged(nameof(MexicoUses));
        OnPropertyChanged(nameof(MexicoReceiverLine));
        var usual = MexicoCustomer?.EInvoicing?.MexicoUsoCfdi;
        MexicoUse = MexicoUses.FirstOrDefault(u => u.Value == usual)
                    ?? (MexicoUse != null && MexicoUses.Contains(MexicoUse) ? MexicoUse : null)
                    ?? MexicoUses.FirstOrDefault(u => u.Value == "G03")
                    ?? MexicoUses.FirstOrDefault();
    }

    /// <summary>Fills the CFDI choices from a saved invoice.</summary>
    private void LoadMexicoFrom(Invoice invoice)
    {
        if (!IsMexico || invoice.EInvoiceDetails is not { } details)
            return;
        if (MexicoPaymentMethods.FirstOrDefault(m => m.Value == details.MexicoMetodoPago) is { } method)
            MexicoPaymentMethod = method;
        if (MexicoPaymentForms.FirstOrDefault(f => f.Value == details.MexicoFormaPago) is { } form)
            MexicoPaymentForm = form;
        if (MexicoUses.FirstOrDefault(u => u.Value == details.MexicoUsoCfdi) is { } use)
            MexicoUse = use;
    }

    private void ApplyMexicoTo(Invoice invoice)
    {
        if (!IsMexico)
            return;
        // A fresh copy, so an undo that put the old details object back still holds the old choices.
        var details = invoice.EInvoiceDetails is { } saved
            ? JsonSerializer.Deserialize<InvoiceEInvoiceDetails>(JsonSerializer.Serialize(saved))!
            : new InvoiceEInvoiceDetails();
        details.MexicoUsoCfdi = MexicoUse?.Value;
        details.MexicoMetodoPago = MexicoPaymentMethod?.Value;
        details.MexicoFormaPago = MexicoPaymentForm?.Value;
        invoice.EInvoiceDetails = details;
    }
}
