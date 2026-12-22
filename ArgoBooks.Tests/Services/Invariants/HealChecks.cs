using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>Moves a copy of the company to each place the tax code update treats differently, runs the update, and checks no amount it reports moved.</summary>
internal static class HealChecks
{
    private static readonly (string Country, string? Province)[] Places =
    [
        ("Canada", "AB"), ("Canada", "British Columbia"), ("Canada", "MB"), ("Canada", "NB"), ("Canada", "NL"),
        ("Canada", "NT"), ("Canada", "NS"), ("Canada", "NU"), ("Canada", "Ontario"), ("Canada", "PE"),
        ("Canada", "Quebec"), ("Canada", "SK"), ("Canada", "YT"),
        ("United States", "TX"), ("United States", "California"),
        ("United Kingdom", null), ("Egypt", null)
    ];

    public static async Task<List<string>> Run(RandomCompany company)
    {
        var failures = new List<string>();
        var service = new FileService(new CompressionService(), new FooterService());
        var folder = TestTempFolder.New("argo-heal-");
        Directory.CreateDirectory(folder);
        var rules = SalesTaxTestRules.Service("CA");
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

                var before = Figures(data, rules);
                TaxCodeHeal.HealIfNeeded(data, rules);
                var after = Figures(data, rules);

                var place = province == null ? country : $"{country} {province}";
                failures.AddRange(before.Where(b => after[b.Key] != b.Value)
                    .Select(b => $"{place}: {b.Key} was {b.Value} and is {after[b.Key]} after the update"));
                failures.AddRange(PartsThatDoNotAddUp(data).Select(f => $"{place}: {f}"));
            }
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }

        return failures;
    }

    /// <summary>Every amount the update must leave alone, the claimable tax to the cent as the brief sets it.</summary>
    private static Dictionary<string, decimal> Figures(CompanyData data, SalesTaxRulesService rules)
    {
        var figures = new Dictionary<string, decimal>();
        var rule = PurchaseTax.RuleFor(data, rules);
        foreach (var r in data.Revenues)
        {
            figures[$"revenue {r.Id} tax"] = r.TaxAmount;
            figures[$"revenue {r.Id} total"] = r.Total;
        }
        foreach (var e in data.Expenses)
        {
            figures[$"expense {e.Id} tax"] = e.TaxAmount;
            figures[$"expense {e.Id} total"] = e.Total;
            figures[$"expense {e.Id} claimable"] = TaxPartMath.Round(PurchaseTax.Claimable(e, rule));
        }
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
