using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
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

    /// <summary>Takes out the codes an import made that no sale, purchase, invoice or quote uses once its records are gone.</summary>
    public static void RemoveUnused(CompanyData data, IEnumerable<TaxCode> made)
    {
        foreach (TaxCode code in made)
        {
            bool used = data.Revenues.Any(r => r.TaxCodeId == code.Id)
                        || data.Expenses.Any(e => e.TaxCodeId == code.Id)
                        || data.Invoices.Any(i => i.LineItems.Any(l => l.TaxCodeId == code.Id))
                        || data.Quotes.Any(q => q.LineItems.Any(l => l.TaxCodeId == code.Id));
            if (!used)
            {
                data.TaxCodes.Remove(code);
            }
        }
    }

    private static bool SameCountry(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
