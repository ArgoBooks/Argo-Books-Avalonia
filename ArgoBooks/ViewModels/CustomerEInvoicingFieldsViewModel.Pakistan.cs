using System.Text.Json;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The customer window's FBR rows: whether the buyer is registered for sales tax, where the goods go, and what FBR said about the number.</summary>
public partial class CustomerEInvoicingFieldsViewModel
{
    private string? _loadedPakistanJson;
    private CustomerPakistan? _pakistanCheck;

    public bool ShowPakistan => Country == EInvoiceCountry.Pakistan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PakistanUnregistered), nameof(PakistanBuyerHelp))]
    private bool _pakistanRegistered = true;

    public bool PakistanUnregistered
    {
        get => !PakistanRegistered;
        set => PakistanRegistered = !value;
    }

    public string PakistanBuyerHelp => PakistanRegistered
        ? "Their NTN above goes on each invoice, and FBR loads the invoice into their Annex-A so they can claim the sales tax.".Translate()
        : "Each sale to them carries 4% further tax on top of the 18% sales tax. Their CNIC above is optional but worth giving.".Translate();

    public IReadOnlyList<EInvoicingChoice<string?>> PakistanProvinceChoices { get; } =
        [new(null, "Choose a province".Translate()), .. FbrDigitalInvoicing.Provinces.Select(p => new EInvoicingChoice<string?>(p, FbrDigitalInvoicing.ProvinceName(p)))];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedPakistanProvince;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPakistanCheck))]
    private string? _pakistanCheckLine;

    [ObservableProperty]
    private bool _pakistanCheckOk;

    public bool HasPakistanCheck => !string.IsNullOrEmpty(PakistanCheckLine);

    /// <summary>Set by the customer window, which holds the number to check.</summary>
    public Func<Task>? FbrCheckRequested { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckWithFbrCommand))]
    private bool _isCheckingWithFbr;

    /// <summary>Asks FBR whether the number above is registered for sales tax and on today's Active Taxpayers List.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckWithFbr))]
    private async Task CheckWithFbr()
    {
        if (FbrCheckRequested != null)
            await FbrCheckRequested();
    }

    private bool CanCheckWithFbr() => !IsCheckingWithFbr;

    /// <summary>Keeps what FBR answered, and sets the buyer type it means: registered and active, or else unregistered for further tax.</summary>
    public void TakeFbrCheck(bool registered, bool? active, DateTime day)
    {
        _pakistanCheck = new CustomerPakistan { FbrRegistration = registered ? "Registered" : "unregistered", FbrActive = active, CheckedOn = day };
        PakistanRegistered = registered && active != false;
        ShowPakistanCheck(_pakistanCheck);
    }

    /// <summary>Shows why FBR couldn't be asked, in place of its answer.</summary>
    public void ShowFbrCheckProblem(string problem)
    {
        PakistanCheckOk = false;
        PakistanCheckLine = problem;
    }

    public void LoadPakistan(CustomerPakistan? pakistan)
    {
        PakistanRegistered = (pakistan?.BuyerType ?? FbrBuyerType.Registered) == FbrBuyerType.Registered;
        SelectedPakistanProvince = PakistanProvinceChoices.FirstOrDefault(c => c.Value == pakistan?.Province) ?? PakistanProvinceChoices[0];
        _pakistanCheck = pakistan;
        ShowPakistanCheck(pakistan);
        _loadedPakistanJson = PakistanJson(PakistanToSave());
    }

    private void ShowPakistanCheck(CustomerPakistan? pakistan)
    {
        if (pakistan?.CheckedOn is not { } checkedOn || pakistan.FbrRegistration == null)
        {
            PakistanCheckLine = null;
            return;
        }
        var day = DateFormatService.Format(checkedOn);
        var registered = string.Equals(pakistan.FbrRegistration, "Registered", StringComparison.OrdinalIgnoreCase);
        PakistanCheckOk = registered && pakistan.FbrActive == true;
        PakistanCheckLine = (registered, pakistan.FbrActive) switch
        {
            (true, true) => "FBR: registered for sales tax and on the Active Taxpayers List. Checked {0}.".TranslateFormat(day),
            (true, null) => "FBR: registered for sales tax. Its Active Taxpayers List status couldn't be read. Checked {0}.".TranslateFormat(day),
            (true, _) => "FBR: registered, but not on the Active Taxpayers List, so sales to them carry further tax. Checked {0}.".TranslateFormat(day),
            _ => "FBR: this number is not registered for sales tax. Checked {0}.".TranslateFormat(day)
        };
    }

    /// <summary>The FBR details to save, or null when nothing was given.</summary>
    public CustomerPakistan? PakistanToSave()
    {
        var pakistan = new CustomerPakistan
        {
            BuyerType = PakistanRegistered ? FbrBuyerType.Registered : FbrBuyerType.Unregistered,
            Province = SelectedPakistanProvince?.Value,
            FbrRegistration = _pakistanCheck?.FbrRegistration,
            FbrActive = _pakistanCheck?.FbrActive,
            CheckedOn = _pakistanCheck?.CheckedOn
        };
        return PakistanJson(pakistan) == PakistanJson(new CustomerPakistan()) ? null : pakistan;
    }

    private bool PakistanChanged => ShowPakistan && PakistanJson(PakistanToSave()) != _loadedPakistanJson;

    private static string PakistanJson(CustomerPakistan? pakistan) => pakistan == null ? "" : JsonSerializer.Serialize(pakistan);
}
