using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One code in the tax code picker, with the treatment beside its name.</summary>
public sealed record TaxCodeOption(string Id, string Name, string Treatment)
{
    // A name that already says its treatment, such as "(reverse charge)", is not followed by it a second time.
    public string Display => Treatment.Length == 0 || Name.Contains(Treatment, StringComparison.OrdinalIgnoreCase) ? Name : $"{Name} · {Treatment}";

    public override string ToString() => Display;
}

/// <summary>A purchase kind or product kind from SalesTaxKinds, with the name the owner reads.</summary>
public sealed record TaxKindOption(string Id, string Name)
{
    public override string ToString() => Name;

    /// <summary>The name a kind is listed under, for the change history, or the kind itself when the list doesn't know it.</summary>
    public static string NameOf(IReadOnlyList<TaxKindOption> options, string? id) =>
        id == null ? string.Empty : options.FirstOrDefault(o => o.Id == id)?.Name ?? id;

    /// <summary>The kinds of purchase a category can be, which pick its partly claimable codes.</summary>
    public static IReadOnlyList<TaxKindOption> PurchaseKinds() =>
        SalesTaxKinds.PurchaseKinds.Select(id => new TaxKindOption(id, id switch
        {
            "general" => "General".Translate(),
            "meals" => "Meals".Translate(),
            "entertainment" => "Entertainment".Translate(),
            "vehicles" => "Vehicles".Translate(),
            "fuel" => "Fuel".Translate(),
            "travel" => "Travel".Translate(),
            "gifts" => "Gifts".Translate(),
            "phone" => "Phone".Translate(),
            "capital" => "Equipment and other capital purchases".Translate(),
            _ => id
        })).ToList();

    /// <summary>The kinds of product, which can give a product a rate other than the standard one.</summary>
    public static IReadOnlyList<TaxKindOption> ProductKinds() =>
        SalesTaxKinds.ProductKinds.Select(id => new TaxKindOption(id, id switch
        {
            "standard" => "Standard".Translate(),
            "groceries" => "Groceries".Translate(),
            "freshProduce" => "Fresh fruit and vegetables".Translate(),
            "restaurantMeals" => "Restaurant meals".Translate(),
            "alcohol" => "Alcohol".Translate(),
            "books" => "Books".Translate(),
            "newspapers" => "Newspapers".Translate(),
            "clothing" => "Clothing".Translate(),
            "childrensClothing" => "Children's clothing".Translate(),
            "medicine" => "Medicine".Translate(),
            "medicalDevices" => "Medical devices".Translate(),
            "digitalServices" => "Digital services".Translate(),
            "passengerTransport" => "Passenger transport".Translate(),
            "accommodation" => "Accommodation".Translate(),
            "financialServices" => "Financial services".Translate(),
            "insurance" => "Insurance".Translate(),
            "education" => "Education".Translate(),
            "healthcare" => "Healthcare".Translate(),
            "residentialRent" => "Residential rent".Translate(),
            "land" => "Land".Translate(),
            _ => id
        })).ToList();
}

/// <summary>One tax in the add-a-code form, with the rates as typed.</summary>
public partial class TaxCodePartRow : ObservableObject
{
    [ObservableProperty]
    private RegistrationChoice? _agency;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _percent = string.Empty;

    [ObservableProperty]
    private string _claimablePercent = string.Empty;
}

/// <summary>The searchable list of a company's sales tax codes, and the small form that adds a code of its own.</summary>
public partial class TaxCodePickerViewModel : ViewModelBase
{
    private readonly Func<SalesTaxRulesService> _rules;
    private readonly Func<DateTime> _date;
    private Action<TaxCode>? _onSaved;
    private bool _showingCommon;

    public TaxCodePickerViewModel() : this(() => SalesTaxRulesService.Shared, () => DateTime.Today)
    {
    }

    public TaxCodePickerViewModel(Func<SalesTaxRulesService> rules, Func<DateTime> date)
    {
        _rules = rules;
        _date = date;
    }

    /// <summary>Raised with the id of a code picked from the list.</summary>
    public event Action<string>? CodeChosen;

    public ObservableCollection<TaxCodeOption> Options { get; } = [];

    [ObservableProperty]
    private TaxCodeOption? _selectedOption;

    /// <summary>True on purchase records, where the list holds the codes for purchases instead of sales.</summary>
    [ObservableProperty]
    private bool _forPurchases;

    [ObservableProperty]
    private bool _isFormOpen;

    [ObservableProperty]
    private string _formName = string.Empty;

    [ObservableProperty]
    private string? _formNameError;

    [ObservableProperty]
    private string? _formError;

    public ObservableCollection<TaxCodePartRow> FormParts { get; } = [];

    public ObservableCollection<RegistrationChoice> AgencyOptions { get; } = [];

    /// <summary>The e-invoice codes a new code carries in an e-invoicing country.</summary>
    public TaxCodeEInvoiceFieldsViewModel EInvoice { get; } = new();

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    partial void OnForPurchasesChanged(bool value) => Refresh();

    /// <summary>Fills the list with the codes for sales, or for purchases, on the document's date.</summary>
    public void Refresh()
    {
        string? selected = SelectedOption?.Id;
        Options.Clear();
        if (Data is not { } data) return;

        var catalog = new TaxCodeCatalog(data, _rules());
        foreach (ResolvedTaxCode code in ForPurchases ? catalog.ForPurchases(_date()) : catalog.ForSales(_date()))
            Options.Add(new TaxCodeOption(code.Id, code.Name, TreatmentText(code.Treatment)));
        ShowCommon(selected);
    }

    /// <summary>Shows the code every line shares, or nothing when they differ, without applying it again.</summary>
    public void ShowCommon(string? codeId)
    {
        _showingCommon = true;
        SelectedOption = codeId == null ? null : Options.FirstOrDefault(o => o.Id == codeId) ?? JoinedOption(codeId);
        _showingCommon = false;
    }

    // A kind code charged with the owner's local rate is made per sale, so the list gains it once a line holds it.
    private TaxCodeOption? JoinedOption(string codeId)
    {
        if (codeId.IndexOf(TaxCodeCatalog.LocalJoin) <= 0 || Data is not { } data
            || new TaxCodeCatalog(data, _rules()).Resolve(codeId, _date()) is not { } code) return null;
        var option = new TaxCodeOption(code.Id, code.Name, TreatmentText(code.Treatment));
        Options.Add(option);
        return option;
    }

    partial void OnSelectedOptionChanged(TaxCodeOption? value)
    {
        NotifyManage();
        if (!_showingCommon && value != null)
            CodeChosen?.Invoke(value.Id);
    }

    /// <summary>The place a hand-picked code applies to: where the chooser would use it for this record, else the region the code belongs to, else no place.</summary>
    public static SupplyPlace? PlaceOfPickedCode(TaxChoice? choice, string codeId, ResolvedTaxCode? code)
    {
        if (choice != null && choice.CodeId == codeId) return choice.Place;
        return code is { Region: { Length: > 0 } region }
            ? new SupplyPlace { Country = code.Country, Region = RegionCodes.Normalize(code.Country, region) ?? region }
            : null;
    }

    /// <summary>Raised with the id of a code the owner removed, so a record holding it can choose again.</summary>
    public event Action<string>? CodeRemoved;

    private TaxCode? SelectedOwnCode =>
        SelectedOption is { } option && Data is { } data ? data.TaxCodes.FirstOrDefault(c => c.Id == option.Id) : null;

    /// <summary>True when the picked code is one the company made, which the owner can mark as the default or remove.</summary>
    public bool CanManageSelected => SelectedOwnCode != null;

    public bool SelectedIsDefault => SelectedOwnCode?.IsDefault == true;

    /// <summary>True when the owner's code is one the chooser starts sales with, so marking it the default does something.</summary>
    private bool DefaultCounts => SelectedOwnCode is { } code && TaxCodeChooser.OwnersDefaultCounts(code, _rules());

    public bool ShowMakeDefault => DefaultCounts && !SelectedIsDefault;

    public bool ShowIsDefault => DefaultCounts && SelectedIsDefault;

    /// <summary>Only a code nothing saved names can go, so no record loses the code its tax was worked out with.</summary>
    public bool CanRemoveSelected => SelectedOwnCode is { } code && Data is { } data && !IntegrationTaxCodes.InUse(data, code.Id);

    private void NotifyManage()
    {
        OnPropertyChanged(nameof(CanManageSelected));
        OnPropertyChanged(nameof(SelectedIsDefault));
        OnPropertyChanged(nameof(ShowMakeDefault));
        OnPropertyChanged(nameof(ShowIsDefault));
        OnPropertyChanged(nameof(CanRemoveSelected));
    }

    /// <summary>Marks the picked code as the one new sales at its place start with, taking the mark off any other code there.</summary>
    [RelayCommand]
    private void MakeDefault()
    {
        if (Data is not { } data || SelectedOwnCode is not { } code || code.IsDefault) return;

        List<TaxCode> before = data.TaxCodes.Where(c => c.IsDefault && SamePlace(c, code)).ToList();
        void Apply()
        {
            foreach (TaxCode other in before) other.IsDefault = false;
            code.IsDefault = true;
            NotifyManage();
        }

        var touched = before.Append(code).ToList();
        var history = touched.Select(HistoryFields.DefaultTaxCode.Capture).ToList();
        Apply();
        HistoryFields.Note(HistoryFields.ForEach(touched.Select((c, i) => (c.Name, HistoryFields.DefaultTaxCode.Changes(history[i], c)))));
        App.UndoRedoManager.RecordAction(new DelegateAction($"Make {code.Name} the default tax code", () =>
        {
            code.IsDefault = false;
            foreach (TaxCode other in before) other.IsDefault = true;
            NotifyManage();
        }, Apply));
        App.CompanyManager?.MarkAsChanged();
    }

    /// <summary>Takes out the picked code when nothing saved names it.</summary>
    [RelayCommand]
    private void RemoveCode()
    {
        if (Data is not { } data || SelectedOwnCode is not { } code || IntegrationTaxCodes.InUse(data, code.Id)) return;

        int index = data.TaxCodes.IndexOf(code);
        void Apply()
        {
            data.TaxCodes.Remove(code);
            Refresh();
            CodeRemoved?.Invoke(code.Id);
        }

        Apply();
        HistoryFields.Note(HistoryFields.OneChange("Tax code", code.Name, string.Empty));
        App.UndoRedoManager.RecordAction(new DelegateAction($"Remove tax code {code.Name}", () =>
        {
            data.TaxCodes.Insert(Math.Min(index, data.TaxCodes.Count), code);
            Refresh();
        }, Apply));
        App.CompanyManager?.MarkAsChanged();
    }

    private static bool SamePlace(TaxCode a, TaxCode b) =>
        string.Equals(a.Country, b.Country, StringComparison.OrdinalIgnoreCase)
        && string.Equals(RegionCodes.Normalize(a.Country, a.Region) ?? string.Empty, RegionCodes.Normalize(b.Country, b.Region) ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    public static string TreatmentText(TaxTreatment treatment) => treatment switch
    {
        TaxTreatment.Reduced => "Reduced rate".Translate(),
        TaxTreatment.ZeroRated => "Zero-rated".Translate(),
        TaxTreatment.Exempt => "Exempt".Translate(),
        TaxTreatment.OutOfScope => "Out of scope".Translate(),
        TaxTreatment.ReverseCharge => "Reverse charge".Translate(),
        TaxTreatment.PartlyClaimable => "Partly claimable".Translate(),
        _ => "Standard".Translate()
    };

    /// <summary>Opens the add-a-code form, starting from the part the company's codes are usually made of.</summary>
    public void OpenAddForm(Action<TaxCode>? onSaved = null)
    {
        if (Data is not { } data) return;
        _onSaved = onSaved;
        SalesTaxRulesService rules = _rules();
        CustomPartStart start = CustomTaxCodes.StartingPart(data, rules, _date());

        AgencyOptions.Clear();
        IEnumerable<string> agencies = SalesTaxRegistrations.Of(data).Where(r => !r.IsOss).Select(r => r.AgencyId).Prepend(start.AgencyId);
        foreach (string agencyId in agencies.Distinct())
            AgencyOptions.Add(new RegistrationChoice(agencyId, SalesTaxRegistrations.AgencyName(data, agencyId, rules)));

        FormName = string.Empty;
        FormNameError = null;
        FormError = null;
        FormParts.Clear();
        FormParts.Add(NewRow(AgencyOptions[0], ShownPartName(start.Name), start.Percent));
        EInvoice.Open(EInvoiceCountries.Of(data), start.Percent ?? 0m);
        IsFormOpen = true;
    }

    // The starting names are English defaults, so the form shows them in the owner's language.
    private static string ShownPartName(string name) => name switch
    {
        "Sales tax" => "Sales tax".Translate(),
        "Tax" => "Tax".Translate(),
        _ => name
    };

    private TaxCodePartRow NewRow(RegistrationChoice? agency, string name, decimal? percent)
    {
        string country = agency == null || Data is not { } data ? string.Empty : CustomTaxCodes.CountryOf(data, _rules(), agency.Id);
        return new TaxCodePartRow
        {
            Agency = agency,
            Name = name,
            Percent = percent?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty,
            ClaimablePercent = (TaxCodeCatalog.DefaultClaimableShare(country) * 100m).ToString("0.##", CultureInfo.InvariantCulture)
        };
    }

    [RelayCommand]
    private void AddPart() => FormParts.Add(NewRow(AgencyOptions.FirstOrDefault(), "Tax".Translate(), null));

    [RelayCommand]
    private void RemovePart(TaxCodePartRow? row)
    {
        if (row != null && FormParts.Count > 1)
            FormParts.Remove(row);
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        _onSaved = null;
    }

    [RelayCommand]
    private void SaveCode()
    {
        if (Data is not { } data) return;
        FormNameError = null;
        FormError = null;
        if (string.IsNullOrWhiteSpace(FormName))
        {
            FormNameError = "Give the code a name.".Translate();
            return;
        }

        var parts = new List<CustomPartInput>();
        foreach (TaxCodePartRow row in FormParts)
        {
            if (row.Agency == null || string.IsNullOrWhiteSpace(row.Name))
            {
                FormError = "Each tax needs a name and an agency.".Translate();
                return;
            }

            if (!TryPercent(row.Percent, out decimal percent) || !TryPercent(row.ClaimablePercent, out decimal claimable))
            {
                FormError = "Enter each rate as a percent from 0 to 100.".Translate();
                return;
            }

            parts.Add(new CustomPartInput(row.Agency.Id, row.Name, percent, claimable));
        }

        if (!EInvoice.TryBuild(parts.Sum(p => p.Percent), out TaxCodeEInvoice? eInvoice, out string? eInvoiceError))
        {
            FormError = eInvoiceError;
            return;
        }

        TaxCode code = CustomTaxCodes.Add(data, _rules(), FormName, parts);
        code.EInvoice = eInvoice;
        // The code belongs to the company, so it stays even if the document it was made from is closed unsaved.
        App.CompanyManager?.MarkChangedWithoutUndo();

        Action<TaxCode>? onSaved = _onSaved;
        IsFormOpen = false;
        _onSaved = null;
        Refresh();
        onSaved?.Invoke(code);
    }

    /// <summary>Reads a typed rate such as "5.5", "5,5" or "5.5%", taking a lone "." or "," as the decimal point, since a percent never needs a thousands separator.</summary>
    internal static bool TryPercent(string text, out decimal value)
    {
        value = 0m;
        string typed = text.Trim().TrimEnd('%').Trim();
        return typed.Count(c => c is '.' or ',') <= 1
               && decimal.TryParse(typed.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
               && value is >= 0 and <= 100;
    }
}
