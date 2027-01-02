using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>How much purchase tax a company gets back: by tax part where it is registered, or by <see cref="ClaimableRate"/> (null all, else at most that share of the amount before tax) for an expense without parts that <see cref="ClaimsWithoutParts"/> claims.</summary>
public sealed class PurchaseTaxRule : IEquatable<PurchaseTaxRule>
{
    public PurchaseTaxRule(decimal? claimableRate)
        : this(claimableRate, null, null)
    {
    }

    internal PurchaseTaxRule(decimal? claimableRate, IReadOnlyList<(TaxRegistration Registration, FilingMethodRule? Method, string Currency)>? registrations,
        IReadOnlySet<string>? capitalExpenseIds, string? homeCountry = null, string? region = null)
    {
        ClaimableRate = claimableRate;
        Registrations = registrations;
        CapitalExpenseIds = capitalExpenseIds ?? new HashSet<string>();
        HomeCountry = homeCountry;
        Region = region;
    }

    public decimal? ClaimableRate { get; }

    /// <summary>The company's registrations with the filing method each uses and the currency it files in, or null for a rule from the country and province alone.</summary>
    public IReadOnlyList<(TaxRegistration Registration, FilingMethodRule? Method, string Currency)>? Registrations { get; }

    /// <summary>The ids of the expenses that bought fixed assets.</summary>
    public IReadOnlySet<string> CapitalExpenseIds { get; }

    /// <summary>The business's own country code, or null when it is not known.</summary>
    public string? HomeCountry { get; }

    /// <summary>The business's own region code, which picks a scheme's rate rows.</summary>
    public string? Region { get; }

    /// <summary>All of it, as with GST, HST and VAT.</summary>
    public static PurchaseTaxRule All => new(null);

    /// <summary>None of it, as with US sales tax.</summary>
    public static PurchaseTaxRule None => new(0m);

    /// <summary>Whether the expense is read from its tax parts rather than from <see cref="ClaimableRate"/>.</summary>
    public bool UsesParts(Expense expense) => Registrations != null && expense.TaxParts.Count > 0;

    /// <summary>Whether a part owed to the agency is claimed back on the expense; reverseCharge says the part is one the business charged itself.</summary>
    public bool Claims(string agencyId, Expense expense, bool reverseCharge = false)
    {
        foreach (var (registration, method, currency) in Registrations ?? [])
        {
            if (registration.IsOss || registration.AgencyId != agencyId)
                continue;
            // On a date the scheme sets no rate for, its sales owe all their tax, so its purchases are claimed as under the regular method.
            if (method == null || method.Kind == FilingMethodKind.Regular
                || !SalesTaxSchemes.HasRateOn(method, registration, Region, CountedOn(expense, registration, method))
                || (reverseCharge && method.ClaimsReverseCharge)
                || (method.ClaimsCapitalPurchases && CapitalExpenseIds.Contains(expense.Id) && ReachesMinimum(expense, method, currency)))
                return true;
        }
        return false;
    }

    // A cash basis return counts a purchase on the day it was paid, so the scheme's rate is looked up on that day.
    private static DateTime CountedOn(Expense expense, TaxRegistration registration, FilingMethodRule method) =>
        SalesTaxReturns.UsesCashBasis(registration, method) ? expense.CashDate ?? expense.Date : expense.Date;

    /// <summary>Whether the tax on an expense without parts is claimed back: never on a purchase made abroad in a country the business has no direct registration in or in a sales tax country, whose tax no return of its own gives credit for, and otherwise as <see cref="Claims"/> allows for the registration that takes it (<see cref="SalesTaxReturns.WithoutPartsTaker"/>).</summary>
    internal bool ClaimsWithoutParts(Expense expense)
    {
        if (Registrations == null)
            return true;

        _direct ??= Registrations.Where(r => !r.Registration.IsOss).Select(r => r.Registration).ToList();
        bool homeCode = HomeCountry != null && expense.TaxCodeId?.StartsWith(HomeCountry + ":", StringComparison.OrdinalIgnoreCase) == true;
        if (!homeCode && HomeCountry != null && expense.SupplyPlace is { Country.Length: > 0 } place
            && !string.Equals(place.Country, HomeCountry, StringComparison.OrdinalIgnoreCase)
            && !_direct.Any(r => string.Equals(r.Country, place.Country, StringComparison.OrdinalIgnoreCase)))
            return false;
        // Sales tax paid in a sales tax country earns no credit, even where the business is registered to collect it.
        if (!homeCode && HomeCountry != null && expense.SupplyPlace is { Country.Length: > 0 } abroad
            && !string.Equals(abroad.Country, HomeCountry, StringComparison.OrdinalIgnoreCase)
            && PurchaseTax.RuleFor(abroad.Country, abroad.Region).ClaimableRate == 0m)
            return false;

        return SalesTaxReturns.TakerOf(HomeCountry, _direct, expense.TaxCodeId, expense.SupplyPlace) is not { } taker || Claims(taker.AgencyId, expense);
    }

    private List<TaxRegistration>? _direct;

    // A purchase whose total can't be converted yet claims nothing, and its return already shows Pending.
    private static bool ReachesMinimum(Expense expense, FilingMethodRule method, string currency) =>
        method.CapitalPurchaseMinimum is not { } minimum
        || SalesTaxReturns.InCurrency(Math.Abs(expense.Total), expense.OriginalCurrency, expense.IsPendingConversion,
            expense.Total == 0 ? 0 : expense.EffectiveTotalUSD / expense.Total, expense.Date, currency) >= minimum;

    public bool Equals(PurchaseTaxRule? other) =>
        other != null
        && ClaimableRate == other.ClaimableRate
        && (Registrations == null ? other.Registrations == null : other.Registrations != null && Registrations.SequenceEqual(other.Registrations))
        && CapitalExpenseIds.SetEquals(other.CapitalExpenseIds)
        && HomeCountry == other.HomeCountry
        && Region == other.Region;

    public override bool Equals(object? obj) => Equals(obj as PurchaseTaxRule);

    public override int GetHashCode() => HashCode.Combine(ClaimableRate, Registrations?.Count, CapitalExpenseIds.Count, HomeCountry, Region);
}

/// <summary>The tax a company claims back on its purchases and so what each costs it, by tax part, or by country and province without parts (docs/Calculations.md Rule 1).</summary>
public static class PurchaseTax
{
    // In these provinces only the 5% GST on a purchase is claimed back; the provincial sales tax is a cost.
    private const decimal FederalGstRate = 0.05m;

    private static readonly HashSet<string> ProvincesWithOwnSalesTax = new(StringComparer.OrdinalIgnoreCase)
    {
        "BC", "British Columbia", "SK", "Saskatchewan", "MB", "Manitoba"
    };

    /// <param name="capitalExpenseId">An expense about to buy a fixed asset, counted as capital before its asset exists.</param>
    public static PurchaseTaxRule RuleFor(CompanyData? data, SalesTaxRulesService? rules = null, string? capitalExpenseId = null)
    {
        var fromPlace = RuleFor(data?.Settings.Company.Country, data?.Settings.Company.ProvinceState);
        if (data == null)
            return fromPlace;

        var registrations = SalesTaxRegistrations.Of(data)
            .Select(r => (r, SalesTaxRegistrations.RulesOf(r, rules)?.FilingMethods.FirstOrDefault(m => m.Id == r.FilingMethodId),
                SalesTaxRegistrations.CurrencyOf(data, r, rules)))
            .ToList();
        var capital = data.Assets.Where(a => !string.IsNullOrEmpty(a.ExpenseId)).Select(a => a.ExpenseId!).ToHashSet();
        if (capitalExpenseId != null)
            capital.Add(capitalExpenseId);
        return new PurchaseTaxRule(fromPlace.ClaimableRate, registrations, capital, SalesTaxReturns.HomeCountryOf(data, rules),
            RegionCodes.Normalize(data.Settings.Company.Country, data.Settings.Company.ProvinceState));
    }

    public static PurchaseTaxRule RuleFor(string? country, string? provinceState)
    {
        var name = Countries.NormalizeCountryOrKeep(country);
        if (TaxSystems.For(name) == TaxSystem.SalesTax)
            return PurchaseTaxRule.None;
        if (NeedsProvince(name) && provinceState != null && ProvincesWithOwnSalesTax.Contains(provinceState.Trim()))
            return new PurchaseTaxRule(FederalGstRate);
        return PurchaseTaxRule.All;
    }

    /// <summary>Whether the company's province is needed to know how much tax it claims back.</summary>
    public static bool NeedsProvince(string? country) =>
        Countries.NormalizeCountryOrKeep(country).Equals("Canada", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The tax on an expense that is claimed back, in the expense's own currency. A supplier credit is an
    /// expense below zero, and gives back the claim its purchase made.
    /// </summary>
    public static decimal Claimable(Expense expense, PurchaseTaxRule rule)
    {
        if (rule.UsesParts(expense))
            return expense.TaxParts.Where(p => !p.ReverseCharge && rule.Claims(p.AgencyId, expense)).Sum(p => TaxPartMath.Claimed(p.Amount, p.ClaimableShare));
        if (!rule.ClaimsWithoutParts(expense))
            return 0m;
        if (rule.ClaimableRate is not { } rate)
            return expense.TaxAmount;
        var sign = expense.Total < 0 ? -1m : 1m;
        return sign * Math.Min(sign * expense.TaxAmount, Math.Max(0m, sign * (expense.Total - expense.TaxAmount) * rate));
    }

    /// <summary>The tax on an expense that is claimed back, in USD.</summary>
    public static decimal ClaimableUSD(Expense expense, PurchaseTaxRule rule)
    {
        if (rule.ClaimableRate == null && !rule.UsesParts(expense) && rule.ClaimsWithoutParts(expense))
            return expense.EffectiveTaxAmountUSD;
        return expense.TaxAmount == 0 ? 0m : expense.EffectiveTaxAmountUSD * Claimable(expense, rule) / expense.TaxAmount;
    }

    /// <summary>What an expense costs the business in its own currency: its total less the tax claimed back, plus any reverse charge it can't claim.</summary>
    public static decimal Cost(Expense expense, PurchaseTaxRule rule) =>
        expense.Total - Claimable(expense, rule) + UnclaimedReverseCharge(expense, rule);

    /// <summary>What an expense costs the business in USD: its total less the tax claimed back, plus any reverse charge it can't claim.</summary>
    public static decimal CostUSD(Expense expense, PurchaseTaxRule rule)
    {
        var reverseCharge = UnclaimedReverseCharge(expense, rule);
        var reverseChargeUSD = reverseCharge == 0 || expense.Total == 0 ? 0m : reverseCharge * expense.EffectiveTotalUSD / expense.Total;
        return expense.EffectiveTotalUSD - ClaimableUSD(expense, rule) + reverseChargeUSD;
    }

    // A reverse charge is not in the expense's total, so the share of it the business owes but can't claim adds to what the purchase cost.
    private static decimal UnclaimedReverseCharge(Expense expense, PurchaseTaxRule rule) =>
        !rule.UsesParts(expense) ? 0m : expense.TaxParts
            .Where(p => p.ReverseCharge)
            .Sum(p => p.Amount - (rule.Claims(p.AgencyId, expense, reverseCharge: true) ? TaxPartMath.Claimed(p.Amount, p.ClaimableShare) : 0m));
}
