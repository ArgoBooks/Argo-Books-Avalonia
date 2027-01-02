using ArgoBooks.Core.Services.AccountantExports;

namespace ArgoBooks.Core.Services;

public partial class AccountingReportDataService
{
    /// <summary>The Trial Balance's accounts for the report's range in <paramref name="currency"/>, or null while a rate a figure needs is missing.</summary>
    public IReadOnlyList<BookAccount>? BookAccountsIn(string currency)
    {
        if (companyData == null)
            return [];

        var end = EndDateForValuation;
        if (DisplayCurrency.Resolve(currency, DisplayCurrency.ReportDates(companyData, end).Where(d => d.Date <= end)) != currency)
            return null;

        return new AccountingReportDataService(companyData, filters, _translationProvider) { _displayCode = currency, SalesTaxRules = SalesTaxRules }
            .BookAccounts();
    }

    private List<BookAccount>? BookAccounts()
    {
        var b = BalancesAtEnd();
        var income = IncomeInRange();
        if (b.CashPending || b.AssetsPending || b.PayrollPending || b.SalesTaxPaidPending || b.UnregisteredTaxPending || b.LoansPending
            || b.OwnerMoneyPending || b.SupplierTdsPending || b.SalesTcsPending || b.EarningsPending
            || income.AssetsPending || income.PayrollPending || income.CostPending || income.BadDebtsPending)
            return null;

        var accounts = new List<BookAccount>();
        void Add(string key, string name, BookAccountKind kind, decimal balance)
        {
            if (Math.Round(balance, 2, MidpointRounding.AwayFromZero) != 0)
                accounts.Add(new BookAccount(key, name, kind, balance));
        }

        var t = GetAccountingTerms();
        Add(BookAccountKeys.Cash, "Cash", BookAccountKind.Asset, b.Cash);
        Add(BookAccountKeys.Receivables, t.AccountsReceivable, BookAccountKind.Asset, b.AccountsReceivable);
        Add(BookAccountKeys.Inventory, "Inventory", BookAccountKind.Asset, b.InventoryValue);
        Add(BookAccountKeys.FixedAssets, "Property and Equipment", BookAccountKind.Asset, b.FixedAssetCost);
        Add(BookAccountKeys.AccumulatedDepreciation, "Accumulated Depreciation", BookAccountKind.Asset, -b.AccumulatedDepreciation);

        Add(BookAccountKeys.Payables, t.AccountsPayable, BookAccountKind.Liability, -b.AccountsPayable);
        Add(BookAccountKeys.SalesTaxOwed, t.TaxPayableLabel, BookAccountKind.Liability, -b.SalesTaxPayable);
        Add(BookAccountKeys.UnregisteredTax, "Tax collected for places you're not registered in", BookAccountKind.Liability, -b.UnregisteredSalesTax);
        Add(BookAccountKeys.SecurityDeposits, "Security Deposits", BookAccountKind.Liability, -b.SecurityDeposits);
        Add(BookAccountKeys.PayrollOwing, "Payroll Remittances Owing", BookAccountKind.Liability, -b.PayrollOwing);
        Add(BookAccountKeys.TdsOwed, "TDS Payable", BookAccountKind.Liability, -b.SupplierTdsOwed);
        Add(BookAccountKeys.TcsOwed, "TCS Payable", BookAccountKind.Liability, -b.SalesTcsOwed);
        Add(BookAccountKeys.Loans, "Loans", BookAccountKind.Liability, -b.Loans);

        Add(BookAccountKeys.OpeningBalance, "Opening Balance", BookAccountKind.Equity, -b.OpeningCash);
        Add(BookAccountKeys.OwnerContributions, "Owner Contributions", BookAccountKind.Equity, -b.OwnerContributions);
        Add(BookAccountKeys.OwnerDraws, "Owner Draws", BookAccountKind.Equity, b.OwnerDraws);
        Add(BookAccountKeys.OwnersEquity, "Owner's Equity", BookAccountKind.Equity, -b.OwnersEquity);
        Add(BookAccountKeys.RetainedEarnings, "Retained Earnings at Start of Period", BookAccountKind.Equity, income.NetIncome - b.RetainedEarnings);

        foreach (var (id, amount) in RevenueByCategoryId().OrderBy(r => CategoryNameOf(r.Key), StringComparer.CurrentCultureIgnoreCase))
            Add(BookAccountKeys.Revenue(id), CategoryNameOf(id), BookAccountKind.Revenue, -amount);
        Add(BookAccountKeys.Refunds, "Refunds", BookAccountKind.Revenue, income.Refunds);
        Add(BookAccountKeys.SalesTaxKept, "Sales tax kept", BookAccountKind.Revenue, -income.KeptByMethod.Values.Sum());
        Add(BookAccountKeys.AssetDisposals, income.GainOnDisposal > 0 ? "Gain on Sale of Assets" : "Loss on Sale of Assets", BookAccountKind.Revenue, -income.GainOnDisposal);

        Add(BookAccountKeys.CostOfGoodsSold, "Cost of Goods Sold", BookAccountKind.CostOfSales, income.CostOfGoods);
        foreach (var (id, amount) in ExpenseByCategoryId(income).OrderBy(e => CategoryNameOf(e.Key), StringComparer.CurrentCultureIgnoreCase))
            Add(BookAccountKeys.Expense(id), CategoryNameOf(id), BookAccountKind.Expense, amount);
        Add(BookAccountKeys.Wages, "Wages and Salaries", BookAccountKind.Expense, income.Wages);
        Add(BookAccountKeys.EmployerContributions, "Employer Payroll Contributions", BookAccountKind.Expense, income.EmployerContributions);
        Add(BookAccountKeys.Depreciation, "Depreciation", BookAccountKind.Expense, income.Depreciation);
        Add(BookAccountKeys.BadDebts, "Bad Debts", BookAccountKind.Expense, income.BadDebts);
        return accounts;
    }

    private string CategoryNameOf(string categoryId) =>
        companyData?.GetCategory(categoryId)?.Name is { Length: > 0 } name ? name : "Uncategorized";

    /// <summary>The Income Statement's revenue by category, keyed by the category's id instead of its name.</summary>
    private Dictionary<string, decimal> RevenueByCategoryId()
    {
        var result = new Dictionary<string, decimal>();
        foreach (var revenue in companyData!.Revenues.Where(r => IsInDateRange(r.Date)))
        {
            var allocation = LineAllocation.Allocate(revenue, LineAllocationBasis.PreTax, ToDisplay);
            if (!allocation.IsSplit)
            {
                result[""] = result.GetValueOrDefault("") + allocation.UnallocatedUSD;
                continue;
            }

            foreach (var (line, amount) in allocation.Shares)
            {
                var id = GetCategoryIdForProduct(line.ProductId);
                result[id] = result.GetValueOrDefault(id) + amount;
            }
        }
        return result;
    }

    /// <summary>The Income Statement's expenses by category id, with pay-run mileage and tips under the categories they are filed in.</summary>
    private Dictionary<string, decimal> ExpenseByCategoryId(IncomeFigures income)
    {
        var byId = GroupExpensesByCategory(IncomeExpenses(), GetCategoryIdForProduct, "");
        if (income.PayRunMileage != 0m)
        {
            var mileageId = MileageCategory()?.Id ?? "";
            byId[mileageId] = byId.GetValueOrDefault(mileageId) + income.PayRunMileage;
        }
        if (income.PayRunTips != 0m)
        {
            var tipsId = TipsCategory()?.Id ?? "";
            byId[tipsId] = byId.GetValueOrDefault(tipsId) + income.PayRunTips;
        }
        return byId;
    }
}
