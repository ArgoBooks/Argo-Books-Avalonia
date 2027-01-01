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
    private string _pakistanSaleType = FbrDigitalInvoicing.StandardSaleType;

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
        OnPropertyChanged(nameof(PakistanUnregistered));
        OnPropertyChanged(nameof(PakistanBuyerLine));
    }

    partial void OnPakistanSaleTypeChanged(string value) => RefreshPakistan();

    partial void OnPakistanBuyerProvinceChanged(EInvoicingChoice<string>? value) => RefreshPakistan();

    partial void OnPakistanWithheldChanged(bool value) => RefreshPakistan();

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
            BuyerProvince = PakistanBuyerProvince?.Value
        };
        // FBR takes withholding only as nil or the whole sales tax (error 0008).
        if (PakistanWithheld)
            pakistan.Withheld = FbrDigitalInvoicing.Lines(invoice, PakistanBuyer).Sum(l => l.SalesTax);
        invoice.Pakistan = pakistan;
    }
}
