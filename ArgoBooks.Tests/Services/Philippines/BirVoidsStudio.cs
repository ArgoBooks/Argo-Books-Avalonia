using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Philippines;
using Xunit;

namespace ArgoBooks.Tests.Services.Philippines;

/// <summary>Tests that turn the Singapore and Philippines switch run one at a time, because every test in the run reads it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class BirVoidsReleaseCollection
{
    public const string Name = "BirVoidsRelease";
}

/// <summary>Sets the Singapore and Philippines switch for one test and puts back what it was when disposed.</summary>
internal sealed class BirVoidsReleaseScope : IDisposable
{
    private readonly bool _ready = SgPhRelease.Ready;

    public BirVoidsReleaseScope(bool ready) => SgPhRelease.Ready = ready;

    public void Dispose() => SgPhRelease.Ready = _ready;
}

/// <summary>The design's studio, Amorsolo Creative Studio, Inc.: its customers, July to December 2026 invoices and the collections less the 2% its customers withhold.</summary>
internal static class BirVoidsStudio
{
    public const string Tin = "008-456-219-00000";

    private static readonly (string Customer, string What, decimal Amount)[][] Months =
    [
        [("CUS-001", "Brand campaign design, phase 1", 180000m), ("CUS-002", "Packaging design, 6 SKUs", 96000m), ("CUS-004", "Menu and signage design", 28500m)],
        [("CUS-003", "App illustration set", 145000m), ("CUS-001", "Brand campaign design, phase 2", 180000m), ("CUS-002", "Label refresh, 3 SKUs", 42000m)],
        [("CUS-001", "Brand campaign design, phase 3", 180000m), ("CUS-003", "Website illustrations", 118000m), ("CUS-004", "Loyalty card and stickers", 16800m)],
        [("CUS-002", "Packaging design, holiday range", 104000m), ("CUS-003", "Social media templates", 58000m), ("CUS-001", "Showroom wayfinding", 152000m)],
        [("CUS-001", "Brand campaign design, phase 4", 180000m), ("CUS-002", "Trade fair booth graphics", 88000m), ("CUS-004", "Holiday menu design", 14500m)],
        [("CUS-003", "Annual report layout", 220000m), ("CUS-001", "Brand guidelines book", 136000m), ("CUS-002", "Catalogue design", 92000m)],
    ];

    /// <summary>The studio with its customers and no transactions.</summary>
    public static CompanyData Company() => Setup(new CompanyData());

    /// <summary>Makes the company the studio, with its customers and no transactions.</summary>
    public static CompanyData Setup(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = "Amorsolo Creative Studio, Inc.";
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Philippines";
        company.City = "Makati City";
        company.Address = "Unit 1204, 117 Dela Rosa Street, Legaspi Village";
        company.PostalCode = "1229";
        company.Philippines = new CompanyPhilippines
        {
            Tin = "008456219", BranchCode = "00000", VatRegistered = true,
            Cas = new BirCasRegistration { AcNumber = "AC_050_012026_000087", AcIssuedOn = new DateTime(2026, 1, 12) },
            WithholdingCustomers =
            [
                new BirWithholdingCustomer { CustomerId = "CUS-001", Percent = 2m, Atc = "WC160" },
                new BirWithholdingCustomer { CustomerId = "CUS-002", Percent = 2m, Atc = "WC160" },
                new BirWithholdingCustomer { CustomerId = "CUS-003", Percent = 2m, Atc = "WC160" },
            ]
        };
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Carlo Reyes", CompanyName = "Bantayan Land Corporation" });
        data.Customers.Add(new Customer { Id = "CUS-002", Name = "Liza Mendoza", CompanyName = "Pasig River Foods, Inc." });
        data.Customers.Add(new Customer { Id = "CUS-003", Name = "Paolo Villanueva", CompanyName = "Luzon Digital Bank, Inc." });
        data.Customers.Add(new Customer { Id = "CUS-004", Name = "Tess Aquino", CompanyName = "Café Intramuros" });
        data.Suppliers.Add(new Supplier { Id = "SUP-002", Name = "Makati Power Distribution Co." });
        return data;
    }

    /// <summary>A service invoice with 12% VAT on the amount before tax.</summary>
    public static Invoice Invoice(CompanyData data, string number, string customerId, DateTime issued, decimal net, string what = "Design services")
    {
        var invoice = new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(30), OriginalCurrency = "PHP",
            LineItems = [new LineItem { Description = what, Quantity = 1, UnitPrice = net }],
            Subtotal = net, TaxAmount = net * 0.12m, Total = net * 1.12m, Balance = net * 1.12m, Status = InvoiceStatus.Sent
        };
        invoice.BirCwt = BirWithholding.Sale(data, invoice);
        data.Invoices.Add(invoice);
        return invoice;
    }

    public static Expense Purchase(CompanyData data, string id, string reference, DateTime date, decimal net) => Add(data, new Expense
    {
        Id = id, ReferenceNumber = reference, Date = date, Description = "Electricity", SupplierId = "SUP-002", OriginalCurrency = "PHP",
        Amount = net, TaxAmount = net * 0.12m, Total = net * 1.12m, Quantity = 1, UnitPrice = net
    });

    private static Expense Add(CompanyData data, Expense purchase)
    {
        data.Expenses.Add(purchase);
        return purchase;
    }

    /// <summary>The studio's six months: three invoices a month, each collected a month later less what the customer withholds.</summary>
    public static CompanyData Books()
    {
        var data = Company();
        var number = 129;
        var receipt = 201;
        for (var m = 0; m < 6; m++)
        {
            var month = new DateTime(2026, 7, 1).AddMonths(m);
            var days = new[] { 3, 12, 21 };
            for (var i = 0; i < 3; i++)
            {
                var (customer, what, amount) = Months[m][i];
                if (number == 146)
                    number++;
                Invoice(data, $"SI-{number++:000000}", customer, month.AddDays(days[i] - 1), amount, what);
            }
        }

        foreach (var invoice in data.Invoices.Where(i => i.IssueDate.AddDays(30) <= new DateTime(2026, 12, 31)).ToList())
        {
            var paidOn = invoice.IssueDate.AddDays(invoice.IssueDate.Day % 2 == 0 ? 28 : 30);
            data.Payments.Add(new Payment
            {
                Id = $"PAY-CR-{receipt}", InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = paidOn, OriginalCurrency = "PHP",
                Amount = invoice.Total - BirBooks.WithheldOn(invoice), ReferenceNumber = $"CR-{receipt++:000000}"
            });
        }

        return data;
    }
}
