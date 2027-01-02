using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A place the business sells to without a registration; Total is the sales counted toward its threshold, Tax what was collected there for an agency no registration files, and Pending means a counted record waits for its rate.</summary>
public record UnregisteredPlace(string Country, string? Region, string Name, decimal Total, string Currency, decimal? Threshold, string? ThresholdText,
    bool Pending = false, decimal Tax = 0m);

/// <summary>Sales owed to places the business isn't registered in, so the owner can see a registration threshold coming.</summary>
public static class UnregisteredSales
{
    /// <summary>Each place without a registration, with its sales before tax less refunds over its threshold's period, in the threshold's currency.</summary>
    public static List<UnregisteredPlace> ByPlace(CompanyData data, int year, SalesTaxRulesService? rules = null, DateTime? today = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        var lines = new Lines(data, rules, year, (today ?? DateTime.Today).Date);
        Func<RecordedTaxPart, bool> filed = SalesTaxReturns.OwedToAny(data, rules);
        var taxed = new List<(SupplyPlace Place, DateTime Date, decimal Tax, string Currency, bool Waiting, decimal UsdPerUnit)>();

        foreach (Revenue sale in data.Revenues.Where(r => r.SupplyPlace is { Country.Length: > 0 }))
        {
            decimal usdPerUnit = sale.Total == 0 ? 0m : sale.EffectiveTotalUSD / sale.Total;
            foreach (Line line in lines.For(sale.SupplyPlace!))
            {
                line.Add(sale.Date, sale.Total - sale.TaxAmount, sale.OriginalCurrency, sale.IsPendingConversion, usdPerUnit);
            }

            decimal unfiled = sale.TaxParts.Where(p => !p.ReverseCharge && !filed(p)).Sum(p => p.Amount);
            if (unfiled != 0)
            {
                decimal taxUsdPerUnit = sale.TaxAmount == 0 || sale.IsPendingConversion ? usdPerUnit : sale.EffectiveTaxAmountUSD / sale.TaxAmount;
                taxed.Add((sale.SupplyPlace!, sale.Date, unfiled, sale.OriginalCurrency, sale.IsPendingConversion, taxUsdPerUnit));
            }
        }

        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        Dictionary<Payment, decimal> fees = RefundAggregator.FeesReturned(data.Payments);
        foreach (Payment refund in data.Payments.Where(p => p.IsRefund && !p.IsBadDebt))
        {
            (IReadOnlyList<RecordedTaxPart> saleParts, SupplyPlace? salePlace, _) = SalesTaxReturns.SaleOf(data, refund, invoices);
            if (salePlace is not { Country.Length: > 0 } place)
            {
                continue;
            }

            decimal beforeTax = RefundAggregator.SalesBeforeTax(refund, invoices, fees.GetValueOrDefault(refund));
            decimal usdPerUnit = refund.Amount == 0 ? 0m : refund.EffectiveAmountUSD / refund.Amount;
            foreach (Line line in lines.For(place))
            {
                line.Add(refund.Date, -beforeTax, refund.OriginalCurrency, refund.IsPendingConversion, usdPerUnit);
            }

            decimal unfiled = RefundAggregator.TaxParts(refund, saleParts, invoices, fees.GetValueOrDefault(refund))
                .Where(p => !filed(p)).Sum(p => p.Amount);
            if (unfiled != 0)
            {
                taxed.Add((place, refund.Date, -unfiled, refund.OriginalCurrency, refund.IsPendingConversion, usdPerUnit));
            }
        }

        lines.AddBloc();
        foreach ((SupplyPlace place, DateTime date, decimal tax, string currency, bool waiting, decimal usdPerUnit) in taxed)
        {
            foreach (Line line in lines.TaxLinesFor(place))
            {
                line.AddTax(date, tax, currency, waiting, usdPerUnit);
            }
        }

        return lines.All
            .Where(l => l.Counted && !l.Registered)
            .Select(l => new UnregisteredPlace(l.Country, l.Region, l.Name, TaxPartMath.Round(l.Sum.Total), l.Currency, l.Threshold, l.ThresholdText,
                l.Sum.Pending || l.TaxPending, TaxPartMath.Round(l.Tax)))
            .OrderBy(p => p.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    private static bool Same(string? a, string? b) =>
        a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The lines a sale's place counts toward, made the first time a place is seen.</summary>
    private sealed class Lines(CompanyData data, SalesTaxRulesService rules, int year, DateTime today)
    {
        private readonly SalesTaxRules? _home = rules.For(data.Settings.Company.Country);
        private readonly string? _homeRegion = RegionCodes.Normalize(data.Settings.Company.Country, data.Settings.Company.ProvinceState);
        private readonly IReadOnlyList<TaxRegistration> _registrations = SalesTaxRegistrations.Of(data);
        private readonly Dictionary<(string Country, string? Region), Line> _lines = new();

        public IEnumerable<Line> All => _lines.Values;

        private string? HomeCountry => _home?.Country ?? Countries.Find(data.Settings.Company.Country)?.Code;

        /// <summary>The region's line when it has its own threshold, and the country's line, which takes every sale when the country has a threshold; none for another member of the business's bloc.</summary>
        public IEnumerable<Line> For(SupplyPlace place)
        {
            string country = place.Country.ToUpperInvariant();
            SalesTaxRules? file = rules.For(country);
            string? member = _home?.MemberOf;
            if (member != null && rules.MemberOf(country) == member && !Same(_home!.Country, country) && rules.Bloc(member)?.Bloc != null)
            {
                yield break;
            }

            string? region = RegionCodes.Normalize(country, place.Region);
            // A region's own threshold is for sellers based outside it, so the business's home region follows the country's rules.
            bool homeRegion = Same(country, HomeCountry) && Same(region, _homeRegion);
            ThresholdRule? regional = region == null || homeRegion ? null : file?.Thresholds.FirstOrDefault(t => Same(t.Region, region));
            ThresholdRule? national = file?.Thresholds.FirstOrDefault(t => t.Region == null);

            if (regional != null)
            {
                yield return Get(country, region, () => ThresholdLine(country, region, file, regional));
            }

            if (national != null || regional == null)
            {
                yield return Get(country, null, () => ThresholdLine(country, null, file, national));
            }
        }

        /// <summary>The lines tax collected at the place shows on: its own lines, or for another member of the business's bloc the member's line once it has one.</summary>
        public IEnumerable<Line> TaxLinesFor(SupplyPlace place)
        {
            List<Line> own = For(place).ToList();
            return own.Count > 0 || !_lines.TryGetValue((place.Country.ToUpperInvariant(), null), out Line? member) ? own : [member];
        }

        private Line Get(string country, string? region, Func<Line> make)
        {
            if (!_lines.TryGetValue((country, region), out Line? line))
            {
                line = make();
                _lines[(country, region)] = line;
            }

            return line;
        }

        /// <summary>A line for each member country with distance sales, all carrying the bloc's total as the code chooser counts it.</summary>
        public void AddBloc()
        {
            if (_home?.MemberOf is not { } member || rules.Bloc(member) is not { Bloc: { } bloc } blocFile)
            {
                return;
            }

            SupplyPlace home = BlocDistanceSales.HomePlace(data, rules);
            List<DistanceSale> current = BlocDistanceSales.Between(data, rules, new DateTime(year, 1, 1), new DateTime(year, 12, 31), member,
                bloc.ThresholdCurrency, home);
            List<DistanceSale> preceding = BlocDistanceSales.Between(data, rules, new DateTime(year - 1, 1, 1), new DateTime(year - 1, 12, 31), member,
                bloc.ThresholdCurrency, home);

            // Passing the threshold in either year means the customer's country's tax is owed, so the line shows the larger year.
            var sum = new Sum
            {
                Total = Math.Max(current.Sum(s => s.Amount), preceding.Sum(s => s.Amount)),
                Pending = current.Concat(preceding).Any(s => s.Pending)
            };
            foreach (string country in current.Concat(preceding).Select(s => s.Country.ToUpperInvariant()).Distinct())
            {
                Get(country, null, () => BlocLine(country, blocFile.Name, bloc, sum)).MarkCounted();
            }
        }

        private Line BlocLine(string country, string blocName, BlocRules bloc, Sum sum)
        {
            string amount = bloc.DistanceSalesThreshold.ToString("N0", CultureInfo.InvariantCulture);
            string text = $"Once sales to consumers in other {blocName} countries together pass {bloc.ThresholdCurrency} {amount} in this or the last calendar year, "
                          + "each customer's country's tax is owed.";
            // The One Stop Shop can only report a member whose rates Argo Books holds, so a member without a file needs a registration of its own.
            bool registered = _registrations.Any(r => (r.IsOss && rules.For(country) != null) || Same(r.Country, country));
            return new Line(country, null, CountryName(country, rules.For(country)), bloc.ThresholdCurrency, bloc.DistanceSalesThreshold, text,
                registered, Window(ThresholdRule.CalendarYear), sum);
        }

        private Line ThresholdLine(string country, string? region, SalesTaxRules? file, ThresholdRule? threshold)
        {
            bool registered = threshold?.AgencyId is { } agencyId
                ? Covers(file, agencyId)
                : _registrations.Any(r => !r.IsOss && Same(r.Country, country));
            string name = region != null ? RegionCodes.NameOf(country, region) : CountryName(country, file);
            string currency = threshold?.Currency is { Length: > 0 } thresholdCurrency
                ? thresholdCurrency
                : file?.Currency is { Length: > 0 } fileCurrency ? fileCurrency : data.Settings.Localization.Currency;
            (DateTime Start, DateTime End) window = Window(threshold?.Basis);
            return new Line(country, region, name, currency, threshold?.AmountOn(window.End), string.IsNullOrEmpty(threshold?.Text) ? null : threshold.Text,
                registered, window, new Sum());
        }

        private static string CountryName(string country, SalesTaxRules? file) => Countries.Find(country)?.Name ?? file?.Name ?? country;

        /// <summary>The 12 months ending on the earlier of today and the year's last day, or the calendar year.</summary>
        private (DateTime Start, DateTime End) Window(string? basis)
        {
            var yearEnd = new DateTime(year, 12, 31);
            if (basis != ThresholdRule.Previous12Months)
            {
                return (new DateTime(year, 1, 1), yearEnd);
            }

            DateTime end = today < yearEnd ? today : yearEnd;
            return (end.AddMonths(-12).AddDays(1), end);
        }

        /// <summary>Whether the business files for the agency, directly or through the agency its home region sends those parts to, as a Quebec business files GST with Revenu Québec.</summary>
        private bool Covers(SalesTaxRules? file, string agencyId)
        {
            if (_registrations.Any(r => !r.IsOss && r.AgencyId == agencyId))
            {
                return true;
            }

            if (file == null || _home?.Country != file.Country)
            {
                return false;
            }

            return file.Parts
                .Where(p => p.AgencyId == agencyId)
                .Select(p => TaxCodeCatalog.AgencyOf(p, _homeRegion))
                .Any(owedTo => _registrations.Any(r => !r.IsOss && r.AgencyId == owedTo));
        }
    }

    /// <summary>A line's running total, which the member lines of a bloc share, since its threshold counts them together.</summary>
    private sealed class Sum
    {
        public decimal Total { get; set; }
        public bool Pending { get; set; }
    }

    private sealed class Line(string country, string? region, string name, string currency, decimal? threshold, string? thresholdText,
        bool registered, (DateTime Start, DateTime End) window, Sum sum)
    {
        public string Country { get; } = country;
        public string? Region { get; } = region;
        public string Name { get; } = name;
        public string Currency { get; } = currency;
        public decimal? Threshold { get; } = threshold;
        public string? ThresholdText { get; } = thresholdText;
        public bool Registered { get; } = registered;
        public Sum Sum { get; } = sum;

        /// <summary>True once a record dated in the window reached this line.</summary>
        public bool Counted { get; private set; }

        public decimal Tax { get; private set; }

        public bool TaxPending { get; private set; }

        public void MarkCounted() => Counted = true;

        public void Add(DateTime date, decimal amount, string recordCurrency, bool waitingForRate, decimal usdPerUnit)
        {
            if (date.Date < window.Start || date.Date > window.End)
            {
                return;
            }

            Counted = true;
            if (SalesTaxReturns.InCurrency(amount, recordCurrency, waitingForRate, usdPerUnit, date, Currency) is { } converted)
            {
                Sum.Total += converted;
            }
            else
            {
                Sum.Pending = true;
            }
        }

        public void AddTax(DateTime date, decimal amount, string recordCurrency, bool waitingForRate, decimal usdPerUnit)
        {
            if (date.Date < window.Start || date.Date > window.End)
            {
                return;
            }

            if (SalesTaxReturns.InCurrency(amount, recordCurrency, waitingForRate, usdPerUnit, date, Currency) is { } converted)
            {
                Tax += converted;
            }
            else
            {
                TaxPending = true;
            }
        }
    }
}
