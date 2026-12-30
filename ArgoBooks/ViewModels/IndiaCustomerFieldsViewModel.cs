using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The customer window's GST rows for an Indian company: the customer's GST status and GSTIN, and their PAN when TCS is collected from them.</summary>
public partial class IndiaCustomerFieldsViewModel : ObservableObject
{
    private GstStatus _loadedStatus = GstStatus.Unregistered;
    private string _loadedGstin = "";
    private string? _loadedTaxNumber;
    private string _loadedPan = "";
    private GstinLine _line = GstinLine.Empty;
    private bool _loading;

    public IndiaCustomerFieldsViewModel()
    {
        SelectedStatus = Statuses.First(s => s.Value == GstStatus.Unregistered);
    }

    public IReadOnlyList<IndiaChoice<GstStatus>> Statuses { get; } = IndiaFieldText.CustomerStatuses();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(ShowGstin), nameof(ShowPan), nameof(StateNote), nameof(HasChanges))]
    private IndiaChoice<GstStatus>? _selectedStatus;

    public GstStatus Status => SelectedStatus?.Value ?? GstStatus.Unregistered;

    /// <summary>Consumers and overseas customers have no GSTIN, so the box shows only for the others.</summary>
    public bool ShowGstin => IndiaFieldText.HasGstin(Status);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GstinCheck), nameof(StateNote), nameof(HasChanges))]
    private string _gstin = "";

    /// <summary>The line under a valid GSTIN, such as "Maharashtra (27) · check digit OK".</summary>
    public string? GstinCheck => _line.Check;

    [ObservableProperty]
    private string? _gstinError;

    /// <summary>True when the company collects TCS on its sales, which a buyer's PAN sets the rate of.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPan))]
    private bool _collectsTcs;

    /// <summary>A GSTIN carries the PAN, so the box shows only for a customer without one.</summary>
    public bool ShowPan => CollectsTcs && !ShowGstin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private string _pan = "";

    [ObservableProperty]
    private string? _panError;

    partial void OnPanChanged(string value) =>
        PanError = IndianIds.Clean(value).Length >= 10 && !IndianIds.IsPan(value) ? IndianIds.PanMessage.Translate() : null;

    /// <summary>The state on the customer's address, as the window holds it: an ISO code such as "MH" or a state's name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateNote))]
    private string? _addressState;

    [ObservableProperty]
    private string? _addressCountry;

    /// <summary>Raised with the state of a valid GSTIN as it is typed, so the window can fill an address that has none.</summary>
    public event EventHandler<GstState>? GstinStateFound;

    /// <summary>A note when the GSTIN's state isn't the address's, since the place of supply follows the delivery address.</summary>
    public string? StateNote =>
        ShowGstin && _line.State is { } registered && GstStates.ForRegion(AddressState) is { } address && address.Code != registered.Code
            ? "Their GSTIN is registered in {0}. Place of supply follows where the goods are delivered, which you can change on each invoice."
                .TranslateFormat(registered.Label)
            : null;

    /// <summary>Whether the status or the GSTIN differs from what was loaded.</summary>
    public bool HasChanges =>
        Status != _loadedStatus || (ShowGstin && IndianIds.Clean(Gstin) != IndianIds.Clean(_loadedGstin))
        || (ShowPan && IndianIds.Clean(Pan) != IndianIds.Clean(_loadedPan));

    partial void OnGstinChanged(string value)
    {
        _line = IndiaFieldText.Gstin(value);
        GstinError = _line.Error;
        if (!_loading && _line.State is { IsoCode: not null } state)
            GstinStateFound?.Invoke(this, state);
    }

    /// <summary>Fills the rows from a saved customer, or empties them for a new one.</summary>
    public void Load(Customer? customer)
    {
        _loading = true;
        try
        {
            var taxNumber = customer?.TaxNumber?.Trim() ?? "";
            var status = customer == null ? GstStatus.Unregistered : customer.India?.GstStatus ?? StatusBefore(customer, taxNumber);
            SelectedStatus = Statuses.First(s => s.Value == status);
            Gstin = IndiaFieldText.HasGstin(status) ? taxNumber : "";
            GstinError = _line.Error;
            _loadedStatus = status;
            _loadedGstin = Gstin;
            _loadedTaxNumber = customer?.TaxNumber;
            Pan = _loadedPan = customer?.India?.Pan ?? "";
            PanError = null;
        }
        finally
        {
            _loading = false;
        }
        OnPropertyChanged(nameof(HasChanges));
    }

    public void Clear() => Load(null);

    /// <summary>Whether the rows can be saved: a status that carries a GSTIN needs a valid one.</summary>
    public bool Validate()
    {
        if (!ShowGstin)
        {
            GstinError = null;
            PanError = ShowPan && IndianIds.Clean(Pan).Length > 0 && !IndianIds.IsPan(Pan) ? IndianIds.PanMessage.Translate() : null;
            return PanError == null;
        }

        if (string.IsNullOrWhiteSpace(Gstin))
        {
            GstinError = IndiaFieldText.MissingGstinMessage.Translate();
            return false;
        }

        GstinError = _line.Error;
        return _line.IsValid;
    }

    /// <summary>The India details and tax number to save; an overseas customer keeps its saved number, such as a foreign VAT number, which decides where its services are taxed.</summary>
    public (CustomerIndia India, string? TaxNumber) ToSave()
    {
        string? taxNumber;
        if (ShowGstin)
            taxNumber = IndianIds.Clean(Gstin) is { Length: > 0 } gstin ? gstin : null;
        else
            taxNumber = Status == GstStatus.Overseas && _loadedStatus == GstStatus.Overseas ? _loadedTaxNumber : null;
        // A customer kept out of TCS keeps the PAN saved before, and one with a GSTIN needs none of their own.
        var pan = ShowPan ? IndianIds.IsPan(Pan) ? IndianIds.Clean(Pan) : null : ShowGstin ? null : Blank(_loadedPan);
        return (new CustomerIndia { GstStatus = Status, Pan = pan }, taxNumber);
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text;

    // A customer saved before the company used India's fields has only a tax number and an address to go by.
    private static GstStatus StatusBefore(Customer customer, string taxNumber)
    {
        if (IndianIds.CheckGstin(taxNumber).IsValid)
            return GstStatus.Registered;
        var country = customer.Address.Country;
        if (!string.IsNullOrWhiteSpace(country) && !CraFormat.IsIndia(country))
            return GstStatus.Overseas;
        return taxNumber.Length > 0 ? GstStatus.Registered : GstStatus.Unregistered;
    }
}
