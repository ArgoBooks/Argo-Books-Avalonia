using System.Text.Json;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The customer window's NFS-e rows: the customer's city and inscrição municipal, and whether it withholds ISS.</summary>
public partial class CustomerEInvoicingFieldsViewModel
{
    private string? _loadedBrazilJson;

    public bool ShowBrazil => Country == EInvoiceCountry.Brazil;
    public bool ShowBrazilBusiness => ShowBrazil && IsBusiness;

    private IReadOnlyList<EInvoicingChoice<string?>>? _brazilCityChoices;

    // The 5,571 cities are listed only for a Brazilian company, so no other customer window reads the list.
    public IReadOnlyList<EInvoicingChoice<string?>> BrazilCityChoices => ShowBrazil
        ? _brazilCityChoices ??= [new(null, "Choose a city".Translate()), .. BrazilCities.All.Select(c => new EInvoicingChoice<string?>(c.Code, c.Label))]
        : [];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedBrazilCity;

    [ObservableProperty]
    private string _brazilMunicipalRegistration = "";

    [ObservableProperty]
    private bool _brazilWithholdsIss = true;

    public string BrazilWithholdingHelp => "On services where the law makes a company customer withhold ISS, such as fairs and events (17.10), they pay the ISS to the city and pay you the rest. Untick it if a court order or exemption frees them from withholding.".Translate();

    public void LoadBrazil(CustomerBrazil? brazil)
    {
        SelectedBrazilCity = BrazilCityChoices.FirstOrDefault(c => c.Value == brazil?.MunicipalityCode) ?? BrazilCityChoices.FirstOrDefault();
        BrazilMunicipalRegistration = brazil?.MunicipalRegistration ?? "";
        BrazilWithholdsIss = brazil?.WithholdsIss ?? true;
        _loadedBrazilJson = BrazilJson(BrazilToSave());
    }

    /// <summary>The NFS-e details to save, or null when nothing was given.</summary>
    public CustomerBrazil? BrazilToSave()
    {
        var brazil = new CustomerBrazil
        {
            MunicipalityCode = SelectedBrazilCity?.Value,
            MunicipalRegistration = Trimmed(BrazilMunicipalRegistration),
            WithholdsIss = BrazilWithholdsIss,
            FinalConsumer = !IsBusiness
        };
        return BrazilJson(brazil) == BrazilJson(new CustomerBrazil()) ? null : brazil;
    }

    private bool BrazilChanged => ShowBrazil && BrazilJson(BrazilToSave()) != _loadedBrazilJson;

    private static string BrazilJson(CustomerBrazil? brazil) => brazil == null ? "" : JsonSerializer.Serialize(brazil);
}
