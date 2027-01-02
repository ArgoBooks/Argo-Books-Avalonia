using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>One buyer's or seller's line in a month's RELIEF file, with the purchase split BIR asks for.</summary>
public sealed record BirReliefLine(string Tin, string RegisteredName, string LastName, string FirstName, string MiddleName, string Address1, string Address2,
    decimal Exempt, decimal ZeroRated, decimal Taxable, decimal Services, decimal CapitalGoods, decimal OtherGoods, decimal Vat);

// Layout as BIR RELIEF 2.3's data entry module writes it (https://bir-cdn.bir.gov.ph/local/pdf/BIRReliefv2.3.zip); file names from RMO 4-2003 Annex A-3 (https://bir-cdn.bir.gov.ph/BIR/pdf/3223Microsoft%20PowerPoint%20-%20Annex%20A-3%20JobAid%20(RMO%204-03).pdf)
/// <summary>The quarterly Summary List of Sales and Purchases as the .dat files BIR RELIEF makes: a sales and a purchases file for each month.</summary>
public static class BirRelief
{
    public static string FileName(CompanyData data, char kind, DateTime month) => $"{BirDat.CompanyTin(data)}{kind}{month:MMyyyy}.DAT";

    /// <summary>The month's sales, one line for each buyer, in the order RELIEF sorts them, with credit notes and refunds taken off, in pesos.</summary>
    public static IReadOnlyList<BirReliefLine> Sales(CompanyData data, DateTime month)
    {
        var books = new BirBooks(data, month, month.AddMonths(1).AddDays(-1));
        var lines = books.Sales.Select(row =>
        {
            Customer? customer = data.GetCustomer(row.PartyId ?? string.Empty);
            (string registered, string last, string first, string middle) = NameOf(customer?.CompanyName, customer?.Name);
            return new BirReliefLine(BirDat.NineDigits(customer?.TaxNumber), registered, last, first, middle,
                BirDat.Clean(customer?.Address.Street, 30), BirDat.Clean(Join(customer?.Address.City, customer?.Address.ZipCode), 30),
                row.Exempt, row.ZeroRated, row.Vatable, 0m, 0m, 0m, row.Vat);
        });
        return Combine(lines);
    }

    /// <summary>The month's purchases, one line for each seller, split into services, capital goods and other goods.</summary>
    public static IReadOnlyList<BirReliefLine> Purchases(CompanyData data, DateTime month)
    {
        DateTime end = month.AddMonths(1).AddDays(-1);
        var assetBills = data.Assets.Select(a => a.ExpenseId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var pesos = new BirPesos();
        var lines = PurchasesIn(data, month, end)
            .Select(e =>
            {
                Supplier? supplier = data.GetSupplier(e.SupplierId ?? string.Empty);
                decimal vat = pesos.Of(e, e.TaxAmount);
                decimal net = pesos.Of(e, e.Total) - vat;
                decimal capital = vat != 0 && assetBills.Contains(e.Id) ? net : 0m;
                decimal goods = vat != 0 && capital == 0 ? BirWithholding.Cents(net * GoodsShare(data, e)) : 0m;
                decimal services = vat != 0 ? net - capital - goods : 0m;
                var ph = supplier?.Philippines;
                bool person = ph?.LastName is { Length: > 0 };
                return new BirReliefLine(BirDat.NineDigits(supplier?.TaxNumber),
                    person ? string.Empty : BirDat.Clean(supplier?.Name ?? e.Description, 50),
                    person ? BirDat.Clean(ph!.LastName, 30) : string.Empty, person ? BirDat.Clean(ph!.FirstName, 30) : string.Empty,
                    person ? BirDat.Clean(ph!.MiddleName, 30) : string.Empty,
                    BirDat.Clean(supplier?.Address.Street, 30), BirDat.Clean(Join(supplier?.Address.City, supplier?.Address.ZipCode), 30),
                    vat == 0 ? net : 0m, 0m, vat == 0 ? 0m : net, services, capital, goods, vat);
            });
        return Combine(lines);
    }

    private static IEnumerable<Expense> PurchasesIn(CompanyData data, DateTime from, DateTime to) =>
        data.Expenses.Where(e => e.Date.Date >= from && e.Date.Date <= to);

    /// <summary>What has to be filled in first: the company's TIN and RDO, a supplier for each purchase, and each seller's TIN and address, which RELIEF requires on purchases.</summary>
    public static IReadOnlyList<BirDatProblem> Problems(CompanyData data, DateTime quarterStart)
    {
        var problems = BirDat.CompanyProblems(data).ToList();
        foreach (Expense purchase in PurchasesIn(data, quarterStart, quarterStart.AddMonths(3).AddDays(-1)).OrderBy(e => e.Date))
        {
            Supplier? supplier = data.GetSupplier(purchase.SupplierId ?? string.Empty);
            if (supplier == null)
                problems.Add(new BirDatProblem("purchase-supplier", string.IsNullOrWhiteSpace(purchase.ReferenceNumber) ? purchase.Description : $"{purchase.ReferenceNumber} {purchase.Description}".Trim()));
            else if (BirDat.NineDigits(supplier.TaxNumber).Length == 0)
                problems.Add(new BirDatProblem("seller-tin", supplier.Name));
            else if (string.IsNullOrWhiteSpace(supplier.Address.Street) && string.IsNullOrWhiteSpace(supplier.Address.City) && string.IsNullOrWhiteSpace(supplier.Address.ZipCode))
                problems.Add(new BirDatProblem("seller-address", supplier.Name));
        }

        return [.. problems.DistinctBy(p => (p.Kind, p.Name))];
    }

    /// <summary>The quarter's files: for each month with entries, the sales file and the purchases file.</summary>
    public static IReadOnlyList<BirDatFile> Files(CompanyData data, DateTime quarterStart)
    {
        var files = new List<BirDatFile>();
        for (int m = 0; m < 3; m++)
        {
            DateTime month = quarterStart.AddMonths(m);
            if (Sales(data, month) is { Count: > 0 } sales)
                files.Add(SalesFile(data, month, sales));
            if (Purchases(data, month) is { Count: > 0 } purchases)
                files.Add(PurchasesFile(data, month, purchases));
        }

        return files;
    }

    private static BirDatFile SalesFile(CompanyData data, DateTime month, IReadOnlyList<BirReliefLine> sales)
    {
        string date = LastDay(month);
        string tin = BirDat.CompanyTin(data);
        var lines = new List<string>
        {
            Header(data, 'S', [sales.Sum(l => l.Exempt), sales.Sum(l => l.ZeroRated), sales.Sum(l => l.Taxable), sales.Sum(l => l.Vat)], date),
        };
        lines.AddRange(sales.Select(l => string.Join(",", "D", "S", Names(l), Detail(l.Exempt), Detail(l.ZeroRated), Detail(l.Taxable), Detail(l.Vat), tin, date)));
        return new BirDatFile(FileName(data, 'S', month), lines);
    }

    private static BirDatFile PurchasesFile(CompanyData data, DateTime month, IReadOnlyList<BirReliefLine> purchases)
    {
        string date = LastDay(month);
        string tin = BirDat.CompanyTin(data);
        decimal vat = purchases.Sum(l => l.Vat);
        var lines = new List<string>
        {
            // The header's input tax is followed by the creditable part and the part that isn't, which for Argo Books is all of it and none.
            Header(data, 'P', [purchases.Sum(l => l.Exempt), purchases.Sum(l => l.ZeroRated), purchases.Sum(l => l.Services), purchases.Sum(l => l.CapitalGoods),
                purchases.Sum(l => l.OtherGoods), vat, vat, 0m], date),
        };
        lines.AddRange(purchases.Select(l => string.Join(",", "D", "P", Names(l), Detail(l.Exempt), Detail(l.ZeroRated), Detail(l.Services),
            Detail(l.CapitalGoods), Detail(l.OtherGoods), Detail(l.Vat), tin, date)));
        return new BirDatFile(FileName(data, 'P', month), lines);
    }

    private static string Header(CompanyData data, char kind, IEnumerable<decimal> totals, string date)
    {
        var company = data.Settings.Company;
        string[] quoted =
        [
            BirDat.CompanyTin(data), BirDat.Clean(company.Name, 50), string.Empty, string.Empty, string.Empty, string.Empty,
            BirDat.Clean(company.Address, 30), BirDat.Clean(Join(company.City, company.PostalCode), 30),
        ];
        return string.Join(",", new[] { "H", kind.ToString() }
            .Concat(quoted.Select(q => $"\"{q}\""))
            .Concat(totals.Select(BirDat.Amount))
            .Concat([BirDat.Rdo(data), date, FiscalYearEnd(data).ToString(CultureInfo.InvariantCulture)]));
    }

    /// <summary>The counterparty's TIN, names and address, each quoted when it has a value.</summary>
    private static string Names(BirReliefLine l) =>
        string.Join(",", new[] { l.Tin, l.RegisteredName, l.LastName, l.FirstName, l.MiddleName, l.Address1, l.Address2 }.Select(BirDat.Quoted));

    /// <summary>A detail amount: two decimals, or a bare 0 when there is none.</summary>
    private static string Detail(decimal amount) => amount == 0 ? "0" : BirDat.Amount(amount);

    private static string LastDay(DateTime month) => month.AddMonths(1).AddDays(-1).ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);

    /// <summary>The month the company's year ends, 12 for a calendar year.</summary>
    private static int FiscalYearEnd(CompanyData data) =>
        data.Settings.Company.FinancialYearStartMonth is { } start and > 1 and <= 12 ? start - 1 : 12;

    private static string Join(string? city, string? zip) =>
        string.Join(" ", new[] { city, zip }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    /// <summary>A registered name for a business, or a person's last, first and middle names.</summary>
    private static (string Registered, string Last, string First, string Middle) NameOf(string? company, string? person)
    {
        if (!string.IsNullOrWhiteSpace(company))
            return (BirDat.Clean(company, 50), string.Empty, string.Empty, string.Empty);
        (string last, string first, string middle) = BirDat.SplitName(person ?? string.Empty);
        return (string.Empty, BirDat.Clean(last, 30), BirDat.Clean(first, 30), BirDat.Clean(middle, 30));
    }

    /// <summary>The share of a purchase that is stock: lines for products the business keeps in inventory; everything else counts as services.</summary>
    private static decimal GoodsShare(CompanyData data, Expense expense)
    {
        decimal all = expense.LineItems.Sum(l => Math.Abs(l.Quantity * l.UnitPrice));
        if (all == 0)
            return 0m;
        decimal goods = expense.LineItems.Where(l => data.GetProduct(l.ProductId ?? string.Empty) is { TrackInventory: true, ItemType: not "Service" })
            .Sum(l => Math.Abs(l.Quantity * l.UnitPrice));
        return goods / all;
    }

    /// <summary>One line for each counterparty, summed over the month and sorted by name then TIN, as RELIEF writes them.</summary>
    private static List<BirReliefLine> Combine(IEnumerable<BirReliefLine> lines) =>
    [
        .. lines.GroupBy(l => (l.Tin, l.RegisteredName, l.LastName, l.FirstName, l.MiddleName))
            .Select(g => g.First() with
            {
                Exempt = g.Sum(l => l.Exempt), ZeroRated = g.Sum(l => l.ZeroRated), Taxable = g.Sum(l => l.Taxable), Services = g.Sum(l => l.Services),
                CapitalGoods = g.Sum(l => l.CapitalGoods), OtherGoods = g.Sum(l => l.OtherGoods), Vat = g.Sum(l => l.Vat),
            })
            .OrderBy(l => l.RegisteredName, StringComparer.Ordinal).ThenBy(l => l.LastName, StringComparer.Ordinal).ThenBy(l => l.FirstName, StringComparer.Ordinal)
            .ThenBy(l => l.MiddleName, StringComparer.Ordinal).ThenBy(l => l.Tin, StringComparer.Ordinal),
    ];
}
