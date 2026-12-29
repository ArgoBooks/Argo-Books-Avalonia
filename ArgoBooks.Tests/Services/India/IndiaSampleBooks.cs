using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The sample company's books from design section 3: Deshmukh Home Furnishings in Pune, its products and its customers.</summary>
public static class IndiaSampleBooks
{
    public const string Gstin = "27AKXPD4821M1ZM";
    public const string UpiId = "deshmukhhome@hdfcbank";
    public const string Lut = "AD2703260012345";

    public const string Stool = "PRD-STOOL";
    public const string Lamp = "PRD-LAMP";
    public const string Fitting = "PRD-FIT";
    public const string Table = "PRD-TABLE";
    public const string Chair = "PRD-CHAIR";
    public const string Curtain = "PRD-CURTAIN";

    public const string Cafe = "CUS-CAFE";
    public const string Goa = "CUS-GOA";
    public const string Ravi = "CUS-RAVI";
    public const string Harbourline = "CUS-DUBAI";

    public static readonly DateTime InvoiceDate = new(2026, 12, 21);

    public static CompanyData Books(string filingMethod = "regular", bool registered = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Deshmukh Home Furnishings";
        company.Address = "Shop 4, Prabhat Road, Erandwane";
        company.City = "Pune";
        company.PostalCode = "411004";
        company.ProvinceState = "MH";
        company.Country = "India";
        company.India = new CompanyIndia { Pan = "AKXPD4821M", UpiId = UpiId, TurnoverLastYear = 2_40_00_000m };
        data.Settings.Localization.Currency = "INR";
        if (registered)
        {
            company.SalesTaxRegistrations.Add(new TaxRegistration
            {
                Id = "REG-GST", Country = "IN", AgencyId = IndiaCompany.GstAgencyId, IsHome = true, Number = Gstin,
                FilingMethodId = filingMethod, YearStartMonth = 4,
                India = new GstRegistrationDetails { Luts = [new GstLut { Year = 2026, Arn = Lut }] }
            });
        }

        Product(data, Table, "Teak dining table, 6-seater", 38_000m, "9403", "NOS", 18m);
        Product(data, Chair, "Office chair, high back", 6_400m, "9401", "NOS", 18m);
        Product(data, Stool, "Bar stool, sheesham", 4_500m, "9401", "NOS", 18m);
        Product(data, Lamp, "Pendant lamp, brass", 3_200m, "9405", "NOS", 18m);
        Product(data, Curtain, "Cotton curtain panel", 1_450m, "6303", "NOS", 5m);
        Product(data, Fitting, "Fitting and installation", 0m, "9987", null, 18m, service: true);

        Customer(data, Cafe, "Café Mocha Hospitality LLP", "27AAJFC8821P1ZT", "14 Lane 5, Koregaon Park", "Pune", "MH", "411001");
        Customer(data, Goa, "Goa Coastal Resorts Pvt Ltd", "30AACCG4410H1ZB", "Candolim Beach Road, Candolim", "Bardez", "GA", "403515");
        Customer(data, Ravi, "Ravi Menon", null, "No. 42, 8th Cross, Indiranagar", "Bengaluru", "KA", "560038");
        data.Customers.Add(new Customer
        {
            Id = Harbourline, Name = "Harbourline Interiors LLC",
            Address = new Address { Street = "Office 1204, Bay Square Building 9, Business Bay", City = "Dubai", Country = "United Arab Emirates" }
        });
        return data;
    }

    private static void Product(CompanyData data, string id, string name, decimal price, string hsn, string? unit, decimal rate, bool service = false) =>
        data.Products.Add(new Product
        {
            Id = id, Name = name, UnitPrice = price, ItemType = service ? "Service" : "Product",
            India = new ProductIndia { HsnCode = hsn, GstUnit = unit, GstRate = rate }
        });

    private static void Customer(CompanyData data, string id, string name, string? gstin, string street, string city, string state, string zip) =>
        data.Customers.Add(new Customer
        {
            Id = id, Name = name, TaxNumber = gstin,
            Address = new Address { Street = street, City = city, State = state, ZipCode = zip, Country = "India" }
        });

    /// <summary>A line of a product at its rate, coded the way the chooser codes it.</summary>
    public static LineItem Line(CompanyData data, string productId, decimal quantity, decimal? price = null, string code = "IN:cgst-sgst-18")
    {
        var product = data.GetProduct(productId)!;
        return new LineItem
        {
            ProductId = productId, Description = product.Name, Quantity = quantity, UnitPrice = price ?? product.UnitPrice,
            TaxCodeId = code, HsnCode = product.India!.HsnCode, GstUnit = product.India.GstUnit, GstRate = product.India.GstRate
        };
    }

    public static Invoice Invoice(string number, string customerId, decimal total, params LineItem[] lines) => new()
    {
        Id = number, InvoiceNumber = number, CustomerId = customerId,
        IssueDate = InvoiceDate, DueDate = new DateTime(2027, 1, 5),
        LineItems = [.. lines], Subtotal = lines.Sum(l => l.Subtotal), Total = total, Balance = total, OriginalCurrency = "INR"
    };

    /// <summary>INV/26-27/0438 to Café Mocha: 6 bar stools, 2 pendant lamps and fitting, ₹42,480.</summary>
    public static Invoice CafeMocha(CompanyData data) =>
        Invoice("INV/26-27/0438", Cafe, 42_480m, Line(data, Stool, 6), Line(data, Lamp, 2), Line(data, Fitting, 1, 2_600m));

    /// <summary>INV/26-27/0451 to Ravi Menon in Bengaluru: 2 dining tables, 6 chairs and fitting, ₹1,20,000 taxable and ₹21,600 IGST.</summary>
    public static Invoice RaviMenon(CompanyData data) =>
        Invoice("INV/26-27/0451", Ravi, 1_41_600m, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Chair, 6, code: "IN:igst-18"),
            Line(data, Fitting, 1, 5_600m, "IN:igst-18"));
}
