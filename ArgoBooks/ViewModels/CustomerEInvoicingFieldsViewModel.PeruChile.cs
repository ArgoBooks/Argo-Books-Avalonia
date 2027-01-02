using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The customer rows Peru and Chile ask for: the kind of identity document a Peruvian customer gave, and a Chilean customer's giro and comuna.</summary>
public partial class CustomerEInvoicingFieldsViewModel
{
    public bool ShowPeru => Country == EInvoiceCountry.Peru;
    public bool ShowChile => Country == EInvoiceCountry.Chile;

    public IReadOnlyList<EInvoicingChoice<string?>> PeruIdentityTypes { get; } =
    [
        new(null, "Read from the tax number".Translate()),
        .. PeruDocuments.IdentityTypes.Where(t => t.Code != PeruDocuments.NoDocument).Select(t => new EInvoicingChoice<string?>(t.Code, t.Name))
    ];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedPeruIdentityType;

    [ObservableProperty]
    private string _chileGiro = "";

    [ObservableProperty]
    private string _chileComuna = "";

    private void LoadPeruChile(Core.EInvoicing.Details.CustomerEInvoiceDetails? details)
    {
        SelectedPeruIdentityType = PeruIdentityTypes.FirstOrDefault(t => t.Value == details?.PeruIdentityType) ?? PeruIdentityTypes[0];
        ChileGiro = details?.ChileGiro ?? "";
        ChileComuna = details?.ChileComuna ?? "";
    }
}
