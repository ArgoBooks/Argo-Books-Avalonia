using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The tax code window's e-invoice rows: the EN 16931 category, the exemption reason and the one code the country's own file needs.</summary>
public partial class TaxCodeEInvoiceFieldsViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(CountryCodeLabel))]
    private EInvoiceCountry? _country;

    public bool IsShown => Country != null;

    public IReadOnlyList<EInvoicingChoice<string>> Categories { get; } =
        EInvoiceCodeLists.Categories.Select(c => new EInvoicingChoice<string>(c, $"{EInvoiceCodeLists.CategoryName(c).Translate()} ({c})")).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReason), nameof(ShowCountryCode), nameof(ShowExemption))]
    private EInvoicingChoice<string>? _selectedCategory;

    private string Category => SelectedCategory?.Value ?? EInvoiceCodeLists.Categories[0];

    public ObservableCollection<EInvoicingChoice<string?>> VatexChoices { get; } = [];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedVatex;

    /// <summary>Exempt, reverse-charge, export and out-of-scope supplies say why no tax is charged, except on a CFDI, which has no place for it.</summary>
    public bool ShowReason => (EInvoiceCodeLists.TakesReason(Category) || Country == EInvoiceCountry.SaudiArabia && Category == "Z") && Country != EInvoiceCountry.Mexico;

    [ObservableProperty]
    private string _reason = "";

    public ObservableCollection<EInvoicingChoice<string?>> CountryCodes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExemption))]
    private EInvoicingChoice<string?>? _selectedCountryCode;

    /// <summary>A taxed code's country code follows its rate, so only the other categories ask for one.</summary>
    public bool ShowCountryCode => CountryCodes.Count > 0 && Category != "S";

    public string CountryCodeLabel => Country switch
    {
        EInvoiceCountry.Poland => "KSeF rate (P_12)".Translate(),
        EInvoiceCountry.Hungary => "NAV VAT case".Translate(),
        EInvoiceCountry.Italy => "Natura".Translate(),
        EInvoiceCountry.Greece => "myDATA VAT category".Translate(),
        EInvoiceCountry.Croatia => "HR-CIUS tax category".Translate(),
        EInvoiceCountry.Mexico => "Objeto de impuesto (ObjetoImp)".Translate(),
        _ => string.Empty
    };

    public IReadOnlyList<EInvoicingChoice<string?>> Exemptions { get; } =
        [new(null, "Choose a reason".Translate()), .. EInvoiceCodeLists.MyDataExemptions.Select(Choice)];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedExemption;

    /// <summary>Greece's category 7 (no VAT) names the article of the VAT code it rests on.</summary>
    public bool ShowExemption => Country == EInvoiceCountry.Greece && ShowCountryCode && SelectedCountryCode?.Value == "7";

    /// <summary>Starts the rows for a new code in the company's country, at the rate the form starts from.</summary>
    public void Open(EInvoiceCountry? country, decimal percent)
    {
        Country = country;
        CountryCodes.Clear();
        if (country is { } c && EInvoiceCodeLists.CountryCodes(c) is { } list)
        {
            CountryCodes.Add(new EInvoicingChoice<string?>(null, "Choose a code".Translate()));
            foreach (EInvoiceCode code in list)
                CountryCodes.Add(Choice(code));
        }

        SelectedCategory = null;
        SelectedCategory = Categories.First(o => o.Value == (percent > 0 ? "S" : "Z"));
    }

    partial void OnSelectedCategoryChanged(EInvoicingChoice<string>? value)
    {
        if (value == null)
            return;

        VatexChoices.Clear();
        VatexChoices.Add(new EInvoicingChoice<string?>(null, "None".Translate()));
        // ZATCA takes its own VATEX-SA list, and only for zero-rated, exempt and out-of-scope codes.
        var codes = Country == EInvoiceCountry.SaudiArabia ? Core.EInvoicing.Saudi.ZatcaVatex.For(Core.EInvoicing.Saudi.ZatcaVatex.CategoryFor(value.Value))
            : Country == EInvoiceCountry.UnitedArabEmirates ? (value.Value == "E" ? Core.EInvoicing.Emirati.UaeFacts.ExemptionReasons.Select(r => r.Code).ToList() : [])
            : EInvoiceCodeLists.VatexFor(value.Value);
        foreach (string vatex in codes)
            VatexChoices.Add(new EInvoicingChoice<string?>(vatex, VatexLabel(vatex)));

        TaxCodeEInvoice defaults = TaxCodeEInvoices.WithDefaults(Country, value.Value, 0m);
        SelectedVatex = VatexChoices.FirstOrDefault(v => v.Value == defaults.Vatex) ?? VatexChoices[0];
        SelectedCountryCode = CountryCodes.FirstOrDefault(o => o.Value != null && o.Value == CountryCodeOf(defaults)) ?? CountryCodes.FirstOrDefault();
        SelectedExemption = Exemptions.FirstOrDefault(o => o.Value == defaults.MyDataExemption?.ToString(CultureInfo.InvariantCulture)) ?? Exemptions[0];
        if (!ShowReason)
            Reason = "";
        OnPropertyChanged(nameof(ShowCountryCode));
        OnPropertyChanged(nameof(ShowExemption));
    }

    /// <summary>The codes to save on a code charging <paramref name="percent"/> in total, or the reason they can't be saved.</summary>
    public bool TryBuild(decimal percent, out TaxCodeEInvoice? block, out string? error)
    {
        block = null;
        error = null;
        if (Country is not { } country)
            return true;

        string category = Category;
        if (percent > 0 && category != "S")
        {
            error = "A code that charges tax takes the standard or reduced rate category for e-invoices.".Translate();
            return false;
        }

        if (percent == 0 && category == "S")
        {
            error = "A code without a rate needs an e-invoice category other than standard or reduced rate.".Translate();
            return false;
        }

        TaxCodeEInvoice built = TaxCodeEInvoices.WithDefaults(country, category, percent);
        built.Vatex = ShowReason ? SelectedVatex?.Value : null;
        built.VatexReason = ShowReason && !string.IsNullOrWhiteSpace(Reason) ? Reason.Trim() : null;
        if (ShowCountryCode)
            SetCountryCode(built, SelectedCountryCode?.Value);
        if (ShowExemption)
            built.MyDataExemption = int.TryParse(SelectedExemption?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int exemption) ? exemption : null;

        if (!TaxCodeEInvoices.IsComplete(country, built))
        {
            error = category == "E" && built.Vatex == null && built.VatexReason == null
                ? "Give the exemption reason e-invoices print for this code.".Translate()
                : "Choose the {0} for e-invoices.".TranslateFormat(CountryCodeLabel);
            return false;
        }

        block = built;
        return true;
    }

    private string? CountryCodeOf(TaxCodeEInvoice block) => Country switch
    {
        EInvoiceCountry.Poland => block.KsefP12,
        EInvoiceCountry.Hungary => block.NavCase,
        EInvoiceCountry.Italy => block.ItalyNatura,
        EInvoiceCountry.Greece => block.MyDataVatCategory?.ToString(CultureInfo.InvariantCulture),
        EInvoiceCountry.Croatia => block.HrCategoryName,
        EInvoiceCountry.Mexico => block.MexicoObjetoImp,
        _ => null
    };

    private void SetCountryCode(TaxCodeEInvoice block, string? code)
    {
        switch (Country)
        {
            case EInvoiceCountry.Poland: block.KsefP12 = code; break;
            case EInvoiceCountry.Hungary: block.NavCase = code; break;
            case EInvoiceCountry.Italy: block.ItalyNatura = code; break;
            case EInvoiceCountry.Greece:
                block.MyDataVatCategory = int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out int category) ? category : null;
                if (block.MyDataVatCategory != 7)
                    block.MyDataExemption = null;
                break;
            case EInvoiceCountry.Croatia: block.HrCategoryName = code; break;
            case EInvoiceCountry.Mexico: block.MexicoObjetoImp = code; break;
        }
    }

    private static string VatexLabel(string vatex) =>
        Core.EInvoicing.Saudi.ZatcaVatex.Find(vatex) is { } saudi ? $"{vatex} · {saudi.English.Translate()}"
        : Core.EInvoicing.Emirati.UaeFacts.ExemptionReasons.FirstOrDefault(r => r.Code == vatex) is { } uae ? $"{vatex} · {uae.Name.Translate()}"
        : EInvoiceCodeLists.VatexName(vatex) is var name && name != vatex
            ? $"{vatex} · {name.Translate()}"
            : EInvoiceCodeLists.VatexArticle(vatex) is { } article ? $"{vatex} · {"VAT Directive article {0}".TranslateFormat(article)}" : vatex;

    private static EInvoicingChoice<string?> Choice(EInvoiceCode code) => new(code.Code, code.Code == code.Label ? code.Code : $"{code.Code} · {code.Label}");
}
