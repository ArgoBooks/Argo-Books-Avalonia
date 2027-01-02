using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>
/// The sample shop's December 2026 sales as design section 3 and screen S15 give them: nine invoices to businesses in 4A, Ravi Menon's
/// in table 5, 53 counter sales in table 7, a credit note to Kothari Interiors, and INV/26-27/0420 cancelled.
/// </summary>
public static class Gstr1SampleBooks
{
    public const string Kothari = "CUS-KOTHARI";
    public const string WalkIn = "CUS-WALKIN";
    public const string GoaHome = "CUS-GOA-HOME";
    public const string Surat = "CUS-SURAT";

    public static readonly DateTime December = new(2026, 12, 1);
    public static readonly DateTime DecemberEnd = new(2026, 12, 31);

    public static CompanyData DecemberBooks()
    {
        var data = IndiaSampleBooks.Books();
        data.Customers.Add(new Customer
        {
            Id = Kothari, Name = "Kothari Developers LLP", TaxNumber = "27AAKFK3302L1ZA",
            Address = new Address { Street = "Baner Road", City = "Pune", State = "MH", ZipCode = "411045", Country = "India" }
        });
        data.Customers.Add(new Customer { Id = WalkIn, Name = "Walk-in customer", Address = new Address { City = "Pune", State = "MH", Country = "India" } });
        data.Customers.Add(new Customer { Id = GoaHome, Name = "Anita Fernandes", Address = new Address { City = "Panaji", State = "GA", Country = "India" } });
        data.Customers.Add(new Customer { Id = Surat, Name = "Harsh Patel", Address = new Address { City = "Surat", State = "GJ", Country = "India" } });

        Sale(data, 399, 1, Kothari, Line(data, Table, 1), Line(data, Chair, 4), Line(data, Fitting, 1, 4_400m));
        Sale(data, 405, 5, Cafe, Line(data, Chair, 7), Line(data, Fitting, 1, 2_800m));
        Sale(data, 412, 9, Kothari, Line(data, Chair, 8), Line(data, Fitting, 1, 8_800m));
        Sale(data, 416, 11, Goa, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Fitting, 1, 4_000m, "IN:igst-18"));
        Sale(data, 425, 15, Kothari, Line(data, Table, 1), Line(data, Chair, 1), Line(data, Fitting, 1, 1_600m));
        Sale(data, 438, 21, Cafe, Line(data, Stool, 6), Line(data, Lamp, 2), Line(data, Fitting, 1, 2_600m));
        Sale(data, 444, 23, Kothari, Line(data, Chair, 10), Line(data, Lamp, 5), Line(data, Fitting, 1, 400m));
        Sale(data, 449, 26, Goa, Line(data, Stool, 6, code: "IN:igst-18"), Line(data, Fitting, 1, 3_000m, "IN:igst-18"));
        Sale(data, 457, 29, Kothari, Line(data, Table, 1));
        Sale(data, 451, 27, Ravi, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Chair, 6, code: "IN:igst-18"),
            Line(data, Fitting, 1, 5_600m, "IN:igst-18"));

        // Counter sales fill every other number from 0398 to 0461, leaving out the cancelled 0420.
        var counter = new Queue<int>(Enumerable.Range(398, 64).Where(n => n is not (399 or 405 or 412 or 416 or 425 or 438 or 444 or 449 or 457 or 451 or 420)));
        void Counter(string customer, params LineItem[] lines)
        {
            int number = counter.Dequeue();
            Sale(data, number, Math.Min(31, 1 + (number - 398) / 2), customer, lines);
        }

        Counter(GoaHome, Line(data, Chair, 2, code: "IN:igst-18"), Line(data, Stool, 2, 3_600m, "IN:igst-18"));
        Counter(Surat, Line(data, Chair, 2, 6_000m, "IN:igst-18"));
        for (int i = 0; i < 10; i++) Counter(WalkIn, Line(data, Chair, 2), Line(data, Lamp, 3));
        for (int i = 0; i < 5; i++) Counter(WalkIn, Line(data, Chair, 1), Line(data, Stool, 2, 4_000m));
        for (int i = 0; i < 20; i++) Counter(WalkIn, Line(data, Curtain, 5, code: "IN:cgst-sgst-5"));
        for (int i = 0; i < 6; i++) Counter(WalkIn, Line(data, Table, 1));
        for (int i = 0; i < 10; i++) Counter(WalkIn, Line(data, Fitting, 1, 1_600m));

        var cancelled = Sale(data, 420, 13, WalkIn, Line(data, Lamp, 1));
        cancelled.Status = InvoiceStatus.Cancelled;

        data.CorrectionNotes =
        [
            new CorrectionNote
            {
                Id = "CN/26-27/0009", Number = "CN/26-27/0009", Kind = DocumentKind.CreditNote, Date = new DateTime(2026, 12, 18),
                InvoiceId = "INV/26-27/0412", CustomerId = Kothari, Status = CorrectionNoteStatus.Issued,
                Series = new SeriesNumber { Kind = DocumentKind.CreditNote, Year = 2026, Number = 9 },
                Lines =
                [
                    new CorrectionNoteLine { LineIndex = 0, Hsn = "9401", GstUnit = "NOS", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Quantity = 2, Taxable = 12_800m },
                    new CorrectionNoteLine { LineIndex = 1, Hsn = "9987", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Taxable = 5_200m }
                ],
                Taxable = 18_000m, Tax = 3_240m, Total = 21_240m
            }
        ];

        Voucher(data, "EXP-SI-1", 10, new DateTime(2026, 12, 1));
        Voucher(data, "EXP-SI-2", 11, new DateTime(2026, 12, 15));
        return data;
    }

    public static TaxRegistration Registration(CompanyData data) => IndiaCompany.GstRegistration(data)!;

    public static Gstr1Return December1(CompanyData? data = null)
    {
        data ??= DecemberBooks();
        return Gstr1.Build(data, Registration(data), December, DecemberEnd, rules: GstReturnListTests.Rules);
    }

    /// <summary>An invoice numbered INV/26-27/{number} on the given day of December, with its total worked out from its lines.</summary>
    public static Invoice Sale(CompanyData data, int number, int day, string customerId, params LineItem[] lines)
    {
        string printed = $"INV/26-27/{number:D4}";
        decimal total = lines.Sum(l => Math.Round(l.Subtotal * (1m + (IndiaInvoices.RateInCode(l.TaxCodeId) ?? 0m) / 100m), 2));
        var invoice = Invoice(printed, customerId, total, lines);
        invoice.IssueDate = new DateTime(2026, 12, day);
        invoice.Status = InvoiceStatus.Sent;
        invoice.Series = new SeriesNumber { Kind = DocumentKind.TaxInvoice, Year = 2026, Number = number };
        data.Invoices.Add(invoice);
        return invoice;
    }

    // A purchase from an unregistered supplier under reverse charge needs a self-invoice and a payment voucher, numbered from their own series.
    private static void Voucher(CompanyData data, string id, int number, DateTime date) =>
        data.Expenses.Add(new Expense
        {
            Id = id, Date = date, OriginalCurrency = "INR", Total = 10_000m, TotalUSD = 10_000m,
            Gst = new ExpenseGst
            {
                SelfInvoice = new GstDocument
                {
                    Number = $"SI/26-27/{number:D4}", Date = date, Series = new SeriesNumber { Kind = DocumentKind.SelfInvoice, Year = 2026, Number = number }
                },
                PaymentVoucher = new GstDocument
                {
                    Number = $"PV/26-27/{number:D4}", Date = date, Series = new SeriesNumber { Kind = DocumentKind.PaymentVoucher, Year = 2026, Number = number }
                }
            }
        });
}
