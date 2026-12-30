using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>The shop's December 2026 as GSTR-3B sees it (S20): section 3's sales, the two reverse-charge purchases, the 13 supplier purchases with December's GSTR-2B imported, and ₹8,400 of exempt purchases.</summary>
internal static class SampleGstr3b
{
    public static Gstr3bModalViewModel Window()
    {
        var data = December();
        var reg = IndiaCompany.GstRegistration(data)!;
        var entry = GstReturnList.For(data, reg, new DateTime(2026, 4, 1), IndiaSampleViewModel.Today, SalesTaxRulesService.Shared, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == Gstr3b.ReturnId && e.Return.PeriodStart == new DateTime(2026, 12, 1));
        var window = new Gstr3bModalViewModel(() => data, SalesTaxRulesService.Shared, () => true, _ => Task.FromResult<string?>(null), _ => { }, _ => { });
        window.Open(entry);
        return window;
    }

    private static CompanyData December()
    {
        var data = SampleGstReturns.WithDecemberPurchases(SampleGstr1.December(), imported: true);
        data.Suppliers.Add(new Supplier { Id = "SUP-LANDLORD", Name = "Suresh Bhosale", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.ShopRent } });
        data.Suppliers.Add(new Supplier { Id = "SUP-ADVOCATE", Name = "Adv. Kiran Pawar", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.LegalServices } });
        ReverseCharge(data, "EXP-SI-1", "SUP-LANDLORD", "Shop rent, December", 45_000m);
        ReverseCharge(data, "EXP-SI-2", "SUP-ADVOCATE", "Legal fees", 15_000m);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-FLOWERS", Date = new DateTime(2026, 12, 20), Description = "Fresh flowers for the showroom", OriginalCurrency = "INR",
            Amount = 8_400m, Total = 8_400m, TotalUSD = 8_400m, TaxCodeId = "IN:exempt"
        });
        return data;
    }

    /// <summary>Makes one of December's self-invoiced purchases a reverse-charge purchase at 18%.</summary>
    private static void ReverseCharge(CompanyData data, string expenseId, string supplierId, string description, decimal amount)
    {
        var expense = data.Expenses.Single(e => e.Id == expenseId);
        expense.SupplierId = supplierId;
        expense.Description = description;
        expense.TaxCodeId = "IN:reverse-charge-cgst-sgst";
        expense.TaxParts = TaxPartMath.Compute(new TaxCodeCatalog(data, SalesTaxRulesService.Shared).Resolve(expense.TaxCodeId, expense.Date)!, amount, amountIncludesTax: false);
        expense.Amount = amount;
        expense.Total = amount;
        expense.TotalUSD = amount;
    }
}
