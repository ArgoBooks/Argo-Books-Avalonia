using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>The sample shop with its December goods sales to Kothari Developers, Goa Coastal Resorts and Ravi Menon, for the E-way bills window (S12).</summary>
internal static class SampleEwayBills
{
    public static CompanyData Company()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = IndiaSampleViewModel.CompanyName;
        company.Address = IndiaSampleViewModel.AddressLines[0];
        company.City = IndiaSampleViewModel.City;
        company.PostalCode = "411004";
        company.ProvinceState = IndiaSampleViewModel.State.IsoCode;
        company.Country = "India";
        data.Settings.Localization.Currency = "INR";
        company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-GST", Country = "IN", AgencyId = IndiaCompany.GstAgencyId, IsHome = true, Number = IndiaSampleViewModel.Gstin,
            FilingMethodId = "regular", YearStartMonth = 4, India = new GstRegistrationDetails()
        });

        for (var i = 0; i < IndiaSampleViewModel.Products.Count; i++)
        {
            var p = IndiaSampleViewModel.Products[i];
            data.Products.Add(new Product
            {
                Id = $"PRD-IN-{i + 1}", Name = p.Name, UnitPrice = p.Price, ItemType = p.IsService ? "Service" : "Product",
                India = new ProductIndia { HsnCode = p.Hsn, GstUnit = p.GstUnit, GstRate = p.GstRate }
            });
        }

        Sale(data, IndiaSampleViewModel.CreditedInvoice, IndiaSampleViewModel.KothariInvoiceDate, "Kothari Developers LLP",
            "Kothari House, Baner Road", "Pune", "411045", IndiaSampleViewModel.KothariInvoiceLines, 12, "MH12AB4521", "1412 0987 6543");
        Sale(data, IndiaSampleViewModel.GoaInvoice, IndiaSampleViewModel.GoaInvoiceDate, "Goa Coastal Resorts Pvt Ltd",
            "Candolim Beach Road, Candolim", "Bardez", "403515", IndiaSampleViewModel.GoaInvoiceLines, 450, "MH12CD7788", "1412 1188 0412");
        Sale(data, IndiaSampleViewModel.RaviInvoice, IndiaSampleViewModel.RaviInvoiceDate, "Ravi Menon",
            "No. 42, 8th Cross, Indiranagar", "Bengaluru", "560038", IndiaSampleViewModel.RaviInvoiceLines, 840, null, null);
        return data;
    }

    private static void Sale(CompanyData data, string number, DateTime date, string name, string street, string city, string pin,
        IReadOnlyList<IndiaSampleLine> lines, int km, string? vehicle, string? ewayBill)
    {
        var sample = IndiaSampleViewModel.Customers.First(c => c.Name == name);
        var id = $"CUS-{data.Customers.Count + 1}";
        data.Customers.Add(new Customer
        {
            Id = id, Name = name, TaxNumber = sample.Gstin,
            Address = new Address { Street = street, City = city, ZipCode = pin, State = sample.State.IsoCode!, Country = "India" }
        });

        var items = lines.Select(l => new LineItem
        {
            ProductId = data.Products.First(p => p.Name == l.Description).Id,
            Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Rate,
            HsnCode = l.Hsn, GstUnit = l.Unit, GstRate = l.GstRate
        }).ToList();
        var subtotal = lines.Sum(l => l.Taxable);
        var total = lines.Sum(l => l.Amount);
        data.Invoices.Add(new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = id, IssueDate = date, DueDate = date.AddDays(30),
            LineItems = items, Subtotal = subtotal, TaxAmount = total - subtotal, Total = total, Balance = total,
            OriginalCurrency = "INR", Status = InvoiceStatus.Sent,
            India = new InvoiceIndia
            {
                Kind = IndiaDocumentKind.TaxInvoice, PlaceOfSupply = sample.StateCode, DistanceKm = km,
                VehicleNumber = vehicle, EwayBillNumber = ewayBill
            }
        });
    }
}
