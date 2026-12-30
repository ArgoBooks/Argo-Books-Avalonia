using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.India;

/// <summary>The interest paid on a late CMP-08 as an expense, with the category and product made for it when the books had none, so the filing's undo takes all of them out.</summary>
public sealed record GstInterestExpense(Expense Expense, Category? NewCategory = null, Product? NewProduct = null)
{
    public void Add(CompanyData data)
    {
        if (NewCategory != null)
            data.Categories.RestoreRecord(NewCategory);
        if (NewProduct != null)
            data.Products.RestoreRecord(NewProduct);
        data.Expenses.RestoreRecord(Expense);
        UsdConversion.Requeue(data, Expense);
    }

    public void Remove(CompanyData data)
    {
        data.Expenses.RemoveRecord(Expense);
        UsdConversion.Set(data, UsdConversion.KeyOf(Expense), null);
        if (NewProduct != null)
            data.Products.RemoveRecord(NewProduct);
        if (NewCategory != null)
            data.Categories.RemoveRecord(NewCategory);
    }
}

/// <summary>Interest under CGST Act s.50(1) on a CMP-08 paid after its due date, which the books keep as an expense beside the tax payment.</summary>
public static class GstInterest
{
    /// <summary>The expense category and product the interest is recorded under.</summary>
    public const string Name = "GST Interest";

    /// <summary>Row 4 of CMP-08 for a payment made on <paramref name="paidOn"/>: interest at the rules file's percent on each head's tax for the days after the due date; 0 for any other return.</summary>
    public static decimal For(CompanyData data, TaxRegistration reg, ScheduledReturn ret, DateTime paidOn, SalesTaxRulesService? rules = null) =>
        ret.Rule.Id == CompositionReturns.Cmp08 && ret.Rule.InterestPercent is > 0m and var percent
            ? CompositionReturns.Statement(data, reg, ret, rules).InterestOn(paidOn, percent).Total
            : 0m;

    /// <summary>The expense for a late CMP-08's interest, dated the day it was paid and not yet in the books, or null when nothing is owed.</summary>
    public static GstInterestExpense? Expense(CompanyData data, TaxRegistration reg, ScheduledReturn ret, GstFilingDetails details, SalesTaxRulesService? rules = null)
    {
        decimal interest = For(data, reg, ret, details.FiledOn, rules);
        if (interest <= 0)
            return null;

        var ids = new IdGenerator(data);
        var category = data.Categories.FirstOrDefault(c => c.Type == CategoryType.Expense && string.Equals(c.Name, Name, StringComparison.OrdinalIgnoreCase));
        Category? newCategory = null;
        if (category == null)
            category = newCategory = new Category { Id = ids.NextCategoryId(CategoryType.Expense), Type = CategoryType.Expense, Name = Name };

        var product = data.Products.FirstOrDefault(p => p.Type == CategoryType.Expense && string.Equals(p.Name, Name, StringComparison.OrdinalIgnoreCase));
        Product? newProduct = null;
        if (product == null)
        {
            product = newProduct = new Product
            {
                Id = ids.NextProductId(), Name = Name, ItemType = "Service", Type = CategoryType.Expense, CategoryId = category.Id, TaxRate = 0m, TrackInventory = false
            };
        }

        var culture = CultureInfo.InvariantCulture;
        string currency = SalesTaxRegistrations.CurrencyOf(data, reg, rules);
        var expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
            Date: details.FiledOn.Date,
            Description: $"Interest on late {ret.Rule.Name}, {ret.PeriodStart.ToString("MMM yyyy", culture)} to {ret.PeriodEnd.ToString("MMM yyyy", culture)}",
            Total: interest,
            CounterpartyId: null,
            Notes: string.IsNullOrWhiteSpace(details.Challan) ? null : $"Challan {details.Challan.Trim()}",
            OriginalCurrency: currency,
            ProductId: product.Id));
        expense.PaymentMethod = MethodOf(details.PaidFrom);
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, expense.Date));
        return new GstInterestExpense(expense, newCategory, newProduct);
    }

    /// <summary>The interest expense recorded with a filed return, so taking the filing back takes it too.</summary>
    public static GstInterestExpense? Of(CompanyData data, GstFiledReturn filed) =>
        filed.InterestExpenseId is { } id && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense ? new GstInterestExpense(expense) : null;

    private static PaymentMethod MethodOf(string? paidFrom) => paidFrom switch
    {
        "Cheque" => PaymentMethod.Check,
        "Credit card" => PaymentMethod.CreditCard,
        "Cash" => PaymentMethod.Cash,
        _ => PaymentMethod.BankTransfer
    };
}
