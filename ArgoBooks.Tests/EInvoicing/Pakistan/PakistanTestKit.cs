using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Pakistani;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Pakistan;

/// <summary>One call the fake PRAL gateway received.</summary>
internal sealed record PralCall(string Url, string Body, string? Token);

/// <summary>
/// Stands in for PRAL's DI gateway. Validate and post answer in the layout of DI API v1.12 sections 4.1.3 to 4.2.4, valid unless a
/// test queues another answer; the reference APIs answer as sections 5.1, 5.6, 5.9, 5.10 and 5.11 show.
/// </summary>
internal sealed class FakePral : HttpMessageHandler
{
    public const string Number = "4821736DI1801912807413";

    public List<PralCall> Calls { get; } = [];

    /// <summary>Answers to give in turn instead of the usual one; a function may also throw, as a dropped connection does.</summary>
    public Queue<Func<HttpResponseMessage>> Overrides { get; } = new();

    /// <summary>How long a post takes to answer, as a slow gateway does.</summary>
    public TimeSpan PostDelay { get; set; }

    public IEnumerable<PralCall> Posts => Calls.Where(c => c.Url.Contains("postinvoicedata"));
    public IEnumerable<PralCall> Validations => Calls.Where(c => c.Url.Contains("validateinvoicedata"));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var url = request.RequestUri!.ToString();
        Calls.Add(new PralCall(url, body, request.Headers.Authorization?.Parameter));
        if (PostDelay > TimeSpan.Zero && url.Contains("postinvoicedata"))
            await Task.Delay(PostDelay, cancellationToken);
        if (Overrides.Count > 0)
            return Overrides.Dequeue()();
        if (url.Contains("/pdi/v1/provinces"))
            return Json("""[{"stateProvinceCode": 7, "stateProvinceDesc": "PUNJAB"}, {"stateProvinceCode": 8, "stateProvinceDesc": "SINDH"}]""");
        if (url.Contains("/pdi/v1/uom"))
            return Json("""[{"uoM_ID": 77, "description": "Square Metre"}, {"uoM_ID": 13, "description": "KG"}, {"uoM_ID": 80, "description": "Meter"}]""");
        if (url.Contains("HS_UOM"))
            return Json("""[{"uoM_ID": 80, "description": "Meter"}]""");
        if (url.Contains("Get_Reg_Type"))
            return Json("""{"statuscode": "00", "REGISTRATION_NO": "5172460", "REGISTRATION_TYPE": "Registered"}""");
        if (url.Contains("statl"))
            return Json("""{"status code": "01", "status": "Active"}""");
        var items = (JsonNode.Parse(body)?["items"] as JsonArray)?.Count ?? 1;
        return Json(Valid(url.Contains("validateinvoicedata") ? null : Number, items));
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>FBR's valid answer (section 4.1.3), with an item number for each line when <paramref name="number"/> is given.</summary>
    public static string Valid(string? number, int items)
    {
        var statuses = string.Join(",", Enumerable.Range(1, items).Select(i =>
            $$"""{"itemSNo": "{{i}}", "statusCode": "00", "status": "Valid", "invoiceNo": {{(number == null ? "null" : $"\"{number}-{i}\"")}}, "errorCode": "", "error": ""}"""));
        var head = number == null ? string.Empty : $"\"invoiceNumber\": \"{number}\",";
        return $$"""
            { {{head}} "dated": "2027-02-06 16:20:07",
              "validationResponse": { "statusCode": "00", "status": "Valid", "error": "", "invoiceStatuses": [{{statuses}}] } }
            """;
    }

    /// <summary>FBR's "Invalid Response 2": the invoice 00 but an item 01 with its error code (section 4.1.5).</summary>
    public static string ItemRefused(string code, string text) => $$"""
        { "dated": "2027-02-06 16:20:07",
          "validationResponse": { "statusCode": "00", "status": "invalid", "error": "",
            "invoiceStatuses": [{"itemSNo": "1", "statusCode": "01", "status": "Invalid", "invoiceNo": null, "errorCode": "{{code}}", "error": "{{text}}"}] } }
        """;

    /// <summary>FBR's "Invalid Response 1": the invoice itself 01 with an error code and no items (section 4.1.4).</summary>
    public static string HeaderRefused(string code, string text) => $$"""
        { "dated": "2027-02-05 12:38:46",
          "validationResponse": { "statusCode": "01", "status": "Invalid", "errorCode": "{{code}}", "error": "{{text}}", "invoiceStatuses": null } }
        """;
}

/// <summary>Zarnigar Textiles of Azam Cloth Market, Lahore, as the design doc has it: NTN 4821736, a Punjab wholesaler posting to FBR.</summary>
internal static class PakistanTestKit
{
    public const string Ntn = "4821736";
    public const string Seaview = "CUS-002";
    public const string Bilal = "CUS-003";
    public const string Drill = "PRD-PK-L3";
    public const string Sheeting = "PRD-PK-L4";
    public const string Lawn = "PRD-PK-L1";

    /// <summary>Saturday 6 February 2027, the day the design's posted invoice went to FBR.</summary>
    public static readonly DateTime IssueDay = new(2027, 2, 6);

    public static CompanyData Company(bool production = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Zarnigar Textiles";
        company.Country = "Pakistan";
        company.ProvinceState = "PB";
        company.City = "Lahore";
        company.Address = "Shop 27, Block C, Azam Cloth Market";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-PK", Country = "PK", AgencyId = "pk-fbr", Frequency = SalesTaxFrequency.Monthly, IsHome = true, FilingMethodId = "regular", Number = Ntn
            }
        ];
        data.Settings.Localization.Currency = "PKR";
        InvoiceTemplateFactory.EnsureDefaults(data);
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Pakistan = new PakistanEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2026, 10, 1), Environment = production ? EInvoiceEnvironment.Production : EInvoiceEnvironment.Test,
                RegisteredName = "ZARNIGAR TEXTILES", Ntn = Ntn, Province = "PUNJAB", Activity = "Wholesaler", Sector = "Wholesale / Retails"
            },
            Credentials = new EInvoiceCredentials { FbrSandboxToken = "sandbox-test", FbrProductionToken = production ? "production-test" : null }
        };

        Customer(data, Seaview, "Seaview Uniforms (Pvt) Ltd", "5172460", "Plot C-17, Sector 24, Korangi Industrial Area", "Karachi",
            new CustomerPakistan { BuyerType = FbrBuyerType.Registered, Province = "SINDH" });
        Customer(data, Bilal, "Bilal Tailors", "35202-4417893-5", "12 Main Bazaar, Ichhra", "Lahore",
            new CustomerPakistan { BuyerType = FbrBuyerType.Unregistered, Province = "PUNJAB" });
        Product(data, Lawn, "Cotton lawn, dyed, 60s x 60s, 92 x 88", "5208.3100", 420m);
        Product(data, Drill, "Cotton drill, dyed, 20s x 16s, 108 x 56", "5209.3200", 346m);
        Product(data, Sheeting, "PC 65/35 sheeting, bleached, 45s x 45s, 133 x 72", "5513.1100", 285m);
        return data;
    }

    private static void Customer(CompanyData data, string id, string name, string number, string street, string city, CustomerPakistan pakistan) =>
        data.Customers.Add(new Customer
        {
            Id = id, Name = name, CompanyName = name, TaxNumber = number,
            Address = new Address { Street = street, City = city, Country = "Pakistan" }, Pakistan = pakistan
        });

    private static void Product(CompanyData data, string id, string name, string hs, decimal price) =>
        data.Products.Add(new Product
        {
            Id = id, Name = name, ItemType = "Product", Type = CategoryType.Revenue, UnitPrice = price, UnitOfMeasure = "Meter",
            Pakistan = new ProductPakistan { HsCode = hs, FbrUnit = "Meter" }
        });

    /// <summary>A line of the product, with its HS code and FBR unit stamped on as the invoice window stamps them.</summary>
    public static LineItem Line(CompanyData data, string product, decimal metres, decimal? price = null)
    {
        var p = data.GetProduct(product)!;
        return new LineItem
        {
            ProductId = product, Description = p.Name, Quantity = metres, UnitPrice = price ?? p.UnitPrice, Unit = p.Pakistan!.FbrUnit!,
            HsnCode = p.Pakistan.HsCode, RetailPrice = p.Pakistan.RetailPrice
        };
    }

    /// <summary>A draft worked out the way the invoice window works it out: 18% sales tax, with 4% further tax for an unregistered buyer.</summary>
    public static Invoice Draft(CompanyData data, string customerId, DateTime issued, params LineItem[] lines)
    {
        var customer = data.GetCustomer(customerId)!;
        var buyer = customer.Pakistan!.BuyerType;
        foreach (var line in lines)
            line.TaxCodeId ??= buyer == FbrBuyerType.Unregistered ? "PK:standard-further" : "PK:standard";
        var invoice = new Invoice
        {
            Id = "INV-" + Guid.NewGuid().ToString("N")[..8], InvoiceNumber = string.Empty, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(30),
            LineItems = [.. lines], OriginalCurrency = "PKR", TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty,
            Status = InvoiceStatus.Draft, CreatedAt = issued, UpdatedAt = issued,
            Pakistan = new InvoicePakistan { BuyerType = buyer, SellerProvince = "PUNJAB", BuyerProvince = customer.Pakistan.Province }
        };
        InvoiceMath.RecomputeCodedTax(invoice, new TaxCodeCatalog(data, SalesTaxRulesService.Shared));
        invoice.TotalUSD = invoice.Total;
        return invoice;
    }

    /// <summary>Begins issuing a draft as the invoice window does, books it as sent, and waits for FBR's answer as it does before printing.</summary>
    public static async Task<EInvoiceIssue> IssueAsync(CompanyData data, Invoice invoice, FakePral pral)
    {
        var issue = EInvoiceIssuer.Begin(data, invoice) ?? throw new InvalidOperationException("FBR Digital Invoicing did not apply.");
        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        Assert.True(issue.NeedsAnswerBeforePrinting);
        invoice.Status = InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        await issue.SendBeforePrintingAsync(TimeSpan.FromSeconds(30), new HttpClient(pral));
        issue.Complete();
        return issue;
    }

    public static EInvoiceRouteContext Context(CompanyData data, FakePral pral, TimeProvider clock) =>
        EInvoiceRouteContext.For(data, EInvoiceCountry.Pakistan, new HttpClient(pral), clock);
}

/// <summary>Pakistan switched on for one test, with the e-invoicing switches and clock put back afterwards.</summary>
internal sealed class PakistanScope : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public PakistanScope(bool on = true)
    {
        EInvoicingRelease.Set(EInvoiceCountry.Pakistan, on);
        // Saturday 6 February 2027, 16:20:07.413 in Lahore, the moment the design's invoice reached FBR.
        _scope.Clock.Now = new DateTimeOffset(2027, 2, 6, 11, 20, 7, 413, TimeSpan.Zero);
    }

    public ManualClock Clock => _scope.Clock;

    public void Dispose()
    {
        FbrRoute.PostTimeout = TimeSpan.FromSeconds(60);
        _scope.Dispose();
    }
}
