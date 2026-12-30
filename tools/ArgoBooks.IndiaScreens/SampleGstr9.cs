using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>The shop's 2025-26 as GSTR-9 sees it (S22), with every month's GSTR-1 and GSTR-3B filed in turn and GSTR-9 filed on 29 December 2026.</summary>
internal static class SampleGstr9
{
    private const string Table = "PRD-TABLE", Chair = "PRD-CHAIR", Curtain = "PRD-CURTAIN", Fitting = "PRD-FIT";
    private const string Ravi = "CUS-RAVI", Goa = "CUS-GOA", Kothari = "CUS-KOTHARI", WalkIn = "CUS-WALKIN";
    private static readonly DateTime Year = new(2025, 4, 1);

    private static SalesTaxRulesService Rules => SalesTaxRulesService.Shared;

    /// <summary>The GSTR-9 window on 2025-26, with nothing to save or file.</summary>
    public static Gstr9ModalViewModel Window()
    {
        var data = Books();
        var window = new Gstr9ModalViewModel(() => data, () => IndiaSampleViewModel.Today, Rules, new GstReturnBooks(), () => true, () => { },
            (_, _) => Task.FromResult<string?>(null), _ => { });
        window.Open(Entry(data));
        return window;
    }

    private static GstReturnEntry Entry(CompanyData data) =>
        GstReturnList.For(data, IndiaCompany.GstRegistration(data)!, Year, IndiaSampleViewModel.Today, Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == Gstr9.ReturnId);

    private static CompanyData Books()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = IndiaSampleViewModel.CompanyName;
        company.City = "Pune";
        company.ProvinceState = "MH";
        company.Country = "India";
        company.India = new CompanyIndia { Pan = "AKXPD4821M", TurnoverLastYear = 2_40_00_000m };
        data.Settings.Localization.Currency = "INR";
        data.Settings.Localization.DateFormat = "DD-MM-YYYY";
        company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-GST", Country = "IN", AgencyId = IndiaCompany.GstAgencyId, IsHome = true, Number = IndiaSampleViewModel.Gstin,
            FilingMethodId = "regular", YearStartMonth = 4
        });

        Product(data, Table, "Teak dining table, 6-seater", 38_000m, "9403", "NOS", 18m);
        Product(data, Chair, "Office chair, high back", 6_400m, "9401", "NOS", 18m);
        Product(data, Curtain, "Cotton curtain panel", 1_450m, "6303", "NOS", 5m);
        Product(data, Fitting, "Fitting and installation", 0m, "9987", null, 18m, service: true);
        Customer(data, Goa, "Goa Coastal Resorts Pvt Ltd", "30AACCG4410H1ZB", "Bardez", "GA");
        Customer(data, Ravi, "Ravi Menon", null, "Bengaluru", "KA");
        Customer(data, Kothari, "Kothari Developers LLP", "27AAKFK3302L1ZA", "Pune", "MH");
        Customer(data, WalkIn, "Walk-in customer", null, "Pune", "MH");
        data.Suppliers.Add(new Supplier { Id = "SUP-BLR", Name = "Bengaluru Furniture Wholesale" });
        data.Suppliers.Add(new Supplier { Id = "SUP-PUNE", Name = "Pune Timber Mart" });
        data.Suppliers.Add(new Supplier { Id = "SUP-JOSHI", Name = "Joshi & Associates" });
        data.Suppliers.Add(new Supplier { Id = "SUP-LANDLORD", Name = "Suresh Bhosale", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.ShopRent } });
        data.Suppliers.Add(new Supplier { Id = "SUP-ADVOCATE", Name = "Adv. Kiran Pawar", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.LegalServices } });

        int number = 1;
        for (int m = 0; m < 12; m++)
        {
            DateTime month = Year.AddMonths(m);
            DateTime On(int day) => month.AddDays(day - 1);

            Sell(data, number++, On(10), WalkIn, m == 11
                ? [Line(data, Table, 15), Line(data, Chair, 50), Line(data, Fitting, 1, 40_000m)]
                : [Line(data, Table, 15), Line(data, Chair, 50)]);
            if (m < 8)
                Sell(data, number++, On(10), WalkIn, Line(data, Curtain, 80, 1_250m, "IN:cgst-sgst-5"));
            Sell(data, number++, On(12), Ravi, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Chair, 10, code: "IN:igst-18"),
                Line(data, Fitting, 1, 10_000m, "IN:igst-18"));
            var kothari = Sell(data, number++, On(14), Kothari, Line(data, Table, 10), Line(data, Chair, 50), Line(data, Fitting, 1, 10_000m));
            Sell(data, number++, On(16), Goa, Line(data, Table, 4, code: "IN:igst-18"), Line(data, Chair, 7, code: "IN:igst-18"),
                Line(data, Fitting, 1, 3_200m, "IN:igst-18"));
            if (m is 5 or 10)
                CreditNote(data, kothari, On(20));

            Purchase(data, On(1), 45_000m, "IN:reverse-charge-cgst-sgst", "SUP-LANDLORD", "Shop rent").PaidDate = On(1);
            Purchase(data, On(1), 15_000m, "IN:reverse-charge-cgst-sgst", "SUP-ADVOCATE", "Legal fees").PaidDate = On(1);
            Purchase(data, On(5), 2_00_000m, "IN:igst-18", "SUP-BLR");
            Purchase(data, On(5), 80_000m, "IN:igst-5", "SUP-BLR");
            if (m < 10)
                Purchase(data, On(6), 2_00_000m, "IN:cgst-sgst-18", "SUP-PUNE");
            if (m < 8)
                Purchase(data, On(7), 2_00_000m, "IN:cgst-sgst-5", "SUP-PUNE");
            if (m < 7)
            {
                Purchase(data, On(8), 40_000m, "IN:cgst-sgst-18", "SUP-JOSHI", "Accounting fees").LineItems =
                    [new LineItem { Description = "Accounting services", Quantity = 1, UnitPrice = 40_000m, HsnCode = "998222", TaxCodeId = "IN:cgst-sgst-18" }];
            }
        }

        File(data);
        var entry = Entry(data);
        var (filed, _) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures,
            new GstFilingDetails(IndiaSampleViewModel.Gstr9Filed, "AA2712260098765"), rules: Rules);
        GstFilings.Add(data, filed, null);
        return data;
    }

    /// <summary>Files each month's GSTR-1 on the 11th and GSTR-3B on the 20th of the month after, in order.</summary>
    private static void File(CompanyData data)
    {
        var reg = IndiaCompany.GstRegistration(data)!;
        foreach (var period in SalesTaxReturnSchedule.EndingBetween(data, reg, Year, Year.AddYears(1).AddDays(-1), Rules)
                     .Where(r => r.Rule.Id is Gstr1.ReturnId or Gstr3b.ReturnId)
                     .OrderBy(r => r.PeriodStart).ThenBy(r => r.Rule.Id == Gstr1.ReturnId ? 0 : 1))
        {
            var query = new GstReturnQuery(data, reg, period, Rules);
            bool sales = period.Rule.Id == Gstr1.ReturnId;
            var figures = sales ? Gstr1.Figures(query) : Gstr3b.Figures(query);
            var (filed, payment) = GstFilings.Record(data, reg, period, figures,
                new GstFilingDetails(period.PeriodEnd.AddDays(sales ? 11 : 20), "AA2725260012345", sales ? null : "CPIN1"), rules: Rules);
            GstFilings.Add(data, filed, payment);
        }
    }

    private static Invoice Sell(CompanyData data, int number, DateTime date, string customerId, params LineItem[] lines)
    {
        string printed = $"INV/25-26/{number:D4}";
        decimal total = lines.Sum(l => Math.Round(l.Subtotal * (1m + (IndiaInvoices.RateInCode(l.TaxCodeId) ?? 0m) / 100m), 2));
        var invoice = new Invoice
        {
            Id = printed, InvoiceNumber = printed, CustomerId = customerId, IssueDate = date, DueDate = date.AddDays(15),
            LineItems = [.. lines], Subtotal = lines.Sum(l => l.Subtotal), Total = total, Balance = total, OriginalCurrency = "INR",
            Status = InvoiceStatus.Sent, Series = new SeriesNumber { Kind = IndiaDocumentKind.TaxInvoice, Year = 2025, Number = number }
        };
        data.Invoices.Add(invoice);
        InvoiceSendService.CreateRevenueFromInvoice(invoice, data);
        var catalog = new TaxCodeCatalog(data, Rules);
        var sale = data.Revenues[^1];
        sale.TaxParts = [.. lines.GroupBy(l => l.TaxCodeId!)
            .SelectMany(g => TaxPartMath.Compute(catalog.Resolve(g.Key, date)!, g.Sum(l => l.Subtotal), amountIncludesTax: false))];
        sale.TaxAmount = TaxPartMath.Tax(sale.TaxParts);
        return invoice;
    }

    /// <summary>A credit note of ₹1,20,000 and ₹21,600 GST to Kothari: a table, 12 chairs and ₹5,200 of fitting.</summary>
    private static void CreditNote(CompanyData data, Invoice invoice, DateTime date)
    {
        int number = (data.GstNotes?.Count ?? 0) + 1;
        (data.GstNotes ??= []).Add(new GstNote
        {
            Id = $"CN/25-26/{number:D4}", Number = $"CN/25-26/{number:D4}", Kind = IndiaDocumentKind.CreditNote, Date = date,
            InvoiceId = invoice.Id, CustomerId = Kothari, Status = GstNoteStatus.Issued,
            Series = new SeriesNumber { Kind = IndiaDocumentKind.CreditNote, Year = 2025, Number = number },
            Lines =
            [
                new GstNoteLine { LineIndex = 0, Hsn = "9403", GstUnit = "NOS", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Quantity = 1, Taxable = 38_000m },
                new GstNoteLine { LineIndex = 1, Hsn = "9401", GstUnit = "NOS", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Quantity = 12, Taxable = 76_800m },
                new GstNoteLine { LineIndex = 2, Hsn = "9987", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Taxable = 5_200m }
            ],
            Taxable = 1_20_000m, Tax = 21_600m, Total = 1_41_600m
        });
    }

    /// <summary>A purchase with the GST its code charges; on reverse charge the shop pays that GST, so the total leaves it out.</summary>
    private static Expense Purchase(CompanyData data, DateTime date, decimal amount, string codeId, string supplierId, string description = "Stock")
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);
        bool reverse = codeId.StartsWith("IN:reverse-charge", StringComparison.Ordinal);
        decimal tax = reverse ? 0m : TaxPartMath.Tax(parts);
        var expense = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = supplierId, Description = description, OriginalCurrency = "INR",
            Amount = amount, Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = codeId, TaxParts = parts
        };
        data.Expenses.Add(expense);
        return expense;
    }

    private static void Product(CompanyData data, string id, string name, decimal price, string hsn, string? unit, decimal rate, bool service = false) =>
        data.Products.Add(new Product
        {
            Id = id, Name = name, UnitPrice = price, ItemType = service ? "Service" : "Product",
            India = new ProductIndia { HsnCode = hsn, GstUnit = unit, GstRate = rate }
        });

    private static void Customer(CompanyData data, string id, string name, string? gstin, string city, string state) =>
        data.Customers.Add(new Customer { Id = id, Name = name, TaxNumber = gstin, Address = new Address { City = city, State = state, Country = "India" } });

    private static LineItem Line(CompanyData data, string productId, decimal quantity, decimal? price = null, string code = "IN:cgst-sgst-18")
    {
        var product = data.GetProduct(productId)!;
        return new LineItem
        {
            ProductId = productId, Description = product.Name, Quantity = quantity, UnitPrice = price ?? product.UnitPrice,
            TaxCodeId = code, HsnCode = product.India!.HsnCode, GstUnit = product.India.GstUnit, GstRate = product.India.GstRate
        };
    }
}
