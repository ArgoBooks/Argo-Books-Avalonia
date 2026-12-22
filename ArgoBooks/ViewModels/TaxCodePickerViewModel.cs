using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One code in the tax code picker, with the treatment beside its name.</summary>
public sealed record TaxCodeOption(string Id, string Name, string Treatment)
{
    public string Display => Treatment.Length == 0 ? Name : $"{Name} · {Treatment}";

    public override string ToString() => Display;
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
    private string? _formError;

    public ObservableCollection<TaxCodePartRow> FormParts { get; } = [];

    public ObservableCollection<RegistrationChoice> AgencyOptions { get; } = [];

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
        SelectedOption = codeId == null ? null : Options.FirstOrDefault(o => o.Id == codeId);
        _showingCommon = false;
    }

    partial void OnSelectedOptionChanged(TaxCodeOption? value)
    {
        if (!_showingCommon && value != null)
            CodeChosen?.Invoke(value.Id);
    }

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
        FormError = null;
        FormParts.Clear();
        FormParts.Add(NewRow(AgencyOptions[0], ShownPartName(start.Name), start.Percent));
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
        if (string.IsNullOrWhiteSpace(FormName))
        {
            FormError = "Give the code a name.".Translate();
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

        TaxCode code = CustomTaxCodes.Add(data, _rules(), FormName, parts);
        // The code belongs to the company, so it stays even if the document it was made from is closed unsaved.
        App.CompanyManager?.MarkChangedWithoutUndo();

        Action<TaxCode>? onSaved = _onSaved;
        IsFormOpen = false;
        _onSaved = null;
        Refresh();
        onSaved?.Invoke(code);
    }

    private static bool TryPercent(string text, out decimal value) =>
        decimal.TryParse(text.Trim().TrimEnd('%').Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value)
        && value is >= 0 and <= 100;
}
