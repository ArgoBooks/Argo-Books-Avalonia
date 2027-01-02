using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Platform;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Saudi rows of the tab: the seller's details ZATCA checks, and the unit Argo signs invoices with.</summary>
public partial class EInvoicingSettingsViewModel
{
    public bool IsSaudi => _country == EInvoiceCountry.SaudiArabia;

    private SaudiEInvoiceSettings? Saudi => Draft<SaudiEInvoiceSettings>();

    public string? CrNumber
    {
        get => _identity.LegalRegistrationId;
        set => Edit(_identity.LegalRegistrationId, N(value?.Trim()), v => _identity.LegalRegistrationId = v);
    }

    public string? ArabicName
    {
        get => _identity.NameArabic;
        set => Edit(_identity.NameArabic, N(value?.Trim()), v => _identity.NameArabic = v);
    }

    public string? BuildingNumber
    {
        get => _identity.BuildingNumber;
        set => Edit(_identity.BuildingNumber, N(value?.Trim()), v => _identity.BuildingNumber = v);
    }

    public string? AdditionalNumber
    {
        get => _identity.AdditionalNumber;
        set => Edit(_identity.AdditionalNumber, N(value?.Trim()), v => _identity.AdditionalNumber = v);
    }

    public string? District
    {
        get => _identity.District;
        set => Edit(_identity.District, N(value?.Trim()), v => _identity.District = v);
    }

    public string SaudiVatHint => VatNumber is not { Length: > 0 } vat || IsSaudiVat(vat)
        ? "15 digits, starting and ending with 3, as on your VAT certificate.".Translate()
        : "A Saudi VAT number is 15 digits starting and ending with 3. Check it against your VAT certificate.".Translate();

    private static bool IsSaudiVat(string vat) => vat.Length == 15 && vat.All(char.IsAsciiDigit) && vat[0] == '3' && vat[^1] == '3';

    public string? UnitName
    {
        get => Saudi?.UnitName;
        set
        {
            if (Saudi is { } saudi)
                Edit(saudi.UnitName, N(value?.Trim()), v => saudi.UnitName = v);
        }
    }

    public string? BranchName
    {
        get => Saudi?.BranchName;
        set
        {
            if (Saudi is { } saudi)
                Edit(saudi.BranchName, N(value?.Trim()), v => saudi.BranchName = v);
        }
    }

    public string? SaudiIndustry
    {
        get => Saudi?.Industry;
        set
        {
            if (Saudi is { } saudi)
                Edit(saudi.Industry, N(value?.Trim()), v => saudi.Industry = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<ZatcaInvoiceTypes>> ZatcaTypeChoices { get; } =
    [
        new(ZatcaInvoiceTypes.Both, "Tax and simplified invoices".Translate()),
        new(ZatcaInvoiceTypes.StandardOnly, "Tax invoices only".Translate()),
        new(ZatcaInvoiceTypes.SimplifiedOnly, "Simplified invoices only".Translate())
    ];

    public EInvoicingChoice<ZatcaInvoiceTypes>? SelectedZatcaTypes
    {
        get => ZatcaTypeChoices.FirstOrDefault(c => c.Value == (Saudi?.InvoiceTypes ?? ZatcaInvoiceTypes.Both));
        set
        {
            if (value != null && Saudi is { } saudi)
                Edit(saudi.InvoiceTypes, value.Value, v => saudi.InvoiceTypes = v);
        }
    }

    /// <summary>Changing what the unit issues takes a new certificate, so the choice is fixed once it has one.</summary>
    public bool CanChangeZatcaTypes => !HasZatcaCertificate;

    public bool HasZatcaCertificate => Saudi?.CertificateValidUntil != null;

    public bool ShowConnectZatca => IsSaudi && Status == EInvoicingStatus.NotConnected;

    public string ZatcaCertificateTitle => Saudi?.Environment == EInvoiceEnvironment.Test
        ? "Simulation certificate".Translate()
        : "Production certificate".Translate();

    public string ZatcaCertificateText => Saudi is { CertificateValidUntil: { } until } saudi
        ? "Issued {0}, valid until {1}.".TranslateFormat(DateFormatService.Format(saudi.CertificateIssuedAt ?? until), DateFormatService.Format(until))
        : string.Empty;

    public string ZatcaUnitSerial => Saudi?.UnitSerial ?? string.Empty;

    public string ZatcaCounterText => Saudi is { } saudi
        ? "Last document signed: number {0}. Each one carries the hash of the one before it, so none can be taken out of the chain.".TranslateFormat(
            saudi.Counter.ToString("N0", CultureInfo.CurrentCulture))
        : string.Empty;

    public string ZatcaLastHash => Saudi?.LastHash ?? string.Empty;

    /// <summary>The simplified invoices waiting to reach ZATCA, which have 24 hours from issue.</summary>
    private List<EInvoiceRecord> WaitingToReport => _data?.Invoices
        .Select(i => i.EInvoice)
        .OfType<EInvoiceRecord>()
        .Where(r => r.Country == EInvoiceCountry.SaudiArabia && r.Status == EInvoiceStatus.WaitingToSend && r.Zatca?.Flow == ZatcaFlow.Reporting)
        .ToList() ?? [];

    public bool HasZatcaQueue => IsSaudi && WaitingToReport.Count > 0;

    public string ZatcaQueueText
    {
        get
        {
            var waiting = WaitingToReport;
            if (waiting.Count == 0)
                return string.Empty;
            var first = waiting.Min(r => r.Zatca!.ReportBy ?? DateTime.MaxValue);
            var by = first == DateTime.MaxValue ? string.Empty : When(first);
            return waiting.Count == 1
                ? "1 simplified invoice waits to be reported. It has to reach ZATCA by {0}.".TranslateFormat(by)
                : "{0} simplified invoices wait to be reported. The first has to reach ZATCA by {1}.".TranslateFormat(waiting.Count, by);
        }
    }

    public DateTimeOffset? ZatcaConnectBy
    {
        get => Saudi?.ConnectBy is { } date ? new DateTimeOffset(date.Date) : null;
        set
        {
            if (Saudi is { } saudi)
                Edit(saudi.ConnectBy, value?.Date, v => saudi.ConnectBy = v);
        }
    }

    public string ZatcaWaveHint
    {
        get
        {
            var latest = ZatcaFacts.Waves[^1];
            return "From ZATCA's email or text to you. The latest wave, for revenue over SAR {0}, connects by {1}.".TranslateFormat(
                latest.RevenueOver.ToString("N0", CultureInfo.CurrentCulture), DateFormatService.Format(latest.ConnectBy));
        }
    }

    [RelayCommand]
    private void ConnectZatca()
    {
        if (_data == null || Saudi == null)
            return;
        if (!EInvoiceCredentialStore.CanStore(_fileHasPassword))
        {
            ConnectionOk = false;
            ConnectionMessage = "Add a password to this company file first. It encrypts the keys Argo keeps.".Translate();
            PasswordNeeded?.Invoke();
            return;
        }
        // The certificate request carries what the tab shows, so edits not yet saved go into the company first.
        if (HasChanges && SaveProblem == null)
            Save();
        App.ZatcaConnectModalViewModel?.Open(_data, renew: HasZatcaCertificate, connected: Revert);
    }

    [RelayCommand]
    private void OpenFatoora() => UrlHelper.SafeOpenUrl(ZatcaFacts.PortalUrl);

    [RelayCommand]
    private Task ReportNowAsync() => App.RunEInvoiceOutboxAsync();
}
