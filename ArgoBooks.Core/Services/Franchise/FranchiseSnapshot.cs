using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>The records a franchise step can add, remove or change, held so undo and redo can put them back exactly.</summary>
public sealed class FranchiseSnapshot
{
    private readonly List<Invoice> _invoices;
    private readonly List<Revenue> _revenues;
    private readonly List<Payment> _payments;
    private readonly List<Expense> _expenses;
    private readonly string _customers;
    private readonly string _suppliers;
    private readonly string _categories;
    private readonly string _products;
    private readonly string? _books;
    private readonly string? _link;
    private readonly Dictionary<string, string> _invoiceStates;
    private readonly Dictionary<string, string> _revenueStates = [];

    private FranchiseSnapshot(CompanyData data)
    {
        _invoices = [.. data.Invoices];
        _revenues = [.. data.Revenues];
        _payments = [.. data.Payments];
        _expenses = [.. data.Expenses];
        _customers = Json(data.Customers);
        _suppliers = Json(data.Suppliers);
        _categories = Json(data.Categories);
        _products = Json(data.Products);
        _books = data.Franchise == null ? null : Json(data.Franchise);
        _link = data.Settings.Company.Franchise == null ? null : Json(data.Settings.Company.Franchise);
        // Paying or returning a debit changes the invoice and its revenue in place, so both are held whole as well.
        _invoiceStates = FranchiseInvoices(data).ToDictionary(i => i.Id, Json);
        foreach (var revenue in data.Revenues.Where(r => r.InvoiceId != null && _invoiceStates.ContainsKey(r.InvoiceId)))
            _revenueStates[revenue.Id] = Json(revenue);
    }

    public static FranchiseSnapshot Take(CompanyData data) => new(data);

    public void Restore(CompanyData data)
    {
        Replace(data.Invoices, _invoices);
        Replace(data.Revenues, _revenues);
        Replace(data.Payments, _payments);
        Replace(data.Expenses, _expenses);
        Replace(data.Customers, Read<List<Customer>>(_customers));
        Replace(data.Suppliers, Read<List<Supplier>>(_suppliers));
        Replace(data.Categories, Read<List<Category>>(_categories));
        Replace(data.Products, Read<List<Product>>(_products));
        data.Franchise = _books == null ? null : Read<FranchiseBooks>(_books);
        data.Settings.Company.Franchise = _link == null ? null : Read<FranchiseLink>(_link);
        for (var i = 0; i < data.Invoices.Count; i++)
        {
            if (_invoiceStates.TryGetValue(data.Invoices[i].Id, out var held))
                data.Invoices[i] = Read<Invoice>(held);
        }
        for (var i = 0; i < data.Revenues.Count; i++)
        {
            if (_revenueStates.TryGetValue(data.Revenues[i].Id, out var held))
                data.Revenues[i] = Read<Revenue>(held);
        }
        data.InvalidateLookupCaches();
        data.MarkAsModified();
    }

    private static IEnumerable<Invoice> FranchiseInvoices(CompanyData data)
    {
        if (data.Franchise is not { } books)
            return [];
        var ids = books.Reports.SelectMany(r => r.AdjustmentInvoiceIds.Append(r.InvoiceId)).OfType<string>().ToHashSet();
        return data.Invoices.Where(i => ids.Contains(i.Id));
    }

    private static void Replace<T>(List<T> into, List<T> from)
    {
        into.Clear();
        into.AddRange(from);
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, FileService.JsonOptions);

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, FileService.JsonOptions)!;
}
