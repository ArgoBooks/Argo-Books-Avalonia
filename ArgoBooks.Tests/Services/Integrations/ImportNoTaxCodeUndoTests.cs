using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>Undoing an import takes away the "No tax" code it made for a company whose country Argo Books hasn't checked.</summary>
public class ImportNoTaxCodeUndoTests
{
    private static readonly DateTime Date = new(2027, 3, 15);

    /// <summary>A company in a country with no rules held, taxing its sales with a 13% code of its own.</summary>
    private static CompanyData Unchecked()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "Ontario";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "custom:CA", IsHome = true });
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:ca-13", Name = "Sales tax 13%", Treatment = TaxTreatment.Standard, Country = "CA", IsDefault = true,
            Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "custom:CA", Name = "Sales tax", Percent = 13m }]
        });
        return data;
    }

    [Fact]
    public void UndoingAStripeImport_TakesAwayTheNoTaxCodeItMade_AndRedoPutsItBack()
    {
        var data = Unchecked();
        long created = new DateTimeOffset(Date.AddHours(12)).ToUnixTimeSeconds();
        var charge = new StripeChargeDetail("ch_1", created, 10000, 0, "cad", null, null, "Widget", 0, 0, 0);

        var creation = new StripeSyncService(new StripeApiClient(new HttpClient()))
            .ImportPreview(data, new StripeSyncPreview([charge], "ch_1", [], [], null, []));

        Assert.Equal(TaxCodeChooser.CustomNoTaxId, Assert.Single(data.Revenues).TaxCodeId);
        Assert.Contains(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);

        creation.Undo(data);
        Assert.DoesNotContain(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
        Assert.Contains(data.TaxCodes, c => c.Id == "custom:ca-13");

        creation.Redo(data);
        Assert.Contains(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
    }

    [Fact]
    public void UndoingAnApiImport_TakesAwayTheNoTaxCodeItMade()
    {
        var data = Unchecked();
        var sale = new ArgoRevenue(
            Id: "rev_1", Description: "Order #9",
            Amount: 10000, Currency: "CAD", TaxAmount: 0, DiscountAmount: 0, FeeAmount: 0,
            OccurredOn: "2027-03-15", Customer: null, Category: null, PaymentMethod: null,
            Reference: null, Notes: null, LineItems: null,
            Import: new ArgoImportState("pending", null, null, null));
        var creation = new ArgoApiImportCreation();

        new ArgoApiImporter(SalesTaxTestRules.Service()).Import(data,
            new ArgoApiSyncPreview([], [], [], [], [], [sale], [], new Dictionary<string, ArgoExternalRef>()), creation);

        Assert.Equal(TaxCodeChooser.CustomNoTaxId, Assert.Single(data.Revenues).TaxCodeId);

        creation.Undo(data);
        Assert.DoesNotContain(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
    }

    [Fact]
    public async Task UndoingASpreadsheetImport_TakesAwayTheNoTaxCodeItMade_AndRedoPutsItBack()
    {
        var data = Unchecked();
        string path = Path.Combine(Path.GetTempPath(), $"notax_undo_{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.AddWorksheet("Sales");
                object[] headers = ["ID", "Date", "Product", "Unit Price", "Tax", "Total"];
                object[] row = ["SAL-001", Date, "Widget", 100m, 0m, 100m];
                for (int c = 0; c < headers.Length; c++)
                {
                    ws.Cell(1, c + 1).Value = XLCellValue.FromObject(headers[c]);
                    ws.Cell(2, c + 1).Value = XLCellValue.FromObject(row[c]);
                }
                wb.SaveAs(path);
            }

            var beforeImport = App.CreateCompanyDataSnapshot(data);
            await new SpreadsheetImportService { SalesTaxRules = SalesTaxTestRules.Service() }
                .ImportFromExcelAsync(path, data, new ImportOptions { SkipExistingRecords = false });
            var afterImport = App.CreateCompanyDataSnapshot(data);
            Assert.Equal(TaxCodeChooser.CustomNoTaxId, Assert.Single(data.Revenues).TaxCodeId);

            App.RestoreCompanyDataFromSnapshot(data, beforeImport);
            Assert.DoesNotContain(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
            Assert.Contains(data.TaxCodes, c => c.Id == "custom:ca-13");

            App.RestoreCompanyDataFromSnapshot(data, afterImport);
            Assert.Contains(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static async Task<(string Before, string After)> ImportZeroTaxSaleAsync(CompanyData data)
    {
        string path = Path.Combine(Path.GetTempPath(), $"notax_undo_{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.AddWorksheet("Sales");
                object[] headers = ["ID", "Date", "Product", "Unit Price", "Tax", "Total"];
                object[] row = ["SAL-001", Date, "Widget", 100m, 0m, 100m];
                for (int c = 0; c < headers.Length; c++)
                {
                    ws.Cell(1, c + 1).Value = XLCellValue.FromObject(headers[c]);
                    ws.Cell(2, c + 1).Value = XLCellValue.FromObject(row[c]);
                }
                wb.SaveAs(path);
            }

            var before = App.CreateCompanyDataSnapshot(data);
            await new SpreadsheetImportService { SalesTaxRules = SalesTaxTestRules.Service() }
                .ImportFromExcelAsync(path, data, new ImportOptions { SkipExistingRecords = false });
            return (before, App.CreateCompanyDataSnapshot(data));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task UndoingAndRedoingASpreadsheetImport_LeavesACodeTheOwnerMadeSince()
    {
        var data = Unchecked();
        var (before, after) = await ImportZeroTaxSaleAsync(data);
        var owners = new TaxCode
        {
            Id = "custom:tax-7", Name = "Tax at 7%", Treatment = TaxTreatment.Standard, Country = "CA",
            Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "custom:CA", Name = "Sales tax", Percent = 7m }]
        };
        data.TaxCodes.Add(owners);

        App.RestoreCompanyDataFromSnapshot(data, before, after);
        Assert.DoesNotContain(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
        Assert.Contains(owners, data.TaxCodes);

        App.RestoreCompanyDataFromSnapshot(data, after, before);
        Assert.Contains(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
        Assert.Contains(owners, data.TaxCodes);
    }

    [Fact]
    public async Task UndoingASpreadsheetImport_DoesNotBringBackACodeTheOwnerDeletedSince()
    {
        var data = Unchecked();
        var (before, after) = await ImportZeroTaxSaleAsync(data);
        data.TaxCodes.RemoveAll(c => c.Id == "custom:ca-13");

        App.RestoreCompanyDataFromSnapshot(data, before, after);

        Assert.DoesNotContain(data.TaxCodes, c => c.Id == "custom:ca-13");
        Assert.DoesNotContain(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
    }

    [Theory]
    [InlineData("category")]
    [InlineData("recurringSale")]
    [InlineData("recurringInvoice")]
    public void UndoingAStripeImport_KeepsTheNoTaxCode_WhileSomethingElseNamesIt(string user)
    {
        var data = Unchecked();
        long created = new DateTimeOffset(Date.AddHours(12)).ToUnixTimeSeconds();
        var creation = new StripeSyncService(new StripeApiClient(new HttpClient()))
            .ImportPreview(data, new StripeSyncPreview([new StripeChargeDetail("ch_1", created, 10000, 0, "cad", null, null, "Widget", 0, 0, 0)], "ch_1", [], [], null, []));
        switch (user)
        {
            case "category":
                data.Categories.Add(new ArgoBooks.Core.Models.Entities.Category { Id = "CAT-9", Name = "Exports", TaxCodeId = TaxCodeChooser.CustomNoTaxId });
                break;
            case "recurringSale":
                data.RecurringTransactions.Add(new ArgoBooks.Core.Models.Transactions.RecurringTransaction
                {
                    Id = "REC-TXN-1", Type = ArgoBooks.Core.Enums.CategoryType.Revenue,
                    RevenueTemplate = new ArgoBooks.Core.Models.Transactions.Revenue { TaxCodeId = TaxCodeChooser.CustomNoTaxId }
                });
                break;
            case "recurringInvoice":
                data.RecurringInvoices.Add(new ArgoBooks.Core.Models.Transactions.RecurringInvoice
                {
                    Id = "REC-INV-1",
                    Template = new ArgoBooks.Core.Models.Transactions.Invoice
                    {
                        LineItems = [new ArgoBooks.Core.Models.Common.LineItem { Description = "Export", TaxCodeId = TaxCodeChooser.CustomNoTaxId }]
                    }
                });
                break;
        }

        creation.Undo(data);

        Assert.Contains(data.TaxCodes, c => c.Id == TaxCodeChooser.CustomNoTaxId);
    }
}
