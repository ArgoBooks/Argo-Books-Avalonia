using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The French rows of the tab: the SIREN, the registered platform and its API application, and how VAT and e-reporting work.</summary>
public partial class EInvoicingSettingsViewModel
{
    public bool IsFrance => _country == EInvoiceCountry.France;

    private FranceEInvoiceSettings? France => Draft<FranceEInvoiceSettings>();

    public string? Siren
    {
        get => _identity.LegalRegistrationId;
        set => Edit(_identity.LegalRegistrationId, N(FrenchIds.Digits(value) is { Length: > 0 } digits ? digits : value), v => _identity.LegalRegistrationId = v);
    }

    public string? Siret
    {
        get => _identity.FranceSiret;
        set => Edit(_identity.FranceSiret, N(FrenchIds.Digits(value) is { Length: > 0 } digits ? digits : value), v => _identity.FranceSiret = v);
    }

    public string? SirenHint => string.IsNullOrEmpty(Siren) || FrenchIds.IsSiren(Siren)
        ? "The 9 digits on your Kbis or INSEE notice.".Translate()
        : "A SIREN is 9 digits, and these don't add up. Check it against your Kbis.".Translate();

    public IReadOnlyList<EInvoicingChoice<FrenchPlatform>> FrenchPlatformChoices { get; } =
        FrenchPlatforms.All.Select(p => new EInvoicingChoice<FrenchPlatform>(p.Id, p.Name)).ToList();

    public EInvoicingChoice<FrenchPlatform>? SelectedFrenchPlatform
    {
        get => FrenchPlatformChoices.FirstOrDefault(c => c.Value == (France?.Platform ?? FrenchPlatform.SuperPdp));
        set
        {
            if (value != null && France is { } france)
                Edit(france.Platform, value.Value, v => france.Platform = v);
        }
    }

    private FrenchPlatformInfo Platform => FrenchPlatforms.For(France?.Platform ?? FrenchPlatform.SuperPdp);

    public string FrenchPlatformName => Platform.Name;

    public string FrenchPriceLine => Platform.PriceLine.Translate();

    public string? FrenchClientId
    {
        get => France?.ClientId;
        set
        {
            if (France is { } france)
                Edit(france.ClientId, N(value?.Trim()), v => france.ClientId = v);
        }
    }

    public string? FrenchClientSecret
    {
        get => _credentials.FrenchPlatformSecret;
        set => Edit(_credentials.FrenchPlatformSecret, N(value), v => _credentials.FrenchPlatformSecret = v);
    }

    /// <summary>True once a connection test has read the company back from the platform.</summary>
    public bool HasFrenchAccount => !string.IsNullOrEmpty(France?.PlatformCompanyName);

    public string FrenchAccountName => France?.PlatformCompanyName ?? string.Empty;

    public string FrenchVerificationText => France?.Verification switch
    {
        FrenchVerification.Verified => "Identity checked".Translate(),
        FrenchVerification.Pending => "Identity check in progress".Translate(),
        _ => "Identity not checked yet".Translate()
    };

    public bool IsFrenchVerified => France?.Verification == FrenchVerification.Verified;

    public bool HasFrenchReceivingAddress => !string.IsNullOrEmpty(France?.ReceivingAddress);

    public string FrenchReceivingAddress => France?.ReceivingAddress ?? string.Empty;

    public string FrenchReceivingText => France?.ReceivingSince is { } since
        ? "Listed in the national directory since {0}. Suppliers' platforms send your invoices here.".TranslateFormat(DateFormatService.Format(since))
        : "Argo asks {0} to list you in the national directory when you connect.".TranslateFormat(Platform.Name);

    public IReadOnlyList<EInvoicingChoice<FrenchCompanySize>> FrenchSizeChoices { get; } =
    [
        new(FrenchCompanySize.Micro, "Micro-entreprise (under 10 staff and €2 million turnover)".Translate()),
        new(FrenchCompanySize.Pme, "PME (under 250 staff and €50 million turnover)".Translate()),
        new(FrenchCompanySize.Eti, "ETI (intermediate size)".Translate()),
        new(FrenchCompanySize.Large, "Grande entreprise".Translate())
    ];

    public EInvoicingChoice<FrenchCompanySize>? SelectedFrenchSize
    {
        get => FrenchSizeChoices.FirstOrDefault(c => c.Value == (France?.Size ?? FrenchCompanySize.Micro));
        set
        {
            if (value == null || France is not { } france)
                return;
            Edit(france.Size, value.Value, v => france.Size = v);
            OnPropertyChanged(nameof(FrenchSizeHint));
        }
    }

    public string FrenchSizeHint => France?.Size is FrenchCompanySize.Eti or FrenchCompanySize.Large
        ? "Judged on your last year closed before 2025. You have issued e-invoices and e-reported since 1 September 2026.".Translate()
        : "Judged on your last year closed before 2025. You issue e-invoices and e-report from 1 September 2027.".Translate();

    public IReadOnlyList<EInvoicingChoice<FrenchVatRegime>> FrenchRegimeChoices { get; } =
    [
        new(FrenchVatRegime.MonthlyReal, "Réel normal, monthly return (CA3)".Translate()),
        new(FrenchVatRegime.QuarterlyReal, "Réel normal, quarterly return (CA3)".Translate()),
        new(FrenchVatRegime.Franchise, "Franchise en base (no VAT charged)".Translate())
    ];

    public EInvoicingChoice<FrenchVatRegime>? SelectedFrenchRegime
    {
        get => FrenchRegimeChoices.FirstOrDefault(c => c.Value == (France?.VatRegime ?? FrenchVatRegime.MonthlyReal));
        set
        {
            if (value == null || France is not { } france)
                return;
            Edit(france.VatRegime, value.Value, v => france.VatRegime = v);
            OnPropertyChanged(nameof(IsFranchise));
            OnPropertyChanged(nameof(IsNotFranchise));
            OnPropertyChanged(nameof(FrenchRegimeHint));
        }
    }

    public bool IsFranchise => France?.VatRegime == FrenchVatRegime.Franchise;

    public bool IsNotFranchise => !IsFranchise;

    public string FrenchRegimeHint => France?.VatRegime switch
    {
        FrenchVatRegime.QuarterlyReal => "Sales to households and abroad go out every month, with the payments for your services, within 10 days.".Translate(),
        FrenchVatRegime.Franchise => "Your sales to households and abroad go out every two months, between the 25th and the end of the next month.".Translate(),
        _ => "Sales to households and abroad go out every ten days. Payments for your services go out every month, by the 10th.".Translate()
    };

    public bool FrenchVatOnDebits
    {
        get => France?.VatOnDebits ?? false;
        set
        {
            if (France is { } france)
                Edit(france.VatOnDebits, value, v => france.VatOnDebits = v);
        }
    }

    public bool FrenchSendReportsAutomatically
    {
        get => France?.SendReportsAutomatically ?? true;
        set
        {
            if (France is { } france)
                Edit(france.SendReportsAutomatically, value, v => france.SendReportsAutomatically = v);
        }
    }

    public string? FranchiseMention
    {
        get => France?.FranchiseMention;
        set
        {
            if (France is { } france)
                Edit(france.FranchiseMention, string.IsNullOrWhiteSpace(value) ? FrenchMentions.Franchise : value, v => france.FranchiseMention = v);
        }
    }

    public string? FrenchLegalLine
    {
        get => France?.LegalLine;
        set
        {
            if (France is { } france)
                Edit(france.LegalLine, N(value), v => france.LegalLine = v);
        }
    }

    [RelayCommand]
    private void OpenEReporting() => App.FrenchEReportingModalViewModel?.Open();
}
