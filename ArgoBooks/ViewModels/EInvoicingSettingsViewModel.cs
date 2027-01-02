using System.Runtime.CompilerServices;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Where a company's e-invoicing stands, as the status panel at the top of the tab shows it.</summary>
public enum EInvoicingStatus
{
    NotConnected,
    TestEnvironment,
    Connected,
    FileRoute,
    FileRouteOff
}

/// <summary>One step of the "What to do first" list, with the site it happens on.</summary>
public sealed record EInvoicingStep(int Number, string Text, string? LinkText = null, string? Url = null)
{
    public bool HasLink => Url != null;
}

/// <summary>The E-invoicing settings tab: an editable copy of the company's setup for its country, saved with the other settings.</summary>
public partial class EInvoicingSettingsViewModel : ObservableObject
{
    private CompanyData? _data;
    private EInvoiceCountry? _country;
    private bool _fileHasPassword;
    private bool _connectAfterPassword;
    private bool _accountChangeConfirmed;
    private EInvoiceCountrySettings? _loaded;
    private EInvoiceCountrySettings? _draft;
    private EInvoiceCredentials _loadedCredentials = new();
    private EInvoiceCredentials _credentials = new();
    private CompanyEInvoiceIdentity _loadedIdentity = new();
    private CompanyEInvoiceIdentity _identity = new();
    private string? _loadedVat;
    private string? _vat;
    private bool _hasHomeRegistration;
    private string _baseline = string.Empty;

    /// <summary>Raised after any edit, so the settings modal can tell it has unsaved changes.</summary>
    public event Action? Changed;

    /// <summary>Raised when a step needs the company file to have a password first.</summary>
    public event Action? PasswordNeeded;

    /// <summary>True when the company's country has e-invoicing switched on, which is when the tab shows.</summary>
    public bool IsAvailable => _draft != null;

    public EInvoiceCountry? Country => _country;

    public bool IsPoland => _country == EInvoiceCountry.Poland;
    public bool IsHungary => _country == EInvoiceCountry.Hungary;
    public bool IsItaly => _country == EInvoiceCountry.Italy;
    public bool IsGreece => _country == EInvoiceCountry.Greece;
    public bool IsRomania => _country == EInvoiceCountry.Romania;
    public bool IsCroatia => _country == EInvoiceCountry.Croatia;
    public bool IsSlovakia => _country == EInvoiceCountry.Slovakia;
    public bool IsGermany => _country == EInvoiceCountry.Germany;
    public bool IsMexico => _country == EInvoiceCountry.Mexico;
    public bool IsColombia => _country == EInvoiceCountry.Colombia;
    public bool IsSpain => _country == EInvoiceCountry.Spain;
    public bool IsSingapore => _country == EInvoiceCountry.Singapore;
    public bool IsBrazil => _country == EInvoiceCountry.Brazil;

    /// <summary>The name of the country's e-invoicing system, the page's heading.</summary>
    public string SystemName => _country is EInvoiceCountry.Pakistan ? "FBR Digital Invoicing" : _country is { } country ? EInvoiceCountries.SystemName(country) : string.Empty;

    /// <summary>Whether the company's plan includes the premium e-invoicing features, such as watching a German mailbox.</summary>
    public bool HasPremium { get; private set; }

    /// <summary>The certificates a token or the computer's store offers; tests replace it.</summary>
    internal static Func<IReadOnlyList<EInvoiceCertificateInfo>> StoreCertificates { get; set; } = AnafCertificates.System.List;

    /// <summary>Whether this computer can present a certificate from its store, which Linux can't, so Romania keeps the SPV upload there.</summary>
    internal static Func<bool> CertificatesSupported { get; set; } = () => AnafCertificates.Supported;

    /// <summary>Takes a fresh copy of the company's setup, dropping any edit not yet saved.</summary>
    public void Load(CompanyData? data, bool fileHasPassword, bool hasPremium)
    {
        _data = data;
        _fileHasPassword = fileHasPassword;
        _connectAfterPassword = false;
        _accountChangeConfirmed = false;
        HasPremium = hasPremium;
        _country = EInvoiceCountries.For(data);
        ConnectionMessage = null;
        AuditMessage = null;
        IsAuditOpen = false;
        NewOperatorName = string.Empty;
        NewOperatorOib = string.Empty;

        if (data == null || _country is not { } country)
        {
            _loaded = _draft = null;
            _baseline = string.Empty;
            OnPropertyChanged(string.Empty);
            return;
        }

        var eInvoicing = data.Settings.EInvoicing;
        _loaded = eInvoicing?.For(country) is { } live ? EInvoiceSettingsDraft.Copy(live) : new EInvoicingSettings().Ensure(country);
        _draft = EInvoiceSettingsDraft.Copy(_loaded);
        // A French setup not saved yet starts from how the company files its VAT, which the first save keeps.
        if (eInvoicing?.For(country) == null && _draft is FranceEInvoiceSettings fresh)
            Core.EInvoicing.French.FrenchReports.FillFromFiling(data, fresh);
        _loadedCredentials = EInvoiceSettingsDraft.Copy(eInvoicing?.Credentials ?? new EInvoiceCredentials());
        _credentials = EInvoiceSettingsDraft.Copy(_loadedCredentials);
        _loadedIdentity = EInvoiceSettingsDraft.Copy(data.Settings.Company.EInvoicing ?? new CompanyEInvoiceIdentity());
        _identity = EInvoiceSettingsDraft.Copy(_loadedIdentity);
        var home = EInvoiceSettingsDraft.HomeRegistration(data);
        _hasHomeRegistration = home != null;
        _loadedVat = _vat = string.IsNullOrWhiteSpace(home?.Number) ? null : home.Number;
        LoadNumbering(data, country);
        LoadFieldTexts();
        _colombiaResponsibilities = null;
        FillColombiaResolutions();
        _baseline = Fingerprint();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Puts the tab back to the company's saved setup.</summary>
    public void Revert() => Load(_data, _fileHasPassword, HasPremium);

    /// <summary>True when anything on the tab differs from the company's saved setup.</summary>
    public bool HasChanges => _draft != null && Fingerprint() != _baseline;

    /// <summary>True when a key, password or certificate was added, changed or removed.</summary>
    public bool SecretsChanged => EInvoiceSettingsDraft.Fingerprint(_credentials) != EInvoiceSettingsDraft.Fingerprint(_loadedCredentials);

    /// <summary>True when saving would keep a secret in a company file that has no password to encrypt it.</summary>
    public bool NeedsPasswordToSave => _draft != null && SecretsChanged && !EInvoiceCredentialStore.CanStore(_fileHasPassword);

    /// <summary>What stops the tab saving, in plain words, or null when it can save.</summary>
    public string? SaveProblem => _draft == null ? null : NumberingProblem ?? OperatorProblem;

    /// <summary>Called by the settings modal when the company file gets or loses its password.</summary>
    public void PasswordChanged(bool fileHasPassword)
    {
        _fileHasPassword = fileHasPassword;
        Refresh(nameof(NeedsPasswordNotice));
        if (fileHasPassword && _connectAfterPassword)
        {
            _connectAfterPassword = false;
            _ = TestConnectionAsync();
        }
    }

    /// <summary>Writes the tab's edits into the company, leaving alone anything the edits didn't touch. False when there was nothing to save.</summary>
    public bool Save()
    {
        if (_data is not { } data || _country is not { } country || _draft == null || _loaded == null || !HasChanges)
            return false;

        Tidy();
        if (EInvoiceSettingsDraft.Fingerprint(_draft) != EInvoiceSettingsDraft.Fingerprint(_loaded))
            EInvoiceSettingsDraft.ApplyChanges(_loaded, _draft, (data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(country));
        if (SecretsChanged)
            EInvoiceCredentialStore.Set(data, _fileHasPassword, live => EInvoiceSettingsDraft.ApplyChanges(_loadedCredentials, _credentials, live));
        if (_accountChangeConfirmed)
            data.IrasData = null;
        if (EInvoiceSettingsDraft.Fingerprint(_identity) != EInvoiceSettingsDraft.Fingerprint(_loadedIdentity))
            EInvoiceSettingsDraft.ApplyChanges(_loadedIdentity, _identity, data.Settings.Company.EInvoicing ??= new CompanyEInvoiceIdentity());
        if (_vat != _loadedVat && EInvoiceSettingsDraft.HomeRegistration(data) is { } home)
            home.Number = _vat ?? string.Empty;
        SaveNumbering(data, country);

        Load(data, _fileHasPassword, HasPremium);
        return true;
    }

    private string Fingerprint() => string.Join('\n',
        EInvoiceSettingsDraft.Fingerprint(_draft),
        EInvoiceSettingsDraft.Fingerprint(_credentials),
        EInvoiceSettingsDraft.Fingerprint(_identity),
        _vat,
        NumberingFingerprint());

    // Blank boxes are kept as no value, so an emptied field means the same as one never filled in.
    private void Tidy()
    {
        foreach (var target in new object?[] { _draft, _credentials, _identity })
            if (target != null)
                EInvoiceSettingsDraft.Tidy(target);
        _vat = string.IsNullOrWhiteSpace(_vat) ? null : _vat.Trim();
        KeepPlace();
    }

    #region Editing helpers

    private T? Draft<T>() where T : EInvoiceCountrySettings => _draft as T;

    /// <summary>The settings as saved in the company now, which the outbox keeps up to date while the tab is open.</summary>
    private EInvoiceCountrySettings? Live => _country is { } country ? _data?.Settings.EInvoicing?.For(country) : null;

    private void Edit<T>(T current, T value, Action<T> set, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
            return;
        set(value);
        Refresh(name);
    }

    private static readonly string[] Derived =
    [
        nameof(Status), nameof(StatusTitle), nameof(StatusDetail), nameof(IsStatusOn), nameof(IsStatusTest), nameof(IsStatusNeutral),
        nameof(ShowSwitchEnvironment), nameof(SwitchEnvironmentText), nameof(ShowStatusTestConnection), nameof(ShowCheckMailbox),
        nameof(ShowTurnOn), nameof(ShowTurnOff), nameof(ShowSectionTestConnection), nameof(IsLiveRoute), nameof(IsFileRoute),
        nameof(ShowConnection), nameof(Steps), nameof(HasSteps), nameof(LockText), nameof(ShowLock), nameof(NeedsPasswordNotice),
        nameof(InvoicePreview), nameof(CorrectivePreview), nameof(NumberingProblem), nameof(HasNumberingProblem), nameof(CanChangeOwnSeries),
        nameof(OperatorChoices), nameof(SelectedOperator), nameof(KsefCertificate), nameof(KsefOfflineCertificate),
        nameof(FinaCertificate), nameof(FiscalCertificate), nameof(TokenValidText), nameof(UsesKsefCertificate), nameof(UsesKsefToken),
        nameof(HasChanges), nameof(StartDate), nameof(SavedCertificateText), nameof(SelectedCertificate),
        nameof(MexicoRegimenChoices), nameof(SelectedMexicoRegimen), nameof(FacturapiKeyHint), nameof(MexicoPendingText), nameof(HasMexicoPending),
        nameof(ChileResolutionPreview), nameof(ChileSignerRutError), nameof(ChileCertificate), nameof(HasChileFolios),
        nameof(SingaporePeppolId), nameof(UenProblem), nameof(HasUenProblem), nameof(IrasRequirementText), nameof(CorppassText), nameof(IrasDataText),
        nameof(NeedsCorppassAdmin), nameof(SingaporePeppolStatus), nameof(RequirementFrom), nameof(RequirementWarning), nameof(HasRequirementWarning),
        nameof(ColombiaCheckDigit),
        nameof(AeatCertificate), nameof(IcpCertificate), nameof(BrazilCityChoices), nameof(BrazilServiceChoices), nameof(SelectedBrazilCity), nameof(SelectedBrazilSimples),
        nameof(SelectedBrazilService), nameof(BrazilRegimeNotice),
        nameof(SelectedPakistanProvince), nameof(SelectedPakistanActivity), nameof(SelectedPakistanSector), nameof(PakistanScenarios),
        nameof(PakistanScenariosHint), nameof(FbrProductionTokenHint)
    ];

    private void Refresh(string? name = null)
    {
        if (name != null)
            OnPropertyChanged(name);
        foreach (var derived in Derived)
            OnPropertyChanged(derived);
        Changed?.Invoke();
    }

    #endregion

    #region Status

    /// <summary>Where the company's e-invoicing stands now.</summary>
    public EInvoicingStatus Status => _draft switch
    {
        null => EInvoicingStatus.NotConnected,
        _ when !UsesLiveRoute => _draft.Enabled ? EInvoicingStatus.FileRoute : EInvoicingStatus.FileRouteOff,
        { Enabled: false } => EInvoicingStatus.NotConnected,
        // Italy's PEC, Romania's certificate and Singapore's access point reach the live system straight away; none has a test one.
        { Environment: EInvoiceEnvironment.Test } when !IsItaly && !IsRomania && !IsSingapore => EInvoicingStatus.TestEnvironment,
        _ => EInvoicingStatus.Connected
    };

    public bool IsStatusOn => Status is EInvoicingStatus.Connected or EInvoicingStatus.FileRoute;
    public bool IsStatusTest => Status == EInvoicingStatus.TestEnvironment;
    public bool IsStatusNeutral => Status is EInvoicingStatus.NotConnected or EInvoicingStatus.FileRouteOff;

    public bool ShowSwitchEnvironment => Status == EInvoicingStatus.TestEnvironment;
    public string SwitchEnvironmentText => IsGreece || IsSlovakia || IsMexico ? "Switch to live".Translate() : "Switch to production".Translate();
    public bool ShowStatusTestConnection => Status == EInvoicingStatus.Connected && !IsItaly && !IsSaudi;
    public bool ShowCheckMailbox => Status == EInvoicingStatus.Connected && IsItaly;
    public bool ShowTurnOn => Status == EInvoicingStatus.FileRouteOff;
    public bool ShowTurnOff => Status == EInvoicingStatus.FileRoute;
    public bool ShowSectionTestConnection => UsesLiveRoute && !ShowStatusTestConnection && !IsSaudi;

    /// <summary>True when invoices go to the tax system from Argo, false when Argo saves files for the owner to upload, as Germany always does and Italy and Romania do until sending from Argo is switched on.</summary>
    private bool UsesLiveRoute => _draft != null && !IsGermany && (!(IsItaly || IsRomania) || (HasRouteChoice && _draft.Route == EInvoiceRouteChoice.Live));

    /// <summary>True when the sign-in sections show: the company sends from Argo rather than saving files.</summary>
    public bool ShowConnection => UsesLiveRoute;

    #endregion

    #region Route choice

    /// <summary>True for Italy and Romania once sending from Argo is switched on; until then they save files only.</summary>
    public bool HasRouteChoice => (IsItaly && EInvoicingRelease.ItalyPec) || (IsRomania && EInvoicingRelease.RomaniaCertificate && CertificatesSupported());

    public bool IsLiveRoute
    {
        get => UsesLiveRoute;
        set
        {
            if (_draft == null || !HasRouteChoice || value == UsesLiveRoute)
                return;
            _draft.Route = value ? EInvoiceRouteChoice.Live : EInvoiceRouteChoice.FileExport;
            // A route Argo sends on starts only once its connection test passes.
            if (value)
                _draft.Enabled = false;
            ConnectionMessage = null;
            Refresh();
        }
    }

    public bool IsFileRoute
    {
        get => !UsesLiveRoute;
        set => IsLiveRoute = !value;
    }

    #endregion

    #region Commands

    [ObservableProperty]
    private bool _isTesting;

    /// <summary>The answer to the last connection test or mailbox check, in plain words.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnectionMessage))]
    private string? _connectionMessage;

    [ObservableProperty]
    private bool _connectionOk;

    public bool HasConnectionMessage => !string.IsNullOrEmpty(ConnectionMessage);

    /// <summary>True when the country keeps a secret in the company file; Romania's certificate stays on its token.</summary>
    private bool KeepsSecrets => !IsRomania && !IsGermany;

    /// <summary>Signs in with the details on the tab, without saving them, and turns sending on when it works.</summary>
    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (_data == null || _country is not { } country || _draft == null || IsTesting || !await ConfirmAccountChangeAsync())
            return;

        if (KeepsSecrets && !EInvoiceCredentialStore.CanStore(_fileHasPassword))
        {
            _connectAfterPassword = true;
            ConnectionOk = false;
            ConnectionMessage = "Add a password to this company file first. It encrypts the keys Argo keeps.".Translate();
            PasswordNeeded?.Invoke();
            return;
        }

        IsTesting = true;
        ConnectionMessage = null;
        try
        {
            Tidy();
            var scratch = EInvoiceSettingsDraft.ForTest(_data, _draft, _credentials, _identity, _vat);
            var tried = scratch.Settings.EInvoicing!.Ensure(country);
            var before = EInvoiceSettingsDraft.Copy(tried);
            var route = EInvoiceModules.For(country)?.CreateRoute(EInvoiceRouteContext.For(scratch, country));
            if (route == null)
            {
                ConnectionOk = false;
                ConnectionMessage = "Argo Books can't connect to {0} yet.".TranslateFormat(ServiceName);
                return;
            }

            var result = await route.TestConnectionAsync(CancellationToken.None);
            if (result.Ok)
            {
                EInvoiceSettingsDraft.ApplyChanges(before, tried, _draft);
                if (IsColombia)
                    FillColombiaResolutions();
                _draft.Enabled = true;
                _draft.LastConnectedAt = DateTime.Now;
                _draft.StartDate ??= DateTime.Today;
                if (result.Environment is { } environment)
                    _draft.Environment = environment;
                if (result.ValidUntil is { } validUntil && _draft is PolandEInvoiceSettings poland)
                    poland.TokenValidUntil = validUntil;
                if (result.PlanName is { } plan)
                {
                    if (_draft is GreeceEInvoiceSettings greece) greece.PlanName = plan;
                    if (_draft is SlovakiaEInvoiceSettings slovakia) slovakia.PlanName = plan;
                }
            }
            // Facturapi's list of what the organization still needs is worth showing when it can't stamp live yet.
            else if (_draft is MexicoEInvoiceSettings)
                EInvoiceSettingsDraft.ApplyChanges(before, tried, _draft);
            // A company Storecove made before a later step failed is kept, so the next test doesn't make a second one.
            else if (_draft is SingaporeEInvoiceSettings singapore && tried is SingaporeEInvoiceSettings { LegalEntityId: { } entity })
                singapore.LegalEntityId = entity;
            ConnectionOk = result.Ok;
            ConnectionMessage = string.IsNullOrWhiteSpace(result.Summary)
                ? (result.Ok ? "Connected.".Translate() : "The connection didn't work. Check the details and try again.".Translate())
                : result.Summary.Translate();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Network, "E-invoicing connection test");
            ConnectionOk = false;
            ConnectionMessage = "Argo Books couldn't reach {0}. Check your internet connection and try again.".TranslateFormat(ServiceName);
        }
        finally
        {
            IsTesting = false;
            Refresh();
        }
    }

    /// <summary>True when the API key on the tab replaces the one the company registered with, which moves it to another access point account.</summary>
    public bool ReplacesAccessPointAccount => !_accountChangeConfirmed && _loaded is SingaporeEInvoiceSettings { LegalEntityId: not null }
        && _loadedCredentials.AccessPointApiKey is { Length: > 0 } saved && _credentials.AccessPointApiKey is { Length: > 0 } typed && typed != saved;

    /// <summary>Asks the owner before a new API key moves the company to another account, then starts its registration and its IRAS data again there.</summary>
    public async Task<bool> ConfirmAccountChangeAsync()
    {
        if (!ReplacesAccessPointAccount || Draft<SingaporeEInvoiceSettings>() is not { } singapore)
            return true;
        if (App.ConfirmationDialog is { } dialog && await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "Use another access point account?".Translate(),
                Message = "The new API key is for another account. Argo registers your company and Peppol ID there, your Corppass Admin authorises them again, and your invoice data goes to IRAS again from the date the requirement applies.".Translate(),
                PrimaryButtonText = "Use the new key".Translate(),
                CancelButtonText = "Cancel".Translate()
            }) != ConfirmationResult.Primary)
            return false;

        _accountChangeConfirmed = true;
        singapore.LegalEntityId = null;
        singapore.PeppolIdActive = false;
        singapore.IrasRequestedOn = null;
        singapore.CorppassAuthorisedOn = null;
        singapore.AccessPointEvents = [];
        singapore.LastConnectedAt = null;
        Refresh();
        return true;
    }

    /// <summary>Moves from the test system to the real one. Sending stops until the production details pass a connection test.</summary>
    [RelayCommand]
    private void SwitchEnvironment()
    {
        if (_draft == null)
            return;
        _draft.Environment = EInvoiceEnvironment.Production;
        _draft.Enabled = false;
        _draft.LastConnectedAt = null;
        ConnectionOk = false;
        ConnectionMessage = IsSaudi
            ? "Get a code for production from the Fatoora portal, then press Connect with ZATCA.".Translate()
            : "Enter the details you use for production, then press Test connection.".Translate();
        Refresh();
    }

    /// <summary>Starts issuing e-invoice files, from today unless a start date is set.</summary>
    [RelayCommand]
    private void TurnOn()
    {
        if (_draft == null)
            return;
        _draft.Enabled = true;
        _draft.StartDate ??= DateTime.Today;
        Refresh();
    }

    [RelayCommand]
    private void TurnOff()
    {
        if (_draft == null)
            return;
        _draft.Enabled = false;
        Refresh();
    }

    /// <summary>Asks the settings modal for a company file password, so secrets can be kept.</summary>
    [RelayCommand]
    private void AddPassword() => PasswordNeeded?.Invoke();

    #endregion

    #region Start date

    /// <summary>The first issue date that goes to the tax system; earlier invoices stay as they are.</summary>
    public DateTimeOffset? StartDate
    {
        get => _draft?.StartDate is { } date ? new DateTimeOffset(date.Date) : null;
        set
        {
            if (_draft == null)
                return;
            Edit(_draft.StartDate, value?.Date, v => _draft.StartDate = v);
        }
    }

    #endregion

    #region Secrets

    /// <summary>True when the file has no password, so keys can't be kept until it gets one.</summary>
    public bool NeedsPasswordNotice => _draft != null && ShowsSecrets && !EInvoiceCredentialStore.CanStore(_fileHasPassword);

    /// <summary>True when the page shows a field for a secret: a sign-in for the tax system, or Germany's mailbox password.</summary>
    private bool ShowsSecrets => KeepsSecrets ? UsesLiveRoute : IsGermany && WatchMailbox;

    public bool ShowLock => _draft != null && !string.IsNullOrEmpty(LockText);

    #endregion

    /// <summary>Shows a date the way the tab writes it: "today at 11:06", or the day and time.</summary>
    private static string When(DateTime moment) => moment.Date == DateTime.Today
        ? "today at {0}".TranslateFormat(moment.ToString("t", System.Globalization.CultureInfo.CurrentCulture))
        : "{0} at {1}".TranslateFormat(moment.ToString(DateFormats.Short, System.Globalization.CultureInfo.CurrentCulture),
            moment.ToString("t", System.Globalization.CultureInfo.CurrentCulture));
}
