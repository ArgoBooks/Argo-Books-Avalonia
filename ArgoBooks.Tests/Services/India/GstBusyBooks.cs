using System.Globalization;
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
using ArgoBooks.Core.Validation;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>
/// A busy monthly filer on 29 December 2026: 21 months of books from April 2025, about 20,000 invoices and 10,000 purchases from registered
/// suppliers, a GSTR-2B imported for every month but September 2026, and GSTR-1 and GSTR-3B filed up to June 2026.
/// </summary>
internal static class GstBusyBooks
{
    public static readonly DateTime Today = new(2026, 12, 29);
    public static readonly DateTime First = new(2025, 4, 1);
    public static readonly DateTime LastFiled = new(2026, 6, 1);
    public static readonly DateTime NoGstr2b = new(2026, 9, 1);

    public static SalesTaxRulesService Rules => GstReturnListTests.Rules;

    private const int Months = 21;
    private const int SupplierCount = 120;
    private const int PurchasesPerMonth = 480;
    private const int InvoicesPerMonth = 960;
    private const int SalesPerMonth = 60;

    private static readonly string[] States = ["27", "27", "27", "27", "27", "27", "24", "29", "30", "33"];

    public static TaxRegistration Reg(CompanyData data) => IndiaCompany.GstRegistration(data)!;

    public static CompanyData Build()
    {
        var rng = new Random(20261229);
        var data = Books();
        var reg = Reg(data);
        reg.Frequency = SalesTaxFrequency.Monthly;
        data.Customers.Add(new Customer { Id = Gstr1SampleBooks.Kothari, Name = "Kothari Developers LLP", TaxNumber = "27AAKFK3302L1ZA",
            Address = new Address { City = "Pune", State = "MH", Country = "India" } });
        data.Customers.Add(new Customer { Id = Gstr1SampleBooks.WalkIn, Name = "Walk-in customer", Address = new Address { City = "Pune", State = "MH", Country = "India" } });
        data.Customers.Add(new Customer { Id = Gstr1SampleBooks.Surat, Name = "Harsh Patel", Address = new Address { City = "Surat", State = "GJ", Country = "India" } });

        var catalog = new TaxCodeCatalog(data, Rules);
        AddSuppliers(data, rng);

        var late = new List<(Gstr2bDocument Document, int Supplier)>();
        var waits = new Dictionary<DateTime, List<string>>();
        var links = new Dictionary<DateTime, List<(Gstr2bDocument Document, string ExpenseId)>>();
        var unmatches = new Dictionary<DateTime, List<(Gstr2bDocument Document, string ExpenseId)>>();
        var keeps = new Dictionary<DateTime, List<Gstr2bDocument>>();
        var rejects = new Dictionary<DateTime, List<Gstr2bDocument>>();
        var documents = new Dictionary<DateTime, List<Gstr2bDocument>>();
        var nextNumber = new int[SupplierCount];
        int invoiceNumber = 0;

        for (int m = 0; m < Months; m++)
        {
            DateTime month = First.AddMonths(m);
            DateTime next = month.AddMonths(1);
            int days = DateTime.DaysInMonth(month.Year, month.Month);
            bool running = month.Year == Today.Year && month.Month == Today.Month;
            int lastDay = running ? Today.Day - 1 : days;
            documents.TryAdd(month, []);
            documents.TryAdd(next, []);
            waits[month] = [];
            links[month] = [];
            unmatches[month] = [];
            keeps[month] = [];
            rejects[month] = [];
            if (month.Month == 4)
                invoiceNumber = 0;

            for (int p = 0; p < PurchasesPerMonth; p++)
            {
                int supplier = rng.Next(SupplierCount);
                var date = month.AddDays(rng.Next(lastDay));
                decimal taxable = Math.Round((decimal)(rng.NextDouble() * 1_95_000 + 1_000), 2);
                decimal rate = rng.Next(4) == 0 ? 5m : 18m;
                string number = $"S{supplier + 1:D3}/{FinancialYear(date)}/{++nextNumber[supplier]:D4}";
                var expense = Purchase(data, catalog, supplier, number, date, taxable, rate,
                    meals: rng.Next(60) == 0, bill: rng.Next(25) == 0 ? rng.Next(3) : null);
                var document = DocumentFor(data, supplier, number, date, taxable, rate);
                int roll = rng.Next(100);
                if (roll < 88)
                {
                    documents[month].Add(document);
                }
                else if (roll < 90)
                {
                    // Written with dots, so only the loose pass of matching pairs it.
                    documents[month].Add(document with { Number = number.Replace("/", ".", StringComparison.Ordinal) });
                }
                else if (roll < 93)
                {
                    var differs = document with { Taxable = document.Taxable + 50m, Igst = document.Igst == 0 ? 0 : document.Igst + 9m,
                        Cgst = document.Cgst == 0 ? 0 : document.Cgst + 4.5m, Sgst = document.Sgst == 0 ? 0 : document.Sgst + 4.5m };
                    documents[month].Add(differs);
                    if (rng.Next(2) == 0)
                        keeps[month].Add(differs);
                }
                else if (roll < 95)
                {
                    // The supplier reported it a month late, so it is in the next GSTR-2B.
                    documents[next].Add(document);
                }
                else if (roll < 97)
                {
                    if (rng.Next(2) == 0)
                        waits[month].Add(expense.Id);
                }
                else if (roll < 98)
                {
                    documents[month].Add(document with { CreditAvailable = false, NoCreditReason = "P" });
                }
                else if (roll < 99)
                {
                    // GSTR-2B gives a number the books don't have, and the business links the two.
                    var renumbered = document with { Number = $"X{supplier + 1:D3}-{nextNumber[supplier]:D5}" };
                    documents[month].Add(renumbered);
                    links[month].Add((renumbered, expense.Id));
                }
                else
                {
                    documents[month].Add(document);
                    unmatches[month].Add((document, expense.Id));
                }
            }

            for (int d = 0; d < 12; d++)
            {
                int supplier = rng.Next(SupplierCount);
                var date = month.AddDays(rng.Next(lastDay));
                decimal taxable = Math.Round((decimal)(rng.NextDouble() * 40_000 + 500), 2);
                var missing = DocumentFor(data, supplier, $"M{supplier + 1:D3}/{m:D2}/{d:D3}", date, taxable, 18m);
                documents[month].Add(missing);
                if (d < 3)
                    rejects[month].Add(missing);
                else if (d < 7)
                    late.Add((missing, supplier));
            }

            for (int c = 0; c < 3; c++)
            {
                int supplier = rng.Next(SupplierCount);
                var date = month.AddDays(rng.Next(lastDay));
                documents[month].Add(DocumentFor(data, supplier, $"CN{supplier + 1:D3}/{m:D2}/{c}", date, Math.Round((decimal)(rng.NextDouble() * 9_000 + 100), 2), 18m)
                    with { Section = "cdnr", Kind = Gstr2bDocumentKind.CreditNote });
            }

            if (m > 1 && documents.TryGetValue(month.AddMonths(-1), out var earlier) && earlier.Count > 0)
            {
                for (int a = 0; a < 2; a++)
                {
                    var amended = earlier[rng.Next(earlier.Count)];
                    if (amended.Kind != Gstr2bDocumentKind.Invoice || amended.Section != "b2b")
                        continue;
                    documents[month].Add(amended with { Section = "b2ba", OriginalNumber = amended.Number, Taxable = amended.Taxable + 100m,
                        Igst = amended.Igst == 0 ? 0 : amended.Igst + 18m, Cgst = amended.Cgst == 0 ? 0 : amended.Cgst + 9m, Sgst = amended.Sgst == 0 ? 0 : amended.Sgst + 9m });
                }
            }

            for (int r = 0; r < 8; r++)
            {
                var date = month.AddDays(rng.Next(lastDay));
                Gstr3bSample.ReverseCharge(Gstr3bSample.Purchase(data, date, 0m, "IN:reverse-charge-cgst-sgst"), data, "SUP-LANDLORD", "Shop rent",
                    Math.Round((decimal)(rng.NextDouble() * 50_000 + 5_000), 2));
            }

            for (int x = 0; x < 6; x++)
            {
                var date = month.AddDays(rng.Next(lastDay));
                data.Expenses.Add(new Expense
                {
                    Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = x % 2 == 0 ? "SUP-COMPOSITION" : null, Description = "Flowers",
                    OriginalCurrency = "INR", Amount = 2_000m, Total = 2_000m, TotalUSD = 2_000m, TaxCodeId = x % 3 == 0 ? "IN:fuel" : "IN:exempt"
                });
            }

            var invoiceDays = Enumerable.Range(0, InvoicesPerMonth).Select(_ => rng.Next(lastDay)).Order().ToList();
            foreach (int day in invoiceDays)
                AddInvoice(data, rng, month.AddDays(day), ++invoiceNumber);

            for (int s = 0; s < SalesPerMonth; s++)
            {
                var sale = GstReturnListTests.Sale(data, month.AddDays(rng.Next(lastDay)), Math.Round((decimal)(rng.NextDouble() * 80_000 + 1_000), 2),
                    s % 7 == 0 ? "IN:cgst-sgst-5" : "IN:cgst-sgst-18");
                sale.ReferenceNumber = $"CS/{m:D2}/{s:D3}";
            }
        }

        var statements = new List<Gstr2bStatement>();
        for (int m = 0; m < Months - 1; m++)
        {
            DateTime month = First.AddMonths(m);
            if (month == NoGstr2b)
                continue;
            var statement = new Gstr2bStatement
            {
                Gstin = Gstin, ReturnPeriod = month.ToString("MMyyyy", CultureInfo.InvariantCulture), GeneratedOn = month.AddMonths(1).AddDays(13),
                FileName = $"returns_{month:MMyyyy}_R2B_{Gstin}.zip", Documents = [.. documents[month]]
            };
            data.Gstr2bStatements = Gstr2bMatching.WithImported(data, reg, statement, month.AddMonths(1).AddDays(14));
            var imported = data.Gstr2bStatements.Single(s => s.ReturnPeriod == statement.ReturnPeriod);
            DateTime made = month.AddMonths(1).AddDays(15);
            imported.Choices =
            [
                .. keeps[month].Select(d => Choice(d, Gstr2bChoiceKind.KeepMine, made)),
                .. rejects[month].Select(d => Choice(d, Gstr2bChoiceKind.RejectInIms, made)),
                .. waits[month].Select(id => new Gstr2bChoice { Key = "exp:" + id, Kind = Gstr2bChoiceKind.Wait, MadeOn = made }),
                .. links[month].Select(l => Choice(l.Document, Gstr2bChoiceKind.Link, made, l.ExpenseId)),
                .. unmatches[month].Select(u => Choice(u.Document, Gstr2bChoiceKind.Unmatch, made, u.ExpenseId)),
            ];
            statements.Add(imported);
        }

        for (DateTime month = First; month <= LastFiled; month = month.AddMonths(1))
        {
            File(data, Gstr1.ReturnId, month, month.AddMonths(1).AddDays(10));
            File(data, Gstr3b.ReturnId, month, month.AddMonths(1).AddDays(19));
        }

        // Purchases entered after their month was filed, which a later GSTR-3B claims from the earlier GSTR-2B.
        foreach (var (document, supplier) in late)
        {
            if (document.Date >= LastFiled)
                continue;
            decimal rate = Math.Round((document.Igst + document.Cgst + document.Sgst) / document.Taxable * 100m);
            Purchase(data, catalog, supplier, document.Number, document.Date, document.Taxable, rate, meals: false, bill: null);
        }

        return data;
    }

    private static Gstr2bChoice Choice(Gstr2bDocument document, Gstr2bChoiceKind kind, DateTime made, string? expenseId = null) => new()
    {
        Key = Gstr2bMatching.KeyOf(document), Kind = kind, ExpenseId = expenseId, Figures = Gstr2bMatching.Fingerprint(document), MadeOn = made
    };

    private static void File(CompanyData data, string returnId, DateTime month, DateTime filedOn)
    {
        var reg = Reg(data);
        var ret = GstSchemes.EndingBetween(data, reg, month, month.AddMonths(1).AddDays(-1), Rules)
            .Single(r => r.Rule.Id == returnId && r.PeriodStart == month);
        var forReturn = GstSchemes.For(reg, ret);
        var figures = GstReturnBooks.Baseline(new GstReturnQuery(data, forReturn, ret, Rules));
        var (filed, payment) = GstFilings.Record(data, forReturn, ret, figures, new GstFilingDetails(filedOn, "AA27" + month.ToString("MMyy", CultureInfo.InvariantCulture) + "0012345"), rules: Rules);
        GstFilings.Add(data, filed, payment);
    }

    private static string FinancialYear(DateTime date)
    {
        int year = DocumentNumbering.FinancialYearOf(date);
        return $"{year % 100:D2}-{(year + 1) % 100:D2}";
    }

    private static void AddSuppliers(CompanyData data, Random rng)
    {
        for (int i = 0; i < SupplierCount; i++)
        {
            string state = States[i % States.Length];
            string pan = $"AA{(char)('A' + i % 26)}F{(char)('A' + i / 26 % 26)}{1000 + i:D4}{(char)('A' + rng.Next(26))}";
            string first14 = state + pan + "1Z";
            data.Suppliers.Add(new Supplier
            {
                Id = $"SUP-B{i + 1:D3}", Name = $"Supplier {i + 1:D3} Traders", Email = $"accounts{i + 1}@example.com",
                India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = first14 + IndianIds.GstinCheckCharacter(first14) }
            });
        }

        data.Suppliers.Add(new Supplier { Id = "SUP-LANDLORD", Name = "Suresh Bhosale", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.ShopRent } });
        data.Suppliers.Add(new Supplier { Id = "SUP-COMPOSITION", Name = "Pune Flower Stall", India = new SupplierIndia { GstStatus = GstStatus.Composition, Gstin = "27AAKPF1234Q1ZC" } });
    }

    private static Supplier SupplierAt(CompanyData data, int supplier) => data.Suppliers[supplier];

    private static bool InterState(CompanyData data, int supplier) =>
        !SupplierAt(data, supplier).India!.Gstin!.StartsWith("27", StringComparison.Ordinal);

    private static string Code(CompanyData data, int supplier, decimal rate, bool meals)
    {
        if (meals)
            return InterState(data, supplier) ? "IN:meals-igst" : "IN:meals-cgst-sgst";
        return InterState(data, supplier) ? (rate == 5m ? "IN:igst-5" : "IN:igst-18") : rate == 5m ? "IN:cgst-sgst-5" : "IN:cgst-sgst-18";
    }

    private static Expense Purchase(CompanyData data, TaxCodeCatalog catalog, int supplier, string number, DateTime date, decimal taxable, decimal rate,
        bool meals, int? bill)
    {
        var code = Code(data, supplier, rate, meals);
        var parts = TaxPartMath.Compute(catalog.Resolve(code, date)!, taxable, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var expense = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = SupplierAt(data, supplier).Id, Description = "Stock",
            OriginalCurrency = "INR", Quantity = 1, UnitPrice = taxable, Amount = taxable, Total = taxable + tax, TotalUSD = taxable + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = code, TaxParts = parts,
            LineItems = [new() { Description = "Stock", Quantity = 1, UnitPrice = taxable }],
            Gst = new ExpenseGst { SupplierInvoiceNumber = number }
        };
        if (bill is { } paid)
        {
            // Some bills are paid on time, some after 180 days and some not yet.
            expense.DueDate = date.AddDays(30);
            expense.PaidDate = paid switch { 0 => date.AddDays(20), 1 => date.AddDays(200), _ => null };
        }

        data.Expenses.Add(expense);
        return expense;
    }

    private static Gstr2bDocument DocumentFor(CompanyData data, int supplier, string number, DateTime date, decimal taxable, decimal rate)
    {
        var tax = Math.Round(taxable * rate / 100m, 2);
        var inter = InterState(data, supplier);
        var cgst = Math.Round(tax / 2, 2);
        return new Gstr2bDocument
        {
            SupplierGstin = SupplierAt(data, supplier).India!.Gstin!, SupplierName = SupplierAt(data, supplier).Name, Number = number, Date = date,
            Value = taxable + tax, PlaceOfSupply = "27", Taxable = taxable,
            Igst = inter ? tax : 0m, Cgst = inter ? 0m : cgst, Sgst = inter ? 0m : tax - cgst,
        };
    }

    private static void AddInvoice(CompanyData data, Random rng, DateTime date, int number)
    {
        int roll = rng.Next(100);
        LineItem[] lines;
        string customer;
        if (roll < 60)
        {
            customer = Gstr1SampleBooks.WalkIn;
            lines = rng.Next(3) == 0
                ? [Line(data, Curtain, rng.Next(1, 6), code: "IN:cgst-sgst-5")]
                : [Line(data, Chair, rng.Next(1, 3)), Line(data, Lamp, rng.Next(0, 3))];
        }
        else if (roll < 85)
        {
            customer = rng.Next(2) == 0 ? Cafe : Gstr1SampleBooks.Kothari;
            lines = [Line(data, Table, rng.Next(1, 3)), Line(data, Chair, rng.Next(2, 8)), Line(data, Fitting, 1, Math.Round((decimal)(rng.NextDouble() * 5_000 + 500), 2))];
        }
        else if (roll < 93)
        {
            customer = Goa;
            lines = [Line(data, Stool, rng.Next(2, 8), code: "IN:igst-18"), Line(data, Fitting, 1, 3_000m, "IN:igst-18")];
        }
        else if (roll < 98)
        {
            customer = Gstr1SampleBooks.Surat;
            lines = [Line(data, Chair, rng.Next(1, 3), code: "IN:igst-18")];
        }
        else
        {
            customer = Ravi;
            lines = [Line(data, Table, rng.Next(2, 4), code: "IN:igst-18"), Line(data, Chair, 6, code: "IN:igst-18")];
        }

        lines = lines.Where(l => l.Quantity > 0).ToArray();
        int year = DocumentNumbering.FinancialYearOf(date);
        string printed = $"INV/{FinancialYear(date)}/{number:D4}";
        decimal total = lines.Sum(l => Math.Round(l.Subtotal * (1m + (IndiaInvoices.RateInCode(l.TaxCodeId) ?? 0m) / 100m), 2));
        var invoice = Invoice(printed, customer, total, lines);
        invoice.IssueDate = date;
        invoice.DueDate = date.AddDays(15);
        int status = rng.Next(400);
        invoice.Status = status == 0 ? InvoiceStatus.Cancelled : status == 1 ? InvoiceStatus.Draft : status < 200 ? InvoiceStatus.Paid : InvoiceStatus.Sent;
        invoice.Series = new SeriesNumber { Kind = IndiaDocumentKind.TaxInvoice, Year = year, Number = number };
        data.Invoices.Add(invoice);
    }
}
