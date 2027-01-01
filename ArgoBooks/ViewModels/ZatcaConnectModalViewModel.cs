using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public enum ZatcaConnectStep
{
    Code,
    Checking,
    Done
}

public enum ZatcaCheckState
{
    Waiting,
    Running,
    Passed,
    Failed
}

/// <summary>One of the sample documents ZATCA checks before it issues the production certificate.</summary>
public sealed partial class ZatcaCheckRow(ZatcaCheckDocument document) : ObservableObject
{
    public ZatcaCheckDocument Document { get; } = document;

    public string Name => Document switch
    {
        ZatcaCheckDocument.StandardInvoice => "Tax invoice".Translate(),
        ZatcaCheckDocument.StandardCreditNote => "Credit note on a tax invoice".Translate(),
        ZatcaCheckDocument.StandardDebitNote => "Debit note on a tax invoice".Translate(),
        ZatcaCheckDocument.SimplifiedInvoice => "Simplified tax invoice".Translate(),
        ZatcaCheckDocument.SimplifiedCreditNote => "Credit note on a simplified invoice".Translate(),
        _ => "Debit note on a simplified invoice".Translate()
    };

    public string How => Document is ZatcaCheckDocument.StandardInvoice or ZatcaCheckDocument.StandardCreditNote or ZatcaCheckDocument.StandardDebitNote
        ? "Sent for clearance".Translate()
        : "Sent as a report".Translate();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting), nameof(IsRunning), nameof(IsPassed), nameof(IsFailed), nameof(StateText))]
    private ZatcaCheckState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private int _warnings;

    public bool IsWaiting => State == ZatcaCheckState.Waiting;
    public bool IsRunning => State == ZatcaCheckState.Running;
    public bool IsPassed => State == ZatcaCheckState.Passed;
    public bool IsFailed => State == ZatcaCheckState.Failed;

    public string StateText => State switch
    {
        ZatcaCheckState.Running => "Checking".Translate(),
        ZatcaCheckState.Passed when Warnings == 1 => "Passed, 1 warning".Translate(),
        ZatcaCheckState.Passed when Warnings > 1 => "Passed, {0} warnings".TranslateFormat(Warnings),
        ZatcaCheckState.Passed => "Passed".Translate(),
        ZatcaCheckState.Failed => "Failed".Translate(),
        _ => "Waiting".Translate()
    };
}

/// <summary>
/// Connects this computer to ZATCA as one of the company's units: the owner types a one-time code from the Fatoora portal,
/// Argo makes the unit's key and certificate request, passes ZATCA's compliance checks and keeps the production certificate.
/// </summary>
public partial class ZatcaConnectModalViewModel : ViewModelBase
{
    private CompanyData? _data;

    /// <summary>Runs the onboarding with ZATCA; the build replaces it with the real calls, and until then the window says it can't connect.</summary>
    internal Func<ZatcaConnectModalViewModel, CancellationToken, Task<bool>>? Onboard { get; set; }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCodeStep), nameof(IsCheckingStep), nameof(IsDoneStep), nameof(CanConnect))]
    private ZatcaConnectStep _step;

    public bool IsCodeStep => Step == ZatcaConnectStep.Code;
    public bool IsCheckingStep => Step == ZatcaConnectStep.Checking;
    public bool IsDoneStep => Step == ZatcaConnectStep.Done;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnect))]
    private string _code = string.Empty;

    [ObservableProperty]
    private bool _useSimulation;

    public bool UseProduction
    {
        get => !UseSimulation;
        set => UseSimulation = !value;
    }

    partial void OnUseSimulationChanged(bool value) => OnPropertyChanged(nameof(UseProduction));

    public bool CanConnect => IsCodeStep && Code.Count(char.IsAsciiDigit) == 6;

    /// <summary>What the certificate request tells ZATCA about the unit, as label and value.</summary>
    public ObservableCollection<EInvoiceField> RequestFields { get; } = [];

    public ObservableCollection<ZatcaCheckRow> Checks { get; } = [];

    [ObservableProperty]
    private string _checkingText = string.Empty;

    public ObservableCollection<EInvoiceField> DoneFields { get; } = [];

    [ObservableProperty]
    private string _doneText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public void Open(CompanyData data, bool renew = false)
    {
        _data = data;
        var saudi = (SaudiEInvoiceSettings)(data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(Core.EInvoicing.EInvoiceCountry.SaudiArabia);
        saudi.UnitSerial ??= ZatcaFacts.UnitSerial(AppInfo.VersionNumber, Guid.NewGuid());
        Title = renew ? "Renew this unit's certificate".Translate() : "Connect with ZATCA".Translate();
        Subtitle = "{0} · VAT number {1}".TranslateFormat(data.Settings.Company.Name, EInvoiceSettingsDraft.HomeRegistration(data)?.Number ?? string.Empty);
        UseSimulation = saudi.Environment == EInvoiceEnvironment.Test && !saudi.Enabled;
        Code = string.Empty;
        ErrorMessage = null;
        FillRequest(data, saudi);
        Checks.Clear();
        foreach (var document in ZatcaFacts.ChecksFor(saudi.InvoiceTypes))
            Checks.Add(new ZatcaCheckRow(document));
        Step = ZatcaConnectStep.Code;
        IsOpen = true;
    }

    private void FillRequest(CompanyData data, SaudiEInvoiceSettings saudi)
    {
        var company = data.Settings.Company;
        RequestFields.Clear();
        RequestFields.Add(new EInvoiceField("Taxpayer".Translate(), company.EInvoicing?.NameArabic is { Length: > 0 } arabic ? $"{company.Name} · {arabic}" : company.Name));
        RequestFields.Add(new EInvoiceField("VAT number".Translate(), EInvoiceSettingsDraft.HomeRegistration(data)?.Number ?? string.Empty));
        RequestFields.Add(new EInvoiceField("Unit".Translate(), saudi.UnitName ?? string.Empty));
        RequestFields.Add(new EInvoiceField("Branch".Translate(), saudi.BranchName ?? string.Empty));
        RequestFields.Add(new EInvoiceField("Serial".Translate(), saudi.UnitSerial ?? string.Empty));
        RequestFields.Add(new EInvoiceField("Issues".Translate(), saudi.InvoiceTypes switch
        {
            ZatcaInvoiceTypes.StandardOnly => "Tax invoices".Translate(),
            ZatcaInvoiceTypes.SimplifiedOnly => "Simplified tax invoices".Translate(),
            _ => "Tax invoices and simplified tax invoices".Translate()
        }));
        RequestFields.Add(new EInvoiceField("Address".Translate(), string.Join(", ",
            new[] { company.EInvoicing?.District, company.City }.Where(s => !string.IsNullOrWhiteSpace(s)))));
        RequestFields.Add(new EInvoiceField("Line of business".Translate(), saudi.Industry ?? string.Empty));
    }

    /// <summary>Shows the checks as they stand, with the line above them saying what is happening.</summary>
    public void ShowChecking(string text)
    {
        CheckingText = text;
        Step = ZatcaConnectStep.Checking;
    }

    /// <summary>Shows the finished unit: its certificate and where its chain of invoices starts.</summary>
    public void ShowDone(SaudiEInvoiceSettings saudi)
    {
        DoneFields.Clear();
        DoneFields.Add(new EInvoiceField(saudi.Environment == EInvoiceEnvironment.Test ? "Simulation certificate".Translate() : "Production certificate".Translate(),
            saudi.CertificateValidUntil is { } until ? "Valid until {0}".TranslateFormat(DateFormatService.Format(until)) : string.Empty));
        DoneFields.Add(new EInvoiceField("Unit".Translate(), saudi.UnitName ?? string.Empty));
        DoneFields.Add(new EInvoiceField("Serial".Translate(), saudi.UnitSerial ?? string.Empty));
        DoneFields.Add(new EInvoiceField("Next invoice counter".Translate(), (saudi.Counter + 1).ToString(System.Globalization.CultureInfo.CurrentCulture)));
        DoneText = saudi.Environment == EInvoiceEnvironment.Test
            ? "Invoices from this unit now go to ZATCA's simulation, where they don't count for tax.".Translate()
            : "From now on, tax invoices are cleared by ZATCA before your customer gets them, and simplified invoices are reported within 24 hours.".Translate();
        Step = ZatcaConnectStep.Done;
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (!CanConnect)
            return;
        ErrorMessage = null;
        if (Onboard == null)
        {
            ErrorMessage = "Argo Books can't connect to ZATCA yet.".Translate();
            return;
        }
        ShowChecking("Asking ZATCA for a compliance certificate...".Translate());
        if (!await Onboard(this, CancellationToken.None))
            Step = ZatcaConnectStep.Code;
    }

    [RelayCommand]
    private static void OpenPortal() => UrlHelper.SafeOpenUrl(ZatcaFacts.PortalUrl);

    [RelayCommand]
    private void Close() => IsOpen = false;
}
