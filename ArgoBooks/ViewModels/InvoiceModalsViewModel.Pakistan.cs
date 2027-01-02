using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's FBR section for a Pakistani company: the buyer's registration, where the goods go, the sale type and withholding.</summary>
public partial class InvoiceModalsViewModel
{
    [ObservableProperty]
    private bool _isPakistan;

    [ObservableProperty]
    private FbrBuyerType _pakistanBuyer = FbrBuyerType.Registered;

    public IReadOnlyList<string> PakistanSaleTypes { get; } = FbrDigitalInvoicing.SaleTypes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPakistanRate), nameof(ShowPakistanSro), nameof(ShowPakistanRetail))]
    private string _pakistanSaleType = FbrDigitalInvoicing.StandardSaleType;

    [ObservableProperty]
    private string _pakistanReducedRate = string.Empty;

    [ObservableProperty]
    private string _pakistanSroSchedule = string.Empty;

    [ObservableProperty]
    private string _pakistanSroItem = string.Empty;

    public bool ShowPakistanRate => PakistanSaleType == FbrDigitalInvoicing.ReducedSaleType;

    public bool ShowPakistanSro => FbrDigitalInvoicing.NeedsSro(PakistanSaleType);

    public bool ShowPakistanRetail => PakistanSaleType == FbrDigitalInvoicing.ThirdScheduleSaleType;

    public IReadOnlyList<EInvoicingChoice<string>> PakistanProvinceChoices { get; } =
        FbrDigitalInvoicing.Provinces.Select(p => new EInvoicingChoice<string>(p, FbrDigitalInvoicing.ProvinceName(p))).ToList();

    [ObservableProperty]
    private EInvoicingChoice<string>? _pakistanBuyerProvince;

    [ObservableProperty]
    private bool _pakistanWithheld;

    public bool PakistanUnregistered => PakistanBuyer == FbrBuyerType.Unregistered;

    public string PakistanBuyerLine
    {
        get
        {
            var customer = SelectedCustomer?.Id is { Length: > 0 } id ? App.CompanyManager?.CompanyData?.GetCustomer(id) : null;
            var number = customer?.TaxNumber;
            return PakistanBuyer == FbrBuyerType.Registered
                ? "Registered buyer, NTN {0}. FBR loads the invoice into their Annex-A.".TranslateFormat(number ?? "-")
                : string.IsNullOrWhiteSpace(number)
                    ? "Unregistered buyer. FBR adds 4% further tax to the 18% sales tax.".Translate()
                    : "Unregistered buyer, CNIC {0}. FBR adds 4% further tax to the 18% sales tax.".TranslateFormat(number);
        }
    }

    public string PakistanSupplyLine => "From {0}, the province you are registered in.".TranslateFormat(
        FbrDigitalInvoicing.ProvinceName(App.CompanyManager?.CompanyData is { } data ? FbrDigitalInvoicing.SettingsOf(data)?.Province : null));

    public string PakistanPostLine => "Saving posts the invoice to FBR through PRAL. FBR's invoice number and QR code then print on it, and it can be cancelled in IRIS for 72 hours.".Translate();

    partial void OnPakistanBuyerChanged(FbrBuyerType value)
    {
        // Only a registered buyer withholds, and the tick is hidden for an unregistered one, where FBR refuses it (error 0070).
        PakistanWithheld = false;
        OnPropertyChanged(nameof(PakistanUnregistered));
        OnPropertyChanged(nameof(PakistanBuyerLine));
    }

    partial void OnPakistanSaleTypeChanged(string value) => RefreshPakistan();

    partial void OnPakistanBuyerProvinceChanged(EInvoicingChoice<string>? value) => RefreshPakistan();

    partial void OnPakistanWithheldChanged(bool value) => RefreshPakistan();

    partial void OnPakistanReducedRateChanged(string value) => RefreshPakistan();

    private void RefreshPakistan()
    {
        if (IsPakistan)
            RegeneratePaper();
    }

    /// <summary>Sets the FBR section up for a new invoice: a registered buyer in the company's own province.</summary>
    private void ResetPakistan()
    {
        var data = App.CompanyManager?.CompanyData;
        IsPakistan = FbrDigitalInvoicing.Is(data) && EInvoicingRelease.Pakistan && EInvoiceCountries.For(data) == EInvoiceCountry.Pakistan;
        if (!IsPakistan || data == null)
            return;
        PakistanBuyer = FbrBuyerType.Registered;
        PakistanSaleType = FbrDigitalInvoicing.StandardSaleType;
        PakistanReducedRate = string.Empty;
        PakistanSroSchedule = string.Empty;
        PakistanSroItem = string.Empty;
        PakistanWithheld = false;
        PakistanBuyerProvince = PakistanProvinceChoices.FirstOrDefault(p => p.Value == FbrDigitalInvoicing.SettingsOf(data)?.Province);
    }

    /// <summary>Takes the buyer's registration and province from the customer chosen.</summary>
    private void FollowPakistanCustomer()
    {
        if (!IsPakistan || SelectedCustomer?.Id is not { Length: > 0 } id || App.CompanyManager?.CompanyData?.GetCustomer(id) is not { } customer)
            return;
        PakistanBuyer = customer.Pakistan?.BuyerType ?? FbrBuyerType.Registered;
        if (customer.Pakistan?.Province is { } province)
            PakistanBuyerProvince = PakistanProvinceChoices.FirstOrDefault(p => p.Value == province) ?? PakistanBuyerProvince;
        RefreshPakistan();
    }

    private void LoadPakistanFrom(Invoice invoice)
    {
        if (!IsPakistan || invoice.Pakistan is not { } pakistan)
        {
            FollowPakistanCustomer();
            return;
        }
        PakistanBuyer = pakistan.BuyerType;
        PakistanSaleType = pakistan.SaleType;
        PakistanReducedRate = pakistan.ReducedRate?.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
        PakistanSroSchedule = pakistan.SroSchedule ?? string.Empty;
        PakistanSroItem = pakistan.SroItem ?? string.Empty;
        PakistanWithheld = pakistan.Withheld != 0;
        PakistanBuyerProvince = PakistanProvinceChoices.FirstOrDefault(p => p.Value == pakistan.BuyerProvince) ?? PakistanBuyerProvince;
    }

    private void ApplyPakistanTo(Invoice invoice)
    {
        if (!IsPakistan || App.CompanyManager?.CompanyData is not { } data)
            return;
        var pakistan = new InvoicePakistan
        {
            BuyerType = PakistanBuyer,
            SaleType = PakistanSaleType,
            SellerProvince = FbrDigitalInvoicing.SettingsOf(data)?.Province,
            BuyerProvince = PakistanBuyerProvince?.Value,
            ReducedRate = ShowPakistanRate && decimal.TryParse(PakistanReducedRate, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.CurrentCulture, out var rate) ? rate : null,
            SroSchedule = ShowPakistanSro && PakistanSroSchedule.Trim() is { Length: > 0 } schedule ? schedule : null,
            SroItem = ShowPakistanSro && PakistanSroItem.Trim() is { Length: > 0 } item ? item : null
        };
        // Each line carries the product's HS code, FBR unit and retail price, as FBR takes them per item.
        foreach (var line in invoice.LineItems)
        {
            if (line.ProductId is not { Length: > 0 } productId || data.GetProduct(productId)?.Pakistan is not { } product)
                continue;
            line.HsnCode = product.HsCode ?? line.HsnCode;
            line.Unit = product.FbrUnit ?? line.Unit;
            line.RetailPrice = product.RetailPrice ?? line.RetailPrice;
        }
        invoice.Pakistan = pakistan;
        // FBR takes withholding only as nil or the whole sales tax (error 0008).
        if (PakistanWithheld && PakistanBuyer == FbrBuyerType.Registered)
            pakistan.Withheld = FbrDigitalInvoicing.Lines(invoice, PakistanBuyer).Sum(l => l.SalesTax);
    }
}
