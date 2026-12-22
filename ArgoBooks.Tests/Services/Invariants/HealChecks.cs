using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>Moves a copy of the company to each place the tax code update treats differently, runs the update, and checks no amount it reports moved.</summary>
internal static class HealChecks
{
    // Decimal keeps 28 digits, so a share such as 5/13 or a refund's part of its sale's tax can differ from the old figure far below a cent.
    private const decimal Tolerance = 0.00000000000000000001m;

    private static readonly (string Country, string? Province)[] Places =
    [
        ("Canada", "AB"), ("Canada", "British Columbia"), ("Canada", "MB"), ("Canada", "NB"), ("Canada", "NL"),
        ("Canada", "NT"), ("Canada", "NS"), ("Canada", "NU"), ("Canada", "Ontario"), ("Canada", "PE"),
        ("Canada", "Quebec"), ("Canada", "SK"), ("Canada", "YT"),
        ("United States", "TX"), ("United States", "California"), ("United States", null),
        ("United Kingdom", null), ("Egypt", null)
    ];

    public static async Task<List<string>> Run(RandomCompany company)
    {
        var failures = new List<string>();
        var service = new FileService(new CompressionService(), new FooterService());
        var folder = TestTempFolder.New("argo-heal-");
        Directory.CreateDirectory(folder);
        // Every built-in file is loaded, so each place is healed with the rules a real install has.
        var rules = SalesTaxTestRules.Every();
        try
        {
            await service.SaveCompanyDataAsync(folder, company.Data);
            foreach (var (country, province) in Places)
            {
                var data = await service.LoadCompanyDataAsync(folder);
                data.Settings.Company.Country = country;
                data.Settings.Company.ProvinceState = province;
                data.SalesTaxFilings.Add(new SalesTaxFiling
                {
                    Id = "STX-HEAL", PeriodStart = RandomCompanyMaker.Start, PeriodEnd = RandomCompanyMaker.Start.AddMonths(3).AddDays(-1),
                    Collected = 1234.56m, Refunded = 12.34m, ClaimedBack = 456.78m
                });

                AddEuroRecords(data);

                using var scope = CompanyScope.Enter(data, company.Rates);
                var before = Figures(data, rules);
                var centsBefore = new Dictionary<string, (decimal Cents, int Terms)>();
                Periods(data, rules, before, centsBefore, registered: false);
                TaxCodeHeal.HealIfNeeded(data, rules);
                var after = Figures(data, rules);
                var centsAfter = new Dictionary<string, (decimal Cents, int Terms)>();
                Periods(data, rules, after, centsAfter, registered: true);

                var place = province == null ? country : $"{country} {province}";
                failures.AddRange(before.Where(b => Math.Abs(after[b.Key] - b.Value) > Tolerance)
                    .Select(b => $"{place}: {b.Key} was {b.Value} and is {after[b.Key]} after the update"));
                failures.AddRange(centsBefore.Where(b => Math.Abs(centsAfter[b.Key].Cents - b.Value.Cents) > Allowed(centsAfter[b.Key].Terms))
                    .Select(b => $"{place}: {b.Key} showed {b.Value.Cents} and shows {centsAfter[b.Key].Cents} after the update"));
                failures.AddRange(PartsThatDoNotAddUp(data).Select(f => $"{place}: {f}"));
            }
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }

        return failures;
    }

    /// <summary>A sale and a purchase in a third currency whose US dollar tax, rounded on its own, is not the total's rate times the tax.</summary>
    private static void AddEuroRecords(CompanyData data)
    {
        var date = RandomCompanyMaker.Start.AddDays(40);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-EUR", Date = date, OriginalCurrency = "EUR", Amount = 100m, Subtotal = 100m, TaxRate = 13m,
            TaxAmount = 13m, Total = 113m, TaxAmountUSD = 14.17m, TotalUSD = 123.16m
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-EUR", Date = date, OriginalCurrency = "EUR", Amount = 100m, TaxRate = 13m,
            TaxAmount = 13m, Total = 113m, TaxAmountUSD = 14.17m, TotalUSD = 123.16m
        });
    }

    /// <summary>Every amount the update must leave alone, unrounded.</summary>
    private static Dictionary<string, decimal> Figures(CompanyData data, SalesTaxRulesService rules)
    {
        var figures = new Dictionary<string, decimal>();
        var rule = PurchaseTax.RuleFor(data, rules);
        var display = data.Settings.Localization.Currency;
        foreach (var r in data.Revenues)
        {
            figures[$"revenue {r.Id} tax"] = r.TaxAmount;
            figures[$"revenue {r.Id} total"] = r.Total;
        }
        foreach (var e in data.Expenses)
        {
            figures[$"expense {e.Id} tax"] = e.TaxAmount;
            figures[$"expense {e.Id} total"] = e.Total;
            figures[$"expense {e.Id} claimable"] = PurchaseTax.Claimable(e, rule);
        }
        figures["claimed back on every purchase, as the reports add it"] =
            data.Expenses.Sum(e => DisplayCurrency.FromUSD(PurchaseTax.ClaimableUSD(e, rule), display, e.Date));
        foreach (var i in data.Invoices)
        {
            figures[$"invoice {i.Id} tax"] = i.TaxAmount;
            figures[$"invoice {i.Id} total"] = i.Total;
        }
        foreach (var q in data.Quotes)
        {
            figures[$"quote {q.Id} tax"] = q.TaxAmount;
            figures[$"quote {q.Id} total"] = q.Total;
        }
        foreach (var t in data.RecurringTransactions.Where(t => t.Template != null))
        {
            figures[$"recurring {t.Id} tax"] = t.Template!.TaxAmount;
            figures[$"recurring {t.Id} total"] = t.Template.Total;
        }
        foreach (var s in data.RecurringInvoices.Where(s => s.Template != null))
        {
            figures[$"recurring invoice {s.Id} tax"] = s.Template!.TaxAmount;
            figures[$"recurring invoice {s.Id} total"] = s.Template.Total;
        }
        foreach (var f in data.SalesTaxFilings)
            figures[$"filing {f.Id} amount"] = f.Amount;
        return figures;
    }

    // A total made of several parts each rounded to the cent can differ from the old total rounded once by up to half a cent a part, so only a total from one part must match to the cent.
    private static decimal Allowed(int terms) => terms <= 1 ? 0m : Math.Floor(0.005m * (terms + 1) * 100m) / 100m;

    /// <summary>Each quarter's collected, refunded and claimed-back tax, unrounded and as the page shows it in cents: before the update every record's own figure, after it what the registrations' returns count from the parts, with refunds of sales that have no parts counted as the reports count them.</summary>
    private static void Periods(CompanyData data, SalesTaxRulesService rules, Dictionary<string, decimal> figures,
        Dictionary<string, (decimal Cents, int Terms)> cents, bool registered)
    {
        var display = data.Settings.Localization.Currency;
        var invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        var rule = PurchaseTax.RuleFor(data, rules);
        // The page's USD path rounds each record to the cent, so a record already in the display currency is read as saved.
        decimal Shown(decimal native, string currency, decimal usd, DateTime date) =>
            string.Equals(currency, display, StringComparison.OrdinalIgnoreCase)
                ? native
                : usd * ExchangeRateService.Instance!.GetExchangeRate("USD", display, date.Date);

        foreach (var period in SalesTaxPeriods.Between(RandomCompanyMaker.Start, RandomCompanyMaker.End, SalesTaxFrequency.Quarterly))
        {
            bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;
            var refunds = data.Payments.Where(p => p.IsRefund && InPeriod(p.Date)).ToList();
            decimal RefundTax(IEnumerable<Payment> payments) =>
                payments.Sum(p => Shown(RefundAggregator.TaxPortion(p, invoices), p.OriginalCurrency, RefundAggregator.TaxPortionUSD(p, invoices), p.Date));

            decimal collected, refunded, claimed;
            if (registered)
            {
                var parts = SalesTaxRegistrations.Of(data)
                    .SelectMany(reg => SalesTaxReturns.For(data, reg, period, toCents: false, rules, display).Parts).ToList();
                collected = parts.Sum(p => p.Collected);
                refunded = parts.Sum(p => p.Refunded) + RefundTax(refunds.Where(p => SalesTaxReturns.SaleOf(data, p, invoices).Parts.Count == 0));
                claimed = parts.Sum(p => p.ClaimedBack);
                var shown = SalesTaxRegistrations.Of(data)
                    .SelectMany(reg => SalesTaxReturns.For(data, reg, period, toCents: true, rules, display).Parts).ToList();
                decimal partless = refunded - parts.Sum(p => p.Refunded);
                cents[$"{period.Start:yyyy-MM} quarter collected"] = (shown.Sum(p => p.Collected), parts.Count(p => p.Collected != 0));
                cents[$"{period.Start:yyyy-MM} quarter refunded"] = (shown.Sum(p => p.Refunded) + TaxPartMath.Round(partless),
                    parts.Count(p => p.Refunded != 0) + (partless != 0 ? 1 : 0));
                cents[$"{period.Start:yyyy-MM} quarter claimed back"] = (shown.Sum(p => p.ClaimedBack), parts.Count(p => p.ClaimedBack != 0));
            }
            else
            {
                collected = data.Revenues.Where(r => InPeriod(r.Date)).Sum(r => Shown(r.TaxAmount, r.OriginalCurrency, r.EffectiveTaxAmountUSD, r.Date));
                refunded = RefundTax(refunds);
                claimed = data.Expenses.Where(e => InPeriod(e.Date))
                    .Sum(e => Shown(PurchaseTax.Claimable(e, rule), e.OriginalCurrency, PurchaseTax.ClaimableUSD(e, rule), e.Date));
                cents[$"{period.Start:yyyy-MM} quarter collected"] = (TaxPartMath.Round(collected), 1);
                cents[$"{period.Start:yyyy-MM} quarter refunded"] = (TaxPartMath.Round(refunded), 1);
                cents[$"{period.Start:yyyy-MM} quarter claimed back"] = (TaxPartMath.Round(claimed), 1);
            }

            figures[$"{period.Start:yyyy-MM} quarter collected"] = collected;
            figures[$"{period.Start:yyyy-MM} quarter refunded"] = refunded;
            figures[$"{period.Start:yyyy-MM} quarter claimed back"] = claimed;
        }
    }

    private static IEnumerable<string> PartsThatDoNotAddUp(CompanyData data)
    {
        foreach (var t in data.Revenues.Concat<Transaction>(data.Expenses)
                     .Concat(data.RecurringTransactions.Select(r => r.Template).OfType<Transaction>()))
        {
            if (string.IsNullOrEmpty(t.TaxCodeId))
                yield return $"{t.Id} has no tax code";
            if (TaxPartMath.Tax(t.TaxParts) != t.TaxAmount)
                yield return $"{t.Id}'s parts add up to {TaxPartMath.Tax(t.TaxParts)}, not its tax {t.TaxAmount}";
        }

        foreach (var (id, lines, parts, tax) in data.Invoices.Select(i => (i.Id, i.LineItems, i.TaxParts, i.TaxAmount))
                     .Concat(data.Quotes.Select(q => (q.Id, q.LineItems, q.TaxParts, q.TaxAmount)))
                     .Concat(data.RecurringInvoices.Where(s => s.Template != null)
                         .Select(s => (s.Id, s.Template!.LineItems, s.Template.TaxParts, s.Template.TaxAmount))))
        {
            if (lines.Any(l => string.IsNullOrEmpty(l.TaxCodeId)))
                yield return $"{id} has a line with no tax code";
            if (TaxPartMath.Tax(parts) != tax)
                yield return $"{id}'s parts add up to {TaxPartMath.Tax(parts)}, not its tax {tax}";
        }

        foreach (var r in data.Revenues.Where(r => !string.IsNullOrEmpty(r.InvoiceId) && !r.IsKeptDeposit))
        {
            if (data.GetInvoice(r.InvoiceId!) is { } invoice && TaxPartMath.Tax(invoice.TaxParts) == r.TaxAmount
                && !SameParts(invoice.TaxParts, r.TaxParts))
                yield return $"{r.Id} carries different parts from its invoice {invoice.Id}";
        }
    }

    private static bool SameParts(IReadOnlyList<RecordedTaxPart> a, IReadOnlyList<RecordedTaxPart> b) =>
        a.Select(p => (p.AgencyId, p.PartId, p.Amount)).SequenceEqual(b.Select(p => (p.AgencyId, p.PartId, p.Amount)));
}
