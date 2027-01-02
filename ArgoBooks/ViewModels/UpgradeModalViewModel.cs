using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Validation;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the upgrade modal.
/// </summary>
public partial class UpgradeModalViewModel : ViewModelBase
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly string LicenseRedeemUrl = $"{ApiConfig.BaseUrl}/api/license/redeem.php";
    private static readonly string LicenseCaptureEmailUrl = $"{ApiConfig.BaseUrl}/api/license/capture-email.php";
    private readonly IConnectivityService _connectivityService = new ConnectivityService();
    private static readonly string PricingApiUrl = $"{ApiConfig.BaseUrl}/api/pricing/plans.php";

    private static readonly string CancelSubscriptionUrl = $"{ApiConfig.BaseUrl}/community/users/subscription.php";

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>A line shown above the plans when the app opens this screen to explain why, such as the trial ending.</summary>
    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    private bool _isEnterKeyModalOpen;

    [ObservableProperty]
    private bool _isVerifying;

    [ObservableProperty]
    private string? _verificationError;

    [ObservableProperty]
    private bool _isVerificationSuccess;

    [ObservableProperty]
    private bool _showContinueButton;

    [ObservableProperty]
    private string? _successMessage;

    [ObservableProperty]
    private string _licenseKey = string.Empty;

    [ObservableProperty]
    private bool _isOffline;

    partial void OnIsVerificationSuccessChanged(bool value)
    {
        // The key entry form is hidden by either this or the email step, so it has to be told
        // when either moves.
        OnPropertyChanged(nameof(ShowKeyEntryForm));

        if (value)
        {
            // Show continue button after 2 second delay
            _ = ShowContinueButtonAfterDelayAsync();
        }
        else
        {
            ShowContinueButton = false;
        }
    }

    private async Task ShowContinueButtonAfterDelayAsync()
    {
        await Task.Delay(1500);
        if (IsVerificationSuccess)
        {
            ShowContinueButton = true;
        }
    }

    #region Pricing

    // The headline figure only, without a currency symbol: the symbol is a separate, smaller run in the card so the layout matches the website's price block.
    [ObservableProperty]
    private string _premiumAmountDisplay = "";

    [ObservableProperty]
    private string _premiumBillingPeriod = "";

    // Struck-out monthly price (e.g. "$15/month") shown above the amount on yearly.
    [ObservableProperty]
    private string _premiumStrikeText = "";

    // "Billed monthly" or "Billed annually at $150 CAD", below the amount.
    [ObservableProperty]
    private string _premiumBilledText = "";

    // "Save $30" pill on the annual toggle option. The dollar figure, not a
    // percentage, so it matches the website's toggle.
    [ObservableProperty]
    private string _yearlySavingsDisplay = "";

    /// <summary>The currency sign before the Free card's zero, which is the same in every currency and so never approximate.</summary>
    [ObservableProperty]
    private string _freeCurrencyDisplay = "$";

    /// <summary>The currency sign after the Free card's zero, for currencies written as "0 zł".</summary>
    [ObservableProperty]
    private string _freeCurrencyAfterDisplay = "";

    /// <summary>The currency sign before the Premium amount, led by "≈ " when the amount is converted from the Canadian price.</summary>
    [ObservableProperty]
    private string _paidCurrencyDisplay = "$";

    [ObservableProperty]
    private string _paidCurrencyAfterDisplay = "";

    // The payroll card has its own currency, since its plan can be sold in Canadian dollars beside a local Premium price.
    [ObservableProperty]
    private string _payrollCurrencyDisplay = "$";

    [ObservableProperty]
    private string _payrollCurrencyAfterDisplay = "";

    [ObservableProperty]
    private string _payrollBillingPeriod = "";

    /// <summary>True when the buyer's Premium price is an estimate in their own currency of the Canadian price that is actually charged.</summary>
    [ObservableProperty]
    private bool _isApproximatePrice;

    /// <summary>False where Stripe can't sell to the buyer's country, so the cards show no way to buy.</summary>
    [ObservableProperty]
    private bool _isSellable = true;

    partial void OnIsSellableChanged(bool value) => OnPlanChanged(Plan);

    /// <summary>False outside the countries Premium with payroll runs payroll for, where the website neither shows nor sells it.</summary>
    [ObservableProperty]
    private bool _isPayrollOffered = true;

    partial void OnIsPayrollOfferedChanged(bool value) => OnPlanChanged(Plan);

    // The line under a paid price: the Canadian price that is charged under an estimate, or that tax is already included.
    [ObservableProperty]
    private string _premiumPriceNote = "";

    [ObservableProperty]
    private string _payrollPriceNote = "";

    // One-line plan pitches above the price, matching the website cards. These
    // live here rather than the plans API because the website hardcodes them too.
    [ObservableProperty]
    private string _freePlanPitch = "";

    [ObservableProperty]
    private string _premiumPlanPitch = "";

    [ObservableProperty]
    private string _payrollPlanPitch = "";

    // The payroll card shows its own prices because its plan costs more than Premium.
    [ObservableProperty]
    private string _payrollAmountDisplay = "";

    [ObservableProperty]
    private string _payrollStrikeText = "";

    [ObservableProperty]
    private string _payrollBilledText = "";

    // Uppercase plan chips ("FREE" / "PREMIUM") beside the word "Plan".
    [ObservableProperty]
    private string _freeChip = "";

    [ObservableProperty]
    private string _premiumChip = "";

    // Billing-cycle toggle state. Monthly is the default, as on the website.
    [ObservableProperty]
    private bool _isYearlyBilling;

    public bool IsMonthlyBilling => !IsYearlyBilling;

    partial void OnIsYearlyBillingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsMonthlyBilling));
        OnOfferCycleChanged();
        RefreshCycleDisplay();
    }

    [ObservableProperty]
    private bool _isLoadingPlans;

    [ObservableProperty]
    private bool _hasLoadError;

    /// <summary>
    /// True when plans have been fetched successfully and should be displayed.
    /// </summary>
    public bool ShowPlans => !IsOffline && !IsLoadingPlans && !HasLoadError && _hasFetchedPlans;

    partial void OnIsOfflineChanged(bool value) => OnPropertyChanged(nameof(ShowPlans));
    partial void OnIsLoadingPlansChanged(bool value) => OnPropertyChanged(nameof(ShowPlans));
    partial void OnHasLoadErrorChanged(bool value) => OnPropertyChanged(nameof(ShowPlans));

    private bool _hasFetchedPlans;

    public ObservableCollection<string> FreePlanFeatures { get; } = [];

    public ObservableCollection<string> PremiumPlanFeatures { get; } = [];

    public ObservableCollection<string> PayrollPlanFeatures { get; } = [];

    // Raw label/detail pairs from the API, kept so we can re-translate when the language changes
    private List<PlanFeature> _rawFreeFeatures = [];
    private List<PlanFeature> _rawPremiumFeatures = [];
    private List<PlanFeature> _rawPayrollFeatures = [];

    // The prices shown, in the buyer's currency when the server knows it and in Canadian dollars otherwise, kept so the text can be rebuilt when the language changes.
    private UpgradePlanPrice _premiumPrice = UpgradePlanPrice.Canadian(0, 0);
    private UpgradePlanPrice _payrollPrice = UpgradePlanPrice.Canadian(0, 0);
    private double _yearlySavings;
    private bool _yearlySavingsExact = true;

    #endregion

    #region Plan Status

    /// <summary>The plan the customer is on, which decides which cards and buttons the window shows.</summary>
    [ObservableProperty]
    private PlanTier _plan = PlanTier.Free;

    /// <summary>The open company's country as payroll access reads it, which decides whether a Canadian payroll plan covers it.</summary>
    [ObservableProperty]
    private string? _companyCountry;

    private bool CanadaOnlyHere => PayrollAccess.CoversCanadaOnly(Plan, false, CompanyCountry);

    public bool HasPremium => Plan != PlanTier.Free;

    private bool HasPayroll => Plan is PlanTier.PremiumPayroll or PlanTier.PremiumPayrollCanada;

    /// <summary>The Free card is only offered to someone on Free.</summary>
    public bool ShowFreeCard => Plan == PlanTier.Free;

    /// <summary>The Premium card is hidden once payroll is bought, since that plan already includes Premium.</summary>
    public bool ShowPremiumCard => Plan is PlanTier.Free or PlanTier.Premium;

    public bool ShowPremiumActive => Plan == PlanTier.Premium;

    public bool ShowSelectPremium => Plan == PlanTier.Free && IsSellable;

    /// <summary>The line that stands in for the Premium buy button where Premium can't be bought.</summary>
    public bool ShowPremiumNotSold => Plan == PlanTier.Free && !IsSellable;

    public bool ShowCancelPremium => Plan == PlanTier.Premium;

    public bool ShowPayrollActive => HasPayroll && !CanadaOnlyHere;

    /// <summary>The partner organisation the Premium came through, or null.</summary>
    [ObservableProperty]
    private string? _partnerName;

    /// <summary>The line naming the partner the Premium came through, shown on the card of the plan the customer is on.</summary>
    public string? PartnerPlanText => PartnerName == null ? null : "Premium through {0}".TranslateFormat(PartnerName);

    public bool ShowPremiumPartner => ShowPremiumActive && PartnerName != null;

    public bool ShowPayrollPartner => HasPayroll && PartnerName != null;

    partial void OnPartnerNameChanged(string? value) => RaisePartnerLine();

    private void RaisePartnerLine()
    {
        OnPropertyChanged(nameof(PartnerPlanText));
        OnPropertyChanged(nameof(ShowPremiumPartner));
        OnPropertyChanged(nameof(ShowPayrollPartner));
    }

    public bool ShowCancelPayroll => HasPayroll && !CanadaOnlyHere;

    // A company with a country goes by that country wherever its owner is, and only one without a country goes by where the app connects from.
    private bool PayrollShownHere => string.IsNullOrWhiteSpace(CompanyCountry) ? IsPayrollOffered : PayrollAccess.CoversCountry(CompanyCountry);

    /// <summary>The payroll card stays for a customer who already has payroll, so they can still manage it.</summary>
    public bool ShowPayrollCard => PayrollShownHere || HasPayroll;

    private bool CanTakePayroll => (Plan is PlanTier.Free or PlanTier.Premium || CanadaOnlyHere) && PayrollShownHere;

    public bool ShowSelectPayroll => CanTakePayroll && IsSellable;

    public bool ShowPayrollNotSold => CanTakePayroll && !IsSellable;

    public string PayrollCtaText => CanadaOnlyHere
        ? CanadaOnlyButtonFor(CompanyCountry)
        : Plan == PlanTier.Premium ? "Add payroll".Translate() : PremiumCtaText;

    public string? PayrollCardNote => CanadaOnlyHere
        ? CanadaOnlyNoteFor(CompanyCountry)
        : Plan == PlanTier.PremiumPayrollCanada
            ? "Your plan includes payroll for Canada.".Translate()
            : null;

    /// <summary>The button that offers the payroll a Canadian plan lacks in the company's country, written whole per country so each translates as one sentence.</summary>
    public static string CanadaOnlyButtonFor(string? country) =>
        CraFormat.IsIndia(country) ? "Add Indian payroll".Translate()
        : CraFormat.IsSouthAfrica(country) ? "Add South African payroll".Translate()
        : CraFormat.IsSingapore(country) ? "Add Singapore payroll".Translate()
        : CraFormat.IsIreland(country) ? "Add Irish payroll".Translate()
        : "Add US payroll".Translate();

    /// <summary>The note saying a Canadian plan does not cover the company's country, written whole per country so each translates as one sentence.</summary>
    public static string CanadaOnlyNoteFor(string? country) =>
        CraFormat.IsIndia(country) ? "Your plan covers Canadian payroll. Indian payroll needs Premium with payroll.".Translate()
        : CraFormat.IsSouthAfrica(country) ? "Your plan covers Canadian payroll. South African payroll needs Premium with payroll.".Translate()
        : CraFormat.IsSingapore(country) ? "Your plan covers Canadian payroll. Singapore payroll needs Premium with payroll.".Translate()
        : CraFormat.IsIreland(country) ? "Your plan covers Canadian payroll. Irish payroll needs Premium with payroll.".Translate()
        : "Your plan covers Canadian payroll. US payroll needs Premium with payroll.".Translate();

    /// <summary>Three cards need the wider window, and two fit the narrower one.</summary>
    public double ModalWidth => (ShowFreeCard ? 1 : 0) + (ShowPremiumCard ? 1 : 0) + (ShowPayrollCard ? 1 : 0) >= 3 ? 1120 : 780;

    /// <summary>The Premium card pitch is the same everywhere, since payroll has its own card.</summary>
    public static string PlanPitchFor(string? country) =>
        "Want unlimited invoicing, bigger monthly limits, and forecasts you can act on? Go Premium.".Translate();

    /// <summary>The payroll card pitch names what payroll does in the company's country, and only Canada, the United States, India, South Africa, Singapore and Ireland have payroll.</summary>
    public static string PayrollPitchFor(string? country) => PayrollRegions.For(country) switch
    {
        PayrollRegion.UnitedStates => "Run payroll yourself, right in your books, with W-2s ready at year end. One price, no per-employee fees.".Translate(),
        PayrollRegion.India => "Run payroll yourself, right in your books, with PF, ESI, Professional Tax and TDS worked out every month. One price, no per-employee fees.".Translate(),
        PayrollRegion.SouthAfrica => "Run payroll yourself, right in your books, with PAYE, UIF and SDL worked out every month and IRP5s ready at year end. One price, no per-employee fees.".Translate(),
        PayrollRegion.Singapore => "Run payroll yourself, right in your books, with CPF, SDL and self-help group funds worked out every month and IR8A ready at year end. One price, no per-employee fees.".Translate(),
        PayrollRegion.Ireland => "Run Irish payroll: RPNs, PAYE, USC, PRSI and MyFutureFund, with the files ROS and the MyFutureFund portal take.".Translate(),
        _ when CraFormat.IsCanada(country) => "Run payroll yourself, right in your books, with T4s ready at year end. One price, no per-employee fees.".Translate(),
        // The pitch names a country only once its payroll is released, so it never promises payroll a company cannot get yet.
        _ when ZaPayrollRelease.Ready && SgPayrollRelease.Ready && IePayrollRelease.Ready =>
            "Run payroll for Canada, the US, India, South Africa, Singapore or Ireland yourself, right in your books. One price, no per-employee fees.".Translate(),
        _ when ZaPayrollRelease.Ready && SgPayrollRelease.Ready => "Run payroll for Canada, the US, India, South Africa or Singapore yourself, right in your books. One price, no per-employee fees.".Translate(),
        _ => "Run Canadian, US or Indian payroll yourself, right in your books. One price, no per-employee fees.".Translate(),
    };

    partial void OnCompanyCountryChanged(string? value)
    {
        OnPlanChanged(Plan);
        RefreshPricingDisplay();
    }

    partial void OnPlanChanged(PlanTier value)
    {
        OnPropertyChanged(nameof(HasPremium));
        OnPropertyChanged(nameof(ShowFreeCard));
        OnPropertyChanged(nameof(ShowPremiumCard));
        OnPropertyChanged(nameof(ShowPremiumActive));
        OnPropertyChanged(nameof(ShowSelectPremium));
        OnPropertyChanged(nameof(ShowPremiumNotSold));
        OnPropertyChanged(nameof(ShowCancelPremium));
        OnPropertyChanged(nameof(ShowPayrollCard));
        OnPropertyChanged(nameof(ShowPayrollActive));
        OnPropertyChanged(nameof(ShowCancelPayroll));
        OnPropertyChanged(nameof(ShowSelectPayroll));
        OnPropertyChanged(nameof(ShowPayrollNotSold));
        OnPropertyChanged(nameof(PayrollCtaText));
        OnPropertyChanged(nameof(PayrollCardNote));
        OnPropertyChanged(nameof(ModalWidth));
        RaisePartnerLine();
        RefreshPayrollNotice();
    }

    // Set while the payroll prompt has the window open, so its line can follow whether the payroll card shows once the prices arrive.
    private bool _payrollNoticeShown;

    /// <summary>Opens on the line that payroll needs the payroll plan, worded for a window that can't offer that plan where it shows no payroll card.</summary>
    public void ShowPayrollNotice()
    {
        _payrollNoticeShown = true;
        RefreshPayrollNotice();
    }

    private void RefreshPayrollNotice()
    {
        if (_payrollNoticeShown)
            Notice = ShowPayrollCard
                ? "Payroll is part of Premium with payroll.".Translate()
                : !string.IsNullOrWhiteSpace(CompanyCountry)
                    ? "Payroll isn't available for companies in {0}.".TranslateFormat(CompanyCountry.Translate())
                    : "Premium with payroll isn't available to buy in your region.".Translate();
    }

    #endregion

    /// <summary>
    /// Gets the formatted license key for API calls (keeps dashes).
    /// </summary>
    private string GetFormattedLicenseKey()
    {
        return LicenseKey.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Default constructor.
    /// </summary>
    public UpgradeModalViewModel()
    {
        LanguageService.Instance.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        RefreshFeatureDisplay();
        RefreshPayrollNotice();
        OnPropertyChanged(nameof(PartnerPlanText));
    }

    private void RefreshFeatureDisplay()
    {
        FreePlanFeatures.Clear();
        foreach (var feature in _rawFreeFeatures)
            FreePlanFeatures.Add(feature.DisplayText);

        PremiumPlanFeatures.Clear();
        foreach (var feature in _rawPremiumFeatures)
            PremiumPlanFeatures.Add(feature.DisplayText);

        PayrollPlanFeatures.Clear();
        foreach (var feature in _rawPayrollFeatures)
            PayrollPlanFeatures.Add(feature.DisplayText);

        RefreshPricingDisplay();
    }

    private void RefreshPricingDisplay()
    {
        // Period carries the currency code so it renders as e.g. "CAD/month" at the same size and color as the period text.
        var monthWord = "month".Translate();
        if (!string.IsNullOrEmpty(monthWord) && char.IsUpper(monthWord[0]))
        {
            monthWord = char.ToLowerInvariant(monthWord[0]) + monthWord.Substring(1);
        }
        // The currency code is left out where the symbol already names the currency, as in "19 zł/month".
        PremiumBillingPeriod = _premiumPrice.CodeLabel + "/" + monthWord;
        PayrollBillingPeriod = _payrollPrice.CodeLabel + "/" + monthWord;

        FreePlanPitch = "Just starting out, or you only need the basics? This is the place.".Translate();
        PremiumPlanPitch = PlanPitchFor(App.CompanyManager?.CompanyData?.Settings.Company.Country);
        PayrollPlanPitch = PayrollPitchFor(App.CompanyManager?.CompanyData?.Settings.Company.Country);
        FreeChip = "Free".Translate().ToUpperInvariant();
        PremiumChip = "Premium".Translate().ToUpperInvariant();

        IsApproximatePrice = !_premiumPrice.Exact;
        FreeCurrencyDisplay = _premiumPrice.SymbolAfter ? "" : _premiumPrice.Symbol.Trim();
        FreeCurrencyAfterDisplay = _premiumPrice.SymbolAfterAmount;
        PaidCurrencyDisplay = _premiumPrice.SymbolBeforeAmount;
        PaidCurrencyAfterDisplay = _premiumPrice.SymbolAfterAmount;
        PayrollCurrencyDisplay = _payrollPrice.SymbolBeforeAmount;
        PayrollCurrencyAfterDisplay = _payrollPrice.SymbolAfterAmount;

        // The server's own figure can be payroll's saving, so it is only used where the server offers payroll and the window shows its card.
        var (savings, savingsExact) = _yearlySavings > 0 && IsPayrollOffered && PayrollShownHere ? (_yearlySavings, _yearlySavingsExact) : LargestSaving();
        // An empty pill when there is no saving, so a response without yearly prices does not keep the last figure.
        YearlySavingsDisplay = _premiumPrice.Yearly > 0 && savings > 0
            ? "Save up to {0}".TranslateFormat((_premiumPrice with { Exact = savingsExact }).Money(savings))
            : string.Empty;

        // Struck-out reference price, with the currency code left to the period text beside the amount.
        PremiumStrikeText = _premiumPrice.Monthly > 0 ? _premiumPrice.Money(_premiumPrice.Monthly) + "/" + monthWord : string.Empty;
        PayrollStrikeText = _payrollPrice.Monthly > 0 ? _payrollPrice.Money(_payrollPrice.Monthly) + "/" + monthWord : string.Empty;

        RefreshCycleDisplay();
    }

    // The pill sits on the cycle toggle above every card, so it only counts a saving in Premium's currency.
    private (double Amount, bool Exact) LargestSaving() =>
        PayrollShownHere && _payrollPrice.Currency == _premiumPrice.Currency && _payrollPrice.Savings > _premiumPrice.Savings
            ? (_payrollPrice.Savings, _payrollPrice.Exact)
            : (_premiumPrice.Savings, _premiumPrice.Exact);

    /// <summary>
    /// Rebuilds the parts of the price block that depend on the selected billing
    /// cycle. One block serves both cycles, so switching only changes text.
    /// </summary>
    private void RefreshCycleDisplay()
    {
        (PremiumAmountDisplay, PremiumBilledText) = CycleText(_premiumPrice);
        (PayrollAmountDisplay, PayrollBilledText) = CycleText(_payrollPrice);
        PremiumPriceNote = PriceNote(_premiumPrice);
        PayrollPriceNote = PriceNote(_payrollPrice);
    }

    private (string Amount, string Billed) CycleText(UpgradePlanPrice price)
    {
        if (!price.IsComplete)
            return (string.Empty, string.Empty);
        if (OfferCycleText(price) is { } offer)
            return offer;

        // The headline figure is the per-month equivalent so it compares with the monthly plan, but what is charged today has to be stated as well.
        return IsYearlyBilling
            ? (price.PerMonthNumber, "Billed annually at {0}".TranslateFormat(price.MoneyWithCode(price.Yearly)))
            : (price.Number(price.Monthly), "Billed monthly".Translate());
    }

    private string PriceNote(UpgradePlanPrice price)
    {
        if (OfferPriceNote() is { } offerNote)
            return offerNote;

        // An estimate names the Canadian price that Stripe actually charges, as the website's cards do, and that sentence already covers the tax.
        if (price.Exact)
            return price.TaxNote?.Translate() ?? string.Empty;

        if (price.CadMonthly <= 0 || price.CadYearly <= 0)
            return string.Empty;

        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        return IsYearlyBilling
            ? "{0} a year, charged in your currency at Stripe's rate, plus any sales tax".TranslateFormat("CA$" + price.CadYearly.ToString("#,0", invariant))
            : "{0} a month, charged in your currency at Stripe's rate, plus any sales tax".TranslateFormat("CA$" + price.CadMonthly.ToString("#,0", invariant));
    }

    #region Commands

    [RelayCommand]
    private void Open()
    {
        CompanyCountry = PayrollAccess.CountryFor(App.CompanyManager?.CompanyData);
        IsOpen = true;

        // A plan bought or changed on the website since the last check shows here without a restart.
        if (HasPremium)
            _ = App.RefreshPlanAsync();

        // Fetch plans on first open, or retry if a previous attempt failed
        if (!_hasFetchedPlans || IsOffline || HasLoadError)
        {
            _ = FetchPlansAsync();
        }
        else
        {
            // Rebuild display in case language changed while modal was closed
            RefreshFeatureDisplay();
        }
    }

    #region Email capture

    /// <summary>
    /// Shown between redeeming the key and the success panel, and only for a key we hold no
    /// contact address for.
    ///
    /// Keys sold through a reseller arrive as a pre-generated batch with no buyer details, so
    /// this is the only moment their address can be asked for. Anyone who bought through the
    /// website is already on record and never sees this: they get the success panel directly.
    ///
    /// Premium is ALREADY active by the time this appears, both on the server and locally.
    /// Nothing here can withhold it, and closing the modal at this step costs us an address
    /// rather than costing the customer what they paid for.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowKeyEntryForm))]
    private bool _isEmailCaptureStep;

    [ObservableProperty]
    private string _customerEmail = string.Empty;

    [ObservableProperty]
    private string? _emailError;

    [ObservableProperty]
    private bool _isSubmittingEmail;

    /// <summary>The key just redeemed, kept so the capture call can identify it.</summary>
    private string _redeemedKey = string.Empty;

    /// <summary>The entry form is now one of three states rather than the inverse of success.</summary>
    public bool ShowKeyEntryForm => !IsVerificationSuccess && !IsEmailCaptureStep;

    /// <summary>
    /// Records the address, then closes the modal.
    ///
    /// A server failure still closes. The licence is active either way, and stopping someone
    /// on a dead-end screen over a contact detail is precisely the support ticket this whole
    /// flow is meant to avoid.
    /// </summary>
    [RelayCommand]
    private async Task SubmitEmailAsync()
    {
        string email = CustomerEmail.Trim();

        if (email.Length == 0)
        {
            EmailError = "Please enter your email address".Translate();
            return;
        }

        if (!DataValidator.IsValidEmail(email))
        {
            EmailError = "That does not look like an email address".Translate();
            return;
        }

        IsSubmittingEmail = true;
        EmailError = null;

        try
        {
            await CaptureEmailAsync(_redeemedKey, email);
        }
        catch (Exception ex)
        {
            // Logged, not shown. There is nothing the customer can usefully do about it.
            App.ErrorLogger?.LogError(ex, ErrorCategory.License, "License email capture failed");
        }
        finally
        {
            IsSubmittingEmail = false;
        }

        IsEmailCaptureStep = false;

        // Same exit as declining: this step already told them premium is active, so the
        // success panel would only repeat it.
        ContinueAfterSuccess();
    }

    /// <summary>
    /// Dismisses the email request without sending one. The licence is already active by
    /// the time this step appears, so declining costs the user nothing and must not look
    /// like it might. Closes the modal rather than going on to the success panel: this step
    /// already leads with "Premium is active", so that panel would be the same news twice.
    /// </summary>
    [RelayCommand]
    private void SkipEmailCapture()
    {
        CustomerEmail = string.Empty;
        EmailError = null;
        IsEmailCaptureStep = false;

        // Out through the success panel's own exit, because that is what raises KeyVerified and turns premium on in the running app.
        ContinueAfterSuccess();
    }

    private async Task CaptureEmailAsync(string premiumKey, string email)
    {
        var deviceId = App.LicenseService?.GetDeviceId() ?? "";

        var requestBody = new { premium_key = premiumKey, device_id = deviceId, email };
        var json = JsonSerializer.Serialize(requestBody);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await HttpClient.PostAsync(LicenseCaptureEmailUrl, content);

        // Our server answering with a failure is ours to fix; the caller files a request that never arrived as the connection.
        if (!response.IsSuccessStatusCode)
            App.ErrorLogger?.LogError($"License email capture returned HTTP {(int)response.StatusCode}",
                ErrorCategory.License, "License email capture failed", $"Http{(int)response.StatusCode}");
    }

    #endregion

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        Notice = null;
        _payrollNoticeShown = false;
        IsEnterKeyModalOpen = false;
        IsVerificationSuccess = false;
        IsEmailCaptureStep = false;
        CustomerEmail = string.Empty;
        EmailError = null;
        LicenseKey = string.Empty;
        VerificationError = null;
        SuccessMessage = null;
        ClearAccountantCode();
    }

    /// <summary>
    /// What opened the modal, carried onto the pricing URL as ?source=app-&lt;this&gt;. The website
    /// files the visit under that source and attaches it to the subscription if they buy, which
    /// is the only way a sale can be traced back to the limit that prompted it.
    /// </summary>
    public string OpenedFrom { get; set; } = "unknown";

    // track_referral.php accepts [A-Za-z0-9_-] and ignores a source holding anything else.
    private string SafeSource()
    {
        var source = new string(OpenedFrom.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return source.Length == 0 ? "unknown" : source;
    }

    [RelayCommand]
    private void SelectPremium()
    {
        UrlHelper.SafeOpenUrl(PurchaseUrl("premium"));
        Close();
    }

    [RelayCommand]
    private void SelectPayroll()
    {
        // Someone already on Premium changes plan on their subscription page rather than buying again.
        UrlHelper.SafeOpenUrl(Plan == PlanTier.Premium || CanadaOnlyHere
            ? CancelSubscriptionUrl
            : PurchaseUrl("premium_payroll"));
        Close();
    }

    [RelayCommand]
    private void SelectMonthlyBilling() => IsYearlyBilling = false;

    [RelayCommand]
    private void SelectYearlyBilling() => IsYearlyBilling = true;

    [RelayCommand]
    private void CancelSubscription()
    {
        UrlHelper.SafeOpenUrl(CancelSubscriptionUrl);
        Close();
    }

    [RelayCommand]
    private async Task RequestCloseEnterKey()
    {
        // Don't allow closing during success animation - user must click Continue
        if (IsVerificationSuccess)
            return;

        // The email step comes after the licence is already active, so a click on the backdrop must not be treated as abandoning the key entry.
        if (IsEmailCaptureStep)
            return;

        // If no data was entered, just close
        if (string.IsNullOrWhiteSpace(LicenseKey))
        {
            CloseEnterKey();
            return;
        }

        // Data was entered - ask for confirmation
        if (!await ConfirmDiscardNewAsync())
            return;

        CloseEnterKey();
    }

    [RelayCommand]
    private void OpenEnterKey()
    {
        IsOpen = false;
        IsEnterKeyModalOpen = true;
        IsVerificationSuccess = false;
        IsEmailCaptureStep = false;
        LicenseKey = string.Empty;
        VerificationError = null;
        SuccessMessage = null;
    }

    [RelayCommand]
    private void CloseEnterKey()
    {
        IsEnterKeyModalOpen = false;
        IsVerificationSuccess = false;
        IsEmailCaptureStep = false;
        LicenseKey = string.Empty;
        VerificationError = null;
        SuccessMessage = null;
    }

    [RelayCommand]
    private void GoBackToUpgrade()
    {
        IsEnterKeyModalOpen = false;
        IsVerificationSuccess = false;
        IsEmailCaptureStep = false;
        LicenseKey = string.Empty;
        VerificationError = null;
        SuccessMessage = null;
        IsOpen = true;
    }

    [RelayCommand]
    private void ContinueAfterSuccess()
    {
        IsEnterKeyModalOpen = false;
        KeyVerified?.Invoke(this, LicenseKey);
        IsVerificationSuccess = false;
        IsEmailCaptureStep = false;
        LicenseKey = string.Empty;
        SuccessMessage = null;
    }

    [RelayCommand]
    private async Task VerifyKey()
    {
        var key = GetFormattedLicenseKey();

        if (string.IsNullOrWhiteSpace(key))
        {
            VerificationError = "Please enter a license key";
            return;
        }

        // Format: XXXX-XXXX-XXXX-XXXX-XXXX (24 chars with dashes)
        if (key.Length != 24)
        {
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LicenseKeyRedeemed, "bad-format");
            VerificationError = "License key must be in format XXXX-XXXX-XXXX-XXXX-XXXX";
            return;
        }

        IsVerifying = true;
        VerificationError = null;
        IsVerificationSuccess = false;
        IsEmailCaptureStep = false;

        try
        {
            var response = await RedeemLicenseAsync(key);

            if (response?.Success == true)
            {
                _redeemedKey = key;
                SuccessMessage = response.Message ?? "License activated successfully!";

                // Ask for an address only when the server has none. Anyone who bought through
                // the website goes straight to the success panel, unchanged.
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LicenseKeyRedeemed, response.NeedsEmail ? "ok-needs-email" : "ok");

                if (response.NeedsEmail)
                {
                    IsEmailCaptureStep = true;
                }
                else
                {
                    IsVerificationSuccess = true;
                }

                // Save license securely
                var licenseType = response.Type?.ToLowerInvariant() ?? "";
                var hasPremium = licenseType.Contains("premium") || PlanTiers.FromServer(response.Plan ?? licenseType) == PlanTier.Accountant;

                if (App.LicenseService != null)
                {
                    try
                    {
                        await App.LicenseService.SaveLicenseAsync(hasPremium, key, response.Plan, partnerName: response.PartnerName);
                    }
                    catch (Exception ex)
                    {
                        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LicenseKeyRedeemed, "save-failed");
                        App.ErrorLogger?.LogError(ex, ErrorCategory.License, "Failed to save license after verification");
                        await App.ShowWarningDialogAsync(
                            "Warning".Translate(),
                            "Your license was activated but could not be saved locally. You may need to re-enter your license key next time.".Translate());
                    }
                }

                // User will click Continue button to close
            }
            else
            {
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LicenseKeyRedeemed, "rejected");
                VerificationError = response?.Message ?? "Invalid license key";
            }
        }
        catch (HttpRequestException ex)
        {
            // Someone trying to redeem a licence and failing is the most expensive network failure in the app, so it is worth knowing whether it was their connection or ours.
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LicenseKeyRedeemed, "network");
            VerificationError = (await NetworkFailure.ResolveAndReportAsync(
                App.ErrorLogger, ex, "License redemption network error", _connectivityService)).Translate();
        }
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException || ex.CancellationToken != default)
        {
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LicenseKeyRedeemed, "timeout");
            VerificationError = (await NetworkFailure.ResolveAndReportAsync(
                App.ErrorLogger, ex, "License redemption timeout", _connectivityService)).Translate();
        }
        catch (TaskCanceledException)
        {
            VerificationError = "Request was cancelled.".Translate();
        }
        catch (Exception ex)
        {
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LicenseKeyRedeemed, "error");
            App.ErrorLogger?.LogError(ex, ErrorCategory.Network, "License redemption request failed");
            VerificationError = "Verification failed: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsVerifying = false;
        }
    }

    /// <summary>
    /// Redeems a license key on the server, marking it as used and binding to this device.
    /// </summary>
    private async Task<LicenseResponse?> RedeemLicenseAsync(string premiumKey)
    {
        var deviceId = App.LicenseService?.GetDeviceId() ?? "";

        var requestBody = new { premium_key = premiumKey, device_id = deviceId };
        var json = JsonSerializer.Serialize(requestBody);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await HttpClient.PostAsync(LicenseRedeemUrl, content);
        var responseJson = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<LicenseResponse>(responseJson);
    }

    #endregion

    #region Events

    public event EventHandler<string>? KeyVerified;

    #endregion

    #region Plans API

    /// <summary>Premium's benefit of sending documents without the "Made with Argo Books" line, which the website lists and the app shows only once the line is released.</summary>
    public const string MadeWithBenefit = "No “Made with Argo Books” line";

    /// <summary>Premium's franchise benefit, which the website lists and the app shows only once the franchise pack is released.</summary>
    public const string FranchiseBenefit = "Franchise royalty reports and roll-up";

    /// <summary>Reads a plans response into the cards, split from the download so a saved response can drive it.</summary>
    internal void ApplyPlansJson(string json)
    {
        var apiResponse = JsonSerializer.Deserialize<PlansApiResponse>(json);

        if (apiResponse?.Pricing is { } pricing)
        {
            (_premiumPrice, _payrollPrice, _yearlySavings, _yearlySavingsExact) = ReadPrices(pricing);
            IsSellable = pricing.Local?.Sellable ?? true;
            IsPayrollOffered = pricing.Local?.PayrollOffered ?? true;
            RefreshPricingDisplay();
        }

        if (apiResponse?.Plans != null)
        {
            _rawFreeFeatures = apiResponse.Plans.Free?.Features ?? [];
            _rawPremiumFeatures = [.. (apiResponse.Plans.Premium?.Features ?? []).Where(f => (MadeWithLineRelease.Ready || f.Label != MadeWithBenefit)
                && (Core.Services.Franchise.FranchiseRelease.Ready || f.Label != FranchiseBenefit))];
            _rawPayrollFeatures = apiResponse.Plans.PremiumPayroll?.Features ?? [];
            RefreshFeatureDisplay();
        }

        if (apiResponse?.Limits != null)
        {
            FreePlanLimits.Apply(
                apiResponse.Limits.FreeInvoiceMonthlyLimit,
                apiResponse.Limits.FreeReceiptScanMonthlyLimit);
        }

        _hasFetchedPlans = true;
        OnPropertyChanged(nameof(ShowPlans));
    }

    /// <summary>The prices to show: each plan's own entry where the server sends one, else the single set an older server sends, else the Canadian prices.</summary>
    private static (UpgradePlanPrice Premium, UpgradePlanPrice Payroll, double Savings, bool SavingsExact) ReadPrices(PricingData pricing)
    {
        var canadianPayroll = UpgradePlanPrice.Canadian(pricing.PayrollMonthlyPrice, pricing.PayrollYearlyPrice);

        if (pricing.Local is { } local)
        {
            if (local.Plans?.Premium?.ToPrice(local, local.Exact, pricing.PremiumMonthlyPrice, pricing.PremiumYearlyPrice) is { IsComplete: true } premium)
            {
                var payroll = local.Plans.PremiumPayroll?.ToPrice(local, local.PayrollExact ?? local.Exact, pricing.PayrollMonthlyPrice, pricing.PayrollYearlyPrice);
                return (premium, payroll is { IsComplete: true } ? payroll : canadianPayroll, local.YearlySavings, local.YearlySavingsExact ?? premium.Exact);
            }

            if (local.IsComplete)
            {
                var payrollExact = local.PayrollExact ?? local.Exact;
                return (
                    UpgradePlanPrice.Create(local.Currency, local.Symbol, local.Exact, local.PremiumMonthlyPrice, local.PremiumYearlyPrice,
                        pricing.PremiumMonthlyPrice, pricing.PremiumYearlyPrice, local.Exact ? local.SharedTaxNote : null, yearlyPerMonth: local.PremiumYearlyPerMonth),
                    UpgradePlanPrice.Create(local.Currency, local.Symbol, payrollExact, local.PayrollMonthlyPrice, local.PayrollYearlyPrice,
                        pricing.PayrollMonthlyPrice, pricing.PayrollYearlyPrice, payrollExact ? local.SharedTaxNote : null, yearlyPerMonth: local.PayrollYearlyPerMonth),
                    local.YearlySavings,
                    local.YearlySavingsExact ?? local.Exact);
            }
        }

        return (UpgradePlanPrice.Canadian(pricing.PremiumMonthlyPrice, pricing.PremiumYearlyPrice), canadianPayroll, 0, true);
    }

    /// <summary>
    /// Fetches plan details and pricing from the website API.
    /// Updates features lists and pricing from the server so the app stays in sync.
    /// Sets IsOffline if the API is unreachable.
    /// Called once on app startup for free-tier users.
    /// </summary>
    public async Task FetchPlansAsync()
    {
        IsLoadingPlans = true;
        HasLoadError = false;
        // Reset IsOffline so this attempt's outcome isn't blended with a previous one.
        IsOffline = false;

        try
        {
            ApplyPlansJson(await HttpClient.GetStringAsync(PricingApiUrl));
        }
        catch (Exception ex)
        {
            var isConnectivityError = ex is HttpRequestException { StatusCode: null }
                || (ex is TaskCanceledException tce && (tce.InnerException is TimeoutException || tce.CancellationToken != default));

            if (isConnectivityError)
            {
                IsOffline = true;
            }
            else
            {
                HasLoadError = true;
                // isConnectivityError already ruled out the offline case above, so anything
                // reaching here failed with a working connection and is ours.
                NetworkFailure.Report(App.ErrorLogger, ex, "Failed to fetch plans from API");
            }
        }
        finally
        {
            IsLoadingPlans = false;
        }
    }

    #region API Response Models

    private class PlansApiResponse
    {
        [JsonPropertyName("plans")]
        public PlansData? Plans { get; init; }

        [JsonPropertyName("pricing")]
        public PricingData? Pricing { get; init; }

        [JsonPropertyName("limits")]
        public LimitsData? Limits { get; init; }
    }

    private class LimitsData
    {
        [JsonPropertyName("free_invoice_monthly_limit")]
        public int? FreeInvoiceMonthlyLimit { get; init; }

        [JsonPropertyName("free_receipt_scan_monthly_limit")]
        public int? FreeReceiptScanMonthlyLimit { get; init; }
    }

    private class PlansData
    {
        [JsonPropertyName("free")]
        public PlanInfo? Free { get; init; }

        [JsonPropertyName("premium")]
        public PlanInfo? Premium { get; init; }

        [JsonPropertyName("premium_payroll")]
        public PlanInfo? PremiumPayroll { get; init; }
    }

    private class PlanInfo
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }

        [JsonPropertyName("features")]
        public List<PlanFeature>? Features { get; init; }
    }

    private class PlanFeature
    {
        [JsonPropertyName("label")]
        public string Label { get; init; } = "";

        [JsonPropertyName("detail")]
        public string? Detail { get; init; }

        public string DisplayText => Detail != null ? $"{Label.Translate()} ({Detail.Translate()})" : Label.Translate();
    }

    private class PricingData
    {
        [JsonPropertyName("currency")]
        public string? Currency { get; init; }

        [JsonPropertyName("premium_payroll_monthly_price")]
        public double PayrollMonthlyPrice { get; init; }

        [JsonPropertyName("premium_payroll_yearly_price")]
        public double PayrollYearlyPrice { get; init; }

        [JsonPropertyName("premium_monthly_price")]
        public double PremiumMonthlyPrice { get; init; }

        [JsonPropertyName("premium_yearly_price")]
        public double PremiumYearlyPrice { get; init; }

        [JsonPropertyName("local")]
        public LocalPricingData? Local { get; init; }
    }

    private class LocalPricingData
    {
        [JsonPropertyName("currency")]
        public string? Currency { get; init; }

        [JsonPropertyName("symbol")]
        public string? Symbol { get; init; } = "$";

        // False when the amounts are converted from the Canadian price, which Stripe then charges at its own rate.
        [JsonPropertyName("exact")]
        public bool Exact { get; init; } = true;

        [JsonPropertyName("premium_monthly_price")]
        public double PremiumMonthlyPrice { get; init; }

        [JsonPropertyName("premium_yearly_price")]
        public double PremiumYearlyPrice { get; init; }

        [JsonPropertyName("premium_payroll_monthly_price")]
        public double PayrollMonthlyPrice { get; init; }

        [JsonPropertyName("premium_payroll_yearly_price")]
        public double PayrollYearlyPrice { get; init; }

        [JsonPropertyName("yearly_savings")]
        public double YearlySavings { get; init; }

        [JsonPropertyName("premium_yearly_per_month")]
        public double PremiumYearlyPerMonth { get; init; }

        [JsonPropertyName("premium_payroll_yearly_per_month")]
        public double PayrollYearlyPerMonth { get; init; }

        // A server without tax notes sends this only for India, where the rupee price already includes GST.
        [JsonPropertyName("tax_included")]
        public bool TaxIncluded { get; init; }

        [JsonPropertyName("tax_note")]
        public string? TaxNote { get; init; }

        [JsonPropertyName("sellable")]
        public bool Sellable { get; init; } = true;

        [JsonPropertyName("payroll_offered")]
        public bool PayrollOffered { get; init; } = true;

        [JsonPropertyName("payroll_exact")]
        public bool? PayrollExact { get; init; }

        [JsonPropertyName("yearly_savings_exact")]
        public bool? YearlySavingsExact { get; init; }

        [JsonPropertyName("plans")]
        public LocalPlansData? Plans { get; init; }

        public string? SharedTaxNote => TaxNote ?? (TaxIncluded ? "GST included" : null);

        public bool IsComplete => !string.IsNullOrEmpty(Currency) && !string.IsNullOrEmpty(Symbol)
            && PremiumMonthlyPrice > 0 && PremiumYearlyPrice > 0 && PayrollMonthlyPrice > 0 && PayrollYearlyPrice > 0;
    }

    private class LocalPlansData
    {
        [JsonPropertyName("premium")]
        public PlanPriceData? Premium { get; init; }

        [JsonPropertyName("premium_payroll")]
        public PlanPriceData? PremiumPayroll { get; init; }
    }

    /// <summary>One plan's price in the currency its checkout charges, which for Premium with payroll can differ from Premium's.</summary>
    private class PlanPriceData
    {
        private readonly string? _taxNote;

        [JsonPropertyName("currency")]
        public string? Currency { get; init; }

        [JsonPropertyName("symbol")]
        public string? Symbol { get; init; }

        [JsonPropertyName("symbol_after")]
        public bool? SymbolAfter { get; init; }

        [JsonPropertyName("code_label")]
        public string? CodeLabel { get; init; }

        [JsonPropertyName("exact")]
        public bool? Exact { get; init; }

        [JsonPropertyName("monthly")]
        public double Monthly { get; init; }

        [JsonPropertyName("yearly")]
        public double Yearly { get; init; }

        [JsonPropertyName("yearly_per_month")]
        public double YearlyPerMonth { get; init; }

        [JsonPropertyName("per_month_decimals")]
        public int? PerMonthDecimals { get; init; }

        [JsonPropertyName("savings")]
        public double Savings { get; init; }

        // Whether the entry names its note at all, because a null note means this plan has none even where Premium's has one.
        [JsonPropertyName("tax_note")]
        public string? TaxNote
        {
            get => _taxNote;
            init
            {
                _taxNote = value;
                HasTaxNote = true;
            }
        }

        [JsonIgnore]
        public bool HasTaxNote { get; private init; }

        [JsonPropertyName("cad_monthly")]
        public double CadMonthly { get; init; }

        [JsonPropertyName("cad_yearly")]
        public double CadYearly { get; init; }

        public UpgradePlanPrice ToPrice(LocalPricingData local, bool fallbackExact, double cadMonthly, double cadYearly)
        {
            var currency = Currency ?? local.Currency;
            var exact = Exact ?? fallbackExact;
            var sameCurrency = string.Equals(currency, local.Currency, StringComparison.OrdinalIgnoreCase);
            // An entry without its own note borrows the shared one only where that note is about this price: exact and in the same currency.
            var taxNote = HasTaxNote ? TaxNote : exact && sameCurrency ? local.SharedTaxNote : null;
            return UpgradePlanPrice.Create(currency, Symbol ?? (sameCurrency ? local.Symbol : null), exact, Monthly, Yearly,
                CadMonthly > 0 ? CadMonthly : cadMonthly, CadYearly > 0 ? CadYearly : cadYearly, taxNote,
                SymbolAfter, CodeLabel, YearlyPerMonth, PerMonthDecimals, Savings);
        }
    }

    #endregion

    #endregion

    #region Response Models

    private class LicenseResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }

        [JsonPropertyName("message")]
        public string? Message { get; init; }

        [JsonPropertyName("subscription_id")]
        public string? SubscriptionId { get; init; }

        [JsonPropertyName("end_date")]
        public string? EndDate { get; init; }

        [JsonPropertyName("duration_months")]
        public int DurationMonths { get; init; }

        [JsonPropertyName("plan")]
        public string? Plan { get; init; }

        [JsonPropertyName("partner_name")]
        public string? PartnerName { get; init; }

        /// <summary>
        /// True when the server holds no contact address for this key, which is the case for a
        /// batch sold through a reseller. False for anything bought through the website, so an
        /// existing customer is never asked twice.
        /// </summary>
        [JsonPropertyName("needs_email")]
        public bool NeedsEmail { get; init; }
    }

    #endregion
}
