using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>The tax code catalog and chooser one import shares across all its records, so a large file is not slowed by building them for every row.</summary>
public sealed class ImportTaxContext
{
    public ImportTaxContext(CompanyData data, SalesTaxRulesService? rules = null, List<TaxCode>? newCodes = null)
    {
        Data = data;
        Rules = rules ?? SalesTaxRulesService.Shared;
        Catalog = new TaxCodeCatalog(data, Rules);
        Chooser = new TaxCodeChooser(data, Catalog, Rules);
        NewCodes = newCodes ?? [];
    }

    public ImportTaxContext(CompanyData data, TaxCodeCatalog catalog, TaxCodeChooser chooser, SalesTaxRulesService rules, List<TaxCode> newCodes)
    {
        Data = data;
        Rules = rules;
        Catalog = catalog;
        Chooser = chooser;
        NewCodes = newCodes;
    }

    public CompanyData Data { get; }

    public SalesTaxRulesService Rules { get; }

    public TaxCodeCatalog Catalog { get; }

    public TaxCodeChooser Chooser { get; }

    /// <summary>The no-tax codes the import made for a home country with no rules.</summary>
    public List<TaxCode> NewCodes { get; }
}
