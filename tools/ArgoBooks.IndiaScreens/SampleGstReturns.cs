using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>The books behind the GST Returns screens: the shop in Pune on 15 January 2027 (S14), Sai Kirana Stores (S21) and a May with nothing in it (S24).</summary>
internal static class SampleGstReturns
{
    private static SalesTaxRulesService Rules => SalesTaxRulesService.Shared;

    public static GstReturnsPageViewModel Page(CompanyData data) => new(() => data, () => IndiaSampleViewModel.Today, Rules, Books());

    private static GstReturnBooks Books()
    {
        var books = new GstReturnBooks();
        // S14's December purchases are two totals rather than one per supplier, so its GSTR-2B rows show the design's figures.
        books.Register("gstr-2b", query => query.Return.PeriodStart.Month switch
        {
            11 => new GstReturnFigures { Amount = 84_260m, AmountKind = GstAmountKind.Offered, Matched = true },
            12 => new GstReturnFigures { Amount = IndiaSampleViewModel.GstR2bOffered, AmountKind = GstAmountKind.Offered, Matched = false, ToCheck = 4 },
            _ => null
        });
        return books;
    }

    /// <summary>November and section 3's December; November is filed, and December's GSTR-1 was filed before one invoice was corrected.</summary>
    public static CompanyData PuneShop()
    {
        var data = Shop(IndiaSampleViewModel.Gstin, SalesTaxFrequency.Monthly, "regular");
        Sale(data, new DateTime(2026, 11, 6), 11_00_000m, "IN:cgst-sgst-18");
        Sale(data, new DateTime(2026, 11, 20), 8_000m, "IN:cgst-sgst-5");
        Purchase(data, new DateTime(2026, 11, 4), 4_44_000m, "IN:cgst-sgst-18");
        Purchase(data, new DateTime(2026, 11, 12), 1_000m, "IN:cgst-sgst-5");
        Sale(data, new DateTime(2026, 12, 4), 8_00_000m, "IN:cgst-sgst-18");
        Sale(data, new DateTime(2026, 12, 9), 4_97_800m, "IN:cgst-sgst-5");
        Sale(data, new DateTime(2026, 12, 18), 2_62_000m, "IN:igst-18");
        Purchase(data, new DateTime(2026, 12, 3), 2_60_600m, "IN:cgst-sgst-18");
        Purchase(data, new DateTime(2026, 12, 10), 2_30_000m, "IN:igst-18");
        Purchase(data, new DateTime(2026, 12, 15), 60_000m, "IN:reverse-charge-cgst-sgst");

        File(data, "gstr-1", new DateTime(2026, 11, 1), new DateTime(2026, 12, 10));
        File(data, "gstr-3b", new DateTime(2026, 11, 1), new DateTime(2026, 12, 19));
        var december = File(data, "gstr-1", new DateTime(2026, 12, 1), IndiaSampleViewModel.GstR1Filed);
        var corrected = december.Lines.First(l => l.Document);
        corrected.Amount += 900m;
        corrected.Taxable += 5_000m;
        FiledYear(data, "gstr-9", "GSTR-9", new DateTime(2026, 12, 31), IndiaSampleViewModel.Gstr9Filed);
        return data;
    }

    /// <summary>The design's 8 suppliers, with the 11 December documents that match the books exactly.</summary>
    private static readonly (string Name, string Gstin)[] Suppliers =
    [
        ("Gujarat Furniture Works", "24AAGFG1180Q1Z6"), ("Mahalaxmi Timber Mart", "27ABMPM5521C1ZT"), ("Shree Sai Hardware", "27ACXPS9012D1Z6"),
        ("Ahmedabad Lighting House", "24AAHFA2290R1Z4"), ("Solapur Cotton Mills", "27AAFCS4471M1ZV"), ("Joshi & Associates", "27AAFFJ6610B1ZS"),
        ("Pune Packaging Co.", "27AAEFP7743N1ZM"), ("Deccan Courier Services", "27AAHFD3390K1Z6"),
    ];

    private static readonly (int Supplier, string Number, DateTime Date, decimal Taxable, decimal Rate)[] MatchedDocuments =
    [
        (0, "GFW/1182", new DateTime(2026, 12, 2), 1_40_000m, 18m), (1, "MTM/26-27/0611", new DateTime(2026, 12, 4), 98_000m, 18m),
        (2, "SSH/1461", new DateTime(2026, 12, 7), 14_000m, 18m), (3, "ALH/26-27/318", new DateTime(2026, 12, 8), 60_000m, 18m),
        (4, "SCM/26-27/0187", new DateTime(2026, 12, 9), 72_000m, 5m), (5, "JA/26-27/045", new DateTime(2026, 12, 10), 10_000m, 18m),
        (6, "PPC/26-27/233", new DateTime(2026, 12, 12), 9_500m, 18m), (1, "MTM/26-27/0655", new DateTime(2026, 12, 16), 36_000m, 18m),
        (0, "GFW/1219", new DateTime(2026, 12, 19), 30_000m, 18m), (4, "SCM/26-27/0203", new DateTime(2026, 12, 22), 50_400m, 5m),
        (7, "DCS/4471", new DateTime(2026, 12, 31), 7_500m, 18m),
    ];

    /// <summary>December's GSTR-2B as the portal gives it on 14 January: 14 documents from 8 suppliers with ₹90,900 of GST (S18).</summary>
    public static Gstr2bStatement December2b()
    {
        var statement = new Gstr2bStatement
        {
            Gstin = IndiaSampleViewModel.Gstin, ReturnPeriod = "122026", GeneratedOn = IndiaSampleViewModel.GstR2bMade,
            FileName = $"returns_14012027_R2B_{IndiaSampleViewModel.Gstin}.zip"
        };
        foreach (var (supplier, number, date, taxable, rate) in MatchedDocuments)
            statement.Documents.Add(Document(supplier, number, date, taxable, rate));
        statement.Documents.Add(Document(1, "MTM/26-27/0702", new DateTime(2026, 12, 28), 52_000m, 18m));
        statement.Documents.Add(Document(2, "SSH/1502", new DateTime(2026, 12, 24), 9_000m, 18m));
        statement.Documents.Add(Document(6, "PPC/26-27/251", new DateTime(2026, 12, 29), 5_000m, 18m));
        return statement;
    }

    /// <summary>The shop with each December purchase entered by supplier and invoice number, and December's GSTR-2B imported when <paramref name="imported"/> is set (S19).</summary>
    public static CompanyData Matching(bool imported) => WithDecemberPurchases(PuneShop(), imported);

    /// <summary>The books with the design's 8 suppliers and their 13 December purchases, and December's GSTR-2B imported when <paramref name="imported"/> is set.</summary>
    public static CompanyData WithDecemberPurchases(CompanyData data, bool imported)
    {
        for (var i = 0; i < Suppliers.Length; i++)
        {
            data.Suppliers.Add(new Supplier
            {
                Id = $"SUP-{i + 1:D3}", Name = Suppliers[i].Name,
                India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = Suppliers[i].Gstin }
            });
        }

        foreach (var (supplier, number, date, taxable, rate) in MatchedDocuments)
            SupplierPurchase(data, supplier, number, date, taxable, rate);
        SupplierPurchase(data, 1, "MTM/26-27/0702", new DateTime(2026, 12, 28), 51_600m, 18m);
        SupplierPurchase(data, 2, "SSH/1488", new DateTime(2026, 12, 18), 25_000m, 18m);
        if (imported)
            data.Gstr2bStatements = Gstr2bMatching.WithImported(data, Reg(data), December2b(), IndiaSampleViewModel.Today);
        return data;
    }

    private static bool InterState(int supplier) => !Suppliers[supplier].Gstin.StartsWith("27", StringComparison.Ordinal);

    private static Gstr2bDocument Document(int supplier, string number, DateTime date, decimal taxable, decimal rate)
    {
        var tax = Math.Round(taxable * rate / 100m, 2);
        var inter = InterState(supplier);
        return new Gstr2bDocument
        {
            SupplierGstin = Suppliers[supplier].Gstin, SupplierName = Suppliers[supplier].Name, Number = number, Date = date,
            Value = taxable + tax, PlaceOfSupply = "27", Taxable = taxable,
            Igst = inter ? tax : 0m, Cgst = inter ? 0m : tax / 2, Sgst = inter ? 0m : tax / 2,
        };
    }

    private static void SupplierPurchase(CompanyData data, int supplier, string number, DateTime date, decimal taxable, decimal rate)
    {
        var code = InterState(supplier) ? "IN:igst-18" : rate == 5m ? "IN:cgst-sgst-5" : "IN:cgst-sgst-18";
        var parts = Parts(data, code, taxable, date);
        decimal tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = $"SUP-{supplier + 1:D3}", Description = "Stock",
            OriginalCurrency = "INR", Quantity = 1, UnitPrice = taxable, Amount = taxable, Total = taxable + tax, TotalUSD = taxable + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = code, TaxParts = parts,
            LineItems = [new() { Description = "Stock", Quantity = 1, UnitPrice = taxable }],
            Gst = new ExpenseGst { SupplierInvoiceNumber = number }
        });
    }

    /// <summary>Sai Kirana Stores' three wholesalers, each charging 5% GST.</summary>
    private static readonly (string Name, string Gstin, DateTime Date, decimal Taxable)[] Wholesalers =
    [
        ("Nashik Wholesale Grocers", "27AAKFN2210C1ZT", new DateTime(2026, 6, 10), 26_40_000m),
        ("Godavari Oil Mills", "27AABCG7781R1ZQ", new DateTime(2026, 8, 10), 10_20_000m),
        ("Sahyadri Dairy Products", "27AAGCS5560L1ZW", new DateTime(2026, 10, 10), 7_60_000m),
    ];

    /// <summary>Sai Kirana Stores, a composition trader paying 1% each quarter, with April to September paid.</summary>
    public static CompanyData CompositionShop()
    {
        var data = Shop(IndiaSampleViewModel.CompositionGstin, SalesTaxFrequency.Quarterly, "composition");
        data.Settings.Company.Name = IndiaSampleViewModel.CompositionShop;
        Sale(data, new DateTime(2026, 5, 15), 15_20_000m, "IN:composition");
        Sale(data, new DateTime(2026, 8, 14), 16_80_000m, "IN:composition");
        Sale(data, new DateTime(2026, 11, 13), 18_60_000m, "IN:composition");
        foreach (var (name, gstin, date, taxable) in Wholesalers)
        {
            var id = $"SUP-{data.Suppliers.Count + 1:D3}";
            data.Suppliers.Add(new Supplier { Id = id, Name = name, India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = gstin } });
            var parts = Parts(data, "IN:cgst-sgst-5", taxable, date);
            decimal tax = TaxPartMath.Tax(parts);
            data.Expenses.Add(new Expense
            {
                Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = id, Description = "Stock", OriginalCurrency = "INR",
                Total = taxable + tax, TotalUSD = taxable + tax, TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = "IN:cgst-sgst-5", TaxParts = parts
            });
        }

        File(data, "cmp-08", new DateTime(2026, 4, 1), new DateTime(2026, 7, 17));
        File(data, "cmp-08", new DateTime(2026, 7, 1), new DateTime(2026, 10, 16));
        FiledYear(data, "gstr-4", "GSTR-4", new DateTime(2026, 6, 30), new DateTime(2026, 6, 24));
        return data;
    }

    /// <summary>The CMP-08 and GSTR-4 window on the books, on the design's day, with nothing to save or file.</summary>
    public static CompositionReturnModalViewModel CompositionWindow(CompanyData data) =>
        new(() => data, () => IndiaSampleViewModel.Today, Rules, new GstReturnBooks(), () => true, () => { }, (_, _) => Task.FromResult<string?>(null), _ => { });

    /// <summary>The return on the books' GST Returns page for the period starting on the day.</summary>
    public static GstReturnEntry Entry(CompanyData data, string returnId, DateTime periodStart) =>
        GstReturnList.For(data, Reg(data), new DateTime(2026, 4, 1), IndiaSampleViewModel.Today, Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == periodStart);

    /// <summary>The shop in May 2026, a month with no sales, purchases or reverse charge, on 12 June.</summary>
    public static (CompanyData Data, GstReturnEntry Entry) NilMay()
    {
        var data = Shop(IndiaSampleViewModel.Gstin, SalesTaxFrequency.Monthly, "regular");
        Sale(data, new DateTime(2026, 4, 8), 2_00_000m, "IN:cgst-sgst-18");
        var entry = GstReturnList.For(data, Reg(data), new DateTime(2026, 4, 1), new DateTime(2026, 6, 12), Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == "gstr-3b" && e.Return.PeriodStart == new DateTime(2026, 5, 1));
        return (data, entry);
    }

    private static CompanyData Shop(string gstin, SalesTaxFrequency frequency, string method)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = IndiaSampleViewModel.CompanyName;
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "Maharashtra";
        data.Settings.Localization.Currency = "INR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "in", Country = "IN", AgencyId = GstReturnList.AgencyId, Number = gstin, Frequency = frequency, YearStartMonth = 4,
            FilingMethodId = method, SchemeOption = method == "composition" ? "trader" : null, IsHome = true
        });
        return data;
    }

    private static TaxRegistration Reg(CompanyData data) => data.Settings.Company.SalesTaxRegistrations[0];

    private static List<RecordedTaxPart> Parts(CompanyData data, string codeId, decimal amount, DateTime date) =>
        TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);

    private static void Sale(CompanyData data, DateTime date, decimal amount, string codeId)
    {
        var parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = "INR", Total = amount + tax, TotalUSD = amount + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = codeId, TaxParts = parts, PaymentStatus = RevenuePaymentStatus.Paid
        });
    }

    private static void Purchase(CompanyData data, DateTime date, decimal amount, string codeId)
    {
        var parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, OriginalCurrency = "INR", Total = amount + tax, TotalUSD = amount + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = codeId, TaxParts = parts
        });
    }

    private static GstFiledReturn File(CompanyData data, string returnId, DateTime periodStart, DateTime filedOn)
    {
        var entry = GstReturnList.For(data, Reg(data), new DateTime(2026, 4, 1), IndiaSampleViewModel.Today, Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == periodStart);
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, new GstFilingDetails(filedOn), rules: Rules);
        GstFilings.Add(data, filed, payment);
        return filed;
    }

    /// <summary>Last year's annual return, filed before these books began.</summary>
    private static void FiledYear(CompanyData data, string returnId, string name, DateTime due, DateTime filedOn)
    {
        data.GstFiledReturns ??= [];
        data.GstFiledReturns.Add(new GstFiledReturn
        {
            Id = GstFilings.NextId(data), ReturnId = returnId, Name = name, RegistrationId = Reg(data).Id,
            PeriodStart = new DateTime(2025, 4, 1), PeriodEnd = new DateTime(2026, 3, 31), DueDate = due, FiledOn = filedOn
        });
    }
}
