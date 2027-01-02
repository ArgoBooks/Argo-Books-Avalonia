using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One tax part's amounts on a return. A negative net is owed back to the business.</summary>
public record PartAmounts(string AgencyId, string PartId, string Name, decimal Collected, decimal Refunded, decimal ClaimedBack, decimal ReverseCharge)
{
    /// <summary>Tax claimed back on bought goods later lost that the agency takes back in this period (<see cref="LossReversalRule"/>).</summary>
    public decimal Reversed { get; init; }

    public decimal Net => Collected + ReverseCharge - Refunded - ClaimedBack + Reversed;
}

/// <summary>What one registration owes for a period, in the currency it files in; Kept is tax a simplified scheme lets the business keep.</summary>
public record RegistrationAmounts(string Currency, IReadOnlyList<PartAmounts> Parts, decimal Owed, decimal Kept, bool Pending)
{
    /// <summary>The scheme's amount and credit on the period's sales, for a registration on a simplified scheme.</summary>
    public SchemeAmounts? Scheme { get; init; }

    /// <summary>Interest the agency adds for the frequency, included in what is owed.</summary>
    public decimal Interest { get; init; }

    /// <summary>A payment on account taken off what the tax year's last period owes.</summary>
    public decimal Advance { get; init; }

    /// <summary>The surcharges the agency charges on the tax owed, such as China's city construction tax, which Owed includes.</summary>
    public IReadOnlyList<SurchargeAmount> Surcharges { get; init; } = [];
}

/// <summary>One surcharge on a period's tax, in the currency the return is worked out in.</summary>
public record SurchargeAmount(string Id, string Name, decimal Amount);

/// <summary>Tax on records in a period that carry tax but no tax parts yet, which one registration takes so no amount drops out of a return.</summary>
public record WithoutPartsAmounts(decimal Collected, decimal Refunded, decimal ClaimedBack)
{
    public decimal Net => Collected - Refunded - ClaimedBack;

    public bool IsEmpty => Collected == 0 && Refunded == 0 && ClaimedBack == 0;

    /// <summary>True when a record it takes is still waiting for its exchange rate, so its tax counts as 0 until the rate arrives.</summary>
    public bool Pending { get; init; }
}

/// <summary>A simplified scheme's amount on a period's sales less refunds, and the credit taken off it; what is owed is the amount less the credit.</summary>
public record SchemeAmounts(decimal Remittance, decimal Credit);

/// <summary>What each registration owes for a period, worked out from the tax parts on its records (docs/Calculations.md Rule 1).</summary>
public static class SalesTaxReturns
{
    /// <summary>The registration's parts on sales in the period, less refunds and what purchases claim back, plus the claim lost goods take back, in its currency or <paramref name="currency"/>; under a simplified scheme the sales owe what the scheme sets.</summary>
    public static RegistrationAmounts For(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, bool toCents = true,
        SalesTaxRulesService? rules = null, string? currency = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        string filesIn = SalesTaxRegistrations.CurrencyOf(data, reg, rules);
        var tally = new Tally(currency ?? filesIn, OwedTo(data, reg, rules));
        CountSales(Sales(data, reg, rules), period, tally);

        // A One Stop Shop return covers sales only; purchase tax is claimed on the home return.
        if (!reg.IsOss)
        {
            Func<Expense, DateTime?> countedOn = UsesCashBasis(reg, rules) ? e => e.CashDate : e => e.Date;
            PurchaseTaxRule purchaseRule = PurchaseTax.RuleFor(data, rules);
            CountPurchases(data, tally, countedOn, period, purchaseRule);
            CountLosses(data, tally, countedOn, period, purchaseRule);
        }

        decimal Cents(decimal amount) => toCents ? TaxPartMath.Round(amount) : amount;
        List<PartAmounts> parts = tally.Parts
            .Select(p => new PartAmounts(p.AgencyId, p.PartId, p.Name, Cents(p.Collected), Cents(p.Refunded), Cents(p.ClaimedBack), Cents(p.ReverseCharge))
                { Reversed = Cents(p.Reversed) })
            .ToList();

        decimal owed = parts.Sum(p => p.Net);
        decimal kept = 0m;
        SchemeAmounts? scheme = null;
        if (SalesTaxSchemes.MethodOf(reg, rules) is { Base: FilingMethodRule.Turnover } levy)
        {
            scheme = new SchemeAmounts(Cents(TurnoverLevy(data, reg, levy, period, tally)), 0m);
            owed = scheme.Remittance + parts.Sum(p => p.ReverseCharge - p.ClaimedBack + p.Reversed);
        }
        else if (SalesTaxSchemes.MethodOf(reg, rules) is { } method)
        {
            List<SalesTaxSchemes.SchemeEntry> entries = SalesTaxSchemes.Entries(data, reg, method, rules).Where(e => InPeriod(e.Date, period)).ToList();
            // The scheme is worked out in the registration's currency, so each sale's amounts convert from it on that sale's date.
            decimal Converted(SalesTaxSchemes.SchemeEntry e, decimal amount) =>
                InCurrency(amount, filesIn, e.Pending, e.UsdPerUnit, e.Date, tally.Currency) is { } shown ? shown : tally.Wait();
            scheme = new SchemeAmounts(Cents(entries.Sum(e => Converted(e, e.Remittance))), Cents(entries.Sum(e => Converted(e, e.Credit))));
            decimal schemeOwed = scheme.Remittance - scheme.Credit;
            owed = schemeOwed + parts.Sum(p => p.ReverseCharge - p.ClaimedBack + p.Reversed);
            kept = parts.Sum(p => p.Collected - p.Refunded) - schemeOwed;
        }

        List<SurchargeAmount> surcharges = Surcharges(data, reg, period, owed, rules).Select(s => s with { Amount = Cents(s.Amount) }).ToList();
        owed += surcharges.Sum(s => s.Amount);

        decimal advance = 0m;
        decimal interest = 0m;
        if (!reg.IsOss && rules.For(reg.Country)?.Agency(reg.AgencyId) is { } agency)
        {
            if (AdvanceFor(reg, agency, period) is { } paid)
            {
                advance = Cents(DisplayCurrency.FromNative(paid, filesIn, tally.Currency, period.End) ?? tally.Wait());
                owed -= advance;
            }

            if (agency.Interest?.FirstOrDefault(i => i.Frequency == reg.Frequency) is { } rate && owed > 0)
            {
                interest = Cents(owed * rate.Percent / 100m);
                owed += interest;
            }
        }

        return new RegistrationAmounts(tally.Currency, parts, owed, kept, tally.Pending)
        {
            Scheme = scheme,
            Interest = interest,
            Advance = advance,
            Surcharges = surcharges
        };
    }

    /// <summary>The payment on account the registration entered for the tax year, when the period is that year's last and the agency's advance applies to it.</summary>
    internal static decimal? AdvanceFor(TaxRegistration reg, TaxAgencyRule agency, SalesTaxPeriods.Period period)
    {
        if (agency.Advance is not { } rule || !rule.Frequencies.Contains(reg.Frequency) || (rule.RequiresExtension && !reg.DueExtended)
            || period.End.Month % 12 + 1 != reg.YearStartMonth)
        {
            return null;
        }

        int year = reg.YearStartMonth == 1 ? period.End.Year : period.End.Year - 1;
        return reg.Advances?.FirstOrDefault(a => a.Year == year) is { Amount: not 0 } entered ? entered.Amount : null;
    }

    /// <summary>Each surcharge the registration's agency charges on what the period owes, at the rates in force on its last day, with any relief the business has; nothing when the period owes nothing.</summary>
    internal static List<SurchargeAmount> Surcharges(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, decimal owed, SalesTaxRulesService rules)
    {
        if (reg.IsOss || owed <= 0 || SalesTaxRegistrations.RulesOf(reg, rules)?.Agency(reg.AgencyId)?.Surcharges is not { Count: > 0 } surcharges)
        {
            return [];
        }

        DateTime day = period.End.Date;
        string? businessType = reg.IsHome ? data.Settings.Company.BusinessType : null;
        var amounts = new List<SurchargeAmount>();
        foreach (SurchargeRule surcharge in surcharges)
        {
            if (SurchargeRateOn(surcharge, reg.SurchargeOption, day) is not { } percent)
            {
                continue;
            }

            decimal share = surcharge.Reliefs
                .Where(r => r.From.Date <= day && r.To.Date >= day
                            && (r.FilingMethods.Contains(reg.FilingMethodId, StringComparer.OrdinalIgnoreCase)
                                || (businessType != null && r.BusinessTypes.Contains(businessType, StringComparer.OrdinalIgnoreCase))
                                || r.Options?.Any(o => reg.Options?.Contains(o, StringComparer.OrdinalIgnoreCase) == true) == true))
                .Select(r => r.Share)
                .DefaultIfEmpty(1m)
                .Min();
            amounts.Add(new SurchargeAmount(surcharge.Id, surcharge.Name, owed * percent / 100m * share));
        }

        return amounts;
    }

    /// <summary>The surcharge's percentage on the day for the option chosen, or its first option when none or an unknown one was chosen; null before its first rate.</summary>
    internal static decimal? SurchargeRateOn(SurchargeRule surcharge, string? option, DateTime day)
    {
        List<string> options = surcharge.Rates.Select(r => r.Option).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? chosen = options.FirstOrDefault(o => string.Equals(o, option, StringComparison.OrdinalIgnoreCase)) ?? options.FirstOrDefault();
        return surcharge.Rates
            .Where(r => (r.Option == null || string.Equals(r.Option, chosen, StringComparison.OrdinalIgnoreCase)) && r.From.Date <= day.Date)
            .MaxBy(r => r.From)?.Percent;
    }

    /// <summary>A levy on turnover, such as Sri Lanka's SSCL: the method's rate on every sale made in the registration's country, before tax and less refunds, counted on the day of each sale or refund whatever its tax code.</summary>
    private static decimal TurnoverLevy(CompanyData data, TaxRegistration reg, FilingMethodRule method, SalesTaxPeriods.Period period, Tally tally)
    {
        List<string> options = method.Rates.Select(r => r.Option).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? option = options.Count == 1 && string.IsNullOrEmpty(reg.SchemeOption) ? options[0] : reg.SchemeOption;
        decimal? PercentOn(DateTime date) => method.Rates
            .Where(r => string.Equals(r.Option, option, StringComparison.OrdinalIgnoreCase) && r.From.Date <= date.Date)
            .MaxBy(r => r.From)?.Percent;
        bool AtHome(SupplyPlace? place) => place is not { Country.Length: > 0 } || string.Equals(place.Country, reg.Country, StringComparison.OrdinalIgnoreCase);

        decimal levy = 0m;
        void Count(decimal beforeTax, DateTime date, string recordCurrency, bool waiting, decimal usdPerUnit)
        {
            if (PercentOn(date) is not { } percent || beforeTax == 0)
            {
                return;
            }

            levy += (InCurrency(beforeTax, recordCurrency, waiting, usdPerUnit, date, tally.Currency) ?? tally.Wait()) * percent / 100m;
        }

        foreach (Revenue sale in data.Revenues.Where(r => InPeriod(r.Date, period) && AtHome(r.SupplyPlace)))
        {
            Count(sale.Total - sale.TaxAmount, sale.Date, sale.OriginalCurrency, sale.IsPendingConversion, UsdPerUnit(sale));
        }

        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        Dictionary<Payment, decimal> fees = RefundAggregator.FeesReturned(data.Payments);
        foreach (Payment refund in data.Payments.Where(p => p.IsRefund && InPeriod(p.Date, period)))
        {
            if (AtHome(SaleOf(data, refund, invoices).Place))
            {
                Count(-RefundAggregator.SalesBeforeTax(refund, invoices, fees.GetValueOrDefault(refund)), refund.Date, refund.OriginalCurrency,
                    refund.IsPendingConversion, UsdPerUnit(refund));
            }
        }

        return levy;
    }

    /// <summary>Tax collected less refunded in the period on parts owed to an agency none of the company's registrations files, counted on each sale's and refund's own date in <paramref name="currency"/>, so it shows apart rather than drop out of the books.</summary>
    public static RegistrationAmounts Unregistered(CompanyData data, SalesTaxPeriods.Period period, string currency, bool toCents = true,
        SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        Func<RecordedTaxPart, bool> filed = OwedToAny(data, rules);
        var tally = new Tally(currency, part => part.Amount != 0 && !filed(part));
        CountSales(Sales(data, new TaxRegistration(), rules), period, tally);

        decimal Cents(decimal amount) => toCents ? TaxPartMath.Round(amount) : amount;
        List<PartAmounts> parts = tally.Parts
            .Select(p => new PartAmounts(p.AgencyId, p.PartId, p.Name, Cents(p.Collected), Cents(p.Refunded), 0m, 0m))
            .ToList();
        return new RegistrationAmounts(currency, parts, parts.Sum(p => p.Net), 0m, tally.Pending);
    }

    /// <summary>Whether any of the company's registrations files the part, directly or through a One Stop Shop.</summary>
    internal static Func<RecordedTaxPart, bool> OwedToAny(CompanyData data, SalesTaxRulesService rules)
    {
        List<Func<RecordedTaxPart, bool>> owedTo = SalesTaxRegistrations.Of(data).Select(r => OwedTo(data, r, rules)).ToList();
        return part => owedTo.Any(owed => owed(part));
    }

    /// <summary>Adds the parts of the sales and refunds dated in the period to the tally.</summary>
    private static void CountSales(IEnumerable<CountedSale> sales, SalesTaxPeriods.Period period, Tally tally)
    {
        foreach (CountedSale sale in sales.Where(s => InPeriod(s.Date, period)))
        {
            if (sale.Unconverted)
            {
                tally.WaitFor(sale.Parts);
                continue;
            }

            foreach (RecordedTaxPart part in sale.Parts)
            {
                decimal? printedRate = sale.Home is { } home && string.Equals(home.To, tally.Currency, StringComparison.OrdinalIgnoreCase) ? home.Rate : null;
                tally.Add(part, sale.Date, sale.Currency, sale.WaitingForRate, sale.TaxUsdPerUnit ?? sale.UsdPerUnit,
                    sale.IsRefund ? (t, amount) => t.Refunded += amount : (t, amount) => t.Collected += amount, printedRate);
            }
        }
    }

    /// <summary>A return for the registration's period with what it owes per part, and the tax on records without parts that it takes, in the currency it files in; the caller sets its id and payment.</summary>
    public static SalesTaxFiling NewFiling(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService? rules = null)
    {
        RegistrationAmounts amounts = For(data, reg, period, rules: rules);
        WithoutPartsAmounts loose = TaxWithoutParts(data, reg, period, WithoutPartsTaker(data, rules),
            (usd, date) => DisplayCurrency.FromUSD(usd, amounts.Currency, date), rules);
        var filing = new SalesTaxFiling
        {
            Frequency = reg.Frequency,
            PeriodStart = period.Start,
            PeriodEnd = period.End,
            DueDate = period.DueDate,
            Currency = amounts.Currency,
            RegistrationIds = [reg.Id],
            FilingMethodId = reg.FilingMethodId,
            Parts = amounts.Parts.Select(p => new FiledTaxPart
            {
                AgencyId = p.AgencyId, PartId = p.PartId, Name = p.Name,
                Collected = p.Collected, Refunded = p.Refunded, ClaimedBack = p.ClaimedBack, ReverseCharge = p.ReverseCharge, Reversed = p.Reversed
            }).ToList(),
            Collected = amounts.Parts.Sum(p => p.Collected) + loose.Collected,
            Refunded = amounts.Parts.Sum(p => p.Refunded) + loose.Refunded,
            ClaimedBack = amounts.Parts.Sum(p => p.ClaimedBack) + loose.ClaimedBack,
            Owed = amounts.Owed + loose.Net,
            Surcharges = amounts.Surcharges.Count > 0
                ? amounts.Surcharges.Select(s => new FiledSurcharge { Id = s.Id, Name = s.Name, Amount = s.Amount }).ToList()
                : null
        };
        if (SingaporeReturns.Applies(reg))
        {
            SingaporeReturnPlan plan = SingaporeReturns.Plan(data, reg, rules);
            SalesTaxForm form = SingaporeReturns.Form(data, reg, period, rules, plan);
            filing.Boxes = SalesTaxForms.Boxes(form);
            filing.Owed = form.Result;
            IReadOnlyList<FiledCorrection> carried = plan.CarriedInto(period);
            filing.Corrections = carried.Count > 0 ? [.. carried] : null;
        }

        return filing;
    }

    /// <summary>The registration that takes a record without parts, from its code and place: the home one for a code of the home file, else the first in the place's country, or the business's own when it has no place, else the first home registration.</summary>
    public static Func<string?, SupplyPlace?, TaxRegistration?> WithoutPartsTaker(CompanyData data, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        string? home = HomeCountryOf(data, rules);
        // A levy on turnover owes nothing on a record's tax, so its registration never takes tax without parts.
        List<TaxRegistration> direct = SalesTaxRegistrations.Of(data)
            .Where(r => !r.IsOss && SalesTaxSchemes.MethodOf(r, rules) is not { Base: FilingMethodRule.Turnover })
            .ToList();
        return (codeId, place) => TakerOf(home, direct, codeId, place);
    }

    /// <summary>The business's own country code, or null when its country is not known.</summary>
    internal static string? HomeCountryOf(CompanyData data, SalesTaxRulesService? rules = null)
    {
        string? country = data.Settings.Company.Country;
        return (rules ?? SalesTaxRulesService.Shared).For(country)?.Country ?? Countries.Find(country)?.Code;
    }

    /// <summary>The registration of <paramref name="direct"/> that takes a record without parts, as <see cref="WithoutPartsTaker"/> describes.</summary>
    internal static TaxRegistration? TakerOf(string? home, IReadOnlyList<TaxRegistration> direct, string? codeId, SupplyPlace? place)
    {
        TaxRegistration? fallback = direct.FirstOrDefault(r => r.IsHome) ?? direct.FirstOrDefault();
        TaxRegistration? InCountry(string? code) => direct.FirstOrDefault(r => string.Equals(r.Country, code, StringComparison.OrdinalIgnoreCase));

        // A home code with no parts, such as an export or a service outside the scope, is reported at home wherever the customer is.
        if (home != null && codeId != null && codeId.StartsWith(home + ":", StringComparison.OrdinalIgnoreCase))
            return InCountry(home) ?? fallback;
        return InCountry(place is { Country.Length: > 0 } ? place.Country : home) ?? fallback;
    }

    /// <summary>The tax collected, refunded and claimed back on records in the period that carry tax but no parts and that the registration takes, on the days its basis counts them, each converted from US dollars at its own date by <paramref name="fromUsd"/>; purchase tax is claimed as <see cref="PurchaseTax.Claimable"/> claims it.</summary>
    public static WithoutPartsAmounts TaxWithoutParts(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period,
        Func<string?, SupplyPlace?, TaxRegistration?> takerOf, Func<decimal, DateTime, decimal> fromUsd, SalesTaxRulesService? rules = null, bool toCents = true,
        IReadOnlyDictionary<string, Invoice>? invoices = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        invoices ??= ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        bool Takes(string? codeId, SupplyPlace? place) => ReferenceEquals(takerOf(codeId, place), reg);
        bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;

        // On cash basis an invoice with parts already counts through its payments, so its linked sale adds nothing here.
        bool cashBasis = UsesCashBasis(reg, rules);
        HashSet<string> paidThrough = cashBasis ? PaidThroughPayments(data, invoices) : [];
        bool CountedByInvoice(Revenue r) => cashBasis && !string.IsNullOrEmpty(r.InvoiceId) && paidThrough.Contains(r.InvoiceId)
            && invoices.TryGetValue(r.InvoiceId, out Invoice? invoice) && invoice.TaxParts.Count > 0;

        // On cash basis a sale counts once it is paid, a purchase on the day it is paid, and only a refund that paid money back, as for records with parts.
        List<Revenue> sales = data.Revenues
            .Where(r => r.TaxParts.Count == 0 && InPeriod(r.Date) && (!cashBasis || RevenueAggregator.IsCollected(r))
                        && Takes(r.TaxCodeId, r.SupplyPlace) && !CountedByInvoice(r))
            .ToList();
        decimal collected = sales.Sum(r => fromUsd(r.EffectiveTaxAmountUSD, r.Date));
        List<Payment> refunds = data.Payments
            .Where(p => p.IsRefund && !(cashBasis && p.IsCreditNote) && InPeriod(p.Date) && SaleOf(data, p, invoices) is var sale && sale.Parts.Count == 0
                        && Takes(data.Revenues.FirstOrDefault(r => r.Id == sale.RevenueId)?.TaxCodeId, sale.Place))
            .ToList();
        decimal refunded = RefundAggregator.GetRefundedTaxInDateRangeDisplay(refunds, invoices, DateTime.MinValue, DateTime.MaxValue, fromUsd,
            RefundAggregator.FeesReturned(data.Payments));
        PurchaseTaxRule rule = PurchaseTax.RuleFor(data, rules);
        List<Expense> purchases = data.Expenses
            .Where(e => e.TaxParts.Count == 0 && (cashBasis ? e.CashDate : e.Date) is { } day && InPeriod(day) && Takes(e.TaxCodeId, e.SupplyPlace))
            .ToList();
        decimal claimed = purchases.Sum(e => fromUsd(PurchaseTax.ClaimableUSD(e, rule), e.Date));

        // A record still waiting for its exchange rate counts as 0, so the return waits for it.
        bool pending = sales.Any(r => r.IsPendingConversion && r.TaxAmount != 0)
                       || refunds.Any(p => p.IsPendingConversion && RefundAggregator.TaxPortion(p, invoices) != 0)
                       || purchases.Any(e => e.IsPendingConversion && PurchaseTax.Claimable(e, rule) != 0);

        decimal Cents(decimal amount) => toCents ? TaxPartMath.Round(amount) : amount;
        return new WithoutPartsAmounts(Cents(collected), Cents(refunded), Cents(claimed)) { Pending = pending };
    }

    /// <summary>A sale's or refund's tax parts as a return counts them on one day; while Unconverted they only say which returns wait for it.</summary>
    internal sealed record CountedSale(string? RevenueId, DateTime Date, IReadOnlyList<RecordedTaxPart> Parts, string Currency,
        bool WaitingForRate, decimal UsdPerUnit, bool IsRefund, bool Unconverted = false, decimal? TaxUsdPerUnit = null)
    {
        /// <summary>The rate the sale's invoice printed its tax in the seller's currency with, so the return adds the same figure.</summary>
        public (string To, decimal Rate)? Home { get; init; }

        /// <summary>The refund or credit note this is, for a refund.</summary>
        public Payment? Refund { get; init; }
    }

    /// <summary>Every sale and refund the registration's returns count, each on the day its basis counts it: invoiced, or paid on cash basis.</summary>
    internal static IEnumerable<CountedSale> Sales(CompanyData data, TaxRegistration reg, SalesTaxRulesService rules)
    {
        bool cashBasis = UsesCashBasis(reg, rules);
        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);

        // On cash basis an invoice's sale counts through its payments, so its linked revenue is left out here unless the invoice was marked paid with none.
        HashSet<string> paidThrough = cashBasis ? PaidThroughPayments(data, invoices) : [];
        IEnumerable<Revenue> ownDates = cashBasis
            ? data.Revenues.Where(r => RevenueAggregator.IsCollected(r) && !paidThrough.Contains(r.InvoiceId ?? string.Empty))
            : data.Revenues;
        foreach (Revenue sale in ownDates)
        {
            // An invoiced sale counts on the invoice's tax point, the day its rate and printed exchange rate come from.
            Invoice? invoice = !cashBasis && sale.InvoiceId is { } invoiceId ? invoices.GetValueOrDefault(invoiceId) : null;
            DateTime date = invoice?.SupplyDate != null ? InvoiceParticulars.TaxPoint(invoice) : sale.Date;
            // A reverse-charge part on a sale is owed by the customer, not the seller.
            yield return new CountedSale(sale.Id, date, sale.TaxParts.Where(p => !p.ReverseCharge).ToList(), sale.OriginalCurrency,
                sale.IsPendingConversion, UsdPerUnit(sale), IsRefund: false, TaxUsdPerUnit: TaxUsdPerUnit(sale))
            {
                Home = invoice == null ? null : PrintedRate(invoice, sale, data, rules)
            };
        }

        List<(Invoice Invoice, Revenue Revenue, IReadOnlyList<RecordedTaxPart> Parts, PaidShare Paid)> paidShares =
            cashBasis ? InvoicePaidShares(data, invoices).ToList() : [];
        foreach (CountedSale paid in PaidSales(paidShares.Where(p => !p.Paid.MoneyBack)))
        {
            yield return paid;
        }

        // On cash basis only refunds that paid money back count, since a credit note or write-off comes off a sale whose unpaid tax was never counted.
        var refunds = data.Payments.Where(p => p.IsRefund && !(cashBasis && p.IsCreditNote))
            .Select(p => (Refund: p, Sale: SaleOf(data, p, invoices)))
            .ToList();
        // On cash basis a money refund of an invoice comes off what was paid toward it, which already allows for the deposit, a returned fee and paying again.
        var shares = new Dictionary<Payment, RefundShare?>(ReferenceEqualityComparer.Instance);
        foreach ((Invoice invoice, _, _, PaidShare paid) in paidShares.Where(p => p.Paid.MoneyBack))
        {
            shares[paid.Payment] = paid.Unconverted ? null : new RefundShare(-paid.Fraction, SaleToRefundUnits(paid.Payment, invoice.OriginalCurrency, UsdPerUnit(invoice)));
        }

        foreach ((Payment refund, RefundShare? share) in RefundShares(data, refunds.Where(r => !shares.ContainsKey(r.Refund)).Select(r => (r.Refund, r.Sale.RevenueId)), invoices))
        {
            shares[refund] = share;
        }

        Dictionary<Payment, decimal> fees = RefundAggregator.FeesReturned(data.Payments);
        foreach ((Payment refund, (IReadOnlyList<RecordedTaxPart> saleParts, _, string? revenueId)) in refunds)
        {
            List<RecordedTaxPart> parts = WithTaxable(RefundAggregator.TaxParts(refund, saleParts, invoices, fees.GetValueOrDefault(refund)), saleParts);
            if (shares[refund] is not { } share)
            {
                if (!saleParts.Any(IsUntaxed))
                {
                    yield return new CountedSale(revenueId, refund.Date, parts, refund.OriginalCurrency, refund.IsPendingConversion, UsdPerUnit(refund), IsRefund: true)
                        { Refund = refund };
                    continue;
                }

                // The share of the untaxed sale it gave back isn't known yet, so the refund waits with all of it rather than leave the base wrong.
                yield return new CountedSale(revenueId, refund.Date, [..parts, ..saleParts.Where(IsUntaxed)], refund.OriginalCurrency, true, 0m,
                    IsRefund: true, Unconverted: true) { Refund = refund };
                continue;
            }

            parts.AddRange(Untaxed(saleParts, share.Fraction * share.Units));
            yield return new CountedSale(revenueId, refund.Date, parts, refund.OriginalCurrency, refund.IsPendingConversion, UsdPerUnit(refund), IsRefund: true)
                { Refund = refund };
        }
    }

    /// <summary>Each sale cash basis counts, with the day and the fraction of it counted then: each payment's share of an invoice paid through payments, as the returns share its tax, or the whole of any other sale once it is paid.</summary>
    internal static IEnumerable<(Revenue Sale, DateTime Date, decimal Fraction, bool Unconverted)> CashBasisSales(CompanyData data,
        IReadOnlyDictionary<string, Invoice> invoices)
    {
        var throughPayments = new HashSet<string>();
        foreach ((_, Revenue revenue, _, PaidShare paid) in InvoicePaidShares(data, invoices).Where(p => !p.Paid.MoneyBack))
        {
            throughPayments.Add(revenue.Id);
            yield return (revenue, paid.Payment.Date, paid.Fraction, paid.Unconverted);
        }

        // Any other sale linked to an invoice with parts that was paid through payments is already counted by those payments.
        HashSet<string> paidThrough = PaidThroughPayments(data, invoices);
        foreach (Revenue sale in data.Revenues.Where(r => RevenueAggregator.IsCollected(r) && !throughPayments.Contains(r.Id)))
        {
            if (!(paidThrough.Contains(sale.InvoiceId ?? string.Empty) && invoices.TryGetValue(sale.InvoiceId!, out Invoice? invoice) && invoice.TaxParts.Count > 0))
            {
                yield return (sale, sale.Date, 1m, false);
            }
        }
    }

    /// <summary>The invoices something was paid toward, whose sales cash basis counts through their payments rather than on the sale's own date.</summary>
    private static HashSet<string> PaidThroughPayments(CompanyData data, IReadOnlyDictionary<string, Invoice> invoices) =>
        data.Payments.Where(p => !p.IsRefund && p.Amount > 0 && invoices.ContainsKey(p.InvoiceId ?? string.Empty)).Select(p => p.InvoiceId).ToHashSet();

    /// <summary>Each invoice with its linked revenue, the parts its payments share, and each payment's and refund's share.</summary>
    private static IEnumerable<(Invoice Invoice, Revenue Revenue, IReadOnlyList<RecordedTaxPart> Parts, PaidShare Paid)> InvoicePaidShares(CompanyData data,
        IReadOnlyDictionary<string, Invoice> invoices)
    {
        ILookup<string, Revenue> invoiced = data.Revenues
            .Where(r => !string.IsNullOrEmpty(r.InvoiceId) && invoices.ContainsKey(r.InvoiceId))
            .ToLookup(r => r.InvoiceId!);
        ILookup<string, Payment> payments = data.Payments.Where(p => !string.IsNullOrEmpty(p.InvoiceId)).ToLookup(p => p.InvoiceId);
        foreach (Invoice invoice in data.Invoices.Where(i => invoiced.Contains(i.Id) && payments.Contains(i.Id)))
        {
            Revenue revenue = invoiced[invoice.Id].First();
            IReadOnlyList<RecordedTaxPart> parts = invoice.TaxParts.Count > 0 ? invoice.TaxParts : revenue.TaxParts;
            foreach (PaidShare paid in PaidShares(invoice, parts, payments[invoice.Id]))
            {
                yield return (invoice, revenue, parts, paid);
            }
        }
    }

    /// <summary>Each invoice's payments with their shares of its tax parts, on the payments' dates.</summary>
    private static IEnumerable<CountedSale> PaidSales(IEnumerable<(Invoice Invoice, Revenue Revenue, IReadOnlyList<RecordedTaxPart> Parts, PaidShare Paid)> paidShares)
    {
        foreach ((Invoice invoice, Revenue revenue, IReadOnlyList<RecordedTaxPart> parts, PaidShare paid) in paidShares)
        {
            if (paid.Unconverted)
            {
                yield return new CountedSale(revenue.Id, paid.Payment.Date, paid.Parts, invoice.OriginalCurrency, true, 0m, IsRefund: false, Unconverted: true);
                continue;
            }

            // A payment in another currency is valued at the invoice's rate, since its parts are in the invoice's currency.
            (bool waiting, decimal usdPerUnit) = paid.InInvoiceCurrency
                ? (paid.Payment.IsPendingConversion, UsdPerUnit(paid.Payment))
                : (invoice.IsPendingConversion, UsdPerUnit(invoice));
            yield return new CountedSale(revenue.Id, paid.Payment.Date, WithTaxable(paid.Parts, parts).Concat(Untaxed(parts, paid.Fraction)).ToList(),
                invoice.OriginalCurrency, waiting, usdPerUnit, IsRefund: false);
        }
    }

    /// <summary>Shares of a sale's parts with each taxable amount scaled as its tax was, so a scheme's base follows the share.</summary>
    private static List<RecordedTaxPart> WithTaxable(IEnumerable<RecordedTaxPart> shares, IReadOnlyList<RecordedTaxPart> whole) =>
        shares.Select(share =>
        {
            RecordedTaxPart? of = whole.FirstOrDefault(p => !p.ReverseCharge && p.AgencyId == share.AgencyId && p.PartId == share.PartId);
            RecordedTaxPart scaled = share.Clone();
            scaled.Taxable = of is { Amount: not 0 } ? of.Taxable * share.Amount / of.Amount : 0m;
            return scaled;
        }).ToList();

    /// <summary>A sale's 0% parts with their taxable amounts scaled by the fraction of the sale counted, so untaxed sales follow it into a scheme's base.</summary>
    private static IEnumerable<RecordedTaxPart> Untaxed(IReadOnlyList<RecordedTaxPart> whole, decimal fraction) =>
        fraction == 0 ? [] : whole.Where(IsUntaxed).Select(p =>
        {
            RecordedTaxPart scaled = p.Clone();
            scaled.Amount = 0m;
            scaled.Taxable = p.Taxable * fraction;
            return scaled;
        }).ToList();

    private static bool IsUntaxed(RecordedTaxPart part) => !part.ReverseCharge && part.Amount == 0 && part.Taxable != 0;

    /// <summary>The fraction of its sale a refund gave back, and how many units of the refund's currency one unit of the sale's is, so its 0% parts count in the refund's currency.</summary>
    private sealed record RefundShare(decimal Fraction, decimal Units);

    /// <summary>The share of its sale each refund gave back, taken in date order so a sale's refunds never give back more than all of it, or null while a rate it needs is missing.</summary>
    private static Dictionary<Payment, RefundShare?> RefundShares(CompanyData data, IEnumerable<(Payment Refund, string? RevenueId)> refunds,
        IReadOnlyDictionary<string, Invoice> invoices)
    {
        Dictionary<string, Payment> sources = data.Payments.Where(p => !p.IsRefund).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var refundedFrom = new Dictionary<string, decimal>();
        var given = new Dictionary<string, decimal?>();
        var shares = new Dictionary<Payment, RefundShare?>(ReferenceEqualityComparer.Instance);
        foreach ((Payment refund, string? revenueId) in refunds.OrderBy(r => r.Refund.Date).ThenBy(r => r.Refund.CreatedAt).ThenBy(r => r.Refund.Id))
        {
            Invoice? invoice = string.IsNullOrEmpty(refund.InvoiceId) ? null : invoices.GetValueOrDefault(refund.InvoiceId);
            Revenue? revenue = invoice != null || revenueId == null ? null : data.Revenues.FirstOrDefault(r => r.Id == revenueId);
            if (revenueId == null || (invoice == null && revenue == null))
            {
                shares[refund] = new RefundShare(0m, 0m);
                continue;
            }

            decimal amount = Math.Abs(refund.Amount);
            decimal back = amount * refund.RevenueShare;
            if (!refund.IsCreditNote && refund.RefundedFromPaymentId is { } id && sources.GetValueOrDefault(id) is { } source)
            {
                decimal refundedBefore = refundedFrom.GetValueOrDefault(id);
                back -= RefundAggregator.FeeReturned(source, refundedBefore, amount);
                refundedFrom[id] = refundedBefore + amount;
            }

            // A refund naming the invoice and one naming only its revenue come off the same sale, so they share one limit.
            RefundShare? share = given.TryGetValue(revenueId, out decimal? before) && before == null
                ? null
                : ShareOfSale(Math.Max(0m, back), refund, invoice, revenue);
            decimal taken = before ?? 0m;
            share = share == null ? null : share with { Fraction = Math.Clamp(share.Fraction, 0m, 1m - taken) };
            // One refund waiting for its rate holds back the later refunds of its sale, since each rests on what came off before it.
            given[revenueId] = share == null ? null : taken + share.Fraction;
            shares[refund] = share;
        }

        return shares;
    }

    /// <summary>What part of its sale a refund's amount is: in the sale's own currency when the refund shares it, otherwise through USD, or null while either rate is missing.</summary>
    private static RefundShare? ShareOfSale(decimal back, Payment refund, Invoice? invoice, Revenue? revenue)
    {
        (string currency, bool pending, decimal usdPerUnit, decimal amount) = invoice != null
            ? (invoice.OriginalCurrency, invoice.IsPendingConversion, UsdPerUnit(invoice), invoice.Total - invoice.SecurityDeposit)
            : (revenue!.OriginalCurrency, revenue.IsPendingConversion, UsdPerUnit(revenue), revenue.Total);
        if (SameCurrency(refund.OriginalCurrency, currency))
        {
            return new RefundShare(amount <= 0 ? 0m : back / amount, 1m);
        }

        if (refund.IsPendingConversion || pending)
        {
            return null;
        }

        decimal amountUSD = amount * usdPerUnit;
        return new RefundShare(amountUSD <= 0 ? 0m : back * UsdPerUnit(refund) / amountUSD, SaleToRefundUnits(refund, currency, usdPerUnit));
    }

    /// <summary>How many units of the refund's currency one unit of its sale's currency is, through each record's own USD rate.</summary>
    private static decimal SaleToRefundUnits(Payment refund, string saleCurrency, decimal saleUsdPerUnit) =>
        SameCurrency(refund.OriginalCurrency, saleCurrency) ? 1m : UsdPerUnit(refund) == 0 ? 0m : saleUsdPerUnit / UsdPerUnit(refund);

    /// <summary>True when the registration counts tax when it is paid, which its filing method has to allow; a method allowed only on cash basis counts that way whatever was saved, so registrations made before the rule follow it.</summary>
    public static bool UsesCashBasis(TaxRegistration reg, SalesTaxRulesService rules) =>
        UsesCashBasis(reg, SalesTaxRegistrations.RulesOf(reg, rules)?.FilingMethods.FirstOrDefault(m => m.Id == reg.FilingMethodId));

    /// <summary>True when the registration counts tax when it is paid under <paramref name="method"/>, its filing method.</summary>
    internal static bool UsesCashBasis(TaxRegistration reg, FilingMethodRule? method) =>
        method is { CashBasisAllowed: true } && (reg.CashBasis || method.CashBasisOnly);

    /// <summary>One payment's or credit note's share of its invoice's tax parts; while Unconverted it, or an earlier record, can't be put in the invoice's currency yet, so it holds the invoice's parts only to say which returns wait for it.</summary>
    private sealed record PaidShare(Payment Payment, IReadOnlyList<RecordedTaxPart> Parts, bool InInvoiceCurrency, bool Unconverted, decimal Fraction = 0m,
        bool MoneyBack = false);

    /// <summary>The invoice's tax parts and the fraction of the sale each payment paid, shared in date order in proportion to what is paid toward the total less the deposit, so they add up to the whole invoice once it is paid.</summary>
    private static IEnumerable<PaidShare> PaidShares(Invoice invoice, IReadOnlyList<RecordedTaxPart> saleParts, IEnumerable<Payment> invoicePayments)
    {
        List<RecordedTaxPart> charged = saleParts.Where(p => !p.ReverseCharge && p.Amount != 0).ToList();
        bool anyUntaxed = saleParts.Any(IsUntaxed);
        decimal deposit = Math.Max(0m, invoice.SecurityDeposit);
        decimal owed = invoice.Total - deposit;
        if ((charged.Count == 0 && !anyUntaxed) || owed <= 0)
        {
            yield break;
        }

        List<Payment> payments = invoicePayments.ToList();
        Dictionary<string, Payment> byId = payments.Where(p => !p.IsRefund).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        Dictionary<string, decimal> refundedFrom = new();
        decimal tax = TaxPartMath.Tax(charged);
        decimal net = 0m;
        decimal depositGivenBack = 0m;
        bool waiting = false;
        decimal paidBefore = 0m;
        List<RecordedTaxPart> before = TaxPartMath.ScaleTo(charged, 0m);
        foreach (Payment payment in payments.Where(p => p.IsRefund || p.Amount > 0).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id))
        {
            bool sameCurrency = SameCurrency(payment.OriginalCurrency, invoice.OriginalCurrency);
            bool moneyBack = payment.IsRefund && !payment.IsCreditNote;
            // Every later figure on the invoice rests on the amounts before it, so one waiting for its rate holds back the rest.
            if (waiting || ToInvoiceCurrency(invoice, payment, sameCurrency) is not { } rate)
            {
                waiting = true;
                yield return new PaidShare(payment, [..charged, ..saleParts.Where(IsUntaxed)], sameCurrency, Unconverted: true, MoneyBack: moneyBack);
                continue;
            }

            decimal amount = Math.Abs(payment.Amount);
            if (!payment.IsRefund)
            {
                net += (amount - payment.ProcessingFee) * rate;
            }
            else
            {
                // A credit note moves no money, but the deposit it releases stops being held.
                depositGivenBack += Math.Min(payment.DepositAmount, amount) * rate;
                if (moneyBack)
                {
                    Payment? source = payment.RefundedFromPaymentId is { } id ? byId.GetValueOrDefault(id) : null;
                    decimal refundedBefore = source == null ? 0m : refundedFrom.GetValueOrDefault(source.Id);
                    decimal back = (amount - RefundAggregator.FeeReturned(source, refundedBefore, amount)) * rate;
                    if (source != null)
                    {
                        refundedFrom[source.Id] = refundedBefore + amount;
                    }

                    // A refund can't give back more of the invoice than was paid toward it, so anything beyond is a fee the customer paid on top.
                    net -= Math.Min(back, Math.Max(0m, net));
                }
            }

            // The deposit still held is paid before anything else, so it never carries tax.
            decimal towardSale = Math.Clamp(net - Math.Max(0m, deposit - depositGivenBack), 0m, owed);
            // Each payment's parts are the parts paid so far less those already counted, so rounding never leaves a cent behind.
            List<RecordedTaxPart> through = TaxPartMath.ScaleTo(charged, TaxPartMath.Round(tax * towardSale / owed));
            List<RecordedTaxPart> share = through.Select((p, i) =>
            {
                RecordedTaxPart part = p.Clone();
                part.Amount = p.Amount - before[i].Amount;
                return part;
            }).ToList();
            before = through;
            decimal fraction = (towardSale - paidBefore) / owed;
            paidBefore = towardSale;

            // A money refund's tax comes off on its own date with the other refunds, so here it only gives the fraction of the sale it took back.
            if (moneyBack)
            {
                yield return new PaidShare(payment, [], sameCurrency, Unconverted: false, fraction, MoneyBack: true);
            }
            else if (!payment.IsRefund || share.Any(p => p.Amount != 0) || fraction != 0)
            {
                yield return new PaidShare(payment, share, sameCurrency, Unconverted: false, fraction);
            }
        }
    }

    /// <summary>What one unit of the payment's currency is in the invoice's currency, or null while it can't be converted.</summary>
    private static decimal? ToInvoiceCurrency(Invoice invoice, Payment payment, bool sameCurrency)
    {
        if (sameCurrency)
        {
            return 1m;
        }

        if (payment.IsPendingConversion || invoice.IsPendingConversion || invoice.EffectiveTotalUSD == 0)
        {
            return null;
        }

        return UsdPerUnit(payment) * invoice.Total / invoice.EffectiveTotalUSD;
    }

    // A missing currency counts as USD, as the invoice's payment totals count it.
    private static bool SameCurrency(string a, string b) =>
        string.Equals(string.IsNullOrEmpty(a) ? "USD" : a, string.IsNullOrEmpty(b) ? "USD" : b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes off what purchases counted on a day in the period claim back, which under a simplified scheme is only what capital purchases, and reverse charges where the method allows, claim.</summary>
    private static void CountPurchases(CompanyData data, Tally tally, Func<Expense, DateTime?> countedOn, SalesTaxPeriods.Period period, PurchaseTaxRule rule)
    {
        foreach (Expense purchase in data.Expenses.Where(e => countedOn(e) is { } day && InPeriod(day, period)))
        {
            foreach (RecordedTaxPart part in purchase.TaxParts)
            {
                bool claims = rule.Claims(part.AgencyId, purchase, part.ReverseCharge);
                tally.Add(part, purchase.Date, purchase.OriginalCurrency, purchase.IsPendingConversion,
                    part.ReverseCharge ? UsdPerUnit(purchase) : TaxUsdPerUnit(purchase), (t, amount) =>
                {
                    if (part.ReverseCharge)
                    {
                        t.ReverseCharge += amount;
                    }

                    if (claims)
                    {
                        t.ClaimedBack += TaxPartMath.Claimed(amount, part.ClaimableShare);
                    }
                });
            }
        }
    }

    /// <summary>
    /// Adds back the claim on bought goods found lost in the period, part by part as each loss fixed it, where the purchase's own
    /// claim counts; on cash basis a loss counts once its purchase is paid, on the later of the two days.
    /// </summary>
    private static void CountLosses(CompanyData data, Tally tally, Func<Expense, DateTime?> countedOn, SalesTaxPeriods.Period period, PurchaseTaxRule rule)
    {
        foreach (LostDamaged loss in data.LostDamaged.Where(l => l.ReversedTax is { Count: > 0 }))
        {
            if (data.Expenses.FirstOrDefault(e => e.Id == loss.InventoryItemId) is not { } purchase || LossCountsOn(loss, purchase, countedOn) is not { } day
                || !InPeriod(day, period))
            {
                continue;
            }

            foreach (RecordedTaxPart part in loss.ReversedTax!.Where(p => rule.Claims(p.AgencyId, purchase, p.ReverseCharge)))
            {
                // Converted as the purchase's claim was, so the share taken back matches the share claimed.
                tally.Add(part, purchase.Date, purchase.OriginalCurrency, purchase.IsPendingConversion,
                    part.ReverseCharge ? UsdPerUnit(purchase) : TaxUsdPerUnit(purchase),
                    (t, amount) => t.Reversed += TaxPartMath.Claimed(amount, part.ClaimableShare));
            }
        }
    }

    /// <summary>The day a loss's taken-back claim counts on: the later of the day it was found and the day its purchase counts, or null while the purchase doesn't count yet.</summary>
    internal static DateTime? LossCountsOn(LostDamaged loss, Expense purchase, Func<Expense, DateTime?> countedOn) =>
        countedOn(purchase) is { } paid ? (paid > loss.DateDiscovered.Date ? paid : loss.DateDiscovered) : null;

    private static bool InPeriod(DateTime date, SalesTaxPeriods.Period period) => date.Date >= period.Start && date.Date <= period.End;

    /// <summary>Which parts the registration files: its own agency's, or for a One Stop Shop registration those of the other member countries it isn't registered in directly.</summary>
    internal static Func<RecordedTaxPart, bool> OwedTo(CompanyData data, TaxRegistration reg, SalesTaxRulesService rules)
    {
        if (!reg.IsOss)
        {
            return part => part.AgencyId == reg.AgencyId;
        }

        HashSet<string> direct = SalesTaxRegistrations.Of(data).Where(r => !r.IsOss).Select(r => r.AgencyId).ToHashSet();
        string? bloc = rules.For(reg.Country)?.MemberOf;
        return part =>
        {
            string? country = SalesTaxRegistrations.CountryOf(part.AgencyId);
            return bloc != null && country != null && !direct.Contains(part.AgencyId)
                   && !string.Equals(country, reg.Country, StringComparison.OrdinalIgnoreCase)
                   && rules.For(country)?.MemberOf == bloc;
        };
    }

    /// <summary>The tax parts, place and revenue of the sale a refund gives money back on: its invoice's, the sale's it was recorded against, or the sale its return names.</summary>
    internal static (IReadOnlyList<RecordedTaxPart> Parts, SupplyPlace? Place, string? RevenueId) SaleOf(CompanyData data, Payment refund, IReadOnlyDictionary<string, Invoice> invoices)
    {
        Revenue? revenue = !string.IsNullOrEmpty(refund.InvoiceId)
            ? data.Revenues.FirstOrDefault(r => r.InvoiceId == refund.InvoiceId)
            : !string.IsNullOrEmpty(refund.RevenueId)
                ? data.Revenues.FirstOrDefault(r => r.Id == refund.RevenueId)
                : ReturnedSale(data, refund);
        Invoice? invoice = string.IsNullOrEmpty(refund.InvoiceId) ? null : invoices.GetValueOrDefault(refund.InvoiceId);

        IReadOnlyList<RecordedTaxPart> parts = invoice is { TaxParts.Count: > 0 } ? invoice.TaxParts : revenue?.TaxParts ?? [];
        return (parts, invoice?.SupplyPlace ?? revenue?.SupplyPlace, revenue?.Id);
    }

    // A refund made by returning a sale with no invoice names neither, so the return that recorded it says which sale it gives back.
    private static Revenue? ReturnedSale(CompanyData data, Payment refund) =>
        data.Returns.FirstOrDefault(r => r.RefundRecordId == refund.Id || r.CreditNoteId == refund.Id) is { } returned
            ? data.Revenues.FirstOrDefault(r => r.Id == returned.OriginalTransactionId)
            : null;

    /// <summary>An amount in the target currency: as saved when the record is in it, otherwise through its USD amount at the record's date, or null while the rate is missing.</summary>
    internal static decimal? InCurrency(decimal amount, string recordCurrency, bool waitingForRate, decimal usdPerUnit, DateTime date, string currency)
    {
        if (string.Equals(recordCurrency, currency, StringComparison.OrdinalIgnoreCase))
        {
            return amount;
        }

        if (waitingForRate)
        {
            return null;
        }

        if (UsdConversion.IsUsd(currency))
        {
            return amount * usdPerUnit;
        }

        // The rate itself, not a converted amount, since the conversion helpers round each amount to the cent.
        decimal rate = ExchangeRateService.Instance?.GetExchangeRate("USD", currency, date.Date) ?? -1m;
        return rate > 0 ? amount * usdPerUnit * rate : null;
    }

    /// <summary>The exchange rate the invoice printed its tax in the seller's currency with, when it printed one and the sale is in the invoice's currency.</summary>
    private static (string To, decimal Rate)? PrintedRate(Invoice invoice, Revenue sale, CompanyData data, SalesTaxRulesService rules)
    {
        if (InvoiceParticulars.HomeCurrencyRateFor(invoice, data, rules) is not { } need
            || !string.Equals(string.IsNullOrEmpty(sale.OriginalCurrency) ? "USD" : sale.OriginalCurrency, need.From, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return InvoiceParticulars.ConversionRate(need) is (var rate, _) ? (need.To, rate) : null;
    }

    internal static decimal UsdPerUnit(Transaction record) => record.Total == 0 ? 0m : record.EffectiveTotalUSD / record.Total;

    internal static decimal UsdPerUnit(Invoice invoice) => invoice.Total == 0 ? 0m : invoice.EffectiveTotalUSD / invoice.Total;

    /// <summary>The record's own US dollar tax per unit of its tax, so its parts convert to the same figure the record reports.</summary>
    internal static decimal TaxUsdPerUnit(Transaction record) =>
        record.TaxAmount == 0 || record.IsPendingConversion ? UsdPerUnit(record) : record.EffectiveTaxAmountUSD / record.TaxAmount;

    internal static decimal UsdPerUnit(Payment payment) => payment.Amount == 0 ? 0m : payment.EffectiveAmountUSD / payment.Amount;

    /// <summary>The amounts of each part a registration files, added up in its currency.</summary>
    private sealed class Tally(string currency, Func<RecordedTaxPart, bool> owes)
    {
        private readonly Dictionary<(string AgencyId, string PartId), PartTotals> _parts = new();

        public string Currency { get; } = currency;

        public bool Pending { get; private set; }

        /// <summary>Makes the return pending, counting the amount it couldn't convert as nothing.</summary>
        public decimal Wait()
        {
            Pending = true;
            return 0m;
        }

        /// <summary>Makes the return pending when any of the parts is one it owes.</summary>
        public void WaitFor(IEnumerable<RecordedTaxPart> parts) => Pending |= parts.Any(owes);

        public IEnumerable<PartTotals> Parts => _parts.Values;

        /// <summary>Counts a part the registration owes; one still waiting for its rate makes the return pending.</summary>
        public void Add(RecordedTaxPart part, DateTime date, string recordCurrency, bool waitingForRate, decimal usdPerUnit, Action<PartTotals, decimal> count,
            decimal? directRate = null)
        {
            if (!owes(part))
            {
                return;
            }

            if ((directRate is { } rate ? part.Amount * rate : InCurrency(part.Amount, recordCurrency, waitingForRate, usdPerUnit, date, Currency)) is not { } converted)
            {
                Pending = true;
                return;
            }

            if (!_parts.TryGetValue((part.AgencyId, part.PartId), out PartTotals? totals))
            {
                totals = new PartTotals(part.AgencyId, part.PartId, part.Name);
                _parts[(part.AgencyId, part.PartId)] = totals;
            }

            count(totals, converted);
        }
    }

    private sealed class PartTotals(string agencyId, string partId, string name)
    {
        public string AgencyId { get; } = agencyId;
        public string PartId { get; } = partId;
        public string Name { get; } = name;
        public decimal Collected { get; set; }
        public decimal Refunded { get; set; }
        public decimal ClaimedBack { get; set; }
        public decimal ReverseCharge { get; set; }
        public decimal Reversed { get; set; }
    }
}
