using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Writes each Steam day as a sale per game with its refunds and Steam's share, replacing what an earlier sync wrote for that day.</summary>
public class SteamImporter(SalesTaxRulesService? rules = null)
{
    public const string CustomerName = "Steam";
    public const string SupplierName = "Steam";
    public const string SalesCategoryName = "Steam sales";
    public const string InGameCategoryName = "Steam in-game purchases";
    public const string FeeDescription = "Steam revenue share";
    public const string RefundDescription = "Steam refunds";

    private const string ReferencePrefix = "STEAM-";
    private const string Currency = "USD";

    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;

    private sealed class TakenIds(CompanyData data)
    {
        public readonly HashSet<string> Customers = IdGenerator.TakenSet(data.Customers.Select(c => c.Id));
        public readonly HashSet<string> Suppliers = IdGenerator.TakenSet(data.Suppliers.Select(s => s.Id));
        public readonly HashSet<string> Products = IdGenerator.TakenSet(data.Products.Select(p => p.Id));
        public readonly HashSet<string> Expenses = IdGenerator.TakenSet(data.Expenses.Select(e => e.Id));
        public readonly HashSet<string> Revenues = IdGenerator.TakenSet(data.Revenues.Select(r => r.Id));
        public readonly HashSet<string> Returns = IdGenerator.TakenSet(data.Returns.Select(r => r.Id));
    }

    private TakenIds _taken = null!;
    private TaxCodeCatalog _catalog = null!;
    private string? _customerId;
    private string? _supplierId;
    private readonly Dictionary<SteamRevenueKind, string> _categoryIds = [];

    public void Import(CompanyData data, IReadOnlyList<SteamDay> days, SteamImportCreation creation)
    {
        _taken = new TakenIds(data);
        _catalog = new TaxCodeCatalog(data, _rules);
        _customerId = null;
        _supplierId = null;
        _categoryIds.Clear();

        foreach (var day in days)
        {
            var removedIds = ReplaceDay(data, day.Date, creation);
            foreach (var game in day.Games)
                ImportGame(data, day.Date, game, removedIds, creation);
        }

        if (creation.AnyCreated) data.MarkAsModified();
    }

    /// <summary>Whether the Steam sync wrote the record, as against one that only carries a Steam-like reference.</summary>
    public static bool IsSteamRecord(Transaction t) =>
        t.ReferenceNumber.StartsWith(ReferencePrefix, StringComparison.Ordinal)
        && (t.ImportSource == ImportTracking.Steam || t.Notes == ImportTracking.SteamNote);

    /// <summary>The Steam sync's revenues and expenses for the day and the returns on those revenues.</summary>
    public static (List<Revenue> Revenues, List<Expense> Expenses, List<Return> Returns) RecordsOn(CompanyData data, DateTime date)
    {
        var prefix = SteamDayBuilder.DayPrefix(date);
        bool OnDay(Transaction t) => IsSteamRecord(t) && t.ReferenceNumber.StartsWith(prefix, StringComparison.Ordinal);

        var revenues = data.Revenues.Where(OnDay).ToList();
        var revenueIds = revenues.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var expenses = data.Expenses.Where(OnDay).ToList();
        var returns = data.Returns.Where(r => r.ReturnType != "Expense" && revenueIds.Contains(r.OriginalTransactionId)).ToList();
        return (revenues, expenses, returns);
    }

    /// <summary>Takes the day's earlier Steam records out and returns each removed revenue's id by its reference.</summary>
    private static Dictionary<string, string> ReplaceDay(CompanyData data, DateTime date, SteamImportCreation creation)
    {
        var (revenues, expenses, returns) = RecordsOn(data, date);
        if (revenues.Count == 0 && expenses.Count == 0)
            return [];

        creation.UpdatedDays++;
        creation.Replace(data, revenues, expenses, returns);

        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var revenue in revenues)
            ids.TryAdd(revenue.ReferenceNumber, revenue.Id);
        return ids;
    }

    private void ImportGame(CompanyData data, DateTime date, SteamGameDay game, Dictionary<string, string> removedIds, SteamImportCreation creation)
    {
        Revenue? revenue = null;
        if (game.Sales > 0)
            revenue = AddRevenue(data, date, game, removedIds, creation);

        if (game.Refunds > 0)
        {
            if (revenue != null && game.Refunds <= game.Sales)
                AddReturn(data, date, game, revenue, creation);
            else
                AddExpense(data, date, game, $"{RefundDescription}: {game.GameName}", game.Refunds, creation);
        }

        // On a day with more refunds than sales Steam gives its share back, which is recorded as a credit below zero.
        if (game.Fee != 0)
            AddExpense(data, date, game, $"{FeeDescription}: {game.GameName}", game.Fee, creation);
    }

    private Revenue AddRevenue(CompanyData data, DateTime date, SteamGameDay game, Dictionary<string, string> removedIds, SteamImportCreation creation)
    {
        // Valve sells the game and pays the tax on it, so the sale carries none and has no place of supply.
        var codeId = IntegrationTaxCodes.HomeNoTax(data, _catalog, _rules, date, creation.TaxCodes);
        var lines = game.Lines.Select(line => new LineItem
        {
            ProductId = ResolveProduct(data, line.Name, game.Kind, creation),
            Description = string.Format(CultureInfo.InvariantCulture, "{0} ({1} sold)", line.Name, line.UnitsSold),
            Quantity = 1,
            UnitPrice = line.Sales,
            TaxRate = 0,
            TaxCodeId = codeId
        }).ToList();

        var revenue = new Revenue
        {
            // Reusing the replaced sale's id keeps anything that points at the sale pointing at it.
            Id = removedIds.TryGetValue(game.Reference, out var id) ? id : new IdGenerator(data).NextRevenueId(date, _taken.Revenues),
            Date = date,
            Description = $"{CategoryName(game.Kind)}: {game.GameName}",
            CustomerId = ResolveCustomer(data, creation),
            LineItems = lines,
            Quantity = 1,
            UnitPrice = game.Sales,
            Amount = game.Sales,
            Subtotal = game.Sales,
            TaxAmount = 0,
            TaxRate = 0,
            TaxCodeId = codeId,
            TaxParts = [],
            SupplyPlace = null,
            Total = game.Sales,
            ReferenceNumber = game.Reference,
            Notes = ImportTracking.SteamNote,
            ImportSource = ImportTracking.Steam,
            OriginalCurrency = Currency,
            PaymentStatus = RevenuePaymentStatus.Paid
        };
        UsdConversion.Apply(data, revenue, UsdConversion.CachedRate(Currency, date));
        data.Revenues.Add(revenue);
        creation.Revenues.Add(revenue);
        return revenue;
    }

    private void AddReturn(CompanyData data, DateTime date, SteamGameDay game, Revenue revenue, SteamImportCreation creation)
    {
        var ret = new Return
        {
            Id = new IdGenerator(data).NextReturnId(_taken.Returns),
            OriginalTransactionId = revenue.Id,
            ReturnType = "Customer",
            CustomerId = revenue.CustomerId ?? string.Empty,
            ReturnDate = date,
            RefundAmount = game.Refunds,
            RefundTax = 0m,
            Status = ReturnStatus.Completed,
            Notes = $"{RefundDescription} {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
        };
        // Refunds as large as the day's sales take back every line, so the sale reads as returned in full.
        if (game.Refunds >= revenue.Total)
            ret.Items = TransactionReturns.LinesOf(data, revenue)
                .Where(l => l.Remaining > 0)
                .Select(l => new ReturnItem { ProductId = l.Item.ProductId ?? "", Quantity = l.Remaining, LineIndex = l.Index })
                .ToList();
        data.Returns.Add(ret);
        ReturnRefunds.Record(data, ret);
        creation.Returns.Add(ret);
    }

    private void AddExpense(CompanyData data, DateTime date, SteamGameDay game, string description, decimal amount, SteamImportCreation creation)
    {
        var expense = new Expense
        {
            Id = new IdGenerator(data).NextExpenseId(date, _taken.Expenses),
            Date = date,
            Description = description,
            SupplierId = ResolveSupplier(data, creation),
            Quantity = 1,
            UnitPrice = amount,
            Amount = amount,
            Total = amount,
            ReferenceNumber = game.Reference,
            Notes = ImportTracking.SteamNote,
            ImportSource = ImportTracking.Steam,
            OriginalCurrency = Currency
        };
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(Currency, date));
        data.Expenses.Add(expense);
        creation.Expenses.Add(expense);
    }

    private static string CategoryName(SteamRevenueKind kind) =>
        kind == SteamRevenueKind.InGamePurchases ? InGameCategoryName : SalesCategoryName;

    private string ResolveCustomer(CompanyData data, SteamImportCreation creation)
    {
        if (_customerId != null) return _customerId;

        if (ImportLookup.FindCustomer(data, null, CustomerName) is { } existing) return _customerId = existing.Id;

        var customer = new Customer { Id = new IdGenerator(data).NextCustomerId(_taken.Customers), Name = CustomerName };
        data.Customers.Add(customer);
        creation.Entities.Add(customer);
        return _customerId = customer.Id;
    }

    private string ResolveSupplier(CompanyData data, SteamImportCreation creation)
    {
        if (_supplierId != null) return _supplierId;

        if (ImportLookup.FindSupplier(data, null, SupplierName) is { } existing) return _supplierId = existing.Id;

        var supplier = new Supplier { Id = new IdGenerator(data).NextSupplierId(_taken.Suppliers), Name = SupplierName };
        data.Suppliers.Add(supplier);
        creation.Entities.Add(supplier);
        return _supplierId = supplier.Id;
    }

    private string ResolveProduct(CompanyData data, string name, SteamRevenueKind kind, SteamImportCreation creation)
    {
        if (ImportLookup.FindProduct(data, name, CategoryType.Revenue) is { } existing) return existing.Id;

        var product = new Product
        {
            Id = new IdGenerator(data).NextProductId(_taken.Products),
            Name = name,
            CategoryId = ResolveCategory(data, kind, creation),
            Type = CategoryType.Revenue,
            ItemType = "Product",
            TrackInventory = false
        };
        data.Products.Add(product);
        creation.Entities.Add(product);
        return product.Id;
    }

    private string ResolveCategory(CompanyData data, SteamRevenueKind kind, SteamImportCreation creation)
    {
        if (_categoryIds.TryGetValue(kind, out var cached)) return cached;

        var category = ImportLookup.FindOrCreateCategory(data, CategoryType.Revenue, CategoryName(kind), out var created);
        if (created) creation.Entities.Add(category);
        return _categoryIds[kind] = category.Id;
    }
}
