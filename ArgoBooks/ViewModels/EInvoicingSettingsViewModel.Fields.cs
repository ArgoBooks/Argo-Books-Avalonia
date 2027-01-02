using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Singapore;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A certificate file on the tab. Its bytes and password stay in the unsaved credentials; its name is read from the file.</summary>
public sealed class EInvoicingCertificateSlot(
    Func<byte[]?> file, Action<byte[]?> setFile, Func<string?> password, Action<string?> setPassword,
    Action<EInvoiceCertificateInfo?> read, Action changed) : ObservableObject
{
    public EInvoiceCertificateInfo? Info { get; private set; }

    public bool HasFile => file() != null;

    public string? Password
    {
        get => password();
        set
        {
            var text = string.IsNullOrEmpty(value) ? null : value;
            if (text == password())
                return;
            setPassword(text);
            Update();
        }
    }

    public string Name => !HasFile ? "Not added".Translate() : Info?.Name ?? "Enter the certificate's password.".Translate();

    public string? ValidText => Info is { } info ? "Valid to {0}.".TranslateFormat(DateFormatService.Format(info.ValidTo)) : null;

    public bool HasValidText => ValidText != null;

    public string ChooseText => HasFile ? "Change".Translate() : "Choose file...".Translate();

    /// <summary>Takes the content of a .p12 or .pfx file the owner picked.</summary>
    public void SetFile(byte[] content)
    {
        setFile(content);
        Update();
    }

    public void Remove()
    {
        setFile(null);
        setPassword(null);
        Update();
    }

    internal void Reload()
    {
        Info = file() is { } content ? EInvoiceCertificates.Read(content, password()) : null;
        OnPropertyChanged(string.Empty);
    }

    private void Update()
    {
        Reload();
        read(Info);
        changed();
    }
}

/// <summary>Each country's own fields on the tab, bound to the unsaved copy of its setup.</summary>
public partial class EInvoicingSettingsViewModel
{
    private string _smtpText = string.Empty;
    private string _imapText = string.Empty;
    private string _mailboxServerText = string.Empty;
    private string _peppolText = string.Empty;

    /// <summary>Opens the upgrade window; tests replace it.</summary>
    internal Action<string> OpenUpgrade { get; set; } = App.OpenUpgradeModal;

    private static string? N(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private void LoadFieldTexts()
    {
        _smtpText = Draft<ItalyEInvoiceSettings>() is { } italy ? ServerText(italy.SmtpHost, italy.SmtpPort) : string.Empty;
        _imapText = Draft<ItalyEInvoiceSettings>() is { } pec ? ServerText(pec.ImapHost, pec.ImapPort) : string.Empty;
        _mailboxServerText = Draft<GermanyEInvoiceSettings>() is { } germany ? ServerText(germany.ImapHost, germany.ImapPort) : string.Empty;
        _peppolText = string.IsNullOrEmpty(_identity.ElectronicAddress)
            ? string.Empty
            : $"{_identity.ElectronicAddressScheme}:{_identity.ElectronicAddress}".TrimStart(':');

        KsefCertificate = Slot(() => _credentials.KsefCertificate, v => _credentials.KsefCertificate = v,
            () => _credentials.KsefCertificatePassword, v => _credentials.KsefCertificatePassword = v, _ => { });
        KsefOfflineCertificate = Slot(() => _credentials.KsefOfflineCertificate, v => _credentials.KsefOfflineCertificate = v,
            () => _credentials.KsefOfflineCertificatePassword, v => _credentials.KsefOfflineCertificatePassword = v,
            info => { if (Draft<PolandEInvoiceSettings>() is { } poland) poland.OfflineCertificateName = info?.Name; });
        FinaCertificate = Slot(() => _credentials.FinaCertificate, v => _credentials.FinaCertificate = v,
            () => _credentials.FinaCertificatePassword, v => _credentials.FinaCertificatePassword = v, _ => { });
        FiscalCertificate = Slot(() => _credentials.FiscalCertificate, v => _credentials.FiscalCertificate = v,
            () => _credentials.FiscalCertificatePassword, v => _credentials.FiscalCertificatePassword = v,
            info =>
            {
                if (Draft<CroatiaEInvoiceSettings>() is not { } croatia)
                    return;
                croatia.FiscalCertificateName = info?.Name;
                croatia.FiscalCertificateValidTo = info?.ValidTo;
                croatia.FiscalCertificateThumbprint = info?.Thumbprint;
            });
        IcpCertificate = Slot(() => _credentials.IcpCertificate, v => _credentials.IcpCertificate = v,
            () => _credentials.IcpCertificatePassword, v => _credentials.IcpCertificatePassword = v,
            info =>
            {
                if (Draft<BrazilEInvoiceSettings>() is not { } brazil)
                    return;
                brazil.CertificateName = info?.Name;
                brazil.CertificateValidTo = info?.ValidTo;
            });
        AeatCertificate = Slot(() => _credentials.AeatCertificate, v => _credentials.AeatCertificate = v,
            () => _credentials.AeatCertificatePassword, v => _credentials.AeatCertificatePassword = v,
            info =>
            {
                if (Draft<SpainEInvoiceSettings>() is not { } spain)
                    return;
                spain.CertificateName = info?.Name;
                spain.CertificateValidTo = info?.ValidTo;
            });
        CertificateChoices = IsRomania && HasRouteChoice ? CertificateList() : [];
        LoadPeruChile();
    }

    private EInvoicingCertificateSlot Slot(Func<byte[]?> file, Action<byte[]?> setFile, Func<string?> password, Action<string?> setPassword,
        Action<EInvoiceCertificateInfo?> read)
    {
        var slot = new EInvoicingCertificateSlot(file, setFile, password, setPassword, read, () => Refresh());
        if (_draft != null && file() != null)
            slot.Reload();
        return slot;
    }

    private static string ServerText(string? host, int port) => string.IsNullOrEmpty(host) ? string.Empty : $"{host} : {port}";

    private static (string? Host, int? Port) ParseServer(string? text)
    {
        var parts = (text ?? string.Empty).Split(':', 2);
        var host = N(parts[0].Trim());
        int? port = parts.Length > 1 && int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and < 65536
            ? number
            : null;
        return (host, port);
    }

    #region Shared company fields

    /// <summary>The company's VAT number: NIP, Partita IVA, ΑΦΜ, CUI or IČ DPH, kept on its home tax registration.</summary>
    public string? VatNumber
    {
        get => _vat;
        set => Edit(_vat, N(value), v => _vat = v);
    }

    /// <summary>False when the company has no home tax registration yet, which is where the number is kept.</summary>
    public bool CanEditVatNumber => _hasHomeRegistration;

    public bool NeedsHomeRegistration => _draft != null && !_hasHomeRegistration;

    #endregion

    #region Poland

    public IReadOnlyList<EInvoicingChoice<KsefSignIn>> SignInChoices { get; } =
    [
        new(KsefSignIn.Token, "KSeF token".Translate()),
        new(KsefSignIn.Certificate, "Qualified certificate or seal".Translate())
    ];

    public EInvoicingChoice<KsefSignIn>? SelectedSignIn
    {
        get => SignInChoices.FirstOrDefault(c => c.Value == (Draft<PolandEInvoiceSettings>()?.SignIn ?? KsefSignIn.Token));
        set
        {
            if (value == null || Draft<PolandEInvoiceSettings>() is not { } poland)
                return;
            Edit(poland.SignIn, value.Value, v => poland.SignIn = v);
        }
    }

    public bool UsesKsefToken => Draft<PolandEInvoiceSettings>()?.SignIn != KsefSignIn.Certificate;

    public bool UsesKsefCertificate => !UsesKsefToken;

    public string? KsefToken
    {
        get => _credentials.KsefToken;
        set => Edit(_credentials.KsefToken, N(value), v => _credentials.KsefToken = v);
    }

    public string? TokenValidText => Draft<PolandEInvoiceSettings>()?.TokenValidUntil is { } until && UsesKsefToken
        ? "Valid until {0}.".TranslateFormat(DateFormatService.Format(until))
        : null;

    public EInvoicingCertificateSlot? KsefCertificate { get; private set; }

    public EInvoicingCertificateSlot? KsefOfflineCertificate { get; private set; }

    /// <summary>Whether Argo checks KSeF for supplier invoices every hour.</summary>
    public bool FetchIncoming
    {
        get => _draft?.FetchIncoming ?? false;
        set
        {
            if (_draft == null)
                return;
            Edit(_draft.FetchIncoming, value, v => _draft.FetchIncoming = v);
        }
    }

    #endregion

    #region Hungary

    public string? HungaryTaxNumber
    {
        get => _identity.NationalTaxId;
        set => Edit(_identity.NationalTaxId, N(value), v => _identity.NationalTaxId = v);
    }

    public string? NavLogin
    {
        get => Draft<HungaryEInvoiceSettings>()?.Login;
        set
        {
            if (Draft<HungaryEInvoiceSettings>() is { } hungary)
                Edit(hungary.Login, N(value), v => hungary.Login = v);
        }
    }

    public string? NavPassword
    {
        get => _credentials.NavPassword;
        set => Edit(_credentials.NavPassword, N(value), v => _credentials.NavPassword = v);
    }

    public string? NavSigningKey
    {
        get => _credentials.NavSigningKey;
        set => Edit(_credentials.NavSigningKey, N(value), v => _credentials.NavSigningKey = v);
    }

    public string? NavExchangeKey
    {
        get => _credentials.NavExchangeKey;
        set => Edit(_credentials.NavExchangeKey, N(value), v => _credentials.NavExchangeKey = v);
    }

    [ObservableProperty]
    private bool _isAuditOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AuditByDate))]
    private bool _auditByNumber;

    public bool AuditByDate
    {
        get => !AuditByNumber;
        set => AuditByNumber = !value;
    }

    [ObservableProperty]
    private DateTimeOffset? _auditFrom = new DateTimeOffset(new DateTime(DateTime.Today.Year, 1, 1));

    [ObservableProperty]
    private DateTimeOffset? _auditTo = new DateTimeOffset(DateTime.Today);

    [ObservableProperty]
    private string _auditFirst = string.Empty;

    [ObservableProperty]
    private string _auditLast = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAuditMessage))]
    private string? _auditMessage;

    public bool HasAuditMessage => !string.IsNullOrEmpty(AuditMessage);

    [RelayCommand]
    private void ToggleAudit() => IsAuditOpen = !IsAuditOpen;

    /// <summary>The audit export for the chosen range as one ZIP, or null with a message when it holds nothing.</summary>
    internal (byte[] Zip, string FileName, int Count)? BuildAuditExport()
    {
        if (_data == null)
            return null;
        IReadOnlyList<NavAuditFile> files;
        string range;
        if (AuditByNumber)
        {
            if (string.IsNullOrWhiteSpace(AuditFirst) || string.IsNullOrWhiteSpace(AuditLast))
            {
                AuditMessage = "Enter the first and last invoice number.".Translate();
                return null;
            }
            files = NavAuditExport.ByNumber(_data, AuditFirst.Trim(), AuditLast.Trim());
            range = $"{AuditFirst.Trim()}_{AuditLast.Trim()}";
        }
        else
        {
            if (AuditFrom is not { } from || AuditTo is not { } to || to.Date < from.Date)
            {
                AuditMessage = "Choose a start date on or before the end date.".Translate();
                return null;
            }
            files = NavAuditExport.ByDate(_data, DateOnly.FromDateTime(from.Date), DateOnly.FromDateTime(to.Date));
            range = $"{from.Date:yyyy-MM-dd}_{to.Date:yyyy-MM-dd}";
        }

        if (files.Count == 0)
        {
            AuditMessage = "No invoices in that range.".Translate();
            return null;
        }
        var safe = string.Concat(range.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '/' ? '-' : c));
        AuditMessage = null;
        return (NavAuditExport.Zip(files), $"NAV-audit-{safe}.zip", files.Count);
    }

    /// <summary>Whether the company's invoice numbers run without gaps or repeats, as NAV expects.</summary>
    public string NumberingCheckText
    {
        get
        {
            if (_data == null || !IsHungary)
                return string.Empty;
            var report = NavNumbering.Check(_data);
            if (report.IsClean)
                return "Your invoice numbers run without gaps or repeats.".Translate();
            var lines = new List<string>();
            if (report.Gaps.Count > 0)
                lines.Add("{0} gaps in your invoice numbers, such as after {1}.".TranslateFormat(report.Gaps.Count, report.Gaps[0].After));
            if (report.Duplicates.Count > 0)
                lines.Add("{0} numbers used twice, such as {1}.".TranslateFormat(report.Duplicates.Count, report.Duplicates[0]));
            lines.Add("NAV expects each number in a series once, with none skipped.".Translate());
            return string.Join(' ', lines);
        }
    }

    public bool NumberingCheckClean => _data == null || !IsHungary || NavNumbering.Check(_data).IsClean;

    #endregion

    #region Italy

    /// <summary>The tax regimes of FatturaPA's RegimeFiscaleType, with their official Italian names.</summary>
    public IReadOnlyList<EInvoicingChoice<string>> RegimeChoices { get; } =
    [
        new("RF01", "RF01 Regime ordinario"),
        new("RF02", "RF02 Contribuenti minimi"),
        new("RF04", "RF04 Produttori agricoli"),
        new("RF05", "RF05 Vendita tabacchi"),
        new("RF06", "RF06 Commercio fiammiferi"),
        new("RF07", "RF07 Editoria"),
        new("RF08", "RF08 Telefonia/telecomunicazioni"),
        new("RF09", "RF09 Rivendita documenti di viaggio e sosta"),
        new("RF10", "RF10 Intrattenimenti, giochi e altre attività"),
        new("RF11", "RF11 Agenzie di viaggio e turismo"),
        new("RF12", "RF12 Agriturismo"),
        new("RF13", "RF13 Vendite a domicilio"),
        new("RF14", "RF14 Rivendita beni usati, arte e antiquariato"),
        new("RF15", "RF15 Agenzie di vendite all'asta beni usati"),
        new("RF16", "RF16 IVA per cassa P.A."),
        new("RF17", "RF17 IVA per cassa"),
        new("RF18", "RF18 Altro"),
        new("RF19", "RF19 Forfettario"),
        new("RF20", "RF20 Franchigia IVA transfrontaliera"),
        new("RF21", "RF21 Forfetario del Terzo settore (art. 86 D.Lgs. 117/2017)")
    ];

    public EInvoicingChoice<string>? SelectedRegime
    {
        get => RegimeChoices.FirstOrDefault(c => c.Value == Draft<ItalyEInvoiceSettings>()?.RegimeFiscale);
        set
        {
            if (value != null && Draft<ItalyEInvoiceSettings>() is { } italy)
                Edit(italy.RegimeFiscale, value.Value, v => italy.RegimeFiscale = v);
        }
    }

    public string? PecAddress
    {
        get => Draft<ItalyEInvoiceSettings>()?.PecAddress;
        set
        {
            if (Draft<ItalyEInvoiceSettings>() is { } italy)
                Edit(italy.PecAddress, N(value), v => italy.PecAddress = v);
        }
    }

    public string? PecPassword
    {
        get => _credentials.PecPassword;
        set => Edit(_credentials.PecPassword, N(value), v => _credentials.PecPassword = v);
    }

    /// <summary>The PEC provider's outgoing server, written as host : port.</summary>
    public string SmtpServer
    {
        get => _smtpText;
        set
        {
            if (Draft<ItalyEInvoiceSettings>() is not { } italy || value == _smtpText)
                return;
            _smtpText = value ?? string.Empty;
            var (host, port) = ParseServer(value);
            italy.SmtpHost = host;
            if (port is { } number)
                italy.SmtpPort = number;
            Refresh();
        }
    }

    /// <summary>The PEC provider's incoming server, written as host : port.</summary>
    public string ImapServer
    {
        get => _imapText;
        set
        {
            if (Draft<ItalyEInvoiceSettings>() is not { } italy || value == _imapText)
                return;
            _imapText = value ?? string.Empty;
            var (host, port) = ParseServer(value);
            italy.ImapHost = host;
            if (port is { } number)
                italy.ImapPort = number;
            Refresh();
        }
    }

    /// <summary>The address SdI answers from, which Argo sends to from then on.</summary>
    public string? SdiAddress
    {
        get => Draft<ItalyEInvoiceSettings>()?.SdiAddress;
        set
        {
            if (Draft<ItalyEInvoiceSettings>() is { } italy)
                Edit(italy.SdiAddress, N(value), v => italy.SdiAddress = v);
        }
    }

    /// <summary>Reads SdI's answers in the PEC mailbox now instead of at the next regular check.</summary>
    [RelayCommand]
    private async Task CheckMailboxAsync()
    {
        if (_data == null || IsTesting)
            return;
        IsTesting = true;
        try
        {
            var pass = await Core.EInvoicing.Italian.ItalyPecRoute.CheckMailboxNowAsync(_data, App.EInvoiceOutbox);
            if (pass.Changed)
                _data.MarkAsModified();
            ConnectionOk = true;
            ConnectionMessage = pass.Accepted > 0 || pass.Rejections.Count > 0
                ? "Mailbox checked: {0} accepted, {1} sent back.".TranslateFormat(pass.Accepted, pass.Rejections.Count)
                : "Mailbox checked. Nothing new from SdI.".Translate();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Network, "PEC mailbox check");
            ConnectionOk = false;
            ConnectionMessage = "Argo Books couldn't reach your PEC mailbox. Check your internet connection and try again.".Translate();
        }
        finally
        {
            IsTesting = false;
            Refresh();
        }
    }

    #endregion

    #region Greece

    public IReadOnlyList<EInvoicingChoice<int>> BranchChoices => Enumerable.Range(0, 21)
        .Union(Draft<GreeceEInvoiceSettings>() is { } greece ? [greece.Branch] : [])
        .Order()
        .Select(n => new EInvoicingChoice<int>(n, n == 0 ? "0, head office".Translate() : n.ToString(CultureInfo.InvariantCulture)))
        .ToList();

    public EInvoicingChoice<int>? SelectedBranch
    {
        get => BranchChoices.FirstOrDefault(c => c.Value == (Draft<GreeceEInvoiceSettings>()?.Branch ?? 0));
        set
        {
            if (value != null && Draft<GreeceEInvoiceSettings>() is { } greece)
                Edit(greece.Branch, value.Value, v => greece.Branch = v);
        }
    }

    public string? InvopopApiKey
    {
        get => _credentials.InvopopApiKey;
        set => Edit(_credentials.InvopopApiKey, N(value), v => _credentials.InvopopApiKey = v);
    }

    public string? MyDataUserId
    {
        get => Draft<GreeceEInvoiceSettings>()?.MyDataUserId;
        set
        {
            if (Draft<GreeceEInvoiceSettings>() is { } greece)
                Edit(greece.MyDataUserId, N(value), v => greece.MyDataUserId = v);
        }
    }

    public string? MyDataSubscriptionKey
    {
        get => _credentials.MyDataSubscriptionKey;
        set => Edit(_credentials.MyDataSubscriptionKey, N(value), v => _credentials.MyDataSubscriptionKey = v);
    }

    public EInvoicingChoice<string>? SelectedIncomeCategory
    {
        get => IncomeCategoryChoices.FirstOrDefault(c => c.Value == Draft<GreeceEInvoiceSettings>()?.IncomeCategory);
        set
        {
            if (value != null && Draft<GreeceEInvoiceSettings>() is { } greece)
                Edit(greece.IncomeCategory, value.Value, v => greece.IncomeCategory = v);
        }
    }

    public EInvoicingChoice<string>? SelectedIncomeType
    {
        get => IncomeTypeChoices.FirstOrDefault(c => c.Value == Draft<GreeceEInvoiceSettings>()?.IncomeType);
        set
        {
            if (value != null && Draft<GreeceEInvoiceSettings>() is { } greece)
                Edit(greece.IncomeType, value.Value, v => greece.IncomeType = v);
        }
    }

    public EInvoicingChoice<string>? SelectedExpenseCategory
    {
        get => ExpenseCategoryChoices.FirstOrDefault(c => c.Value == Draft<GreeceEInvoiceSettings>()?.ExpenseCategory);
        set
        {
            if (value != null && Draft<GreeceEInvoiceSettings>() is { } greece)
                Edit(greece.ExpenseCategory, value.Value, v => greece.ExpenseCategory = v);
        }
    }

    public EInvoicingChoice<string>? SelectedExpenseType
    {
        get => ExpenseTypeChoices.FirstOrDefault(c => c.Value == Draft<GreeceEInvoiceSettings>()?.ExpenseType);
        set
        {
            if (value != null && Draft<GreeceEInvoiceSettings>() is { } greece)
                Edit(greece.ExpenseType, value.Value, v => greece.ExpenseType = v);
        }
    }

    #endregion

    #region Romania

    public IReadOnlyList<EInvoicingChoice<string>> CountyChoices { get; } =
        EInvoiceCodeLists.RomanianCounties.Select(c => new EInvoicingChoice<string>(c.Code, $"{c.Label} ({c.Code})")).ToList();

    public EInvoicingChoice<string>? SelectedCounty
    {
        get => CountyChoices.FirstOrDefault(c => c.Value == _identity.Subdivision);
        set
        {
            if (value != null)
                Edit(_identity.Subdivision, value.Value, v => _identity.Subdivision = v);
        }
    }

    /// <summary>The certificates with a private key that the computer offers, such as one on a plugged in token.</summary>
    public IReadOnlyList<EInvoicingChoice<EInvoiceCertificateInfo>> CertificateChoices { get; private set; } = [];

    public EInvoicingChoice<EInvoiceCertificateInfo>? SelectedCertificate
    {
        get => CertificateChoices.FirstOrDefault(c => string.Equals(c.Value.Thumbprint, Draft<RomaniaEInvoiceSettings>()?.CertificateThumbprint, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value == null || Draft<RomaniaEInvoiceSettings>() is not { } romania || value.Value.Thumbprint == romania.CertificateThumbprint)
                return;
            romania.CertificateThumbprint = value.Value.Thumbprint;
            romania.CertificateName = value.Value.Name;
            romania.CertificateValidTo = value.Value.ValidTo;
            Refresh(nameof(SelectedCertificate));
        }
    }

    private static IReadOnlyList<EInvoicingChoice<EInvoiceCertificateInfo>> CertificateList() => StoreCertificates()
        .Select(c => new EInvoicingChoice<EInvoiceCertificateInfo>(c, "{0}, {1}, valid to {2}".TranslateFormat(c.Name, c.Issuer, DateFormatService.Format(c.ValidTo))))
        .ToList();

    /// <summary>The saved certificate when the computer doesn't offer it now, such as when its token is unplugged.</summary>
    public string? SavedCertificateText => Draft<RomaniaEInvoiceSettings>() is { CertificateName: { } name } romania && SelectedCertificate == null
        ? "{0}, valid to {1}. Plug in its token to use it.".TranslateFormat(name, romania.CertificateValidTo is { } to ? DateFormatService.Format(to) : "?")
        : null;

    [RelayCommand]
    private void RefreshCertificates()
    {
        CertificateChoices = CertificateList();
        OnPropertyChanged(nameof(CertificateChoices));
        OnPropertyChanged(nameof(SelectedCertificate));
        OnPropertyChanged(nameof(SavedCertificateText));
    }

    #endregion

    #region Croatia

    public string? FinaAccount
    {
        get => Draft<CroatiaEInvoiceSettings>()?.FinaAccount;
        set
        {
            if (Draft<CroatiaEInvoiceSettings>() is { } croatia)
                Edit(croatia.FinaAccount, N(value), v => croatia.FinaAccount = v);
        }
    }

    /// <summary>The web service address FINA gives with the e-Račun account.</summary>
    public string? FinaAddress
    {
        get => Draft<CroatiaEInvoiceSettings>()?.FinaAddress;
        set
        {
            if (Draft<CroatiaEInvoiceSettings>() is { } croatia)
                Edit(croatia.FinaAddress, N(value), v => croatia.FinaAddress = v);
        }
    }

    public EInvoicingCertificateSlot? FinaCertificate { get; private set; }

    public EInvoicingCertificateSlot? FiscalCertificate { get; private set; }

    public string? PremisesMark
    {
        get => Draft<CroatiaEInvoiceSettings>()?.CurrentPremises;
        set
        {
            if (Draft<CroatiaEInvoiceSettings>() is not { } croatia)
                return;
            Edit(croatia.CurrentPremises, N(value), v => croatia.CurrentPremises = v);
        }
    }

    public string? DeviceMark
    {
        get => Draft<CroatiaEInvoiceSettings>()?.CurrentDevice;
        set
        {
            if (Draft<CroatiaEInvoiceSettings>() is not { } croatia)
                return;
            Edit(croatia.CurrentDevice, N(value), v => croatia.CurrentDevice = v);
        }
    }

    // Every premises and device used here stays in the list, since the Tax Administration keeps the numbers each one issued.
    private void KeepPlace()
    {
        if (Draft<CroatiaEInvoiceSettings>() is not { CurrentPremises: { } mark, CurrentDevice: { } device } croatia)
            return;
        var premises = croatia.Premises.FirstOrDefault(p => p.Mark == mark);
        if (premises == null)
            croatia.Premises.Add(new CroatiaPremises { Mark = mark, Devices = [device] });
        else if (!premises.Devices.Contains(device))
            premises.Devices.Add(device);
    }

    public IReadOnlyList<EInvoicingChoice<string>> OperatorChoices =>
        (Draft<CroatiaEInvoiceSettings>()?.Operators ?? [])
        .Select(o => new EInvoicingChoice<string>(o.Oib, "{0}, OIB {1}".TranslateFormat(o.Name, o.Oib)))
        .ToList();

    public EInvoicingChoice<string>? SelectedOperator
    {
        get => OperatorChoices.FirstOrDefault(c => c.Value == Draft<CroatiaEInvoiceSettings>()?.CurrentOperatorOib);
        set
        {
            if (value != null && Draft<CroatiaEInvoiceSettings>() is { } croatia)
                Edit(croatia.CurrentOperatorOib, value.Value, v => croatia.CurrentOperatorOib = v);
        }
    }

    [ObservableProperty]
    private string _newOperatorName = string.Empty;

    [ObservableProperty]
    private string _newOperatorOib = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOperatorMessage))]
    private string? _operatorMessage;

    public bool HasOperatorMessage => !string.IsNullOrEmpty(OperatorMessage);

    /// <summary>Adds a person who issues invoices, and makes them the one on this computer.</summary>
    [RelayCommand]
    private void AddOperator()
    {
        if (Draft<CroatiaEInvoiceSettings>() is not { } croatia)
            return;
        var name = NewOperatorName.Trim();
        var oib = NewOperatorOib.Trim();
        if (name.Length == 0 || !IsValidOib(oib))
        {
            OperatorMessage = "Enter the person's name and their 11 digit OIB.".Translate();
            return;
        }
        if (croatia.Operators.All(o => o.Oib != oib))
            croatia.Operators.Add(new CroatiaOperator { Name = name, Oib = oib });
        croatia.CurrentOperatorOib = oib;
        NewOperatorName = string.Empty;
        NewOperatorOib = string.Empty;
        OperatorMessage = null;
        Refresh();
    }

    /// <summary>What stops saving Croatian settings, or null: fiscalised invoices need the issuing person's OIB.</summary>
    private string? OperatorProblem => IsCroatia && Draft<CroatiaEInvoiceSettings>() is { FiscaliseConsumerInvoices: true, Enabled: true } croatia
        && string.IsNullOrEmpty(croatia.CurrentOperatorOib)
            ? "Choose the person issuing invoices on this computer.".Translate()
            : null;

    /// <summary>Checks an OIB's control digit (ISO 7064, MOD 11,10).</summary>
    internal static bool IsValidOib(string oib)
    {
        if (oib.Length != 11 || !oib.All(char.IsAsciiDigit))
            return false;
        var a = 10;
        for (var i = 0; i < 10; i++)
        {
            a = (a + (oib[i] - '0')) % 10;
            if (a == 0)
                a = 10;
            a = a * 2 % 11;
        }
        var check = 11 - a;
        return (check == 10 ? 0 : check) == oib[10] - '0';
    }

    public bool FiscaliseConsumerInvoices
    {
        get => Draft<CroatiaEInvoiceSettings>()?.FiscaliseConsumerInvoices ?? false;
        set
        {
            if (Draft<CroatiaEInvoiceSettings>() is { } croatia)
                Edit(croatia.FiscaliseConsumerInvoices, value, v => croatia.FiscaliseConsumerInvoices = v);
        }
    }

    public bool SendReports
    {
        get => Draft<CroatiaEInvoiceSettings>()?.SendReports ?? false;
        set
        {
            if (Draft<CroatiaEInvoiceSettings>() is { } croatia)
                Edit(croatia.SendReports, value, v => croatia.SendReports = v);
        }
    }

    #endregion

    #region Slovakia

    public string? Ico
    {
        get => _identity.LegalRegistrationId;
        set => Edit(_identity.LegalRegistrationId, N(value), v => _identity.LegalRegistrationId = v);
    }

    public string? Dic
    {
        get => _identity.NationalTaxId;
        set => Edit(_identity.NationalTaxId, N(value), v => _identity.NationalTaxId = v);
    }

    /// <summary>The Peppol address other businesses send to, written as scheme:identifier, such as 0245:2023456787.</summary>
    public string PeppolAddress
    {
        get => _peppolText;
        set
        {
            if (value == _peppolText)
                return;
            _peppolText = value ?? string.Empty;
            var parts = _peppolText.Split(':', 2);
            _identity.ElectronicAddressScheme = parts.Length == 2 ? N(parts[0].Trim()) : null;
            _identity.ElectronicAddress = N((parts.Length == 2 ? parts[1] : parts[0]).Trim());
            Refresh();
        }
    }

    public string? B2BrouterApiKey
    {
        get => _credentials.B2BrouterApiKey;
        set => Edit(_credentials.B2BrouterApiKey, N(value), v => _credentials.B2BrouterApiKey = v);
    }

    #endregion

    #region Singapore

    /// <summary>The company's UEN, which its Peppol ID and IRAS's records are made from.</summary>
    public string? Uen
    {
        get => _identity.LegalRegistrationId;
        set => Edit(_identity.LegalRegistrationId, N(value?.Trim().ToUpperInvariant()), v => _identity.LegalRegistrationId = v);
    }

    public string? UenProblem => !string.IsNullOrWhiteSpace(Uen) && SingaporeIds.Uen(Uen) == null
        ? "A UEN is 9 or 10 characters: digits with a letter at the end, such as 202415877K.".Translate()
        : null;

    public bool HasUenProblem => UenProblem != null;

    /// <summary>The Peppol ID other businesses send to, made from the UEN, such as 0195:SGUEN202415877K.</summary>
    public string? SingaporePeppolId => SingaporeIds.Uen(Uen) is { } uen ? SingaporeIds.PeppolId(uen) : null;

    public string SingaporePeppolStatus => Draft<SingaporeEInvoiceSettings>() is { PeppolIdActive: true }
        ? "Registered and able to receive.".Translate()
        : "Registered once your Corppass Admin authorises it.".Translate();

    public string? AccessPointApiKey
    {
        get => _credentials.AccessPointApiKey;
        set => Edit(_credentials.AccessPointApiKey, N(value), v => _credentials.AccessPointApiKey = v);
    }

    /// <summary>The Corppass Admin the access point emails to authorise the Peppol ID and the IRAS data, asked for until both are authorised.</summary>
    public string? CorppassAdminName
    {
        get => _credentials.CorppassAdminName;
        set => Edit(_credentials.CorppassAdminName, N(value), v => _credentials.CorppassAdminName = v);
    }

    public string? CorppassAdminEmail
    {
        get => _credentials.CorppassAdminEmail;
        set => Edit(_credentials.CorppassAdminEmail, N(value?.Trim()), v => _credentials.CorppassAdminEmail = v);
    }

    public bool NeedsCorppassAdmin => Draft<SingaporeEInvoiceSettings>() is { } singapore
                                      && (!singapore.PeppolIdActive || (singapore.SendToIras && singapore.CorppassAuthorisedOn == null));

    public bool SendToIras
    {
        get => Draft<SingaporeEInvoiceSettings>()?.SendToIras ?? false;
        set
        {
            if (Draft<SingaporeEInvoiceSettings>() is { } singapore)
                Edit(singapore.SendToIras, value, v => singapore.SendToIras = v);
        }
    }

    public bool SummariseDailySales
    {
        get => Draft<SingaporeEInvoiceSettings>()?.SummariseDailySales ?? true;
        set
        {
            if (Draft<SingaporeEInvoiceSettings>() is { } singapore)
                Edit(singapore.SummariseDailySales, value, v => singapore.SummariseDailySales = v);
        }
    }

    /// <summary>The first day IRAS's data requirement applies, as IRAS's letter gives it; until one is entered, the day the GST registration took effect.</summary>
    public DateTimeOffset? RequirementFrom
    {
        get => RequirementDate is { } date ? new DateTimeOffset(date) : null;
        set
        {
            if (Draft<SingaporeEInvoiceSettings>() is { } singapore)
                Edit(singapore.RequirementFrom, value?.Date, v => singapore.RequirementFrom = v);
        }
    }

    private DateTime? RequirementDate =>
        Draft<SingaporeEInvoiceSettings>()?.RequirementFrom?.Date ?? (_data == null ? null : Core.Services.DueDates.SgGstDueDates.RegistrationOf(_data)?.SchemeStart?.Date);

    /// <summary>A warning when the requirement starts before the books in Argo, whose earlier sales and purchases Argo can't send.</summary>
    public string? RequirementWarning => RequirementDate is { } from && _data != null && IrasDataPlan.BooksStart(_data) is { } books && from < books
        ? "Your books in Argo start on {0}. Send IRAS the data of anything earlier from the system you used then.".TranslateFormat(DateFormatService.Format(books))
        : null;

    public bool HasRequirementWarning => RequirementWarning != null;

    /// <summary>When IRAS's GST InvoiceNow Requirement reaches the business, and what it asks.</summary>
    public string IrasRequirementText => RequirementDate is { } from
        ? "The GST InvoiceNow Requirement applies to you from {0}. From then, the data of every sale and of every purchase you claim GST on goes to IRAS, by the day each GST return is filed or due, whichever is earlier."
            .TranslateFormat(DateFormatService.Format(from))
        : "The GST InvoiceNow Requirement reaches existing GST-registered businesses from 1 April 2028, starting with those whose 2025 supplies were S$200,000 or less. New voluntary registrants are covered from the day their registration takes effect.".Translate();

    public string CorppassText => Draft<SingaporeEInvoiceSettings>() switch
    {
        { CorppassAuthorisedOn: { } on } => "Your Corppass Admin authorised sending to IRAS on {0}.".TranslateFormat(DateFormatService.Format(on)),
        { IrasRequestedOn: { } asked } => "Your access point emailed your Corppass Admin on {0} to authorise sending to IRAS.".TranslateFormat(DateFormatService.Format(asked)),
        _ => "Your Corppass Admin authorises sending to IRAS once, at your access point.".Translate()
    };

    /// <summary>What has gone to IRAS for the current GST period.</summary>
    public string? IrasDataText
    {
        get
        {
            if (_data == null || Core.Services.DueDates.SgGstDueDates.RegistrationOf(_data) is not { } reg)
                return null;
            // The latest period with data, so a new quarter's first day still shows what went to IRAS for the last one.
            var latest = Core.Services.SalesTaxPeriods.Rows(_data, reg, DateTime.Today)
                .Where(r => r.Period.Start <= DateTime.Today)
                .Select(r => (r.Period, Summary: IrasDataSummary.For(_data, r.Period)))
                .FirstOrDefault(p => p.Summary is { Total: > 0 });
            return latest.Summary is { } summary
                ? "{0}: {1}".TranslateFormat(SalesTaxFormModalViewModel.PeriodText(latest.Period), SalesTaxFormModalViewModel.IrasDataText(summary))
                : null;
        }
    }

    public bool HasIrasData => IrasDataText != null;

    #endregion

    #region Mexico

    /// <summary>The régimenes the company's RFC can be under, with their official names.</summary>
    public IReadOnlyList<EInvoicingChoice<string>> MexicoRegimenChoices =>
        SatCatalogs.RegimenesFor(VatNumber, DateOnly.FromDateTime(DateTime.Today)).Select(r => new EInvoicingChoice<string>(r.Code, $"{r.Code} · {r.Name}")).ToList();

    public EInvoicingChoice<string>? SelectedMexicoRegimen
    {
        get => MexicoRegimenChoices.FirstOrDefault(c => c.Value == Draft<MexicoEInvoiceSettings>()?.RegimenFiscal);
        set
        {
            if (value != null && Draft<MexicoEInvoiceSettings>() is { } mexico)
                Edit(mexico.RegimenFiscal, value.Value, v =>
                {
                    mexico.RegimenFiscal = v;
                    mexico.RegimenChosen = true;
                });
        }
    }

    public string? MexicoLegalName
    {
        get => Draft<MexicoEInvoiceSettings>()?.LegalName;
        set
        {
            if (Draft<MexicoEInvoiceSettings>() is { } mexico)
                Edit(mexico.LegalName, N(value), v => mexico.LegalName = v);
        }
    }

    public string? MexicoPostalCode
    {
        get => Draft<MexicoEInvoiceSettings>()?.PostalCode;
        set
        {
            if (Draft<MexicoEInvoiceSettings>() is { } mexico)
                Edit(mexico.PostalCode, N(value), v => mexico.PostalCode = v);
        }
    }

    public string? FacturapiKey
    {
        get => _credentials.FacturapiKey;
        set => Edit(_credentials.FacturapiKey, N(value), v => _credentials.FacturapiKey = v);
    }

    /// <summary>What the pasted key is, read from the start Facturapi gives each kind of key.</summary>
    public string? FacturapiKeyHint => _credentials.FacturapiKey?.Trim() switch
    {
        null or "" => "Facturapi gives each organization a test key and a live key.".Translate(),
        { } key when key.StartsWith("sk_test_", StringComparison.Ordinal) => "A test key. Test invoices never reach the SAT.".Translate(),
        { } key when key.StartsWith("sk_live_", StringComparison.Ordinal) => "A live key. Every invoice you issue is stamped and sent to the SAT.".Translate(),
        { } key when key.StartsWith("sk_user_", StringComparison.Ordinal) => "This is your account's user key. Paste the organization's own test or live key instead.".Translate(),
        _ => "Facturapi keys start with sk_test_ or sk_live_.".Translate()
    };

    /// <summary>What Facturapi still needs before the company can stamp live, in plain words, or null when nothing.</summary>
    public string? MexicoPendingText => Draft<MexicoEInvoiceSettings>()?.PendingSteps is { Count: > 0 } steps
        ? string.Join("\n", steps.Select(step => "· " + PendingStepName(step)).Prepend("Before you can stamp live, Facturapi still needs:".Translate()))
        : null;

    public bool HasMexicoPending => MexicoPendingText != null;

    private static string PendingStepName(string step) => step switch
    {
        "legal" => "Your fiscal details, checked against the SAT".Translate(),
        "certificate" => "Your CSD certificate (certificado de sello digital)".Translate(),
        "logo" => "Your logo, for the PDF Facturapi sends your customers".Translate(),
        "manifiesto" => "The Carta Manifiesto, signed with your e.firma".Translate(),
        _ => step
    };

    #endregion

    #region Germany

    public IReadOnlyList<EInvoicingChoice<GermanEInvoiceFormat>> GermanFormatChoices { get; } =
    [
        new(GermanEInvoiceFormat.Zugferd, "ZUGFeRD, a PDF with the invoice data inside".Translate()),
        new(GermanEInvoiceFormat.XRechnungUbl, "XRechnung (UBL)".Translate()),
        new(GermanEInvoiceFormat.XRechnungCii, "XRechnung (CII)".Translate()),
        new(GermanEInvoiceFormat.PdfOnly, "Plain PDF, only while the transition allows it".Translate())
    ];

    public EInvoicingChoice<GermanEInvoiceFormat>? SelectedGermanFormat
    {
        get => GermanFormatChoices.FirstOrDefault(c => c.Value == (Draft<GermanyEInvoiceSettings>()?.DefaultFormat ?? GermanEInvoiceFormat.Zugferd));
        set
        {
            if (value != null && Draft<GermanyEInvoiceSettings>() is { } germany)
                Edit(germany.DefaultFormat, value.Value, v => germany.DefaultFormat = v);
        }
    }

    /// <summary>What the books say about last year's turnover, used until the owner answers.</summary>
    private bool? SuggestedTurnover => _data != null && IsGermany ? GermanTurnover.OverThreshold(_data, DateTime.Today.Year - 1) : null;

    public bool TurnoverOverThreshold
    {
        get => Draft<GermanyEInvoiceSettings>()?.TurnoverOverThreshold ?? SuggestedTurnover ?? false;
        set
        {
            if (Draft<GermanyEInvoiceSettings>() is { } germany)
                Edit(germany.TurnoverOverThreshold, value, v => germany.TurnoverOverThreshold = v);
        }
    }

    public string TurnoverHint
    {
        get
        {
            var year = DateTime.Today.Year - 1;
            return _data != null && IsGermany && GermanTurnover.InYear(_data, year) is { } total
                ? "Your books show EUR {0} for {1}. Over EUR 800,000, every invoice to a German business must be an e-invoice from 2027.".TranslateFormat(total.ToString("N0", CultureInfo.CurrentCulture), year)
                : "Over EUR 800,000, every invoice to a German business must be an e-invoice from 2027.".Translate();
        }
    }

    public string? SaveFolder
    {
        get => Draft<GermanyEInvoiceSettings>()?.SaveFolder;
        set
        {
            if (Draft<GermanyEInvoiceSettings>() is { } germany)
                Edit(germany.SaveFolder, N(value), v => germany.SaveFolder = v);
        }
    }

    public bool WatchMailbox
    {
        get => Draft<GermanyEInvoiceSettings>()?.WatchMailbox ?? false;
        set
        {
            if (Draft<GermanyEInvoiceSettings>() is not { } germany)
                return;
            if (value && !HasPremium)
            {
                OpenUpgrade(EInvoicingAccess.UpgradeSource);
                OnPropertyChanged();
                return;
            }
            Edit(germany.WatchMailbox, value, v => germany.WatchMailbox = v);
        }
    }

    public string? MailboxAddress
    {
        get => Draft<GermanyEInvoiceSettings>()?.MailboxAddress;
        set
        {
            if (Draft<GermanyEInvoiceSettings>() is { } germany)
                Edit(germany.MailboxAddress, N(value), v => germany.MailboxAddress = v);
        }
    }

    /// <summary>The mailbox's incoming server, written as host : port.</summary>
    public string MailboxServer
    {
        get => _mailboxServerText;
        set
        {
            if (Draft<GermanyEInvoiceSettings>() is not { } germany || value == _mailboxServerText)
                return;
            _mailboxServerText = value ?? string.Empty;
            var (host, port) = ParseServer(value);
            germany.ImapHost = host;
            if (port is { } number)
                germany.ImapPort = number;
            Refresh();
        }
    }

    public string? MailboxUser
    {
        get => Draft<GermanyEInvoiceSettings>()?.MailboxUser;
        set
        {
            if (Draft<GermanyEInvoiceSettings>() is { } germany)
                Edit(germany.MailboxUser, N(value), v => germany.MailboxUser = v);
        }
    }

    public string? MailboxPassword
    {
        get => _credentials.MailboxPassword;
        set => Edit(_credentials.MailboxPassword, N(value), v => _credentials.MailboxPassword = v);
    }

    #endregion

    #region Brazil

    /// <summary>The company's ICP-Brasil e-CNPJ certificate, which signs each DPS and opens the connection to the Sefin Nacional.</summary>
    public EInvoicingCertificateSlot? IcpCertificate { get; private set; }

    public string? BrazilLegalName
    {
        get => Draft<BrazilEInvoiceSettings>()?.LegalName;
        set
        {
            if (Draft<BrazilEInvoiceSettings>() is { } brazil)
                Edit(brazil.LegalName, N(value), v => brazil.LegalName = v);
        }
    }

    public string? BrazilMunicipalRegistration
    {
        get => Draft<BrazilEInvoiceSettings>()?.MunicipalRegistration;
        set
        {
            if (Draft<BrazilEInvoiceSettings>() is { } brazil)
                Edit(brazil.MunicipalRegistration, N(value), v => brazil.MunicipalRegistration = v);
        }
    }

    public string? BrazilDpsSeries
    {
        get => Draft<BrazilEInvoiceSettings>()?.DpsSeries;
        set
        {
            if (Draft<BrazilEInvoiceSettings>() is { } brazil)
                Edit(brazil.DpsSeries, string.IsNullOrWhiteSpace(value) ? "00001" : value.Trim(), v => brazil.DpsSeries = v);
        }
    }

    private IReadOnlyList<EInvoicingChoice<string>>? _brazilCityChoices;
    private IReadOnlyList<EInvoicingChoice<string>>? _brazilServiceChoices;

    // The official lists are read only for a Brazilian company, so no other company's settings load them.
    public IReadOnlyList<EInvoicingChoice<string>> BrazilCityChoices => IsBrazil
        ? _brazilCityChoices ??= Core.Services.Brazil.BrazilCities.All.Select(c => new EInvoicingChoice<string>(c.Code, $"{c.Label} · {c.Code}")).ToList()
        : [];

    public EInvoicingChoice<string>? SelectedBrazilCity
    {
        get => BrazilCityChoices.FirstOrDefault(c => c.Value == Draft<BrazilEInvoiceSettings>()?.MunicipalityCode);
        set
        {
            if (value != null && Draft<BrazilEInvoiceSettings>() is { } brazil)
                Edit(brazil.MunicipalityCode, value.Value, v => brazil.MunicipalityCode = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<BrazilSimplesOption>> BrazilSimplesChoices { get; } =
    [
        new(BrazilSimplesOption.MeEpp, "Simples Nacional, microempresa or small company (ME/EPP)".Translate()),
        new(BrazilSimplesOption.Mei, "Simples Nacional, MEI".Translate()),
        new(BrazilSimplesOption.NotOptant, "Not in the Simples Nacional".Translate())
    ];

    public EInvoicingChoice<BrazilSimplesOption>? SelectedBrazilSimples
    {
        get => BrazilSimplesChoices.FirstOrDefault(c => c.Value == Draft<BrazilEInvoiceSettings>()?.Simples);
        set
        {
            if (value != null && Draft<BrazilEInvoiceSettings>() is { } brazil)
                Edit(brazil.Simples, value.Value, v => brazil.Simples = v);
        }
    }

    /// <summary>What a company outside the Simples Nacional is told, since Argo issues NFS-e for the Simples only.</summary>
    public string BrazilRegimeNotice => Draft<BrazilEInvoiceSettings>() is { Simples: BrazilSimplesOption.NotOptant } brazil
        ? (brazil.MunicipalityCode == Core.Services.Brazil.BrazilCities.SaoPaulo
            ? Core.EInvoicing.Brazilian.BrazilModule.SaoPauloOwnSystem
            : Core.EInvoicing.Brazilian.BrazilModule.SimplesOnly).Translate()
        : string.Empty;

    public IReadOnlyList<EInvoicingChoice<string>> BrazilServiceChoices => IsBrazil
        ? _brazilServiceChoices ??= Core.Services.Brazil.BrazilServices.All.Select(s => new EInvoicingChoice<string>(s.Code, s.Label)).ToList()
        : [];

    public EInvoicingChoice<string>? SelectedBrazilService
    {
        get => BrazilServiceChoices.FirstOrDefault(c => c.Value == Draft<BrazilEInvoiceSettings>()?.MainServiceCode);
        set
        {
            if (value != null && Draft<BrazilEInvoiceSettings>() is { } brazil)
                Edit(brazil.MainServiceCode, value.Value, v => brazil.MainServiceCode = v);
        }
    }

    #endregion

    #region Spain

    /// <summary>The business's certificate from the FNMT, which signs Argo in to the AEAT's VERI*FACTU service.</summary>
    public EInvoicingCertificateSlot? AeatCertificate { get; private set; }

    /// <summary>The name or company name the AEAT holds for the NIF, which every record must match.</summary>
    public string? SpainLegalName
    {
        get => Draft<SpainEInvoiceSettings>()?.LegalName;
        set
        {
            if (Draft<SpainEInvoiceSettings>() is { } spain)
                Edit(spain.LegalName, N(value), v => spain.LegalName = v);
        }
    }

    /// <summary>How many records the chain holds and the fingerprint of the last, which the next record carries.</summary>
    public string SpainChainText
    {
        get
        {
            if (_data == null)
                return string.Empty;
            var records = Core.EInvoicing.Spanish.VerifactuChain.Records(_data).ToList();
            return records.Count == 0
                ? "No records yet. The first invoice you issue starts the chain.".Translate()
                : "{0} records. The last one's fingerprint is {1}.".TranslateFormat(records.Count, Core.EInvoicing.Spanish.Verifactu.Short(records[^1].Link.Huella));
        }
    }

    [RelayCommand]
    private void OpenVerifactuRecords() => App.VerifactuRecordsModalViewModel?.Open();

    [RelayCommand]
    private void OpenDeclaration() => App.VerifactuDeclarationModalViewModel?.Open();

    #endregion
}
