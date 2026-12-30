using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Tax codes the integration imports share.</summary>
public static class IntegrationTaxCodes
{
    /// <summary>The home country's no-tax code from its rules, else the company's own, else a "No tax" code made for it and listed in <paramref name="newCodes"/>.</summary>
    public static string HomeNoTax(CompanyData data, TaxCodeCatalog catalog, SalesTaxRulesService rules, DateTime date, List<TaxCode> newCodes)
    {
        if (rules.For(data.Settings.Company.Country) is { } homeFile && catalog.Resolve($"{homeFile.Country}:none", date) is { } none)
        {
            return none.Id;
        }

        string home = BlocDistanceSales.HomePlace(data, rules).Country;
        if (data.TaxCodes.FirstOrDefault(c => c.Parts.Count == 0 && SameCountry(c.Country, home)
                                              && (c.Id == TaxCodeChooser.CustomNoTaxId || c.Name == TaxCodeChooser.CustomNoTaxName)) is { } own)
        {
            return own.Id;
        }

        if (data.TaxCodes.All(c => c.Id != TaxCodeChooser.CustomNoTaxId))
        {
            var code = new TaxCode
            {
                Id = TaxCodeChooser.CustomNoTaxId,
                Name = TaxCodeChooser.CustomNoTaxName,
                Treatment = TaxTreatment.OutOfScope,
                Country = home
            };
            data.TaxCodes.Add(code);
            newCodes.Add(code);
        }

        return TaxCodeChooser.CustomNoTaxId;
    }

    /// <summary>Takes out the codes an import or scan made that nothing names once its records are gone, and returns whether it took any out.</summary>
    public static bool RemoveUnused(CompanyData data, IEnumerable<TaxCode> made)
    {
        bool removed = false;
        foreach (TaxCode code in made.ToList())
        {
            if (!InUse(data, code.Id))
            {
                removed |= data.TaxCodes.Remove(code);
            }
        }

        return removed;
    }

    /// <summary>Whether a sale, purchase, invoice, quote, recurring template, category or bank rule names the code.</summary>
    public static bool InUse(CompanyData data, string codeId)
    {
        bool Names(Transaction? t) => t != null && (TaxCodeCatalog.Names(t.TaxCodeId, codeId) || t.LineItems.Any(l => TaxCodeCatalog.Names(l.TaxCodeId, codeId)));
        bool LinesName(IEnumerable<LineItem>? lines) => lines?.Any(l => TaxCodeCatalog.Names(l.TaxCodeId, codeId)) == true;

        return data.Revenues.Any(Names)
               || data.Expenses.Any(Names)
               || data.Invoices.Any(i => LinesName(i.LineItems))
               || data.Quotes.Any(q => LinesName(q.LineItems))
               || data.RecurringTransactions.Any(r => Names(r.RevenueTemplate) || Names(r.ExpenseTemplate))
               || data.RecurringInvoices.Any(r => LinesName(r.Template?.LineItems))
               || data.Categories.Any(c => c.TaxCodeId == codeId)
               || data.Settings.BankCategoryRules.Any(r => TaxCodeCatalog.Names(r.TaxCodeId, codeId));
    }

    private static bool SameCountry(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
