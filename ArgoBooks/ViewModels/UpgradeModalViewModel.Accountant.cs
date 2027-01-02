using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The accountant's code in the upgrade window, which credits the accountant and gives the client their offer at checkout.</summary>
public partial class UpgradeModalViewModel
{
    [ObservableProperty]
    private string _accountantCode = string.Empty;

    /// <summary>The line beside the code once the website accepts it, naming the accountant and what the client gets.</summary>
    [ObservableProperty]
    private string? _accountantCodeConfirmation;

    [ObservableProperty]
    private string? _accountantCodeError;

    [ObservableProperty]
    private bool _isCheckingAccountantCode;

    [ObservableProperty]
    private AccountantOffer _accountantOffer;

    /// <summary>The code the website accepted, whose checkout link credits the accountant.</summary>
    [ObservableProperty]
    private string? _appliedAccountantCode;

    private string? _accountantCheckoutUrl;

    public bool IsAccountantCodeApplied => AppliedAccountantCode != null;

    public bool ShowApplyAccountantCode => !IsAccountantCodeApplied;

    public bool HasAccountantOffer => AccountantOffer != AccountantOffer.None;

    /// <summary>The pill above each paid price while an accountant's offer applies.</summary>
    public string? OfferLabel => AccountantOffer switch
    {
        AccountantOffer.FreeMonth => "First month free".Translate(),
        AccountantOffer.HalfPriceFirstYear => "Half price for your first year".Translate(),
        _ => null
    };

    public string PremiumCtaText => AccountantOffer == AccountantOffer.FreeMonth ? "Start your free month".Translate() : "Buy now".Translate();

    /// <summary>The regular price stays struck out on both cycles while the first year is half price.</summary>
    public bool ShowPriceStrike => IsYearlyBilling || AccountantOffer == AccountantOffer.HalfPriceFirstYear;

    public bool HidePriceStrike => !ShowPriceStrike;

    partial void OnAppliedAccountantCodeChanged(string? value)
    {
        OnPropertyChanged(nameof(IsAccountantCodeApplied));
        OnPropertyChanged(nameof(ShowApplyAccountantCode));
    }

    partial void OnAccountantCodeChanged(string value) => AccountantCodeError = null;

    partial void OnAccountantOfferChanged(AccountantOffer value)
    {
        OnPropertyChanged(nameof(HasAccountantOffer));
        OnPropertyChanged(nameof(OfferLabel));
        OnPropertyChanged(nameof(PremiumCtaText));
        OnPropertyChanged(nameof(PayrollCtaText));
        OnOfferCycleChanged();
        RefreshCycleDisplay();
    }

    private void OnOfferCycleChanged()
    {
        OnPropertyChanged(nameof(ShowPriceStrike));
        OnPropertyChanged(nameof(HidePriceStrike));
    }

    /// <summary>Fills in the linked accountant's code and checks it, for a client sent here to give that accountant the books.</summary>
    public async Task PrefillAccountantCodeAsync(string code)
    {
        AccountantCode = AccountantCodes.Normalize(code);
        await ApplyAccountantCode();
    }

    [RelayCommand]
    private async Task ApplyAccountantCode()
    {
        if (IsCheckingAccountantCode)
            return;

        var code = AccountantCodes.Normalize(AccountantCode);
        if (!AccountantCodes.IsValid(code))
        {
            AccountantCodeError = "A code is 4 to 20 letters and digits.".Translate();
            return;
        }

        IsCheckingAccountantCode = true;
        try
        {
            var server = App.AccountantMode?.Server ?? new AccountantServerClient(errorLogger: App.ErrorLogger);
            var result = await server.LookUpCodeAsync(code);
            if (result == null)
            {
                AccountantCodeError = "That code was not found. Check it with your accountant.".Translate();
                return;
            }

            ShowAccountantCode(result);
        }
        finally
        {
            IsCheckingAccountantCode = false;
        }
    }

    /// <summary>Shows a code the website accepted, with the accountant's name and firm and what their clients get.</summary>
    internal void ShowAccountantCode(AccountantCodeResult result)
    {
        AccountantCode = AccountantCodes.Normalize(result.Code);
        _accountantCheckoutUrl = result.CheckoutUrl;
        AppliedAccountantCode = AccountantCode;
        AccountantCodeError = null;
        AccountantOffer = result.Offer;

        var who = string.IsNullOrWhiteSpace(result.Firm) ? result.Name : "{0} at {1}".TranslateFormat(result.Name, result.Firm);
        AccountantCodeConfirmation = result.Offer switch
        {
            AccountantOffer.FreeMonth => "{0}. Your first month of Premium is free.".TranslateFormat(who),
            AccountantOffer.HalfPriceFirstYear => "{0}. Premium is half price for your first year.".TranslateFormat(who),
            _ => who
        };
    }

    private void ClearAccountantCode()
    {
        AccountantCode = string.Empty;
        _accountantCheckoutUrl = null;
        AppliedAccountantCode = null;
        AccountantCodeConfirmation = null;
        AccountantCodeError = null;
        AccountantOffer = AccountantOffer.None;
    }

    /// <summary>Where a purchase goes: the accountant's checkout link once their code is applied, which credits them and gives their offer, otherwise the pricing page.</summary>
    internal string PurchaseUrl(string plan) => AppliedAccountantCode is { } code
        ? AccountantUrls.Checkout(_accountantCheckoutUrl, code, plan, IsYearlyBilling)
        : plan == "premium_payroll"
            ? $"{WebsiteUrls.Pricing}?source=app-{SafeSource()}&plan=premium_payroll#premium-payroll"
            : $"{WebsiteUrls.Pricing}?source=app-{SafeSource()}";

    /// <summary>The figure and the line under it while an accountant's offer applies, or null to show the usual price.</summary>
    private (string Amount, string Billed)? OfferCycleText(UpgradePlanPrice price) => AccountantOffer switch
    {
        AccountantOffer.HalfPriceFirstYear => IsYearlyBilling
            ? (price.Number(price.Yearly / 2 / 12), "{0} for your first year, then {1} a year".TranslateFormat(
                price.MoneyWithCode(price.Yearly / 2), price.MoneyWithCode(price.Yearly)))
            : (price.Number(price.Monthly / 2), "For your first year, then {0} a month".TranslateFormat(price.MoneyWithCode(price.Monthly))),
        AccountantOffer.FreeMonth => IsYearlyBilling
            ? (price.PerMonthNumber, "Then {0} a year".TranslateFormat(price.MoneyWithCode(price.Yearly)))
            : (price.Number(price.Monthly), "Then {0} a month".TranslateFormat(price.MoneyWithCode(price.Monthly))),
        _ => null
    };

    private string? OfferPriceNote() =>
        AccountantOffer == AccountantOffer.FreeMonth ? "Cancel before your first charge and pay nothing.".Translate() : null;
}
