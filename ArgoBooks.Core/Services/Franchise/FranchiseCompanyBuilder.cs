using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Sets up a new company from a location's template file: a category for each of the template's accounts, the menu as products, and the link back to head office.</summary>
public static class FranchiseCompanyBuilder
{
    public static void Apply(CompanyData data, TemplateHandOut handOut, DateTime started, string? operatingAs = null)
    {
        var template = handOut.Template;
        var location = handOut.Location;
        var ids = new IdGenerator(data);
        var categories = new Dictionary<string, Category>();
        foreach (var account in template.Accounts)
        {
            var type = account.Kind == FranchiseAccountKind.Sales ? CategoryType.Revenue : CategoryType.Expense;
            var category = new Category
            {
                Id = ids.NextCategoryId(type), Type = type, Name = account.Name, Icon = account.Icon, FranchiseAccount = account.Number,
                Description = account.LeftOutBecause
            };
            data.Categories.Add(category);
            categories[account.Number] = category;
        }

        foreach (var item in template.Menu)
        {
            if (!categories.TryGetValue(item.AccountNumber, out var category))
                continue;
            var taxCode = template.Account(item.AccountNumber)?.TaxCode;
            data.Products.Add(new Product
            {
                Id = ids.NextProductId(),
                Name = item.Size == null ? item.Name : $"{item.Name} {item.Size}",
                CategoryId = category.Id,
                Type = CategoryType.Revenue,
                ItemType = "Product",
                UnitPrice = item.Price ?? 0m,
                TaxRate = (template.TaxCodes.FirstOrDefault(c => c.Key == taxCode)?.Rates.GetValueOrDefault(location.Province) ?? 0m) / 100m,
                CreatedAt = started,
                UpdatedAt = started
            });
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
            StartedFromTemplate = started
        };
        data.InvalidateLookupCaches();
    }
}
