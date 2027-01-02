using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's choices for a Peruvian comprobante (factura or boleta, series, contado or crédito) and a Chilean DTE (type, payment form, purchase order).</summary>
public partial class InvoiceModalsViewModel
{
    /// <summary>How a cash sale is paid, in the words the comprobante prints.</summary>
    public IReadOnlyList<string> PeruPaidWithChoices { get; } = ["Efectivo", "Tarjeta Visa", "Tarjeta Mastercard", "Yape", "Plin", "Transferencia bancaria"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeruFactura), nameof(IsPeruBoleta), nameof(PeruCustomerLine), nameof(PeruSendLine), nameof(PeruNeedsDni))]
    private PeruDocumentType _peruType = PeruDocumentType.Factura;

    [ObservableProperty]
    private bool _isPeru;

    public bool IsPeruFactura
    {
        get => PeruType == PeruDocumentType.Factura;
        set
        {
            if (value)
                PeruType = PeruDocumentType.Factura;
        }
    }

    public bool IsPeruBoleta
    {
        get => PeruType == PeruDocumentType.Boleta;
        set
        {
            if (value)
                PeruType = PeruDocumentType.Boleta;
        }
    }

    public IReadOnlyList<string> PeruSeriesChoices =>
        App.CompanyManager?.CompanyData?.Settings.EInvoicing?.Peru?.Series.Where(s => s.Type == PeruType).Select(s => s.Serie).ToList() ?? [];

    [ObservableProperty]
    private string? _peruSerie;

    partial void OnPeruTypeChanged(PeruDocumentType value)
    {
        ShowPeruSeriesChoices();
        RegeneratePaper();
    }

    // The series box empties its choice when its list is replaced, so the series is picked again after the new list is shown.
    private void ShowPeruSeriesChoices()
    {
        var serie = PeruSerie;
        OnPropertyChanged(nameof(PeruSeriesChoices));
        PeruSerie = serie != null && PeruSeriesChoices.Contains(serie) ? serie : PeruSeriesChoices.FirstOrDefault();
    }

    // The paper prints the comprobante's name and the number its series gives next.
    partial void OnPeruSerieChanged(string? value) => RegeneratePaper();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeruCreditLine))]
    private bool _peruOnCredit;

    public bool PeruCash
    {
        get => !PeruOnCredit;
        set => PeruOnCredit = !value;
    }

    partial void OnPeruOnCreditChanged(bool value) => OnPropertyChanged(nameof(PeruCash));

    [ObservableProperty]
    private string? _peruPaidWith = "Efectivo";

    [ObservableProperty]
    private string? _peruTableNote;

    private Customer? PeruChileCustomer => SelectedCustomer?.Id is { Length: > 0 } id ? App.CompanyManager?.CompanyData?.GetCustomer(id) : null;

    /// <summary>Who the comprobante names: the customer's RUC for a factura; for a boleta, the DNI if there is one.</summary>
    public string PeruCustomerLine
    {
        get
        {
            var customer = PeruChileCustomer;
            var id = customer?.TaxNumber;
            if (PeruType == PeruDocumentType.Factura)
                return PeruIds.IsRuc(id) ? "RUC {0}".TranslateFormat(id!) : "A factura needs the customer's RUC.".Translate();
            return string.IsNullOrWhiteSpace(id)
                ? "Clientes varios. No document needed up to S/ 700.".Translate()
                : "{0} {1}".TranslateFormat(PeruDocuments.IdentityName(customer?.EInvoicing?.PeruIdentityType ?? PeruDocuments.Dni), id);
        }
    }

    public bool PeruNeedsDni => PeruType == PeruDocumentType.Boleta && Total > PeruDocuments.BoletaIdLimit && string.IsNullOrWhiteSpace(PeruChileCustomer?.TaxNumber);

    public string PeruCreditLine => "1 cuota of {0}, due {1}. SUNAT needs each cuota's date and amount.".TranslateFormat(
        CurrencyInfo.FormatAmount(Total, "PEN"), ModalDueDate is { } due ? DateFormatService.Format(due.DateTime) : string.Empty);

    public string PeruSendLine => PeruType == PeruDocumentType.Boleta
        ? "Goes to SUNAT in Nubefact's daily summary. Give the customer the ticket straight away.".Translate()
        : "Goes to SUNAT through Nubefact as you issue it, and by {0} at the latest.".TranslateFormat(
            DateFormatService.Format(PeruDeadlines.SendBy(PeruDocumentType.Factura, (ModalIssueDate ?? DateTimeOffset.Now).DateTime)));

    [ObservableProperty]
    private bool _isChile;

    public IReadOnlyList<EInvoicingChoice<int>> ChileTypeChoices { get; } =
        new[] { DteTypes.Factura, DteTypes.FacturaExenta, DteTypes.Boleta }
            .Select(t => new EInvoicingChoice<int>(t, $"{t} · {DteTypes.Name(t)}")).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChileFolioLine), nameof(ChileSendLine), nameof(ChileIsBoleta))]
    private EInvoicingChoice<int>? _chileType;

    partial void OnChileTypeChanged(EInvoicingChoice<int>? value) => RegeneratePaper();

    public bool ChileIsBoleta => ChileType is { } type && DteTypes.IsBoleta(type.Value);

    public IReadOnlyList<EInvoicingChoice<int>> ChilePaymentForms { get; } =
    [
        new(1, "Contado".Translate()),
        new(2, "Crédito".Translate()),
        new(3, "Sin costo".Translate())
    ];

    [ObservableProperty]
    private EInvoicingChoice<int>? _chilePaymentForm;

    [ObservableProperty]
    private string? _chileOrderNumber;

    [ObservableProperty]
    private DateTimeOffset? _chileOrderDate;

    /// <summary>The folio the DTE will take, from the CAF loaded for its type.</summary>
    public string ChileFolioLine
    {
        get
        {
            var settings = App.CompanyManager?.CompanyData?.Settings.EInvoicing?.Chile;
            if (ChileType is not { } type || settings == null)
                return string.Empty;
            var caf = ChileModule.NextCaf(settings, type.Value, EInvoiceTexts.Today());
            return caf == null
                ? "No folios left for this type. Load a new CAF in Settings, E-invoicing.".Translate()
                : "Takes folio {0}. {1} left in this CAF.".TranslateFormat(caf.NextFolio, caf.Left);
        }
    }

    public string ChileSendLine => ChileIsBoleta
        ? "Sent to the SII within the hour. A final consumer needs no RUT.".Translate()
        : "Signed and sent to the SII as you issue it. The buyer then has 8 days to accept or claim it.".Translate();

    private void ResetPeruChile()
    {
        var country = EInvoiceCountries.For(App.CompanyManager?.CompanyData);
        IsPeru = country == EInvoiceCountry.Peru;
        IsChile = country == EInvoiceCountry.Chile;
        PeruType = PeruDocumentType.Factura;
        PeruOnCredit = false;
        PeruPaidWith = "Efectivo";
        PeruTableNote = null;
        ChileType = ChileTypeChoices[0];
        ChilePaymentForm = ChilePaymentForms[0];
        ChileOrderNumber = null;
        ChileOrderDate = null;
        // The series and folios belong to the company open now, which may not be the one these choices were first read for.
        PeruSerie = null;
        ShowPeruSeriesChoices();
        OnPropertyChanged(nameof(ChileFolioLine));
    }

    /// <summary>A customer without a RUC gets a boleta, and one with a RUC a factura, unless the owner chose otherwise after.</summary>
    private void FollowPeruChileCustomer()
    {
        if (IsPeru)
        {
            PeruType = PeruIds.IsRuc(PeruChileCustomer?.TaxNumber) ? PeruDocumentType.Factura : PeruDocumentType.Boleta;
            OnPropertyChanged(nameof(PeruCustomerLine));
            OnPropertyChanged(nameof(PeruNeedsDni));
        }
        if (IsChile && PeruChileCustomer is { } customer && string.IsNullOrWhiteSpace(customer.TaxNumber))
            ChileType = ChileTypeChoices.First(c => c.Value == DteTypes.Boleta);
    }

    private void LoadPeruChileFrom(Invoice invoice)
    {
        if (IsPeru && invoice.EInvoiceDetails?.Peru is { } peru)
        {
            PeruType = peru.Type;
            if (peru.Serie != null && PeruSeriesChoices.Contains(peru.Serie))
                PeruSerie = peru.Serie;
            PeruOnCredit = peru.OnCredit;
            PeruPaidWith = peru.PaidWith ?? PeruPaidWith;
            PeruTableNote = peru.TableNote;
        }
        if (IsChile && invoice.EInvoiceDetails?.Chile is { } chile)
        {
            ChileType = ChileTypeChoices.FirstOrDefault(c => c.Value == chile.DteType) ?? ChileType;
            ChilePaymentForm = ChilePaymentForms.FirstOrDefault(c => c.Value == chile.PaymentForm) ?? ChilePaymentForm;
            var order = chile.References.FirstOrDefault(r => r.Type == "801");
            ChileOrderNumber = order?.Folio;
            ChileOrderDate = order?.Date is { } on ? new DateTimeOffset(on) : null;
        }
    }

    /// <summary>The Spanish legal copy the Download button saves for an issued Peruvian or Chilean invoice, or null to save the app's own.</summary>
    public byte[]? PeruChilePdf() =>
        IsViewOnly && App.CompanyManager?.CompanyData is { } data && data.GetInvoice(_viewingInvoiceId) is { } invoice
            ? PeruChilePrint.ForInvoice(data, invoice)
            : null;

    /// <summary>The number the comprobante or DTE the form describes takes when it is issued: the next of its series, or the next folio of its type.</summary>
    private string? PeruChileNextNumber(CompanyData data)
    {
        if (!IsPeru && !IsChile)
            return null;
        var form = new Invoice();
        ApplyPeruChileTo(form);
        return PeruChileNumbers.ForInvoice(data, form, ModalIssueDate?.DateTime ?? DateTime.Today);
    }

    private void ApplyPeruChileTo(Invoice invoice)
    {
        if (!IsPeru && !IsChile)
            return;
        // A fresh copy, so an undo that put the old details object back still holds the old choices.
        var details = invoice.EInvoiceDetails is { } saved
            ? JsonSerializer.Deserialize<InvoiceEInvoiceDetails>(JsonSerializer.Serialize(saved))!
            : new InvoiceEInvoiceDetails();
        if (IsPeru)
        {
            details.Peru = new PeruInvoiceChoices
            {
                Type = PeruType, Serie = PeruSerie, OnCredit = PeruOnCredit, PaidWith = PeruOnCredit ? null : PeruPaidWith, TableNote = PeruTableNote,
                Instalments = PeruOnCredit ? [new PeruInstalment { DueDate = invoice.DueDate, Amount = invoice.Total }] : []
            };
        }
        if (IsChile)
        {
            details.Chile = new ChileInvoiceChoices
            {
                DteType = ChileType?.Value ?? DteTypes.Factura,
                PaymentForm = ChilePaymentForm?.Value ?? 1,
                References = string.IsNullOrWhiteSpace(ChileOrderNumber) ? [] : [new ChileReference { Folio = ChileOrderNumber.Trim(), Date = ChileOrderDate?.Date }]
            };
        }
        invoice.EInvoiceDetails = details;
    }
}
