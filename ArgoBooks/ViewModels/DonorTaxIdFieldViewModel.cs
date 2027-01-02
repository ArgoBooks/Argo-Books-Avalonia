using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The donor's tax number a nonprofit's donor documents print, shown on the customer window only where the country's rules ask for one.</summary>
public partial class DonorTaxIdFieldViewModel : ObservableObject
{
    private DonorIdentifier? _identifier;
    private string _original = string.Empty;

    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private string _label = string.Empty;

    [ObservableProperty]
    private string _help = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error), nameof(HasError))]
    private string _value = string.Empty;

    public string Error => !IsShown || string.IsNullOrWhiteSpace(Value) || _identifier?.IsValid == null || _identifier.IsValid(Value.Trim())
        ? string.Empty
        : _identifier.FormatError ?? string.Empty;

    public bool HasError => Error.Length > 0;

    public bool HasChanges => IsShown && Value.Trim() != _original;

    public bool HasEnteredData => IsShown && !string.IsNullOrWhiteSpace(Value);

    public void Load(string? value)
    {
        var data = App.CompanyManager?.CompanyData;
        _identifier = NonprofitPack.IsOn(data?.Settings) ? NonprofitCountries.For(data).DonorTaxId(LanguageServiceTranslationProvider.Instance) : null;
        IsShown = _identifier != null;
        Label = _identifier?.Label ?? string.Empty;
        Help = _identifier?.Help ?? string.Empty;
        _original = value ?? string.Empty;
        Value = _original;
    }

    /// <summary>The value to save; a hidden field keeps whatever the customer already had.</summary>
    public string? ToSave(string? current) => !IsShown ? current : string.IsNullOrWhiteSpace(Value) ? null : Value.Trim();
}
