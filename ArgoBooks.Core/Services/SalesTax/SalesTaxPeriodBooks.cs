using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>What a sales tax period's books owe now, as the Sales Tax page shows a period that isn't filed; an amount whose rate isn't in yet, or a record still waiting for its rate, counts as 0 and sets <see cref="RateMissing"/>.</summary>
public sealed record SalesTaxPeriodBooks(decimal Collected, decimal Refunded, decimal ClaimedBack, decimal ReverseCharge, decimal Owed, bool RateMissing)
{
    /// <summary>The registration's tax parts, or null for the company-wide return.</summary>
    public RegistrationAmounts? Returns { get; init; }

    /// <summary>The tax on records without parts that the registration takes, or null for the company-wide return.</summary>
    public WithoutPartsAmounts? WithoutParts { get; init; }

    /// <summary>A registration's period in <paramref name="currency"/>: its tax parts, plus the tax on records without parts that <paramref name="taker"/> gives it.</summary>
    public static SalesTaxPeriodBooks For(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, string currency,
        Func<string?, SupplyPlace?, TaxRegistration?> taker, SalesTaxRulesService? rules = null)
    {
        var rateMissing = false;
        decimal FromUsd(decimal usd, DateTime date)
        {
            if (UsdConversion.IsUsd(currency) || ExchangeRateService.Instance is not { } rates) return usd;
            if (rates.TryConvertFromUSD(usd, currency, date, out var amount)) return amount;
            rateMissing |= usd != 0;
            return 0m;
        }

        var returns = SalesTaxReturns.For(data, reg, period, rules: rules, currency: currency);
        var loose = SalesTaxReturns.TaxWithoutParts(data, reg, period, taker, FromUsd, rules);
        return new SalesTaxPeriodBooks(
            returns.Parts.Sum(p => p.Collected) + loose.Collected,
            returns.Parts.Sum(p => p.Refunded) + loose.Refunded,
            returns.Parts.Sum(p => p.ClaimedBack) + loose.ClaimedBack,
            returns.Parts.Sum(p => p.ReverseCharge),
            returns.Owed + loose.Net,
            rateMissing || loose.Pending)
        {
            Returns = returns,
            WithoutParts = loose
        };
    }

    /// <summary>The one return of a company with no registrations, every record's tax counted in <paramref name="currency"/>.</summary>
    public static SalesTaxPeriodBooks CompanyWide(CompanyData data, SalesTaxPeriods.Period period, string currency)
    {
        var rateMissing = false;
        decimal ToDisplay(decimal usd, DateTime date)
        {
            if (DashboardFigures.TryFromUSD(usd, currency, date, out var amount)) return amount;
            rateMissing |= usd != 0;
            return 0m;
        }

        var books = SalesTaxPeriods.For(data, period, ToDisplay);
        return new SalesTaxPeriodBooks(books.Collected, books.Refunded, books.ClaimedBack, 0m, books.Net, rateMissing);
    }
}
