using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Spain;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>The design's two businesses and their 2026 books, the same figures the screens show: Lucía Ferrer Puig, designer, and Tostadores del Rastro S.L.</summary>
internal static class SpainBooks
{
    private static readonly SalesTaxRulesService Rules = SalesTaxRulesService.Shared;

    public sealed class English : ITranslationProvider
    {
        public string Translate(string text) => text;
    }

    public static CompanyData Designer()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Lucía Ferrer Puig";
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.Country = "Spain";
        company.SalesTaxRegistrations = [SpainTestKit.Registration("24587316V")];
        company.Spain = new CompanySpain
        {
            IncomeTax = SpainIncomeTax.DirectSimplified, Professional = true, ActivityStart = new DateTime(2025, 5, 5), NewProfessional = true, LastYearNetIncome = 6850m
        };
        data.Settings.Localization.Currency = "EUR";

        Customer(data, "CUS-ES-01", "Editorial Mar de Fons S.L.", "B46921474", withholds: true);
        Customer(data, "CUS-ES-02", "Horchatería La Vall S.L.", "B98374150", withholds: true);
        Customer(data, "CUS-ES-03", "Cooperativa Agrícola Sant Vicent Coop. V.", "F46023180", withholds: true);
        Customer(data, "CUS-ES-04", null, "53219874J", withholds: false, name: "Marta Soler Ribes");
        Customer(data, "CUS-ES-05", null, "20418735W", withholds: false, name: "Joan Puig Sanchis");
        Customer(data, "CUS-ES-06", null, "44872019P", withholds: false, name: "Pilar Giner Mas");

        (int Month, int Day, string Customer, decimal Amount)[] invoices =
        [
            (1, 12, "CUS-ES-01", 1200m), (2, 3, "CUS-ES-02", 850m), (2, 20, "CUS-ES-04", 380m), (3, 16, "CUS-ES-03", 1500m),
            (4, 8, "CUS-ES-01", 1400m), (5, 5, "CUS-ES-02", 600m), (5, 27, "CUS-ES-03", 900m), (6, 18, "CUS-ES-05", 450m),
            (7, 10, "CUS-ES-01", 2100m), (9, 4, "CUS-ES-02", 950m), (9, 24, "CUS-ES-03", 700m), (10, 6, "CUS-ES-01", 1800m),
            (10, 22, "CUS-ES-02", 1100m), (11, 12, "CUS-ES-03", 1250m), (12, 1, "CUS-ES-06", 320m), (12, 18, "CUS-ES-01", 800m)
        ];
        var number = 0;
        foreach (var (month, day, customer, amount) in invoices)
        {
            var id = $"F2026-{++number:0000}";
            LineItem[] lines = number switch
            {
                15 => [Line(1, 240m, "ES:standard"), Line(2, 40m, "ES:standard")],
                16 => [Line(16, 50m, "ES:standard")],
                _ => [Line(1, amount, "ES:standard")]
            };
            AddInvoice(data, id, customer, new DateTime(2026, month, day), lines);
        }

        for (var month = 1; month <= 12; month++)
        {
            var on = new DateTime(2026, month, 1);
            AddExpense(data, "SUP-ES-01", on.AddDays(1), 250m, "ES:standard");
            AddExpense(data, "SUP-ES-03", on.AddDays(4), 35m, "ES:standard");
            AddExpense(data, "SUP-ES-04", on.AddDays(2), 45m, "ES:standard");
            AddExpense(data, "SUP-ES-02", on.AddDays(9), 60m, "ES:standard");
            AddExpense(data, null, on.AddMonths(1).AddDays(-1), month <= 4 ? 80m : 294m, null);
        }

        // R2026-0001 takes one 40 € colour variant off F2026-0015.
        var date = new DateTime(2026, 12, 10);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve("ES:standard", date)!, 40m, amountIncludesTax: false);
        data.CorrectionNotes = [new CorrectionNote
        {
            Id = "CN-ES-0001", Number = "R2026-0001", Kind = DocumentKind.CreditNote, Correction = CorrectionKind.CreditPart, Date = date,
            InvoiceId = "F2026-0015", CustomerId = "CUS-ES-06", Taxable = 40m, TaxParts = parts, Tax = TaxPartMath.Tax(parts),
            Total = 40m + TaxPartMath.Tax(parts), Status = CorrectionNoteStatus.Issued
        }];
        return data;
    }

    public static CompanyData Shop()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Tostadores del Rastro S.L.";
        company.BusinessType = CompanyInfo.LimitedCompany;
        company.Country = "Spain";
        company.SalesTaxRegistrations = [SpainTestKit.Registration(SpainTestKit.Nif)];
        company.Spain = new CompanySpain { IncomeTax = SpainIncomeTax.Company };
        data.Settings.Localization.Currency = "EUR";

        Customer(data, "CUS-ES-11", "Café Botánico S.L.", "B87520938", withholds: false);
        Customer(data, "CUS-ES-12", "La Tostada de Lavapiés S.L.", "B86120375", withholds: false);
        Supplier(data, "SUP-ES-11", "Cafés del Estrecho S.A.", "A11048279");
        Supplier(data, "SUP-ES-12", "Patrimonial Ribera de Curtidores S.L.", "B87943122");
        Supplier(data, "SUP-ES-13", "Álvaro Medina Cuesta", "50394127T");
        Supplier(data, "SUP-ES-14", "Nerea Campos Villalba", "29381046H");
        Supplier(data, "SUP-ES-15", "Eléctrica Centro S.A.", "A86730157");
        Supplier(data, "SUP-ES-16", "Envases Arganzuela S.L.", "B85304715");

        decimal[] coffee = [6420m, 6180m, 7050m, 7310m, 7640m, 6890m, 5120m, 4380m, 7260m, 8200m, 8900m, 11400m];
        decimal[] merch = [380m, 310m, 420m, 460m, 510m, 440m, 290m, 240m, 470m, 520m, 780m, 1460m];
        decimal[] botanico = [1120m, 1090m, 1180m, 1210m, 1260m, 1150m, 960m, 840m, 1190m, 1180m, 1230m, 1240m];
        decimal[] tostada = [290m, 280m, 300m, 310m, 330m, 300m, 250m, 220m, 310m, 310m, 320m, 340m];
        var number = 0;
        for (var month = 1; month <= 12; month++)
        {
            var end = new DateTime(2026, month, 1).AddMonths(1).AddDays(-1);
            AddTakings(data, $"REV-ES-{month:00}", end, coffee[month - 1], merch[month - 1]);
            AddInvoice(data, $"F2026-{++number:0000}", "CUS-ES-11", new DateTime(2026, month, 5), [Line(botanico[month - 1] / 20m, 20m, "ES:reduced")]);
            AddInvoice(data, $"F2026-{++number:0000}", "CUS-ES-12", new DateTime(2026, month, 12), [Line(tostada[month - 1] / 20m, 20m, "ES:reduced")]);

            var on = new DateTime(2026, month, 1);
            AddExpense(data, "SUP-ES-12", on, 1800m, "ES:standard",
                new ExpenseSpain { Kind = SpainWithholdingKind.Rent, Rate = 19m, Base = 1800m, Amount = 342m, CadastralReference = "9826104VK4792F0001PT" });
            AddExpense(data, "SUP-ES-13", on.AddDays(27), 250m, "ES:standard",
                new ExpenseSpain { Kind = SpainWithholdingKind.Professional, Rate = 15m, Base = 250m, Amount = 37.5m });
            AddExpense(data, "SUP-ES-15", on.AddDays(14), month is >= 6 and <= 8 ? 340m : 310m, "ES:standard");
            if (month % 3 == 1)
            {
                AddExpense(data, "SUP-ES-11", on.AddDays(8), 5200m, "ES:reduced");
                AddExpense(data, "SUP-ES-16", on.AddDays(10), 640m, "ES:standard");
            }
        }
        AddExpense(data, "SUP-ES-14", new DateTime(2026, 12, 18), 900m, "ES:standard",
            new ExpenseSpain { Kind = SpainWithholdingKind.Professional, Rate = 15m, Base = 900m, Amount = 135m });
        return data;
    }

    private static void Customer(CompanyData data, string id, string? company, string nif, bool withholds, string? name = null) =>
        data.Customers.Add(new Customer
        {
            Id = id, Name = name ?? company!, CompanyName = company, TaxNumber = nif,
            Address = new Address { City = "València", Country = "Spain" },
            Spain = withholds ? new CustomerSpain { WithholdsIrpf = true } : null
        });

    private static void Supplier(CompanyData data, string id, string name, string nif) =>
        data.Suppliers.Add(new Supplier { Id = id, Name = name, TaxNumber = nif, Address = new Address { City = "Madrid", Country = "Spain" } });

    private static LineItem Line(decimal quantity, decimal unitPrice, string codeId) =>
        new() { Description = "Servicio", Quantity = quantity, UnitPrice = unitPrice, TaxCodeId = codeId };

    public static Invoice AddInvoice(CompanyData data, string number, string customerId, DateTime issued, LineItem[] lines)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var subtotal = InvoiceMath.Subtotal(lines);
        var parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, code => catalog.Resolve(code, issued), pricesIncludeTax: false);
        var tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(30), LineItems = [.. lines],
            Subtotal = subtotal, TaxAmount = tax, TaxParts = parts, Total = subtotal + tax, TotalUSD = subtotal + tax, OriginalCurrency = "EUR",
            Status = InvoiceStatus.Sent, CreatedAt = issued, UpdatedAt = issued
        };
        invoice.Spain = SpainCompany.Withholding(data, invoice);
        data.Invoices.Add(invoice);
        return invoice;
    }

    private static void AddTakings(CompanyData data, string id, DateTime end, decimal coffee, decimal merch)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var parts = TaxPartMath.Compute(catalog.Resolve("ES:reduced", end)!, coffee, amountIncludesTax: false)
            .Concat(TaxPartMath.Compute(catalog.Resolve("ES:standard", end)!, merch, amountIncludesTax: false)).ToList();
        var tax = TaxPartMath.Tax(parts);
        data.Revenues.Add(new Revenue
        {
            Id = id, Date = end, Description = "Ventas de la tienda", OriginalCurrency = "EUR", Subtotal = coffee + merch, Total = coffee + merch + tax,
            TotalUSD = coffee + merch + tax, TaxAmount = tax, TaxAmountUSD = tax, TaxParts = parts, PaymentMethod = PaymentMethod.CreditCard
        });
    }

    private static void AddExpense(CompanyData data, string? supplierId, DateTime on, decimal net, string? codeId, ExpenseSpain? withheld = null)
    {
        var parts = codeId == null ? [] : TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, on)!, net, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = $"EXP-ES-{data.Expenses.Count + 1:000}", SupplierId = supplierId, Date = on, Description = "Gasto", Quantity = 1, UnitPrice = net, Amount = net,
            TaxAmount = tax, TaxAmountUSD = tax, TaxRate = parts.Count > 0 ? parts[0].Percent : 0m, TaxCodeId = codeId, TaxParts = parts,
            Total = net + tax, TotalUSD = net + tax, OriginalCurrency = "EUR", PaymentMethod = PaymentMethod.BankTransfer, Spain = withheld
        });
    }
}
