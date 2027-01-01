using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The customer window's rows for Saudi Arabia (the national address ZATCA asks for) and the UAE (the licence, emirate and network address PINT AE asks for).</summary>
public partial class CustomerEInvoicingFieldsViewModel
{
    private bool IsGulf => Country is EInvoiceCountry.SaudiArabia or EInvoiceCountry.UnitedArabEmirates;

    public bool ShowSaudiBusiness => Country == EInvoiceCountry.SaudiArabia && IsBusiness;
    public bool ShowSaudiConsumer => Country == EInvoiceCountry.SaudiArabia && !IsBusiness;
    public bool ShowUaeBusiness => Country == EInvoiceCountry.UnitedArabEmirates && IsBusiness;
    public bool ShowUaeConsumer => Country == EInvoiceCountry.UnitedArabEmirates && !IsBusiness;

    [ObservableProperty]
    private string _arabicName = "";

    [ObservableProperty]
    private string _buildingNumber = "";

    [ObservableProperty]
    private string _district = "";

    [ObservableProperty]
    private string _additionalNumber = "";

    /// <summary>The IDs ZATCA takes for a buyer with no VAT number.</summary>
    public IReadOnlyList<EInvoicingChoice<string?>> SaudiIdSchemes { get; } =
    [
        new(null, "None, they have a VAT number".Translate()),
        new("CRN", "Commercial registration".Translate()),
        new("MOM", "MOMRAH licence".Translate()),
        new("MLS", "MHRSD licence".Translate()),
        new("700", "700 number".Translate()),
        new("SAG", "MISA licence".Translate()),
        new("OTH", "Other ID".Translate())
    ];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedSaudiIdScheme;

    public IReadOnlyList<EInvoicingChoice<UaeRegistrationType?>> UaeRegistrationTypes { get; } =
    [
        new(UaeRegistrationType.TradeLicence, "Trade licence".Translate()),
        new(UaeRegistrationType.EmiratesId, "Emirates ID".Translate()),
        new(UaeRegistrationType.Passport, "Passport".Translate()),
        new(UaeRegistrationType.CabinetDecision, "Cabinet decision".Translate())
    ];

    [ObservableProperty]
    private EInvoicingChoice<UaeRegistrationType?>? _selectedUaeRegistrationType;

    [ObservableProperty]
    private string _uaeIssuingAuthority = "";

    public IReadOnlyList<EInvoicingChoice<string?>> Emirates { get; } =
        [new(null, "Choose an emirate".Translate()), .. UaeFacts.Emirates.Select(e => new EInvoicingChoice<string?>(e.Code, e.Name.Translate()))];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedEmirate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UaeAddressText))]
    private bool _uaeOnNetwork = true;

    public string UaeAddressText => UaeOnNetwork
        ? UaeFacts.ParticipantId(_taxNumber) is { } address
            ? "Their e-invoices go to {0}, worked out from their TRN.".TranslateFormat(address)
            : "Their address on the network comes from their TRN, once it is filled in above.".Translate()
        : "Their e-invoices are reported to the FTA under {0}, and Argo emails them the PDF.".TranslateFormat(UaeFacts.NotOnSystem);

    partial void OnCountryChanged(EInvoiceCountry? value) => NotifyGulf();

    partial void OnIsBusinessChanged(bool oldValue, bool newValue) => NotifyGulf();

    private void NotifyGulf()
    {
        OnPropertyChanged(nameof(ShowSaudiBusiness));
        OnPropertyChanged(nameof(ShowSaudiConsumer));
        OnPropertyChanged(nameof(ShowUaeBusiness));
        OnPropertyChanged(nameof(ShowUaeConsumer));
    }

    private void LoadGulf(CustomerEInvoiceDetails? details)
    {
        ArabicName = details?.NameArabic ?? "";
        BuildingNumber = details?.BuildingNumber ?? "";
        District = details?.District ?? "";
        AdditionalNumber = details?.AdditionalNumber ?? "";
        SelectedSaudiIdScheme = SaudiIdSchemes.FirstOrDefault(s => s.Value == details?.SaudiIdScheme) ?? SaudiIdSchemes[0];
        SelectedUaeRegistrationType = UaeRegistrationTypes.FirstOrDefault(t => t.Value == details?.UaeRegistrationType) ?? UaeRegistrationTypes[0];
        UaeIssuingAuthority = details?.UaeIssuingAuthority ?? "";
        SelectedEmirate = Emirates.FirstOrDefault(e => e.Value == details?.Emirate) ?? Emirates[0];
        UaeOnNetwork = details?.ElectronicAddress != UaeFacts.NotOnSystemId;
        OnPropertyChanged(nameof(UaeAddressText));
    }

    private void SaveGulf(CustomerEInvoiceDetails details)
    {
        if (Country == EInvoiceCountry.SaudiArabia)
        {
            details.NameArabic = Trimmed(ArabicName);
            details.BuildingNumber = Trimmed(BuildingNumber);
            details.District = Trimmed(District);
            details.AdditionalNumber = Trimmed(AdditionalNumber);
            details.SaudiIdScheme = SelectedSaudiIdScheme?.Value;
        }
        else if (Country == EInvoiceCountry.UnitedArabEmirates && IsBusiness)
        {
            details.UaeRegistrationType = details.LegalId == null ? null : SelectedUaeRegistrationType?.Value;
            details.UaeIssuingAuthority = Trimmed(UaeIssuingAuthority);
            details.Emirate = SelectedEmirate?.Value;
            // A buyer on the network receives on the address their TRN gives, so only the stand-in for one who isn't is kept.
            details.ElectronicAddressScheme = UaeOnNetwork ? null : UaeFacts.Scheme;
            details.ElectronicAddress = UaeOnNetwork ? null : UaeFacts.NotOnSystemId;
        }
    }
}
