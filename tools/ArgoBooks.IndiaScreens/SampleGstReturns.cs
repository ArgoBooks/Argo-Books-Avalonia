using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>
/// The books behind the GST Returns page's screens: the shop in Pune on 15 January 2027 (S14), Sai Kirana Stores (S21)
/// and a May with nothing in it (S24), with section 3's December.
/// </summary>
internal static class SampleGstReturns
{
    private static SalesTaxRulesService Rules => SalesTaxRulesService.Shared;

    public static GstReturnsPageViewModel Page(CompanyData data) => new(() => data, () => IndiaSampleViewModel.Today, Rules, Books());

    private static GstReturnBooks Books()
    {
        var books = new GstReturnBooks();
        // GSTR-2B's figures come from the portal's file, so the screens give the design's until purchase matching reads one.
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

    /// <summary>Sai Kirana Stores, a composition trader paying 1% each quarter, with April to September paid.</summary>
    public static CompanyData CompositionShop()
    {
        var data = Shop(IndiaSampleViewModel.CompositionGstin, SalesTaxFrequency.Quarterly, "composition");
        data.Settings.Company.Name = IndiaSampleViewModel.CompositionShop;
        Sale(data, new DateTime(2026, 5, 15), 15_20_000m, "IN:composition");
        Sale(data, new DateTime(2026, 8, 14), 16_80_000m, "IN:composition");
        Sale(data, new DateTime(2026, 11, 13), 18_60_000m, "IN:composition");
        File(data, "cmp-08", new DateTime(2026, 4, 1), new DateTime(2026, 7, 17));
        File(data, "cmp-08", new DateTime(2026, 7, 1), new DateTime(2026, 10, 16));
        FiledYear(data, "gstr-4", "GSTR-4", new DateTime(2026, 6, 30), new DateTime(2026, 6, 24));
        return data;
    }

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
