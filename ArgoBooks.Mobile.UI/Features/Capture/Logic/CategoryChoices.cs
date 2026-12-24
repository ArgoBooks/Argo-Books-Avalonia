using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Logic;

/// <summary>A product to file the item under; its category is the category the computer books it in.</summary>
public sealed record CategoryChoice(string ProductId, string ProductName, string CategoryName)
{
    /// <summary>"Meals and Entertainment · Client Lunch", or just the name when the product is named after its category.</summary>
    public string Display => string.Equals(ProductName, CategoryName, StringComparison.OrdinalIgnoreCase) ? CategoryName : $"{CategoryName} · {ProductName}";
}

public sealed record CategoryGroup(string Name, IReadOnlyList<CategoryChoice> Choices);

public static class CategoryChoices
{
    /// <summary>Active products of the kind, grouped under their categories in name order.</summary>
    public static IReadOnlyList<CategoryGroup> Groups(PhoneSnapshot? books, bool expense, string? search = null)
    {
        var all = All(books, expense);
        var words = (search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all
            .Where(c => words.All(w => c.ProductName.Contains(w, StringComparison.OrdinalIgnoreCase) || c.CategoryName.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(c => c.CategoryName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CategoryGroup(g.Key, g.OrderBy(c => c.ProductName, StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();
    }

    public static IReadOnlyList<CategoryChoice> All(PhoneSnapshot? books, bool expense)
    {
        if (books is null)
            return [];
        var type = expense ? "Expense" : "Revenue";
        return books.Lists.Products
            .Where(p => string.Equals(p.Type, type, StringComparison.OrdinalIgnoreCase) && !string.Equals(p.Status, "Inactive", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(p.Status, "Discontinued", StringComparison.OrdinalIgnoreCase))
            .Select(p => new CategoryChoice(p.Id, p.Name, string.IsNullOrWhiteSpace(p.CategoryName) ? "Other" : p.CategoryName))
            .ToList();
    }

    public static CategoryChoice? Find(PhoneSnapshot? books, string? productId) =>
        productId is null ? null : books?.Lists.Products.FirstOrDefault(p => p.Id == productId) is { } p
            ? new CategoryChoice(p.Id, p.Name, string.IsNullOrWhiteSpace(p.CategoryName) ? "Other" : p.CategoryName)
            : null;

    /// <summary>The products used most recently for this kind, newest first, for the top of the picker.</summary>
    public static IReadOnlyList<CategoryChoice> Recent(PhoneSnapshot? books, bool expense, int count = 3)
    {
        if (books is null)
            return [];
        var kind = expense ? SnapTransactionKind.Expense : SnapTransactionKind.Revenue;
        var choices = All(books, expense).ToDictionary(c => c.ProductId, StringComparer.Ordinal);
        return books.Lists.Transactions
            .Where(t => t.Kind == kind)
            .OrderByDescending(t => t.Date)
            .SelectMany(t => t.Lines.Select(l => l.ProductId))
            .Where(id => id is not null && choices.ContainsKey(id))
            .Distinct()
            .Take(count)
            .Select(id => choices[id!])
            .ToList();
    }
}
