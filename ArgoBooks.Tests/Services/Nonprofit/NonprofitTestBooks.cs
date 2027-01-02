using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>A small nonprofit's books for the tests: a country, funds, categories and the gifts and costs each test adds.</summary>
internal sealed class NonprofitTestBooks
{
    private readonly Dictionary<string, Product> _products = [];
    private int _records;

    public CompanyData Data { get; }

    public NonprofitBooks Books => Data.Nonprofit ??= new NonprofitBooks();

    public NonprofitSetup Setup => Data.Settings.Company.Nonprofit ??= new NonprofitSetup();

    public Fund General { get; }

    public Fund Restricted { get; }

    public Fund Endowment { get; }

    public NonprofitTestBooks(string country, string currency = "USD", CompanyData? data = null)
    {
        Data = data ?? new CompanyData();
        Data.Settings.Company.Name = "Lakeview Harvest Food Bank";
        Data.Settings.Company.BusinessType = CompanyInfo.Charity;
        Data.Settings.Company.Country = country;
        Data.Settings.Company.Email = "office@lakeview.example";
        Data.Settings.Localization.Currency = currency;
        General = AddFund("FND-001", "General fund", FundKind.Unrestricted);
        Restricted = AddFund("FND-002", "Youth program", FundKind.Restricted);
        Endowment = AddFund("FND-003", "Endowment", FundKind.Endowment);
    }

    public Fund AddFund(string id, string name, FundKind kind, decimal opening = 0)
    {
        var fund = new Fund { Id = id, Name = name, Kind = kind, OpeningBalance = opening, OpeningDate = new DateTime(2026, 1, 1) };
        Books.Funds.Add(fund);
        return fund;
    }

    /// <summary>A category with one product of the same name, since the statements read a record's category from its first item.</summary>
    public Category Category(CategoryType type, string name)
    {
        var category = new Category { Id = $"CAT-{Data.Categories.Count + 1:000}", Name = name, Type = type };
        Data.Categories.Add(category);
        var product = new Product { Id = $"PRD-{Data.Products.Count + 1:000}", Name = name, CategoryId = category.Id, Type = type };
        Data.Products.Add(product);
        _products[category.Id] = product;
        Data.InvalidateLookupCaches();
        return category;
    }

    public Customer Donor(string name, string street = "12 Birch Street", string city = "Saskatoon", string zip = "S7K 1A1", string country = "",
        string email = "")
    {
        var donor = new Customer
        {
            Id = $"CUS-{Data.Customers.Count + 1:000}", Name = name, Email = email,
            Address = new Address { Street = street, City = city, ZipCode = zip, Country = country }
        };
        Data.Customers.Add(donor);
        Data.InvalidateLookupCaches();
        return donor;
    }

    public Revenue Gift(DateTime date, Customer? donor, decimal amount, Category? category = null, decimal advantage = 0, bool nonCash = false,
        Fund? fund = null, string? grantId = null, bool receipted = true)
    {
        var revenue = new Revenue
        {
            Id = $"REV-{date.Year}-{++_records:00000}", CustomerId = donor?.Id, Subtotal = amount,
            Gift = new DonationGift
            {
                Receipted = receipted, AdvantageAmount = advantage, AdvantageDescription = advantage > 0 ? "Dinner" : null, IsNonCash = nonCash,
                PropertyDescription = nonCash ? "Two-door refrigerator" : null
            }
        };
        Fill(revenue, date, amount, category, fund);
        revenue.GrantId = grantId;
        Data.Revenues.Add(revenue);
        return revenue;
    }

    public Revenue Income(DateTime date, decimal amount, Category category, Fund? fund = null, string? grantId = null)
    {
        var revenue = new Revenue { Id = $"REV-{date.Year}-{++_records:00000}", Subtotal = amount };
        Fill(revenue, date, amount, category, fund);
        revenue.GrantId = grantId;
        Data.Revenues.Add(revenue);
        return revenue;
    }

    public Expense Cost(DateTime date, decimal amount, Category category, Fund? fund = null)
    {
        var expense = new Expense { Id = $"PUR-{date.Year}-{++_records:00000}", PaidDate = date };
        Fill(expense, date, amount, category, fund);
        Data.Expenses.Add(expense);
        return expense;
    }

    public void Split(Category category, decimal management, decimal fundraising, bool eventCost = false) =>
        Setup.Functions.Add(new ExpenseFunctionSplit
        {
            CategoryId = category.Id, ProgramPercent = 100 - management - fundraising, ManagementPercent = management,
            FundraisingPercent = fundraising, IsEventDirectCost = eventCost
        });

    private void Fill(Transaction record, DateTime date, decimal amount, Category? category, Fund? fund)
    {
        record.Date = date;
        record.Description = "Test record";
        if (category != null)
            record.LineItems = [new LineItem { ProductId = _products[category.Id].Id, Description = category.Name, Quantity = 1, UnitPrice = amount }];
        record.UnitPrice = amount;
        record.Amount = amount;
        record.Total = amount;
        record.TotalUSD = amount;
        record.OriginalCurrency = Data.Settings.Localization.Currency;
        record.FundId = fund?.Id;
    }
}
