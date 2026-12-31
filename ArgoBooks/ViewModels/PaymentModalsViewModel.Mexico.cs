using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The payment window's part for a Mexican invoice paid later: the payment complement each payment on it needs.</summary>
public partial class PaymentModalsViewModel
{
    private Invoice? ComplementInvoice =>
        ModalInvoiceId is { Length: > 0 } id && App.CompanyManager?.CompanyData is { } data
        && EInvoiceCountries.For(data) == EInvoiceCountry.Mexico
        && data.GetInvoice(id) is { EInvoice.Ids.Uuid: not null } invoice
        && invoice.EInvoiceDetails?.MexicoMetodoPago == SatCatalogs.PaidLater
            ? invoice
            : null;

    /// <summary>Shown when the payment is on a stamped CFDI paid later, which the SAT expects a payment complement for.</summary>
    public bool ShowsPaymentComplement => ComplementInvoice != null && !IsPortalPayment;

    // A payment complement never says 99, so it starts from the form the payment method names.
    public IReadOnlyList<EInvoicingChoice<string>> ComplementPaymentForms { get; } =
        SatCatalogs.PaymentForms.Where(f => f.Code != SatCatalogs.NotYetKnown)
            .Select(f => new EInvoicingChoice<string>(f.Code, $"{f.Code} · {f.Name}")).ToList();

    [ObservableProperty]
    private EInvoicingChoice<string>? _complementPaymentForm;

    public string ComplementRelatesText => ComplementInvoice is { } invoice
        ? "Pays {0}, folio fiscal {1}".TranslateFormat(invoice.InvoiceNumber, invoice.EInvoice!.Ids.Uuid!)
        : string.Empty;

    public string ComplementInstalmentText => ComplementInvoice is { } invoice
        ? (App.CompanyManager!.CompanyData!.Payments.Count(p => p.InvoiceId == invoice.Id) + 1).ToString(System.Globalization.CultureInfo.CurrentCulture)
        : string.Empty;

    private decimal ComplementBefore => ComplementInvoice?.Balance ?? 0m;

    private decimal ComplementPaid => decimal.TryParse(ModalAmount, out var amount) ? amount : 0m;

    public string ComplementBeforeText => Money(ComplementBefore);

    public string ComplementPaidText => Money(ComplementPaid);

    public string ComplementAfterText => Money(Math.Max(0m, ComplementBefore - ComplementPaid));

    public string ComplementDueText => ModalDate is { } paid
        ? "Argo stamps the payment complement through Facturapi when you save. The SAT expects it by {0}.".TranslateFormat(
            DateFormatService.Format(SatCatalogs.PaymentComplementDue(paid.Date)))
        : string.Empty;

    private string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, ComplementInvoice?.OriginalCurrency ?? "MXN");

    partial void OnModalDateChanged(DateTimeOffset? value) => RefreshComplement();

    partial void OnModalPaymentMethodChanged(string value)
    {
        var form = value switch
        {
            _ when value == PaymentMethod.Cash.GetDisplayName() => "01",
            _ when value == PaymentMethod.Check.GetDisplayName() => "02",
            _ when value == PaymentMethod.CreditCard.GetDisplayName() => "04",
            _ when value == PaymentMethod.DebitCard.GetDisplayName() => "28",
            _ when value == PaymentMethod.BankTransfer.GetDisplayName() => "03",
            _ => "31"
        };
        ComplementPaymentForm = ComplementPaymentForms.FirstOrDefault(f => f.Value == form);
    }

    private void RefreshComplement()
    {
        OnPropertyChanged(nameof(ShowsPaymentComplement));
        OnPropertyChanged(nameof(ComplementRelatesText));
        OnPropertyChanged(nameof(ComplementInstalmentText));
        OnPropertyChanged(nameof(ComplementBeforeText));
        OnPropertyChanged(nameof(ComplementPaidText));
        OnPropertyChanged(nameof(ComplementAfterText));
        OnPropertyChanged(nameof(ComplementDueText));
        ComplementPaymentForm ??= ComplementPaymentForms.FirstOrDefault(f => f.Value == "03");
    }
}
