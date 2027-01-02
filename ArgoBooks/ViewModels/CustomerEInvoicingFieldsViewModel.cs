using System.Text.Json;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A choice in one of the e-invoicing drop-downs, with the code it saves.</summary>
public sealed record EInvoicingChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The customer window's e-invoicing rows: business or consumer, the IDs e-invoices carry and the details one country asks for.</summary>
public partial class CustomerEInvoicingFieldsViewModel : ObservableObject
{
    private string? _loadedJson;
    private bool? _savedIsConsumer;
    private Core.Models.Czech.CzechInvoiceFile? _savedCzechFile;
    private bool _loading;

    /// <summary>The company's e-invoicing country, which decides the country rows; null hides the section.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(ShowItaly), nameof(ShowGermany), nameof(ShowRomania), nameof(SectionTitle),
        nameof(ShowMexico), nameof(ShowMexicoBusiness), nameof(ShowMexicoConsumer), nameof(ShowBusinessIds), nameof(ShowNationalTaxId), nameof(ShowColombia), nameof(ShowFrance),
        nameof(ShowSingapore), nameof(ShowSingaporeBusiness), nameof(KindHelp),
        nameof(ShowBrazil), nameof(ShowBrazilBusiness), nameof(BrazilCityChoices),
        nameof(ShowPeru), nameof(ShowChile), nameof(ShowPakistan), nameof(ShowKind))]
    private EInvoiceCountry? _country;

    public bool IsShown => Country != null;
    public bool ShowItaly => Country == EInvoiceCountry.Italy;
    public bool ShowGermany => Country == EInvoiceCountry.Germany;
    public bool ShowRomania => Country == EInvoiceCountry.Romania;
    public bool ShowMexico => Country == EInvoiceCountry.Mexico;
    public bool ShowMexicoBusiness => ShowMexico && IsBusiness;
    public bool ShowMexicoConsumer => ShowMexico && !IsBusiness;
    public bool ShowSingapore => Country == EInvoiceCountry.Singapore;
    public bool ShowSingaporeBusiness => ShowSingapore && IsBusiness;

    /// <summary>The customer's Peppol ID, written as scheme:identifier, such as 0195:SGUEN201912345C; a UEN alone is taken as the ID made from it.</summary>
    public string SingaporePeppolId
    {
        get => string.IsNullOrEmpty(ElectronicAddress) ? "" : $"{SelectedScheme?.Value}:{ElectronicAddress}".TrimStart(':');
        set
        {
            var parts = (value ?? "").Trim().Split(':', 2);
            var id = (parts.Length == 2 ? parts[1] : parts[0]).Trim().ToUpperInvariant();
            if (parts.Length == 1 && Core.EInvoicing.Singapore.SingaporeIds.Uen(id) is { } uen)
                id = Core.EInvoicing.Singapore.SingaporeIds.PeppolValue(uen);
            var scheme = parts.Length == 2 ? parts[0].Trim() : id.Length > 0 ? Core.EInvoicing.Singapore.SingaporeIds.PeppolScheme : null;
            ElectronicAddress = id;
            SelectedScheme = Schemes.FirstOrDefault(s => s.Value == scheme) ?? new EInvoicingChoice<string?>(scheme, scheme ?? "");
            OnPropertyChanged();
        }
    }

    /// <summary>The registration number and electronic address rows, which a CFDI, a Colombian factura, an NFS-e, a comprobante, a DTE, an FBR invoice and a Gulf invoice have no place for.</summary>
    public bool ShowBusinessIds => IsBusiness && !ShowMexico && !ShowColombia && !ShowBrazil && !ShowSingapore && Country != EInvoiceCountry.France && !ShowPeru && !ShowChile && !ShowPakistan && !IsGulf;
    public bool ShowNationalTaxId => !ShowMexico && !ShowColombia && !ShowBrazil && !ShowSingapore && Country != EInvoiceCountry.France && !ShowPeru && !ShowChile && !ShowPakistan && !IsGulf;

    /// <summary>The business or consumer choice; FBR asks instead whether the buyer is registered for sales tax.</summary>
    public bool ShowKind => !ShowPakistan;

    public string SectionTitle => Country is { } country
        ? "E-invoicing ({0})".TranslateFormat(EInvoiceCountries.SystemName(country))
        : "E-invoicing".Translate();

    [ObservableProperty]
    private bool _isOpen;

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConsumer), nameof(KindHelp), nameof(ShowMexicoBusiness), nameof(ShowMexicoConsumer), nameof(ShowBusinessIds), nameof(ShowSingaporeBusiness), nameof(ShowFrance),
        nameof(ShowBrazilBusiness))]
    private bool _isBusiness = true;

    public bool IsConsumer
    {
        get => !IsBusiness;
        set => IsBusiness = !value;
    }

    public string KindHelp => (IsBusiness, ShowSingapore) switch
    {
        (true, true) => "Their invoices go to them over InvoiceNow when they have a Peppol ID.".Translate(),
        (true, false) when ShowFrance => "Their e-invoices go through the platforms, to the address the national directory gives.".Translate(),
        (true, false) => "Their e-invoices go through the tax system with their tax number.".Translate(),
        (false, true) => "A person buying for themselves. The sale still goes to IRAS, without their name.".Translate(),
        _ => "A person buying for themselves. Some countries still record the invoice.".Translate(),
    };

    [ObservableProperty]
    private string _legalId = "";

    [ObservableProperty]
    private string _nationalTaxId = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SingaporePeppolId))]
    private string _electronicAddress = "";

    public IReadOnlyList<EInvoicingChoice<string?>> Schemes { get; } =
    [
        new(null, "None".Translate()),
        .. EInvoiceCodeLists.AddressSchemes.Select(s => new EInvoicingChoice<string?>(s, $"{EInvoiceCodeLists.AddressSchemeName(s).Translate()} ({s})"))
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SingaporePeppolId))]
    private EInvoicingChoice<string?>? _selectedScheme;

    [ObservableProperty]
    private string _codiceDestinatario = "";

    [ObservableProperty]
    private string _pec = "";

    [ObservableProperty]
    private string _buyerReference = "";

    public IReadOnlyList<EInvoicingChoice<GermanEInvoiceFormat?>> GermanFormats { get; } =
    [
        new(null, "The company's usual format".Translate()),
        new(GermanEInvoiceFormat.Zugferd, "ZUGFeRD (PDF with the data inside)".Translate()),
        new(GermanEInvoiceFormat.XRechnungUbl, "XRechnung (UBL)".Translate()),
        new(GermanEInvoiceFormat.XRechnungCii, "XRechnung (CII)".Translate()),
        new(GermanEInvoiceFormat.PdfOnly, "PDF only, for a consumer".Translate())
    ];

    [ObservableProperty]
    private EInvoicingChoice<GermanEInvoiceFormat?>? _selectedGermanFormat;

    public IReadOnlyList<EInvoicingChoice<string?>> Counties { get; } =
        [new(null, "Choose a county".Translate()), .. EInvoiceCodeLists.RomanianCounties.Select(c => new EInvoicingChoice<string?>(c.Code, c.Label))];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedCounty;

    [ObservableProperty]
    private string? _codiceError;

    private string? _taxNumber;

    /// <summary>The régimenes the customer's RFC can be under: a company's for 12 characters, a person's for 13.</summary>
    public IReadOnlyList<EInvoicingChoice<string?>> MexicoRegimenes =>
    [
        new(null, "Choose a régimen".Translate()),
        .. SatCatalogs.RegimenesFor(_taxNumber, DateOnly.FromDateTime(DateTime.Today)).Select(r => new EInvoicingChoice<string?>(r.Code, $"{r.Code} · {r.Name}"))
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MexicoUses))]
    private EInvoicingChoice<string?>? _selectedMexicoRegimen;

    /// <summary>The uses the SAT allows under the chosen régimen, since it refuses a CFDI that pairs them wrongly.</summary>
    public IReadOnlyList<EInvoicingChoice<string?>> MexicoUses =>
    [
        new(null, "Ask each time".Translate()),
        .. SatCatalogs.UsesFor(SelectedMexicoRegimen?.Value).Select(u => new EInvoicingChoice<string?>(u.Code, $"{u.Code} · {u.Name}"))
    ];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedMexicoUse;

    [ObservableProperty]
    private string _mexicoPostalCode = "";

    [ObservableProperty]
    private string? _mexicoPostalCodeError;

    partial void OnSelectedMexicoRegimenChanged(EInvoicingChoice<string?>? value)
    {
        if (SelectedMexicoUse != null && !MexicoUses.Contains(SelectedMexicoUse))
            SelectedMexicoUse = MexicoUses[0];
    }

    /// <summary>True when the company's tax system fills a customer's details from its tax number.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LookUpHelp))]
    [NotifyCanExecuteChangedFor(nameof(LookUpCommand))]
    private bool _canLookUp;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookUpCommand))]
    private bool _isLookingUp;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LookUpSucceeded))]
    private string? _lookUpMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LookUpSucceeded))]
    private bool _lookUpFailed;

    public bool LookUpSucceeded => !LookUpFailed && !string.IsNullOrEmpty(LookUpMessage);

    public string LookUpHelp => Country is { } country
        ? "Fill the name, tax number and address from {0} with the tax number above.".TranslateFormat(EInvoiceCountries.SystemName(country))
        : string.Empty;

    /// <summary>What the customer window does when Look up is pressed.</summary>
    public Func<Task>? LookUpRequested { get; set; }

    [RelayCommand(CanExecute = nameof(CanRunLookUp))]
    private async Task LookUp()
    {
        if (LookUpRequested != null)
            await LookUpRequested();
    }

    private bool CanRunLookUp() => CanLookUp && !IsLookingUp;

    private void PickMexicoChoices(CustomerEInvoiceDetails? details)
    {
        OnPropertyChanged(nameof(MexicoRegimenes));
        SelectedMexicoRegimen = MexicoRegimenes.FirstOrDefault(r => r.Value == details?.MexicoRegimenFiscal) ?? MexicoRegimenes[0];
        SelectedMexicoUse = MexicoUses.FirstOrDefault(u => u.Value == details?.MexicoUsoCfdi) ?? MexicoUses[0];
    }

    partial void OnIsBusinessChanged(bool value)
    {
        if (!_loading)
            _savedIsConsumer = !value;
    }

    /// <summary>Fills the rows from the customer, or empties them for a new one.</summary>
    public void Load(CustomerEInvoiceDetails? details, string? taxNumber, EInvoiceCountry? country)
    {
        _loading = true;
        Country = country;
        _savedIsConsumer = details?.IsConsumer;
        _savedCzechFile = details?.CzechFile;
        IsBusiness = !(details?.IsConsumer ?? string.IsNullOrWhiteSpace(taxNumber));
        LegalId = details?.LegalId ?? "";
        NationalTaxId = details?.NationalTaxId ?? "";
        ElectronicAddress = details?.ElectronicAddress ?? "";
        SelectedScheme = Schemes.FirstOrDefault(s => s.Value == details?.ElectronicAddressScheme) ?? Schemes[0];
        CodiceDestinatario = details?.CodiceDestinatario ?? "";
        Pec = details?.Pec ?? "";
        BuyerReference = details?.BuyerReference ?? "";
        SelectedGermanFormat = GermanFormats.FirstOrDefault(f => f.Value == details?.GermanFormat) ?? GermanFormats[0];
        SelectedCounty = Counties.FirstOrDefault(c => c.Value == details?.Subdivision) ?? Counties[0];
        _taxNumber = taxNumber;
        PickMexicoChoices(details);
        MexicoPostalCode = details?.MexicoPostalCode ?? "";
        MexicoPostalCodeError = null;
        LoadColombia(details);
        LoadFrance(details);
        LoadPeruChile(details);
        LoadGulf(details);
        CodiceError = null;
        LookUpMessage = null;
        LookUpFailed = false;
        IsOpen = false;
        _loadedJson = Json(details);
        _loading = false;
    }

    /// <summary>Follows the tax number typed above, so a customer nobody marked follows it too.</summary>
    public void FollowTaxNumber(string? taxNumber)
    {
        _taxNumber = taxNumber;
        OnPropertyChanged(nameof(ColombiaCheckDigitText));
        OnPropertyChanged(nameof(UaeAddressText));
        if (ShowMexico)
            PickMexicoChoices(new CustomerEInvoiceDetails { MexicoRegimenFiscal = SelectedMexicoRegimen?.Value, MexicoUsoCfdi = SelectedMexicoUse?.Value });
        if (_savedIsConsumer == null)
        {
            _loading = true;
            IsBusiness = !string.IsNullOrWhiteSpace(taxNumber);
            _loading = false;
        }
    }

    public void Clear() => Load(null, null, Country);

    public bool HasChanges => IsShown && (Json(ToSave()) != _loadedJson || BrazilChanged || PakistanChanged);

    /// <summary>The details to save, or null when nothing was given.</summary>
    public CustomerEInvoiceDetails? ToSave()
    {
        var details = new CustomerEInvoiceDetails
        {
            IsConsumer = _savedIsConsumer,
            LegalId = Trimmed(LegalId),
            NationalTaxId = Trimmed(NationalTaxId),
            ElectronicAddress = Trimmed(ElectronicAddress),
            ElectronicAddressScheme = Trimmed(ElectronicAddress) == null ? null : SelectedScheme?.Value,
            CodiceDestinatario = Trimmed(CodiceDestinatario)?.ToUpperInvariant(),
            Pec = Trimmed(Pec),
            BuyerReference = Trimmed(BuyerReference),
            Subdivision = SelectedCounty?.Value,
            GermanFormat = SelectedGermanFormat?.Value,
            MexicoRegimenFiscal = SelectedMexicoRegimen?.Value,
            MexicoUsoCfdi = SelectedMexicoUse?.Value,
            MexicoPostalCode = Trimmed(MexicoPostalCode),
            PeruIdentityType = SelectedPeruIdentityType?.Value,
            ChileGiro = Trimmed(ChileGiro),
            ChileComuna = Trimmed(ChileComuna),
            CzechFile = _savedCzechFile,
            FranceSiret = ShowFrance ? Core.EInvoicing.French.FrenchIds.Digits(FranceSiret) is { Length: > 0 } siret ? siret : null : null,
            FranceDirectory = ShowFrance ? SelectedDirectoryEntry() : null
        };
        SaveColombia(details);
        SaveGulf(details);
        return Json(details) == Json(new CustomerEInvoiceDetails()) ? null : details;
    }

    /// <summary>Checks the rows, opening the section to show what is wrong.</summary>
    public bool Validate()
    {
        CodiceError = null;
        if (ShowItaly && Trimmed(CodiceDestinatario) is { } code && (code.Length is not (6 or 7) || !code.All(char.IsAsciiLetterOrDigit)))
            CodiceError = "A recipient code has 7 letters and digits, or 6 for a public office.".Translate();
        MexicoPostalCodeError = ShowMexicoBusiness && Trimmed(MexicoPostalCode) is { } postal && (postal.Length != 5 || !postal.All(char.IsAsciiDigit))
            ? "A Mexican postal code has 5 digits.".Translate()
            : null;

        if (CodiceError != null || MexicoPostalCodeError != null)
            IsOpen = true;
        return CodiceError == null && MexicoPostalCodeError == null;
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Json(CustomerEInvoiceDetails? details) => details == null ? "" : JsonSerializer.Serialize(details);
}
