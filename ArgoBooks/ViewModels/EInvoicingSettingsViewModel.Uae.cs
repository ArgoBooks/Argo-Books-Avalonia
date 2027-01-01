using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The UAE rows of the tab: the company's TRN and licence, its accredited service provider account, and where it receives invoices.</summary>
public partial class EInvoicingSettingsViewModel
{
    public bool IsUae => _country == EInvoiceCountry.UnitedArabEmirates;

    private UaeEInvoiceSettings? Uae => Draft<UaeEInvoiceSettings>();

    private UaeProviderInfo UaeService => UaeFacts.Provider(Uae?.Provider ?? UaeProvider.ACube);

    public string UaeProviderName => UaeService.Name;

    public IReadOnlyList<EInvoicingChoice<UaeProvider>> UaeProviderChoices { get; } =
        UaeFacts.Providers.Select(p => new EInvoicingChoice<UaeProvider>(p.Id, $"{p.Name} ({p.LegalName})")).ToList();

    public EInvoicingChoice<UaeProvider>? SelectedUaeProvider
    {
        get => UaeProviderChoices.FirstOrDefault(c => c.Value == (Uae?.Provider ?? UaeProvider.ACube));
        set
        {
            if (value != null && Uae is { } uae)
                Edit(uae.Provider, value.Value, v => uae.Provider = v);
        }
    }

    public string UaeProviderHint => "On the Ministry of Finance's list of accredited providers. You pay {0} directly, at the price you agree with them.".TranslateFormat(UaeService.Name);

    /// <summary>The TIN, the TRN's first ten digits, which is the company's address on the e-invoicing network.</summary>
    public string UaeTin => UaeFacts.Tin(VatNumber) ?? string.Empty;

    public string UaeParticipantId => UaeFacts.ParticipantId(VatNumber) ?? string.Empty;

    public string? TradeLicence
    {
        get => _identity.LegalRegistrationId;
        set => Edit(_identity.LegalRegistrationId, N(value?.Trim()), v => _identity.LegalRegistrationId = v);
    }

    public string? UaeIssuingAuthority
    {
        get => Uae?.IssuingAuthority;
        set
        {
            if (Uae is { } uae)
                Edit(uae.IssuingAuthority, N(value?.Trim()), v => uae.IssuingAuthority = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<UaeRegistrationType>> UaeRegistrationChoices { get; } =
    [
        new(UaeRegistrationType.TradeLicence, "Trade licence".Translate()),
        new(UaeRegistrationType.EmiratesId, "Emirates ID".Translate()),
        new(UaeRegistrationType.Passport, "Passport".Translate()),
        new(UaeRegistrationType.CabinetDecision, "Cabinet decision".Translate())
    ];

    public EInvoicingChoice<UaeRegistrationType>? SelectedUaeRegistration
    {
        get => UaeRegistrationChoices.FirstOrDefault(c => c.Value == (Uae?.RegistrationType ?? UaeRegistrationType.TradeLicence));
        set
        {
            if (value != null && Uae is { } uae)
                Edit(uae.RegistrationType, value.Value, v => uae.RegistrationType = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<string>> EmirateChoices { get; } =
        UaeFacts.Emirates.Select(e => new EInvoicingChoice<string>(e.Code, e.Name.Translate())).ToList();

    public EInvoicingChoice<string>? SelectedEmirate
    {
        get => EmirateChoices.FirstOrDefault(c => c.Value == (Uae?.Emirate ?? "DXB"));
        set
        {
            if (value != null && Uae is { } uae)
                Edit(uae.Emirate, value.Value, v => uae.Emirate = v);
        }
    }

    public string? UaeIban
    {
        get => _identity.Iban;
        set => Edit(_identity.Iban, N(value?.Replace(" ", string.Empty).ToUpperInvariant()), v => _identity.Iban = v);
    }

    public IReadOnlyList<EInvoicingChoice<UaeBusinessSize>> UaeSizeChoices { get; } =
    [
        new(UaeBusinessSize.Under50Million, "Revenue under AED 50 million".Translate()),
        new(UaeBusinessSize.From50Million, "Revenue of AED 50 million or more".Translate())
    ];

    public EInvoicingChoice<UaeBusinessSize>? SelectedUaeSize
    {
        get => UaeSizeChoices.FirstOrDefault(c => c.Value == (Uae?.Size ?? UaeBusinessSize.Under50Million));
        set
        {
            if (value == null || Uae is not { } uae)
                return;
            Edit(uae.Size, value.Value, v => uae.Size = v);
            OnPropertyChanged(nameof(UaeSizeHint));
            OnPropertyChanged(nameof(Intro));
        }
    }

    public string UaeSizeHint
    {
        get
        {
            var (appointBy, startsOn) = UaeFacts.Dates(Uae?.Size ?? UaeBusinessSize.Under50Million);
            return "Appoint a provider by {0}. E-invoicing starts on {1}.".TranslateFormat(DateFormatService.Format(appointBy), DateFormatService.Format(startsOn));
        }
    }

    public string? UaeAccountEmail
    {
        get => Uae?.AccountEmail;
        set
        {
            if (Uae is { } uae)
                Edit(uae.AccountEmail, N(value?.Trim()), v => uae.AccountEmail = v);
        }
    }

    public string? UaeProviderPassword
    {
        get => _credentials.UaeProviderPassword;
        set => Edit(_credentials.UaeProviderPassword, N(value), v => _credentials.UaeProviderPassword = v);
    }

    /// <summary>True once a connection test has read the company back from the provider.</summary>
    public bool HasUaeEntity => Uae?.EntityStatus is { } status && status != UaeEntityStatus.NotAdded;

    public string UaeLegalName => Uae?.LegalNameEnglish ?? string.Empty;

    public string UaeLegalNameArabic => Uae?.LegalNameArabic ?? string.Empty;

    public bool IsUaeActive => Uae?.EntityStatus == UaeEntityStatus.Active;

    public string UaeEntityText => Uae?.EntityStatus switch
    {
        UaeEntityStatus.Active => "Appointed in EmaraTax".Translate(),
        UaeEntityStatus.Pending => "Waiting for the FTA to confirm".Translate(),
        _ => "Not chosen in EmaraTax yet".Translate()
    };

    public string UaeReceivingText => IsUaeActive
        ? "Other businesses' providers deliver your supplier invoices here, and Argo lists them under Expenses.".Translate()
        : "Once you choose {0} in EmaraTax, invoices sent to this address reach you.".TranslateFormat(UaeService.Name);
}
