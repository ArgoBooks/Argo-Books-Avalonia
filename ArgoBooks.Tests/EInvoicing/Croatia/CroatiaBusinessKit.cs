using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Croatia;

/// <summary>A Croatian business invoicing another through the real module: a VAT-registered Zagreb company with its products' KPD codes and a customer in Split.</summary>
internal static class CroatiaBusinessKit
{
    public static readonly DateTime IssueDay = new(2027, 3, 10);

    public static CompanyData Business(EInvoiceRouteChoice route = EInvoiceRouteChoice.Live)
    {
        var data = CroatiaTestKit.Company();
        var company = data.Settings.Company;
        company.Address = "Ilica 1";
        company.City = "Zagreb";
        company.PostalCode = "10000";
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "HR", AgencyId = "hr-pu", IsHome = true, Number = "HR" + CroatiaTestKit.SellerOib });

        var customer = data.Customers.Single();
        customer.CompanyName = "Kupac d.o.o.";
        customer.Name = "Marko Marić";
        customer.Address = new Address { Street = "Riva 2", City = "Split", ZipCode = "21000", Country = "Croatia" };

        data.Products.Add(new Product { Id = "PRD-1", Name = "Izrada aplikacija", ItemType = "Service", KpdCode = "62.10.11" });
        data.Products.Add(new Product { Id = "PRD-2", Name = "Tehnička podrška", ItemType = "Service", KpdCode = "62.20.30" });
        data.Products.Add(new Product { Id = "PRD-3", Name = "Tečaj engleskog jezika", ItemType = "Service", KpdCode = "85.59.01" });

        var settings = data.Settings.EInvoicing!.Croatia!;
        settings.Route = route;
        settings.FetchIncoming = false;
        return data;
    }

    /// <summary>A euro invoice for two services at 25% VAT, 750.00 net and 187.50 VAT, with a VAT-exempt language course of 200.00 when asked.</summary>
    public static Invoice Invoice(bool withExemptLine = false, string id = "INV-1")
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = "#" + id,
            CustomerId = "CUS-1",
            IssueDate = IssueDay,
            DueDate = IssueDay.AddDays(14),
            OriginalCurrency = "EUR",
            Status = InvoiceStatus.Draft,
            LineItems =
            [
                new LineItem { Description = "Izrada aplikacija", ProductId = "PRD-1", Quantity = 2, UnitPrice = 300m, Unit = "hr", TaxCodeId = "HR:standard" },
                new LineItem { Description = "Tehnička podrška", ProductId = "PRD-2", Quantity = 1, UnitPrice = 150m, TaxCodeId = "HR:standard" }
            ]
        };
        if (withExemptLine)
            invoice.LineItems.Add(new LineItem { Description = "Tečaj engleskog jezika", ProductId = "PRD-3", Quantity = 1, UnitPrice = 200m, TaxCodeId = "HR:exempt-education" });
        invoice.Subtotal = withExemptLine ? 950m : 750m;
        invoice.TaxAmount = 187.50m;
        invoice.Total = invoice.Subtotal + invoice.TaxAmount;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    /// <summary>Issues the invoice as the invoice window does, books it as sent and queues it.</summary>
    public static EInvoiceIssue IssueAsSent(CompanyData data, Invoice invoice)
    {
        var issue = EInvoiceIssuer.Begin(data, invoice) ?? throw new InvalidOperationException("E-invoicing did not apply.");
        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        invoice.Status = InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        issue.Complete();
        return issue;
    }

    /// <summary>Issues a correction that changes the first line's quantity to <paramref name="quantity"/>.</summary>
    public static (CorrectionNote Note, EInvoiceIssue Issue) Correct(CompanyData data, Invoice invoice, CorrectionKind kind, decimal quantity)
    {
        var note = EInvoiceCorrections.Start(data, invoice, kind, IssueDay.AddDays(1));
        note.After![0].Quantity = quantity;
        var corrected = EInvoiceCorrections.Issue(data, invoice, note);
        Assert.False(corrected.Issue.Stopped, string.Join(", ", corrected.Issue.Problems.Select(p => p.Code)));
        return (note, corrected.Issue);
    }
}
