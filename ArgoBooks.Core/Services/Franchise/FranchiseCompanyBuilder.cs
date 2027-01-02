using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>What applying a template changed in a company's books, for the notice the location is shown.</summary>
public sealed record TemplateApplied(int CategoriesAdded, int CategoriesMatched, int ProductsAdded, int ProductsRepriced);

/// <summary>Sets up a company from a location's template file: a category for each of the template's accounts, the menu as products, and the link back to head office.</summary>
public static class FranchiseCompanyBuilder
{
    /// <summary>Fills a new company from the template, in place of the starter categories a new company gets.</summary>
    public static void Apply(CompanyData data, TemplateHandOut handOut, DateTime started, string? operatingAs = null)
    {
        Merge(data, handOut, started, operatingAs, existing: null);
        // A category outside head office's accounts would keep its sales out of gross sales, so a new company keeps only the template's.
        data.Categories.RemoveAll(c => c.FranchiseAccount == null && data.Products.All(p => p.CategoryId != c.Id)
                                       && data.Categories.All(child => child.ParentId != c.Id));
        data.InvalidateLookupCaches();
    }

    /// <summary>The company's own top-level categories that sit under none of the template's accounts, whose sales can't be reported until they are moved under one.</summary>
    public static List<string> UnmappedCategories(CompanyData data)
    {
        if (data.Settings.Company.Franchise is not { } link)
            return [];
        var accounts = link.Template.Accounts.Select(a => a.Number).ToHashSet();
        return data.Categories
            .Where(c => c.Type == CategoryType.Revenue && c.ParentId == null && (c.FranchiseAccount == null || !accounts.Contains(c.FranchiseAccount)))
            .Select(c => c.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Brings an existing company onto the template, or onto a newer version of its own: accounts it already has, by number or by name, are kept and locked to their number; the rest are added; menu items are added and head office's fixed prices are updated.</summary>
    public static TemplateApplied ApplyToExisting(CompanyData data, TemplateHandOut handOut, DateTime today)
    {
        var existing = data.Settings.Company.Franchise;
        if (existing != null && existing.Template.Id.Length > 0 && existing.Template.Id != handOut.Template.Id)
            throw new FranchiseFileException("This company already reports to another franchise system.");
        if (existing != null && existing.Location != handOut.Location.Number)
            throw new FranchiseFileException("This template is for another location.");
        if (existing != null && handOut.Template.Version < existing.Template.Version)
            throw new FranchiseFileException("This company already has a newer version of the template.");
        return Merge(data, handOut, existing?.StartedFromTemplate ?? today, existing?.OperatingAs, existing);
    }

    private static TemplateApplied Merge(CompanyData data, TemplateHandOut handOut, DateTime started, string? operatingAs, FranchiseLink? existing)
    {
        var template = handOut.Template;
        var location = handOut.Location;
        var ids = new IdGenerator(data);
        var categories = new Dictionary<string, Category>();
        int added = 0, matched = 0, productsAdded = 0, repriced = 0;
        foreach (var account in template.Accounts)
        {
            var type = account.Kind == FranchiseAccountKind.Sales ? CategoryType.Revenue : CategoryType.Expense;
            var category = data.Categories.FirstOrDefault(c => c.FranchiseAccount == account.Number)
                           ?? data.Categories.FirstOrDefault(c => c.Type == type && c.FranchiseAccount == null && c.ParentId == null
                                                                  && string.Equals(c.Name.Trim(), account.Name, StringComparison.OrdinalIgnoreCase));
            if (category == null)
            {
                category = new Category { Id = ids.NextCategoryId(type), Type = type, Icon = account.Icon };
                data.Categories.Add(category);
                added++;
            }
            else
            {
                matched++;
            }

            category.Name = account.Name;
            category.FranchiseAccount = account.Number;
            category.Description = account.LeftOutBecause ?? category.Description;
            category.TaxCodeId = FranchiseTax.CodeForAccount(template, account, location.Province, started) ?? category.TaxCodeId;
            categories[account.Number] = category;
        }

        foreach (var item in template.Menu)
        {
            if (!categories.TryGetValue(item.AccountNumber, out var category))
                continue;
            var name = item.Size == null ? item.Name : $"{item.Name} {item.Size}";
            var taxCode = template.Account(item.AccountNumber)?.TaxCode;
            var rate = (template.TaxCodes.FirstOrDefault(c => c.Key == taxCode)?.Rates.GetValueOrDefault(location.Province) ?? 0m) / 100m;
            var product = data.Products.FirstOrDefault(p => p.Type == CategoryType.Revenue && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (product == null)
            {
                data.Products.Add(new Product
                {
                    Id = ids.NextProductId(), Name = name, CategoryId = category.Id, Type = CategoryType.Revenue, ItemType = "Product",
                    UnitPrice = item.Price ?? 0m, TaxRate = rate, CreatedAt = started, UpdatedAt = started
                });
                productsAdded++;
                continue;
            }

            product.CategoryId = category.Id;
            product.TaxRate = rate;
            if (!item.PriceMayChange && item.Price is { } fixedPrice && product.UnitPrice != fixedPrice)
            {
                product.UnitPrice = fixedPrice;
                product.UpdatedAt = DateTime.UtcNow;
                repriced++;
            }
        }

        data.Settings.Company.Franchise = new FranchiseLink
        {
            Template = template,
            Location = location.Number,
            LocationName = location.Name,
            OperatingAs = operatingAs,
            Province = location.Province,
            Agreement = location.Agreement,
            ReportKey = location.ReportKey,
            StartedFromTemplate = started,
            Sent = existing?.Sent ?? [],
            Earlier = Earlier(existing, template.Version)
        };
        data.InvalidateLookupCaches();
        return new TemplateApplied(added, matched, productsAdded, repriced);
    }

    /// <summary>The earlier versions a location keeps: those it had, with the one it is leaving, while any sent month was built under it.</summary>
    private static List<FranchiseTerms> Earlier(FranchiseLink? existing, int newVersion)
    {
        if (existing == null)
            return [];
        var earlier = existing.Earlier.Where(t => t.Template.Version != newVersion).ToList();
        if (existing.Template.Version != newVersion && earlier.All(t => t.Template.Version != existing.Template.Version))
            earlier.Add(new FranchiseTerms { Template = existing.Template, Agreement = existing.Agreement });
        var used = existing.Sent.Select(s => s.TemplateVersion).ToHashSet();
        return earlier.Where(t => used.Contains(t.Template.Version)).ToList();
    }
}
