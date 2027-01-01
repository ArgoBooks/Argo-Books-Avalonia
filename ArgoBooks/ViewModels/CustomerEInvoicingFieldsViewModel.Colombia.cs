using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The customer window's DIAN rows: the kind of document the tax number is, whether the customer is a company, its responsibilities and municipality.</summary>
public partial class CustomerEInvoicingFieldsViewModel
{
    public bool ShowColombia => Country == EInvoiceCountry.Colombia;

    public IReadOnlyList<EInvoicingChoice<string>> ColombiaIdTypes { get; } =
        DianCodes.IdTypes.Select(t => new EInvoicingChoice<string>(t.Key, $"{t.Key} · {t.Value}")).ToList();

    [ObservableProperty]
    private EInvoicingChoice<string>? _selectedColombiaIdType;

    public IReadOnlyList<EInvoicingChoice<string>> ColombiaPersonTypes { get; } =
    [
        new("1", "Company (persona jurídica)".Translate()),
        new("2", "Person (persona natural)".Translate())
    ];

    [ObservableProperty]
    private EInvoicingChoice<string>? _selectedColombiaPersonType;

    [ObservableProperty]
    private string _colombiaMunicipality = string.Empty;

    [ObservableProperty]
    private bool _colombiaGranContribuyente;

    [ObservableProperty]
    private bool _colombiaAutorretenedor;

    [ObservableProperty]
    private bool _colombiaAgenteRetencionIva;

    /// <summary>The check digit of the NIT typed above, which DIAN checks.</summary>
    public string ColombiaCheckDigitText => DianIds.CheckDigit(_taxNumber) is { } dv
        ? "Check digit {0}. DIAN refuses an invoice when the NIT's check digit is wrong.".TranslateFormat(dv)
        : "Type the NIT in Tax number above; Argo works out its check digit.".Translate();

    private void LoadColombia(CustomerEInvoiceDetails? details)
    {
        SelectedColombiaIdType = ColombiaIdTypes.FirstOrDefault(t => t.Value == (details?.ColombiaIdType ?? "31"));
        SelectedColombiaPersonType = ColombiaPersonTypes.FirstOrDefault(t => t.Value == (details?.ColombiaPersonType ?? "1"));
        ColombiaMunicipality = details?.ColombiaMunicipality ?? string.Empty;
        var responsibilities = details?.ColombiaResponsibilities ?? [];
        ColombiaGranContribuyente = responsibilities.Contains("O-13");
        ColombiaAutorretenedor = responsibilities.Contains("O-15");
        ColombiaAgenteRetencionIva = responsibilities.Contains("O-23");
        OnPropertyChanged(nameof(ColombiaCheckDigitText));
    }

    private void SaveColombia(CustomerEInvoiceDetails details)
    {
        if (!ShowColombia)
            return;
        details.ColombiaIdType = SelectedColombiaIdType?.Value;
        details.ColombiaPersonType = SelectedColombiaPersonType?.Value;
        details.ColombiaMunicipality = Trimmed(ColombiaMunicipality);
        var responsibilities = new List<string>();
        if (ColombiaGranContribuyente)
            responsibilities.Add("O-13");
        if (ColombiaAutorretenedor)
            responsibilities.Add("O-15");
        if (ColombiaAgenteRetencionIva)
            responsibilities.Add("O-23");
        details.ColombiaResponsibilities = responsibilities.Count > 0 ? responsibilities : null;
    }
}
