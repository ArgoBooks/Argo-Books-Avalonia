using System.Globalization;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The fund and grant a nonprofit's expense or revenue belongs to, and for a gift, what its receipt will show; hidden for every other company.</summary>
public partial class NonprofitFormViewModel(bool isRevenue, Func<decimal> amountBeforeTax, Func<string?> categoryId) : ObservableObject
{
    private const string NoGrant = "";
    private bool _loading;
    private string _noneAllowed = string.Empty;
    private string _loaded = string.Empty;
    private string? _currentFundId;
    private string? _currentGrantId;

    public bool IsRevenue => isRevenue;

    public bool IsExpense => !isRevenue;

    [ObservableProperty]
    private bool _isShown;

    private NonprofitRules _rules = NonprofitCountries.General;

    /// <summary>False where the donor's document states only what was given, which hides the eligible amount.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLooseHint))]
    private bool _showsEligible = true;

    [ObservableProperty]
    private bool _showAdvantage = true;

    [ObservableProperty]
    private bool _showProperty = true;

    [ObservableProperty]
    private bool _showAppraiser;

    [ObservableProperty]
    private List<NamedOption> _funds = [];

    [ObservableProperty]
    private NamedOption? _fund;

    partial void OnFundChanged(NamedOption? value)
    {
        if (_loading)
            return;
        FillGrants(null);
        Refresh();
    }

    [ObservableProperty]
    private List<NamedOption> _grants = [];

    [ObservableProperty]
    private NamedOption? _grant;

    partial void OnGrantChanged(NamedOption? value)
    {
        if (!_loading)
            Refresh();
    }

    [ObservableProperty]
    private string _fundHint = string.Empty;

    [ObservableProperty]
    private bool _hasFundHint;

    [ObservableProperty]
    private bool _isWarning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGiftFields))]
    private bool _isGift;

    partial void OnIsGiftChanged(bool value) => Refresh();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGiftFields))]
    private bool _isReceipted = true;

    partial void OnIsReceiptedChanged(bool value) => Refresh();

    public bool ShowGiftFields => IsGift && IsReceipted;

    [ObservableProperty]
    private string _advantageText = string.Empty;

    partial void OnAdvantageTextChanged(string value) => Refresh();

    [ObservableProperty]
    private string _advantageDescription = string.Empty;

    [ObservableProperty]
    private string _advantageError = string.Empty;

    [ObservableProperty]
    private string _advantageDescriptionError = string.Empty;

    [ObservableProperty]
    private bool _isNonCash;

    [ObservableProperty]
    private string _propertyDescription = string.Empty;

    [ObservableProperty]
    private string _propertyError = string.Empty;

    [ObservableProperty]
    private string _appraiserName = string.Empty;

    [ObservableProperty]
    private string _appraiserAddress = string.Empty;

    [ObservableProperty]
    private string _giftLabel = string.Empty;

    [ObservableProperty]
    private string _receiptLabel = string.Empty;

    [ObservableProperty]
    private string _advantageLabel = string.Empty;

    [ObservableProperty]
    private string _advantageWhatLabel = string.Empty;

    [ObservableProperty]
    private string _eligibleLabel = string.Empty;

    [ObservableProperty]
    private string _eligibleText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLooseHint))]
    private string _eligibleHint = string.Empty;

    /// <summary>Where the eligible amount isn't shown, its hint sits under the advantage instead.</summary>
    public bool ShowsLooseHint => !ShowsEligible && EligibleHint.Length > 0;

    private decimal Advantage => decimal.TryParse(AdvantageText, NumberStyles.Number, CultureInfo.CurrentCulture, out var a) ? a : 0;

    /// <summary>Fills the card from the record being edited, or empty for a new one.</summary>
    public void Load(Transaction? transaction)
    {
        var data = App.CompanyManager?.CompanyData;
        // Without Premium the card is hidden and a saved record keeps the fund and grant it had.
        IsShown = NonprofitPack.IsOn(data?.Settings) && App.HasPremiumFeatures;
        _loaded = string.Empty;
        if (!IsShown || data == null)
            return;

        _loading = true;
        var ledger = new NonprofitLedger(data);
        _rules = NonprofitCountries.For(data);
        ShowsEligible = _rules.HasEligibleAmount;
        var fields = _rules.GiftCard;
        ShowAdvantage = fields.Advantage;
        ShowProperty = fields.Property;
        ShowAppraiser = fields.Appraiser;
        AdvantageError = AdvantageDescriptionError = PropertyError = string.Empty;
        var fund = transaction == null ? ledger.GeneralFund : ledger.FundOf(transaction);
        _currentFundId = fund?.Id;
        _currentGrantId = transaction?.GrantId;
        // A closed fund or grant the record is already in stays on the list, so saving the record never moves it out.
        Funds = ledger.Books.Funds.Where(f => !f.IsClosed || f.Id == _currentFundId).Select(f => new NamedOption { Id = f.Id, Name = f.Name }).ToList();
        Fund = Funds.FirstOrDefault(f => f.Id == fund?.Id) ?? Funds.FirstOrDefault();
        FillGrants(transaction?.GrantId);

        var gift = (transaction as Revenue)?.Gift;
        IsGift = gift != null;
        IsReceipted = gift?.Receipted ?? true;
        AdvantageText = gift is { AdvantageAmount: > 0 } ? gift.AdvantageAmount.ToString("N2", CultureInfo.CurrentCulture) : string.Empty;
        AdvantageDescription = gift?.AdvantageDescription ?? string.Empty;
        IsNonCash = gift?.IsNonCash ?? false;
        PropertyDescription = gift?.PropertyDescription ?? string.Empty;
        AppraiserName = gift?.AppraiserName ?? string.Empty;
        AppraiserAddress = gift?.AppraiserAddress ?? string.Empty;

        var text = _rules.Text(LanguageServiceTranslationProvider.Instance);
        GiftLabel = "This is a donation".Translate();
        ReceiptLabel = text.GiftIncludeLabel;
        AdvantageLabel = text.GiftAdvantageLabel;
        AdvantageWhatLabel = text.GiftAdvantageWhatLabel;
        EligibleLabel = text.GiftEligibleLabel;
        _noneAllowed = text.NoneAllowed;
        _loading = false;
        Refresh();
        _loaded = Snapshot();
    }

    private string Snapshot() => string.Join("|", Fund?.Id, Grant?.Id, IsGift, IsReceipted, AdvantageText.Trim(), AdvantageDescription.Trim(), IsNonCash,
        PropertyDescription.Trim(), AppraiserName.Trim(), AppraiserAddress.Trim());

    /// <summary>Whether the card differs from how the form opened, for the unsaved-changes check.</summary>
    public bool IsChanged => IsShown && Snapshot() != _loaded;

    private void FillGrants(string? selectedId)
    {
        var data = App.CompanyManager?.CompanyData;
        var books = data?.Nonprofit;
        var grants = new List<NamedOption> { new() { Id = NoGrant, Name = "No grant".Translate() } };
        if (books != null)
            grants.AddRange(books.Grants.Where(g => g.FundId == Fund?.Id && g.Stage == GrantStage.Awarded || g.Id == _currentGrantId && Fund?.Id == _currentFundId)
                .Select(g => new NamedOption { Id = g.Id, Name = g.Name }));
        Grants = grants;
        Grant = Grants.FirstOrDefault(g => g.Id == selectedId) ?? Grants[0];
    }

    /// <summary>Works out the hint under the fund and the eligible amount again after a change on the form.</summary>
    public void Refresh()
    {
        if (_loading || !IsShown || App.CompanyManager?.CompanyData is not { } data)
            return;
        var ledger = new NonprofitLedger(data);
        var fund = ledger.Fund(Fund?.Id);
        var grant = ledger.Grant(Grant?.Id);
        IsWarning = false;
        FundHint = string.Empty;

        if (IsExpense && grant != null)
        {
            var line = grant.Budget.FirstOrDefault(b => b.CategoryId == categoryId());
            if (line == null)
            {
                FundHint = "This category isn't in the grant's budget, so it shows as spending outside the budget.".Translate();
                IsWarning = true;
            }
            else
            {
                var spent = ledger.SpendingOf(grant).Where(e => ledger.CategoryOf(e)?.Id == line.CategoryId).Sum(ledger.AmountOf);
                var left = line.Amount - spent;
                var name = data.GetCategory(line.CategoryId)?.Name ?? string.Empty;
                FundHint = left >= 0
                    ? "{0} has {1} left of its {2} budget in this grant.".TranslateFormat(name, CurrencyService.Format(left), CurrencyService.Format(line.Amount))
                    : "{0} is {1} over its {2} budget in this grant.".TranslateFormat(name, CurrencyService.Format(-left), CurrencyService.Format(line.Amount));
                IsWarning = left < 0;
            }
        }
        else if (fund != null && fund.Kind != FundKind.Unrestricted && !string.IsNullOrWhiteSpace(fund.Purpose))
        {
            FundHint = IsRevenue
                ? "Held for: {0}".TranslateFormat(fund.Purpose)
                : "Only for: {0}".TranslateFormat(fund.Purpose);
        }
        HasFundHint = FundHint.Length > 0;

        var check = _rules.CheckGift(amountBeforeTax(), Advantage, amount => CurrencyService.Format(amount), LanguageServiceTranslationProvider.Instance);
        EligibleText = check.Eligible is { } eligible ? CurrencyService.Format(eligible) : _noneAllowed;
        EligibleHint = check.Hint;
    }

    /// <summary>Checks the gift's details and marks the fields that need changing, returning the line for the window's message, or null when they are fine.</summary>
    public string? Problem()
    {
        AdvantageError = AdvantageDescriptionError = PropertyError = string.Empty;
        if (!IsShown || !IsRevenue || !ShowGiftFields)
            return null;
        if (ShowAdvantage && Advantage > 0)
        {
            if (Advantage > amountBeforeTax())
                AdvantageError = "This is more than the gift.".Translate();
            if (string.IsNullOrWhiteSpace(AdvantageDescription))
                AdvantageDescriptionError = "Say what the donor received.".Translate();
        }
        if (ShowProperty && IsNonCash && string.IsNullOrWhiteSpace(PropertyDescription))
            PropertyError = "Say what was given.".Translate();
        return AdvantageError.Length + AdvantageDescriptionError.Length + PropertyError.Length == 0 ? null : "Check the donation's details.".Translate();
    }

    /// <summary>Puts the card's choices on the record being saved.</summary>
    public void ApplyTo(Transaction transaction)
    {
        if (!IsShown)
            return;
        var data = App.CompanyManager?.CompanyData;
        var general = data == null ? null : new NonprofitLedger(data).GeneralFund;
        transaction.FundId = Fund?.Id == general?.Id ? null : Fund?.Id;
        transaction.GrantId = string.IsNullOrEmpty(Grant?.Id) ? null : Grant.Id;
        if (transaction is not Revenue revenue)
            return;
        revenue.Gift = !IsGift ? null : new DonationGift
        {
            Receipted = IsReceipted,
            AdvantageAmount = Advantage,
            AdvantageDescription = string.IsNullOrWhiteSpace(AdvantageDescription) ? null : AdvantageDescription.Trim(),
            IsNonCash = IsNonCash,
            PropertyDescription = IsNonCash && !string.IsNullOrWhiteSpace(PropertyDescription) ? PropertyDescription.Trim() : null,
            AppraiserName = IsNonCash && !string.IsNullOrWhiteSpace(AppraiserName) ? AppraiserName.Trim() : null,
            AppraiserAddress = IsNonCash && !string.IsNullOrWhiteSpace(AppraiserAddress) ? AppraiserAddress.Trim() : null
        };
    }
}
