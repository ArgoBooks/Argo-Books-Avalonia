using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Imported sales, purchases and invoices get a tax code and parts that keep the imported tax.</summary>
public class SpreadsheetImportTaxCodeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"taxcode_import_{Guid.NewGuid():N}.xlsx");
    private readonly SalesTaxRulesService _rules = SalesTaxTestRules.Service("CA");

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
        GC.SuppressFinalize(this);
    }

    private static CompanyData Company(string country, string? province, string cc, string agencyId)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = Guid.NewGuid().ToString("N"), Country = cc, AgencyId = agencyId, IsHome = true });
        return data;
    }

    private static CompanyData Quebec() => Company("Canada", "Quebec", "CA", "ca-rq");

    private static CompanyData Ontario() => Company("Canada", "Ontario", "CA", "ca-cra");

    private static CompanyData Zedland() => Company("Zedland", null, "ZZ", "zz-tax");

    private async Task<ImportOptions> ImportAsync(CompanyData data, string sheet, string[] headers, params object[][] rows)
    {
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet(sheet);
            for (int c = 0; c < headers.Length; c++)
                ws.Cell(1, c + 1).Value = headers[c];
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                    ws.Cell(r + 2, c + 1).Value = XLCellValue.FromObject(rows[r][c]);
            wb.SaveAs(_path);
        }

        var options = new ImportOptions { SkipExistingRecords = false, SkipFiledPeriods = true };
        await new SpreadsheetImportService { SalesTaxRules = _rules }.ImportFromExcelAsync(_path, data, options);
        return options;
    }

    [Fact]
    public async Task APurchaseRowWithTax_ForAQuebecCompany_GetsGstQst_WithPartsSummingToTheTax()
    {
        var data = Quebec();

        await ImportAsync(data, "Purchases", ["ID", "Date", "Product", "Unit Price", "Tax", "Total"],
            ["PUR-001", new DateTime(2027, 3, 15), "Paper", 100m, 14m, 114m]);

        var purchase = Assert.Single(data.Expenses);
        Assert.Equal("CA:gst-qst", purchase.TaxCodeId);
        Assert.Equal(14.00m, TaxPartMath.Tax(purchase.TaxParts));
        Assert.Equal(2, purchase.TaxParts.Count);
        Assert.Equal(14.00m, purchase.TaxAmount);
        Assert.Equal(114.00m, purchase.Total);
        Assert.Equal("QC", purchase.SupplyPlace?.Region);
    }

    [Fact]
    public async Task ATaxCodeColumnNamingAKnownCode_IsUsedInPlaceOfTheChoosersCode()
    {
        var data = Ontario();

        await ImportAsync(data, "Sales", ["ID", "Date", "Product", "Unit Price", "Tax", "Total", "Tax Code"],
            ["SAL-001", new DateTime(2027, 3, 15), "Widget", 100m, 5m, 105m, "CA:gst"],
            ["SAL-002", new DateTime(2027, 3, 15), "Widget", 100m, 13m, 113m, "not a code"]);

        var named = data.Revenues.Single(r => r.Id == "SAL-001");
        Assert.Equal("CA:gst", named.TaxCodeId);
        Assert.Equal([5.00m], named.TaxParts.Select(p => p.Amount));
        var unknown = data.Revenues.Single(r => r.Id == "SAL-002");
        Assert.Equal("CA:hst-on", unknown.TaxCodeId);
        Assert.Equal([13.00m], unknown.TaxParts.Select(p => p.Amount));
    }

    [Fact]
    public async Task AnExportedSale_KeepsItsCodeAndPricesIncludeTax_WhenImported()
    {
        var source = Ontario();
        source.Revenues.Add(new Revenue
        {
            Id = "SAL-001", Date = new DateTime(2027, 3, 15), Description = "Widget", Quantity = 1, UnitPrice = 105m, Amount = 105m, Subtotal = 105m,
            TaxAmount = 5m, Total = 105m, TaxCodeId = "CA:gst", PricesIncludeTax = true, OriginalCurrency = "CAD"
        });
        await new SpreadsheetExportService { SalesTaxRules = _rules }.ExportToExcelAsync(_path, source, ["Sales"], null, null);

        var target = Ontario();
        await new SpreadsheetImportService { SalesTaxRules = _rules }
            .ImportFromExcelAsync(_path, target, new ImportOptions { SkipExistingRecords = false });

        var sale = Assert.Single(target.Revenues);
        Assert.Equal("CA:gst", sale.TaxCodeId);
        Assert.True(sale.PricesIncludeTax);
        Assert.Equal(5.00m, sale.TaxAmount);
        Assert.Equal(105.00m, sale.Total);
        Assert.Equal([5.00m], sale.TaxParts.Select(p => p.Amount));
        Assert.Equal(100.00m, sale.TaxParts[0].Taxable);
    }

    [Fact]
    public async Task AZedlandSaleWithNoTaxColumn_InAFileWhosePricesIncludeTax_WorksItsTaxOutFromInsideTheTotal()
    {
        var data = Zedland();

        await ImportAsync(data, "Sales", ["ID", "Date", "Product", "Unit Price", "Total"],
            ["SAL-001", new DateTime(2027, 7, 15), "Widget", 121m, 121m]);

        var sale = Assert.Single(data.Revenues);
        Assert.Equal("ZZ:standard", sale.TaxCodeId);
        Assert.True(sale.PricesIncludeTax);
        Assert.Equal(21.00m, sale.TaxAmount);
        Assert.Equal(121.00m, sale.Total);
        Assert.Equal(100.00m, sale.Total - sale.TaxAmount);
        var part = Assert.Single(sale.TaxParts);
        Assert.Equal(21.00m, part.Amount);
        Assert.Equal(100.00m, part.Taxable);
        Assert.Equal(21m, part.Percent);
    }

    [Fact]
    public async Task AnImportedRowInAFiledPeriod_IsStillLeftOut()
    {
        var data = Ontario();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly, PeriodStart = new DateTime(2027, 1, 1), PeriodEnd = new DateTime(2027, 1, 31),
            DueDate = new DateTime(2027, 2, 28), Currency = "CAD"
        });

        var options = await ImportAsync(data, "Sales", ["ID", "Date", "Product", "Unit Price", "Tax", "Total", "Tax Code"],
            ["SAL-001", new DateTime(2027, 1, 15), "Widget", 100m, 13m, 113m, "CA:hst-on"],
            ["SAL-002", new DateTime(2027, 2, 15), "Widget", 100m, 13m, 113m, "CA:hst-on"]);

        var kept = Assert.Single(data.Revenues);
        Assert.Equal("SAL-002", kept.Id);
        Assert.Equal(1, options.LockedSkippedCount);
    }

    [Fact]
    public async Task ReimportingAnExistingSale_LeavesItsCodeAndParts()
    {
        var data = Ontario();
        var saved = new RecordedTaxPart { AgencyId = "ca-cra", PartId = "ca-hst-on", Name = "HST", Percent = 13m, Taxable = 100m, Amount = 13.01m, ClaimableShare = 1m };
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-001", Date = new DateTime(2027, 3, 15), Description = "Widget", Quantity = 1, UnitPrice = 100m, Amount = 100m, Subtotal = 100m,
            TaxAmount = 13.01m, Total = 113.01m, TaxCodeId = "CA:hst-on", TaxParts = [saved], OriginalCurrency = "CAD",
            SupplyPlace = new SupplyPlace { Country = "CA", Region = "ON" }
        });

        await ImportAsync(data, "Sales", ["ID", "Date", "Product", "Unit Price", "Tax", "Total", "Tax Code"],
            ["SAL-001", new DateTime(2027, 3, 15), "Widget", 100m, 13.01m, 113.01m, "CA:hst-on"]);

        var sale = Assert.Single(data.Revenues);
        Assert.Equal("CA:hst-on", sale.TaxCodeId);
        Assert.Equal(13.01m, sale.TaxAmount);
        Assert.Equal(113.01m, sale.Total);
        Assert.Equal(13.01m, Assert.Single(sale.TaxParts).Amount);
    }

    [Fact]
    public async Task AnImportedInvoice_GivesItsLinesTheChoosersCode_AndItsRevenueTheParts()
    {
        var data = Quebec();

        await ImportAsync(data, "Invoices", ["ID", "Invoice #", "Customer ID", "Issue Date", "Subtotal", "Tax", "Total", "Paid", "Status"],
            ["INV-001", "#INV-001", "", new DateTime(2027, 3, 15), 100m, 14.98m, 114.98m, 114.98m, "Paid"]);

        var invoice = Assert.Single(data.Invoices);
        Assert.Equal(14.98m, invoice.TaxAmount);
        Assert.Equal(14.98m, TaxPartMath.Tax(invoice.TaxParts));
        Assert.Equal(2, invoice.TaxParts.Count);
        var revenue = Assert.Single(data.Revenues);
        Assert.Equal("CA:gst-qst", revenue.TaxCodeId);
        Assert.Equal(invoice.TaxParts.Select(p => p.Amount), revenue.TaxParts.Select(p => p.Amount));
    }

    [Fact]
    public async Task ASaleRowWithATotalAboveItsPrice_AndNoTaxColumn_KeepsTheDifferenceAsItsTax()
    {
        var data = Zedland();

        await ImportAsync(data, "Sales", ["ID", "Date", "Product", "Unit Price", "Total"],
            ["SAL-001", new DateTime(2027, 7, 15), "Widget", 100m, 121m]);

        var sale = Assert.Single(data.Revenues);
        Assert.Equal("ZZ:standard", sale.TaxCodeId);
        Assert.False(sale.PricesIncludeTax);
        Assert.Equal(21.00m, sale.TaxAmount);
        Assert.Equal(100m, sale.Amount);
        Assert.Equal(121.00m, sale.Total);
        Assert.Equal(100m, sale.BeforeTax(sale.Amount));
        var part = Assert.Single(sale.TaxParts);
        Assert.Equal(21.00m, part.Amount);
        Assert.Equal(100.00m, part.Taxable);
    }

    [Fact]
    public async Task AnInvoiceWithATotalAboveItsSubtotal_AndNoTaxColumn_KeepsTheDifferenceAsItsTax()
    {
        var data = Zedland();

        await ImportAsync(data, "Invoices", ["ID", "Invoice #", "Customer ID", "Issue Date", "Subtotal", "Total", "Paid", "Status"],
            ["INV-001", "#INV-001", "", new DateTime(2027, 7, 15), 100m, 121m, 0m, "Sent"]);

        var invoice = Assert.Single(data.Invoices);
        Assert.False(invoice.PricesIncludeTax);
        Assert.Equal(100m, invoice.Subtotal);
        Assert.Equal(21.00m, invoice.TaxAmount);
        Assert.Equal(121.00m, invoice.Total);
        Assert.Equal(21.00m, TaxPartMath.Tax(invoice.TaxParts));
    }

    [Fact]
    public async Task ASaleRowWithATaxOfZero_GetsTheHomeNoTaxCode()
    {
        var data = Ontario();

        await ImportAsync(data, "Sales", ["ID", "Date", "Product", "Unit Price", "Tax", "Total"],
            ["SAL-001", new DateTime(2027, 3, 15), "Widget", 100m, 0m, 100m]);

        var sale = Assert.Single(data.Revenues);
        Assert.Equal("CA:none", sale.TaxCodeId);
        Assert.Empty(sale.TaxParts);
        Assert.Equal(0m, sale.TaxAmount);
        Assert.Equal(100m, sale.Total);
    }

    [Fact]
    public async Task ASaleNamingAnImportedInvoice_TakesTheInvoicesCodeAndParts()
    {
        var data = Ontario();
        data.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer
        {
            Id = "CUS-QC", Name = "Montreal Buyer", Address = new Address { Country = "Canada", State = "QC" }
        });

        using (var wb = new XLWorkbook())
        {
            var invoices = wb.AddWorksheet("Invoices");
            object[] invoiceHeaders = ["ID", "Invoice #", "Customer ID", "Issue Date", "Subtotal", "Tax", "Total", "Paid", "Status"];
            object[] invoiceRow = ["INV-001", "#INV-001", "CUS-QC", new DateTime(2027, 3, 15), 100m, 5m, 105m, 105m, "Paid"];
            for (int c = 0; c < invoiceHeaders.Length; c++)
            {
                invoices.Cell(1, c + 1).Value = XLCellValue.FromObject(invoiceHeaders[c]);
                invoices.Cell(2, c + 1).Value = XLCellValue.FromObject(invoiceRow[c]);
            }

            var sales = wb.AddWorksheet("Sales");
            object[] saleHeaders = ["ID", "Date", "Product", "Unit Price", "Tax", "Total", "Invoice ID"];
            object[] saleRow = ["SAL-001", new DateTime(2027, 3, 15), "Widget", 100m, 5m, 105m, "INV-001"];
            for (int c = 0; c < saleHeaders.Length; c++)
            {
                sales.Cell(1, c + 1).Value = XLCellValue.FromObject(saleHeaders[c]);
                sales.Cell(2, c + 1).Value = XLCellValue.FromObject(saleRow[c]);
            }

            wb.SaveAs(_path);
        }

        await new SpreadsheetImportService { SalesTaxRules = _rules }
            .ImportFromExcelAsync(_path, data, new ImportOptions { SkipExistingRecords = false });

        var invoice = Assert.Single(data.Invoices);
        // A Quebec customer of an Ontario company pays GST alone, while the sale on its own would take Ontario's HST.
        Assert.Equal(["ca-gst"], invoice.TaxParts.Select(p => p.PartId));
        var sale = Assert.Single(data.Revenues);
        Assert.Equal("INV-001", sale.InvoiceId);
        Assert.Equal("CA:gst", sale.TaxCodeId);
        Assert.Equal(invoice.TaxParts.Select(p => (p.PartId, p.Amount)), sale.TaxParts.Select(p => (p.PartId, p.Amount)));
        Assert.Equal(5.00m, sale.TaxAmount);
    }

    [Fact]
    public async Task AnInvoiceRowMovingASavedInvoiceToAnotherCustomer_IsTheLastUsedCodeForThatCustomersLaterSales()
    {
        var data = Company("United States", "Texas", "US", "us-tx");
        foreach (var (id, percent) in new[] { ("custom:tx-dallas", 8.25m), ("custom:tx-austin", 8.25m) })
            data.TaxCodes.Add(new TaxCode
            {
                Id = id, Name = id, Treatment = TaxTreatment.Standard, Country = "US", Region = "TX",
                Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "us-tx", Name = "Sales tax", Percent = percent }]
            });
        foreach (var id in new[] { "CUS-A", "CUS-B" })
            data.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer
            {
                Id = id, Name = id, Address = new Address { Country = "United States", State = "Texas" }
            });
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-001", Date = new DateTime(2027, 1, 10), CustomerId = "CUS-B", Amount = 100m, Subtotal = 100m, TaxAmount = 8.25m, Total = 108.25m,
            TaxCodeId = "custom:tx-dallas", SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" }, OriginalCurrency = "USD"
        });
        data.Invoices.Add(new Invoice
        {
            Id = "INV-001", InvoiceNumber = "#INV-001", CustomerId = "CUS-A", IssueDate = new DateTime(2027, 2, 5), Status = InvoiceStatus.Sent,
            Subtotal = 100m, TaxAmount = 8.25m, Total = 108.25m, Balance = 108.25m, OriginalCurrency = "USD",
            SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" },
            LineItems = [new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100m, TaxCodeId = "custom:tx-austin" }]
        });

        using (var wb = new XLWorkbook())
        {
            void Sheet(string name, object[] headers, object[] row)
            {
                var ws = wb.AddWorksheet(name);
                for (int c = 0; c < headers.Length; c++)
                {
                    ws.Cell(1, c + 1).Value = XLCellValue.FromObject(headers[c]);
                    ws.Cell(2, c + 1).Value = XLCellValue.FromObject(row[c]);
                }
            }

            object[] saleHeaders = ["ID", "Date", "Customer ID", "Product", "Unit Price", "Tax", "Total"];
            Sheet("Sales", saleHeaders, ["SAL-002", new DateTime(2027, 1, 20), "CUS-B", "Widget", 100m, 8.25m, 108.25m]);
            Sheet("Invoices", ["ID", "Customer ID"], ["INV-001", "CUS-B"]);
            Sheet("Revenue", saleHeaders, ["SAL-003", new DateTime(2027, 3, 10), "CUS-B", "Widget", 100m, 8.25m, 108.25m]);
            wb.SaveAs(_path);
        }

        await new SpreadsheetImportService { SalesTaxRules = SalesTaxTestRules.Service("US") }
            .ImportFromExcelAsync(_path, data, new ImportOptions { SkipExistingRecords = false });

        Assert.Equal("CUS-B", data.Invoices.Single().CustomerId);
        Assert.Equal("custom:tx-dallas", data.Revenues.Single(r => r.Id == "SAL-002").TaxCodeId);
        Assert.Equal("custom:tx-austin", data.Revenues.Single(r => r.Id == "SAL-003").TaxCodeId);
    }
}
