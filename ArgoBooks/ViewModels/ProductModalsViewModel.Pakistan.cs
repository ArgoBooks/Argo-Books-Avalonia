using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The product window's FBR rows for a Pakistani company: the HS code, FBR's unit and, for Third Schedule goods, the retail price.</summary>
public partial class ProductModalsViewModel
{
    /// <summary>Whether the company posts to FBR, whose invoice lines carry an HS code and FBR's unit in place of an e-invoice unit code.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnitCode))]
    private bool _isPakistan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PakistanUnitHint))]
    private string _modalPakistanHsCode = string.Empty;

    [ObservableProperty]
    private string _modalPakistanUnit = string.Empty;

    [ObservableProperty]
    private string _modalPakistanRetailPrice = string.Empty;

    [ObservableProperty]
    private string? _modalPakistanHsCodeError;

    [ObservableProperty]
    private string? _modalPakistanRetailPriceError;

    /// <summary>FBR's units as PRAL's list gives them, or the ones its documents show until Test connection has read the list, with the saved one kept.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _pakistanUnitChoices = FbrDigitalInvoicing.Units;

    /// <summary>The units FBR takes for the HS code typed, once Test connection has asked PRAL.</summary>
    public string PakistanUnitHint =>
        App.CompanyManager?.CompanyData is { } data && FbrDigitalInvoicing.SettingsOf(data)?.HsUnits.GetValueOrDefault(ModalPakistanHsCode.Trim()) is { Count: > 0 } units
            ? "FBR takes {0} for this HS code.".TranslateFormat(string.Join(", ", units))
            : "As FBR's unit list names it. FBR refuses a unit that doesn't go with the HS code.".Translate();

    private void LoadPakistan(Core.Models.Entities.Product? product)
    {
        IsPakistan = EInvoiceCountries.Of(App.CompanyManager?.CompanyData) == EInvoiceCountry.Pakistan;
        ModalPakistanHsCode = product?.Pakistan?.HsCode ?? string.Empty;
        ModalPakistanUnit = product?.Pakistan?.FbrUnit ?? string.Empty;
        ModalPakistanRetailPrice = product?.Pakistan?.RetailPrice is { } retail ? retail.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
        ModalPakistanHsCodeError = null;
        ModalPakistanRetailPriceError = null;
        var data = App.CompanyManager?.CompanyData;
        IReadOnlyList<string> units = data != null && FbrDigitalInvoicing.SettingsOf(data) is { Units.Count: > 0 } settings ? settings.Units : FbrDigitalInvoicing.Units;
        PakistanUnitChoices = ModalPakistanUnit.Length > 0 && !units.Contains(ModalPakistanUnit) ? [ModalPakistanUnit, .. units] : units;
    }

    private string? PakistanState => IsPakistan ? $"{ModalPakistanHsCode.Trim()}|{ModalPakistanUnit.Trim()}|{ModalPakistanRetailPrice.Trim()}" : null;

    /// <summary>The FBR details to keep, or null when none were given.</summary>
    private ProductPakistan? PakistanToSave()
    {
        var pakistan = new ProductPakistan
        {
            HsCode = string.IsNullOrWhiteSpace(ModalPakistanHsCode) ? null : ModalPakistanHsCode.Trim(),
            FbrUnit = string.IsNullOrWhiteSpace(ModalPakistanUnit) ? null : ModalPakistanUnit.Trim(),
            RetailPrice = decimal.TryParse(ModalPakistanRetailPrice, NumberStyles.Number, CultureInfo.CurrentCulture, out var retail) && retail > 0 ? retail : null
        };
        return pakistan.IsEmpty ? null : pakistan;
    }

    /// <summary>Adds each changed FBR detail to the history's list of changed fields.</summary>
    private static void TrackPakistanChanges(Dictionary<string, Core.Models.FieldChange> changes, ProductPakistan? oldPakistan, ProductPakistan? newPakistan)
    {
        void Track(string field, string? oldValue, string? newValue)
        {
            if (!string.Equals(oldValue ?? "", newValue ?? "", StringComparison.Ordinal))
                changes[field] = new Core.Models.FieldChange { OldValue = oldValue ?? "", NewValue = newValue ?? "" };
        }

        Track("HS code", oldPakistan?.HsCode, newPakistan?.HsCode);
        Track("FBR unit", oldPakistan?.FbrUnit, newPakistan?.FbrUnit);
        Track("Retail price", oldPakistan?.RetailPrice?.ToString(CultureInfo.InvariantCulture), newPakistan?.RetailPrice?.ToString(CultureInfo.InvariantCulture));
    }

    private bool ValidatePakistan()
    {
        ModalPakistanHsCodeError = null;
        ModalPakistanRetailPriceError = null;
        if (!IsPakistan)
            return true;
        if (!string.IsNullOrWhiteSpace(ModalPakistanHsCode) && !FbrDigitalInvoicing.IsHsCode(ModalPakistanHsCode.Trim()))
            ModalPakistanHsCodeError = "Type the HS code as FBR takes it, four digits, a point and four digits, such as 5208.5200.".Translate();
        if (!string.IsNullOrWhiteSpace(ModalPakistanRetailPrice)
            && !(decimal.TryParse(ModalPakistanRetailPrice, NumberStyles.Number, CultureInfo.CurrentCulture, out var retail) && retail > 0))
            ModalPakistanRetailPriceError = "Type the retail price printed on the goods, such as 1250, or leave it empty.".Translate();
        return ModalPakistanHsCodeError == null && ModalPakistanRetailPriceError == null;
    }
}
