using System.Globalization;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>
/// The fund and grant a nonprofit's expense or revenue belongs to, and for a gift, what its receipt or acknowledgment will show.
/// Hidden for every other company.
/// </summary>
public partial class NonprofitFormViewModel(bool isRevenue, Func<decimal> amountBeforeTax, Func<string?> categoryId) : ObservableObject
{
    private const string NoGrant = "";
    private bool _loading;

    public bool IsRevenue => isRevenue;

    public bool IsExpense => !isRevenue;

    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private bool _isUnitedStates;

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
    private bool _isNonCash;

    [ObservableProperty]
    private string _propertyDescription = string.Empty;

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
    private string _eligibleHint = string.Empty;

    private decimal Advantage => decimal.TryParse(AdvantageText, NumberStyles.Number, CultureInfo.CurrentCulture, out var a) ? a : 0;

    /// <summary>Fills the card from the record being edited, or empty for a new one.</summary>
    public void Load(Transaction? transaction)
    {
        var data = App.CompanyManager?.CompanyData;
        IsShown = NonprofitPack.IsOn(data?.Settings);
        if (!IsShown || data == null)
            return;

        _loading = true;
        var ledger = new NonprofitLedger(data);
        IsUnitedStates = NonprofitPack.CountryOf(data.Settings.Company.Country) == NonprofitCountry.UnitedStates;
        Funds = ledger.Books.Funds.Where(f => !f.IsClosed).Select(f => new NamedOption { Id = f.Id, Name = f.Name }).ToList();
        var fund = transaction == null ? ledger.GeneralFund : ledger.FundOf(transaction);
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

        GiftLabel = "This is a donation".Translate();
        ReceiptLabel = IsUnitedStates ? "Include it in the donor's acknowledgment".Translate() : "Issue an official receipt for it".Translate();
        AdvantageLabel = IsUnitedStates ? "Goods or services provided".Translate() : "Advantage received".Translate();
        AdvantageWhatLabel = IsUnitedStates ? "What the donor received".Translate() : "What the advantage was".Translate();
        EligibleLabel = IsUnitedStates ? "Deductible amount".Translate() : "Eligible amount".Translate();
        _loading = false;
        Refresh();
    }

    private void FillGrants(string? selectedId)
    {
        var data = App.CompanyManager?.CompanyData;
        var books = data?.Nonprofit;
        var grants = new List<NamedOption> { new() { Id = NoGrant, Name = "No grant".Translate() } };
        if (books != null)
            grants.AddRange(books.Grants.Where(g => g.FundId == Fund?.Id && g.Stage == GrantStage.Awarded)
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
                var spent = ledger.SpendingOf(grant).Where(e => ledger.CategoryOf(e)?.Id == line.CategoryId).Sum(NonprofitLedger.AmountOf);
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

        var amount = amountBeforeTax();
        var advantage = Advantage;
        if (IsUnitedStates)
        {
            var insubstantial = advantage > 0 && DonationReceipts.IrsInsubstantial(amount, advantage);
            EligibleText = CurrencyService.Format(insubstantial ? amount : amount - advantage);
            EligibleHint = advantage == 0
                ? amount >= 250 ? "The acknowledgment will say no goods or services were provided.".Translate() : string.Empty
                : insubstantial
                    ? "Within the IRS's token-benefit limits, so the acknowledgment can leave it out.".Translate()
                    : DonationReceipts.IrsNeedsDisclosure(amount, advantage)
                        ? "Over $75 with goods or services back, so the acknowledgment must say what they were and what they were worth.".Translate()
                        : string.Empty;
            return;
        }

        var eligible = DonationReceipts.CraEligible(amount, advantage);
        EligibleText = eligible is { } e ? CurrencyService.Format(e) : "No receipt".Translate();
        EligibleHint = advantage == 0
            ? string.Empty
            : eligible == null
                ? "The advantage is more than 80% of the gift, so it isn't a gift for tax purposes and no receipt can be issued.".Translate()
                : advantage <= DonationReceipts.CraDeMinimis(amount)
                    ? "The advantage is no more than $75 or 10% of the gift, so the receipt can leave it out.".Translate()
                    : "The receipt shows the gift, the advantage and the {0} left as the eligible amount.".TranslateFormat(CurrencyService.Format(eligible.Value));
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
